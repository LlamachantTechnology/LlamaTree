using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using LlamaTree.Git;
using LlamaTree.Git.GitHub;
using LlamaTree.Sessions;
using LlamaTree.Teams.Engineering.Facts;
using LlamaTree.Teams.Engineering.Journal;

namespace LlamaTree.Teams.Engineering.PullRequests;

/// <summary>
/// Brings a pull request's head H and base B into the repository, exactly as they were observed, without touching
/// anything of the person's: not the folder, the index, a stash, a branch, a remote-tracking branch, FETCH_HEAD, a
/// hook or a setting. The fetch goes through a remote the checkout's own settings name, only once the person trusts
/// those settings, with every name checked before git is given it, and writes only refs of LlamaTree's own
/// (<see cref="PullRequestRefs"/>). What came is then held against the observation by full object id; where a ref
/// had moved meanwhile nothing is kept, and whatever was reserved on the observation no longer stands.
/// <para>
/// Every git command of a pull request's preparation is started here (<see cref="GitAsync"/>), so that none of them
/// runs a program the repository, a tree or the person's own settings name: no hook, no merge driver, no filter.
/// That holds whether the repository is trusted or not; and nothing is started at all in one that isn't
/// (<see cref="GateAsync"/>).
/// </para>
/// <para>
/// One of these is one window's. A preparation it is at is held (<see cref="Hold"/>) by a lock file in
/// <paramref name="folder"/>, which every window of the project shares and which is never inside a checkout: a sweep
/// (<see cref="SweepAsync"/>) by another window, or by this one, leaves a held preparation's refs alone. What an
/// operation here or in <see cref="PullRequestCombinations"/> made stays held until the window is told the run that
/// names it was saved (<see cref="Saved"/>).
/// </para>
/// </summary>
/// <param name="folder">Where the locks are kept: the same folder for every window, outside any checkout.</param>
/// <param name="options">What this window's git commands are given (<see cref="PullRequestHeadsOptions"/>): the app's own, or a test's.</param>
internal sealed partial class PullRequestHeads(string folder, PullRequestHeadsOptions options, JournalFiles? files = null) : IDisposable
{
    /// <summary>What this window was given, for the operations that are given the window.</summary>
    internal PullRequestHeadsOptions Options => options;

    private readonly JournalFiles files = files ?? new JournalFiles();
    private readonly Dictionary<string, Holding> held = new(StringComparer.Ordinal);

    private static readonly TimeSpan FetchWithin = TimeSpan.FromMinutes(5);
    internal const string Zero = "0000000000000000000000000000000000000000";

    /// <summary>How long a ref is left by a sweep after it was made, whatever is said to be referenced: what made it may not have been saved yet.</summary>
    public static readonly TimeSpan SweepGrace = TimeSpan.FromMinutes(10);

    /// <summary>In what a sweep is told is referenced: what is referenced couldn't be read whole, so everything is.</summary>
    public const string Everything = "*";

    /// <summary>
    /// Settings every git command here is given, which outrank the repository's and the person's own. With the
    /// hooks' folder and the attributes file of <see cref="Nothing"/>: text is merged by git's own way whatever
    /// "merge.default" names, never renormalised through a filter and with conflicts marked the plain way, a diff ignores nothing of a submodule, a log verifies no signature (which starts
    /// gpg), alternates aren't listed by a command, a file is written
    /// whatever a sparse checkout says, nothing is cleaned up or maintained on the side, nothing is taken from an
    /// address a remote only suggests, and no remote is a command line ("ext::").
    /// <para>
    /// And what a commit is built on, and what is reachable from it, is read from the objects alone. Beside the
    /// objects a repository keeps files that say the same faster, which anyone who can write into its folder can
    /// write to say something else, and which the trust check does not look at: a commit-graph (a commit's
    /// parents; "core.commitGraph"), a multi-pack index (where an object is; "core.multiPackIndex"), and bitmaps
    /// (what is reachable; "pack.useBitmaps", "pack.useBitmapBoundaryTraversal"). None of them is read by any git
    /// here, the git that sends included, whichever object folder they lie in (the repository's own or one its
    /// alternates name); "pack.useSparse" is given too, so that what a push gathers is walked the plain way. A
    /// graft file and replace refs are left out by variables (<see cref="SafeEnvironment"/>), a repository with only
    /// part of its history or an extension not known here is judged by nothing (<see cref="ShallowAsync"/>), and
    /// no program is started to list an alternate's refs ("core.alternateRefsCommand").
    /// No setting reaches the objects themselves: git reads one from where a file says it is and does not hash
    /// it again. What a judgment rests on is therefore read as bytes and held to its id here
    /// (<see cref="TrueObjectsAsync"/>, which says what is and what is not). The multi-pack index and the bitmaps
    /// are tried only as settings that are read, not with a file altered by hand. Alternates are read as git
    /// reads them, their objects held to their ids like any other. How refs are kept
    /// (packed-refs, reftable) says where a name points, not what a commit is, and every commit here is named in full.
    /// </para>
    /// </summary>
    private static readonly IReadOnlyList<(string Key, string Value)> Safe =
    [
        ("core.fsmonitor", "false"), ("core.alternateRefsCommand", ""), ("core.sparseCheckout", "false"),
        ("merge.default", "text"), ("merge.renormalize", "false"), ("merge.conflictStyle", "merge"), ("diff.ignoreSubmodules", "none"), ("log.showSignature", "false"),
        ("gc.auto", "0"), ("maintenance.auto", "false"), ("fetch.writeCommitGraph", "false"), ("fetch.bundleURI", ""), ("transfer.bundleURI", "false"),
        ("fetch.recurseSubmodules", "false"), ("submodule.recurse", "false"), ("protocol.ext.allow", "never"),
        // A commit's parents and what is reachable are read from the objects, never from a file beside them.
        ("core.commitGraph", "false"), ("core.multiPackIndex", "false"), ("pack.useBitmaps", "false"), ("pack.useBitmapBoundaryTraversal", "false"), ("pack.useSparse", "false"),
        // What a diff shows as text is git's own to say, by the bytes: no setting calls every file a binary
        // ("diff.default.binary"; "auto" is git's own way) or makes a small file too large to show, and a diff is
        // laid out the one way whatever the person likes.
        ("diff.default.binary", "auto"), ("core.bigFileThreshold", "512m"), ("diff.suppressBlankEmpty", "false"), ("diff.indentHeuristic", "true"),
        // The graft file every git here is given has nothing in it (SafeEnvironment): git's hint that such files are going away is about no file of the person's, and is not printed.
        ("advice.graftFileDeprecated", "false"),
    ];

    /// <summary>The names of the settings no command may ask for a value of its own for: <see cref="Safe"/>, the hooks' folder and the attributes file. Without regard to case, as git reads them.</summary>
    private static readonly HashSet<string> SafeKeys = new([.. Safe.Select(s => s.Key), "core.hooksPath", "core.attributesFile"], StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Why <paramref name="key"/> may not be given as a command's own setting, or null when it may: it is one of
    /// the safe ones (<see cref="SafeKeys"/>); it names a file of more settings ("include.path", "includeIf.*.path"),
    /// which could set any of them; or it is not a setting's name as it stands (a blank or a character that isn't
    /// seen in it, which git would refuse or read as another name).
    /// </summary>
    private static string? SettingProblem(string key)
    {
        if (key.Length == 0 || key != key.Trim() || key.Any(char.IsControl)) return "is not a setting's name as it is written (a blank at an end, or a character that isn't seen)";
        if (SafeKeys.Contains(key)) return "is one every git command here is given a safe value for";
        if (key.StartsWith("include.", StringComparison.OrdinalIgnoreCase) || key.StartsWith("includeIf.", StringComparison.OrdinalIgnoreCase)) return "names a file of more settings, which could give any of the safe ones another value";
        return null;
    }

    private static readonly object NothingLock = new();
    private static (string Root, string Hooks, string Empty)? nothing;

    /// <summary>
    /// A folder with no hook in it and a file with nothing in it, of the app's own, which git is pointed at for its
    /// hooks, for the person's attributes and for grafts. Not "/dev/null": on Windows git takes that for a folder at
    /// the top of the drive, where anyone who may write there can put a hook. Made for this account alone
    /// (<see cref="JournalFiles.MakeFolder"/>), and looked at before every use: the folder a real folder with
    /// nothing in it, the file a real file of no length. When they are not that any more they are left where they
    /// are and a fresh pair is made. Throws when none can be made: no git command is started then.
    /// </summary>
    internal static (string Hooks, string Empty) Nothing(PullRequestHeadsOptions options)
    {
        static bool Good(string hooks, string empty)
        {
            try
            {
                var (folder, file) = (new DirectoryInfo(hooks), new FileInfo(empty));
                return folder.Exists && !folder.Attributes.HasFlag(FileAttributes.ReparsePoint) && !folder.EnumerateFileSystemInfos().Any()
                    && file.Exists && !file.Attributes.HasFlag(FileAttributes.ReparsePoint) && file.Length == 0;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return false; }
        }
        var root = Path.GetFullPath(options.SafeRoot ?? Path.Combine(SessionStore.AppDataFolder, "engineering", "git-nothing"));
        lock (NothingLock)
        {
            if (nothing is { } known && known.Root == root && Good(known.Hooks, known.Empty)) return (known.Hooks, known.Empty);
            var maker = new JournalFiles();
            // Looked at before anything is done to it: an access list is never set through a link.
            if (Linked(root)) throw new IOException("The folder git's empty files are kept in is a link, so git isn't started.");
            maker.MakeFolder(root);
            foreach (var name in new[] { "", "-" + Guid.NewGuid().ToString("N") })
            {
                var (hooks, empty) = (Path.Combine(root, "no-hooks" + name), Path.Combine(root, "nothing" + name));
                if (!Directory.Exists(hooks)) maker.MakeFolder(hooks);
                if (!File.Exists(empty) && !Directory.Exists(empty)) using (new FileStream(empty, FileMode.CreateNew, FileAccess.Write, FileShare.Read)) { }
                if (!Good(hooks, empty)) continue;
                nothing = (root, hooks, empty);
                return (hooks, empty);
            }
            throw new IOException("A folder with no hooks in it couldn't be made for git, so git isn't started.");
        }
    }

    /// <summary>Whether there is something at <paramref name="path"/> that stands for another place (a link, a junction), asked of the thing itself and not of what it points to. Nothing there is no link.</summary>
    internal static bool Linked(string path)
    {
        try { return File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint); }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return false; }
    }

    private static readonly string[] Own = ["GIT_INDEX_FILE", "GIT_WORK_TREE"];

    /// <summary>The variables by which the environment says how a diff is made ("GIT_DIFF_OPTS": how many lines of context), which program shows or edits something, or what a program git starts for a diff is told: each taken away. ("GIT_EXTERNAL_DIFF" is taken away beside them, and the pager is "cat".)</summary>
    private static readonly string[] DiffVariables = ["GIT_DIFF_OPTS", "GIT_DIFF_PATH_COUNTER", "GIT_DIFF_PATH_TOTAL", "PAGER", "LESS", "LV", "GIT_EDITOR", "GIT_SEQUENCE_EDITOR", "GIT_MERGE_AUTOEDIT"];

    /// <summary>The variables by which git is told to write down what it does: each turned off, which outranks a target the settings name.</summary>
    private static readonly string[] Traces =
    [
        "GIT_TRACE2", "GIT_TRACE2_EVENT", "GIT_TRACE2_PERF", "GIT_TRACE", "GIT_TRACE_PACKET", "GIT_TRACE_PACKFILE", "GIT_TRACE_PACK_ACCESS", "GIT_TRACE_PERFORMANCE",
        "GIT_TRACE_SETUP", "GIT_TRACE_SHALLOW", "GIT_TRACE_CURL", "GIT_TRACE_REFS", "GIT_TRACE_FSMONITOR", "GIT_TRACE_BLOOM_FILTER",
    ];

    /// <summary>
    /// Git in <paramref name="repo"/> and nowhere else, whatever started LlamaTree, and with nothing of the
    /// repository's or the person's choosing run by it, as far as git can be told (<see cref="SafeEnvironment"/>).
    /// Where that can't be arranged, git is not started and the answer is a failure; and so is it where git can't
    /// be started at all (the folder is gone, as a worktree's that was removed; there is no git to run). Nothing
    /// but being cancelled is ever thrown from here.
    /// </summary>
    /// <param name="settings">More settings for this command. None of them may be one the safe set has (<see cref="SafeEnvironment"/>): then git is not started.</param>
    internal static async Task<GitResult> GitAsync(PullRequestHeadsOptions options, string repo, IEnumerable<string> args, CancellationToken ct = default, TimeSpan? timeout = null, int? max = null,
        IReadOnlyDictionary<string, string?>? environment = null, string? stdin = null, bool network = false, IReadOnlyList<(string Key, string Value)>? settings = null)
    {
        IReadOnlyDictionary<string, string?> env;
        // Whatever keeps the variables from being made (a root that is no path, a folder that can't be made): git
        // is not started, and that is a failure like any other of git's. Only being cancelled is let through.
        try { env = SafeEnvironment(options, environment, network, settings); }
        catch (Exception ex) when (ex is not OperationCanceledException) { return new GitResult(1, [], "Git wasn't started: what it is to be started with couldn't be made ready. " + ex.Message); }
        try { return await GitService.RunAsync(repo, args, stdin, ct, max, env, timeout ?? TimeSpan.FromMinutes(2)); }
        catch (Exception ex) when (ex is not OperationCanceledException) { return new GitResult(1, [], "Git wasn't started here: " + ex.Message); }
    }

    /// <summary>
    /// The variables <see cref="GitAsync"/> starts git with, also for a git command that something else starts and
    /// that is to run nothing of the repository's choosing either. What a test gives
    /// (<see cref="PullRequestHeadsOptions.Isolation"/>) and what the operation itself asks for
    /// (<paramref name="environment"/>) come first, so that neither can change any of what follows: the variables that would point git at another repository
    /// or add settings are taken out (<see cref="GitService.RepositoryVariables"/>); objects are read as they are,
    /// never as a replace ref or a graft would have them (GIT_NO_REPLACE_OBJECTS, and a graft file of the app's own
    /// with nothing in it); the system's attributes aren't read; no credential is asked for; unless it is the fetch
    /// itself (<paramref name="network"/>) nothing that is missing is fetched on the side; and <see cref="Safe"/>
    /// with the hooks' folder and the attributes file of <see cref="Nothing"/> is given as settings. Throws when
    /// <see cref="Nothing"/> does, and when <paramref name="settings"/> names a setting that is one of those: a
    /// later value would outrank the safe one, so it is refused and not overridden.
    /// </summary>
    internal static IReadOnlyDictionary<string, string?> SafeEnvironment(PullRequestHeadsOptions options, IReadOnlyDictionary<string, string?>? environment = null, bool network = false, IReadOnlyList<(string Key, string Value)>? settings = null)
    {
        foreach (var (key, _) in settings ?? [])
            if (SettingProblem(key) is { } problem)
                throw new ArgumentException($"The setting {(key.Length > 60 ? key[..60] + "…" : key).Trim()} {problem}: a command may not ask for it.", nameof(settings));
        var (hooks, empty) = Nothing(options);
        var env = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var (name, value) in options.Isolation) env[name] = value;
        // What an operation asks for itself (who commits; an index and a folder of its own) comes before the safety
        // variables too, and can change none of them. Of the variables that point git somewhere, it keeps only the
        // two that are an operation's own index and the folder it writes a copy into.
        foreach (var (name, value) in environment ?? new Dictionary<string, string?>()) env[name] = value;
        foreach (var name in GitService.RepositoryVariables)
            if (!(Own.Contains(name) && environment?.ContainsKey(name) == true)) env[name] = null;
        // Nothing is traced into a file the person's settings name ("trace2.*Target"), or one a variable names.
        foreach (var name in Traces) env[name] = "0";
        foreach (var (name, value) in PullRequestService.CredentialEnvironment) env[name] = value;
        (env["GIT_ATTR_NOSYSTEM"], env["GIT_NO_REPLACE_OBJECTS"], env["GIT_GRAFT_FILE"]) = ("1", "1", empty);
        (env["GIT_REPLACE_REF_BASE"], env["GIT_SHALLOW_FILE"], env["GIT_EXTERNAL_DIFF"]) = (null, null, null);
        // Nothing of the environment says how a diff is made or shown, or starts a program to show or edit one.
        foreach (var name in DiffVariables) env[name] = null;
        env["GIT_PAGER"] = "cat";
        env["GIT_NO_LAZY_FETCH"] = network ? null : "1";
        static string Slashes(string path) => path.Replace('\\', '/');
        return GitService.WithOverrides(env, [("core.hooksPath", Slashes(hooks)), ("core.attributesFile", Slashes(empty)), .. Safe, .. settings ?? []])!;
    }

    /// <summary>The repository extensions that are known here, by what follows "extensions.": how objects are named and refs are kept, a worktree's own settings, objects never thrown away, a partial clone (what is missing is never fetched on the side here, so a commit that is missing is a failure and not another answer), and the ones that do nothing.</summary>
    private static readonly HashSet<string> Extensions = new(["objectFormat", "refStorage", "worktreeConfig", "preciousObjects", "partialClone", "relativeWorktrees", "noop", "noop-v1"], StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Why no history is judged in <paramref name="repo"/>, or null when it may be: a repository that has only part
    /// of its history (a shallow one) shows a commit at its edge as one with no parents, which is a graft by another
    /// name, so nothing that goes by parents is decided there. Refused too when git can't say.
    /// <para>
    /// And a repository whose own settings name an extension that is not one of <see cref="Extensions"/>: an
    /// extension changes how the repository's objects or refs are kept or read, and what one not known here
    /// does to what a commit is built on can't be said. (Git itself refuses one it doesn't know only in a
    /// repository of the newer format; in one of the older it reads on.) Named by its key, never by its value.
    /// </para>
    /// </summary>
    internal static async Task<string?> ShallowAsync(PullRequestHeadsOptions options, string repo, CancellationToken ct = default)
    {
        const string Why = "This repository has only part of its history (it is shallow), so what a commit is built on can't be told from it and nothing is decided by it. Fetch the whole history (git fetch --unshallow) first.";
        var asked = await GitAsync(options, repo, ["rev-parse", "--is-shallow-repository", "--path-format=absolute", "--git-common-dir"], ct);
        // A folder that is gone (a worktree that was removed) is said as that: git was never started there, so it said nothing of any history.
        if (!asked.Ok && !Directory.Exists(repo))
            return "The folder this was asked in is not there (a worktree that was removed, or a folder that was moved), so git can't be started in it and nothing is decided there.";
        if (!asked.Ok || asked.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) is not [var shallow, var common])
            return "Git couldn't say whether this repository has its whole history, so nothing is decided by it.";
        if (shallow != "false" || File.Exists(Path.Combine(common, "shallow"))) return Why;
        if (await SettingsAsync(options, repo, ct) is not { } settings) return "This repository's settings couldn't be read, so whether it keeps its history in a way that is known here can't be told, and nothing is decided by it.";
        var unknown = settings.Where(s => s.Scope is not ("global" or "system") && s.Key.StartsWith("extensions.", StringComparison.OrdinalIgnoreCase) && !Extensions.Contains(s.Key["extensions.".Length..]))
            .Select(s => s.Key.Length > 60 ? s.Key[..60] + "…" : s.Key).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return unknown.Count == 0 ? null
            : $"This repository's own settings name {(unknown.Count == 1 ? "an extension" : "extensions")} that LlamaTree doesn't know ({string.Join(", ", unknown.Take(5))}): what it does to how commits are kept and read can't be said here, so nothing is decided by this repository. Take the setting away if nothing needs it, then ask again.";
    }

    /// <summary>The tree of <paramref name="commit"/>, as the commit's own bytes name it and those held to its id (<see cref="CommitAsync"/>); null when it isn't a commit here or can't be read so.</summary>
    internal static async Task<string?> TreeAsync(PullRequestHeadsOptions options, string repo, string commit, CancellationToken ct = default) =>
        (await CommitAsync(options, repo, commit, ct)).Commit?.Tree;

    /// <summary>
    /// Why nothing is run in <paramref name="repo"/> for <paramref name="action"/>, or null when it may be: asked
    /// before the first git command of every operation of a pull request's preparation, whatever it is.
    /// </summary>
    internal static async Task<(string? Status, string? Why)> GateAsync(PullRequestHeadsOptions options, string repo, string action)
    {
        try
        {
            return await RepoTrust.RefusalAsync(repo, action) is { } refusal ? (HeadsStatus.Untrusted, refusal) : (null, null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The folder is gone, there is no git, the settings can't be read: nothing is run, and that is said.
            return (HeadsStatus.Failed, "Git couldn't be started here.");
        }
    }

    // ---------------------------------------------------------------- which remote

    /// <summary>
    /// The checkout's remote that is the repository <paramref name="binding"/>'s pull request is into: the one whose
    /// address, as git would use it, names that repository on that host. Origin when several do, else the first by
    /// name. Null, with why, when none does, or while the checkout's settings aren't trusted. Nothing is ever fetched
    /// from an address that isn't a remote of the checkout's own.
    /// </summary>
    public static async Task<(string? Remote, string? Why)> RemoteOfAsync(PullRequestHeadsOptions options, string repo, PrBinding binding, CancellationToken ct = default)
    {
        var (fits, why) = await RemotesOfAsync(options, repo, binding, ct);
        return fits.Count == 0 ? (null, why) : (fits.Contains("origin") ? "origin" : fits.Order(StringComparer.Ordinal).First(), null);
    }

    /// <summary>
    /// Whether <paramref name="address"/> is the repository <paramref name="binding"/>'s pull request is into: it
    /// parses as a repository on a GitHub host, and the host, owner and name are that repository's (owner and name
    /// as GitHub compares them). The one rule for "this address is that repository", for fetching and for sending.
    /// </summary>
    internal static bool Is(string address, PrBinding binding) =>
        PullRequestService.ParseRemote(address) is { IsGitHub: true } host && host.Host == binding.Address.Host
        && GitHubNames.Same(host.Owner, binding.Address.Owner) && GitHubNames.Same(host.Repo, binding.Address.Repo);

    /// <summary>
    /// Every remote of the checkout that is the repository <paramref name="binding"/>'s pull request is into, by
    /// its one address as git would use it; none, with why, when there is none or the settings aren't trusted.
    /// </summary>
    internal static async Task<(IReadOnlyList<string> Remotes, string? Why)> RemotesOfAsync(PullRequestHeadsOptions options, string repo, PrBinding binding, CancellationToken ct = default)
    {
        var gate = await GateAsync(options, repo, "fetch the pull request's commits");
        if (gate.Status != null) return ([], gate.Why);
        var listed = await GitAsync(options, repo, ["remote"], ct);
        if (!listed.Ok) return ([], "Git couldn't list this checkout's remotes: " + listed.Error.Trim());
        var fits = new List<string>();
        foreach (var name in listed.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(n => PullRequestRefs.RemoteProblem(n) == null))
            if (await options.Addresses.OfAsync(options, repo, name, ct) is { Fetch: [var url] } && Is(url, binding)) fits.Add(name);
        return fits.Count == 0 ? ([], $"No remote of this checkout is {binding.BaseRepository} on {binding.Address.Host}, the repository the pull request is into, so its commits aren't fetched.") : (fits, null);
    }

    /// <summary>
    /// Where a push through <paramref name="remote"/> goes, as an address a person can read (no credential in it),
    /// when that is the repository <paramref name="binding"/>'s pull request is into and nowhere else; else why
    /// not. The whole answer, with what the git that sends is started with, is <see cref="PushTargetAsync"/>'s.
    /// </summary>
    internal static async Task<(string? Address, string? Why)> PushAddressAsync(PullRequestHeadsOptions options, string repo, string remote, PrBinding binding, CancellationToken ct = default) =>
        await PushTargetAsync(options, repo, remote, binding, ct) is var (target, why) && target != null ? (target.Shown, null) : (null, why);

    [GeneratedRegex(@"^https://(?:(?<user>[A-Za-z0-9._~%!$&'()*+,;=-]+)(?::[A-Za-z0-9._~%!$&'()*+,;=:-]*)?@)?(?<rest>[^@\s\\]+)$", RegexOptions.IgnoreCase)]
    private static partial Regex HttpsAddress();

    [GeneratedRegex(@"^(?:git@[^@\s\\:/]+:|ssh://git@)[^@\s\\]+$", RegexOptions.IgnoreCase)]
    private static partial Regex SshAddress();

    private static string ScopeWords(string scope) => scope switch
    {
        "local" => "this repository's own settings (its config file)", "worktree" => "this worktree's own settings", "global" => "your own settings (git's global file)",
        "system" => "the system's settings", "command" => "what git was started with", _ => "the settings",
    };

    /// <summary>The settings git reads in <paramref name="repo"/>, each with where it is from (local, global, system, worktree, command); null when they can't be listed.</summary>
    private static async Task<IReadOnlyList<(string Scope, string Key, string Value)>?> SettingsAsync(PullRequestHeadsOptions options, string repo, CancellationToken ct, IReadOnlyList<(string Key, string Value)>? settings = null, IReadOnlyList<string>? before = null)
    {
        var listed = await GitAsync(options, repo, [.. before ?? [], "config", "--show-scope", "--null", "--list"], ct, max: 4 << 20, settings: settings);
        if (!listed.Ok || listed.Truncated) return null;
        // A scope, a NUL; then a key, a line feed, the value, a NUL. The key's first and last part are in small letters, what is between as it was written.
        var parts = listed.Text.Split('\0');
        var all = new List<(string, string, string)>();
        for (var i = 0; i + 1 < parts.Length; i += 2)
            all.Add(parts[i + 1].Split('\n', 2) is [var key, var value] ? (parts[i], key, value) : (parts[i], parts[i + 1], ""));
        return all;
    }

    private static bool Rewrites(string key, string table) => key.StartsWith("url.", StringComparison.Ordinal) && key.EndsWith("." + table, StringComparison.Ordinal) && key.Length > 4 + table.Length + 1;

    /// <summary>
    /// Where a push through <paramref name="remote"/> goes and what the git that sends it has to be started with,
    /// when that is the repository <paramref name="binding"/>'s pull request is into and nowhere else; else why
    /// not, with the setting that stands in the way named by its key (never by its value, which may carry a
    /// password) and what the person can do about it.
    /// <para>
    /// What is asked. The remote's one fetch address is that repository, and so is every address a push through it
    /// would go to, each read as git resolves it under the settings of this checkout and the person's own (a push
    /// address of the remote's, a rewriting of addresses, a rewriting for pushes). The address a push is sent to is
    /// then the remote's own push address in the form git resolved it to: over ssh where the remote or the
    /// person's rewriting makes it ssh, over https where it is https, so that it is sent with the credential the
    /// person has. Where the remote has more than one push address, though each is that repository, nothing is
    /// permitted: git would send once to each, a permit is for one push to one address, and the person is told
    /// which setting is set how often and to leave one.
    /// </para>
    /// <para>
    /// How it is kept there. Where a push goes is decided by the git that sends it, not by this look, and that
    /// git is not started in the person's repository: it is started in a repository of the app's own
    /// (<see cref="SendingAsync"/>), where no setting of the person's repository, of a worktree of it or of a file
    /// either includes is read. So nothing written there after this look can move the push. The address is
    /// still never given to that git as an argument. It is given a stand-in made for this one answer, with
    /// settings that turn the stand-in into the address ("url.ADDRESS.insteadOf" and "url.ADDRESS.pushInsteadOf",
    /// each the whole stand-in). Git applies the one rewriting that matches the longest beginning, once: nothing
    /// matches more of the stand-in than the whole of it, and nobody could have written a rule for a stand-in
    /// that did not exist, so no rule of the person's own file applies either, and none is applied to the
    /// address it becomes. Settings given through the environment LlamaTree was started with are taken away as
    /// for every command here (<see cref="SafeEnvironment"/>). So a person's own rewriting rules are no reason to
    /// refuse, and are not refused. Before it is returned, git itself is asked, in such a repository and under
    /// those very settings, what it makes of the stand-in (<see cref="StandsAsync"/>). The address is given to
    /// git with how it is reached and its host in small letters, however the remote writes them.
    /// </para>
    /// <para>
    /// With that go: no tags sent along, no submodule pushed, no push options, no signing, no negotiation; and for
    /// an https address the host's certificate is checked whatever a setting says. Where the person's own
    /// settings or the system's turn that check off for the host, nothing is permitted and the person is told
    /// which setting. A proxy, or a command for ssh, in the person's own settings is their own way to their
    /// host: said in <see cref="PushTarget.Remarks"/> as theirs ("from your own settings (global)") and not
    /// refused.
    /// </para>
    /// <para>
    /// What the person's repository itself says of the way to the host is not read where the push is started:
    /// certificates and how they are checked, a proxy, headers, cookies, redirects, which account and by what
    /// program (everything under "http." and "credential.", a remote's proxy, "core.sshCommand",
    /// "core.gitProxy", "core.askPass", "ssh.variant"). Each such setting found at this look is named in a
    /// remark by its key, never by its value: "this repository's own settings — not used for sending". The
    /// person may rely on one of them (a credential helper or an ssh key set for this repository alone): the
    /// push then fails to sign in, and the remark says what to do. The same is said of what the person's own
    /// file gives only to some folders or branches ("includeIf"), which the folder the push is started in is
    /// not one of. A value is never repeated.
    /// </para>
    /// <para>
    /// A repository that borrows objects from a folder outside itself (objects/info/alternates) is given no
    /// permit (<see cref="ObjectsAsync"/>).
    /// </para>
    /// <para>
    /// The person's own settings are trusted, a file a worker can write is not: where they name a file to
    /// include or a folder of hooks inside the person's repository or a checkout of it, nothing is permitted
    /// and the key and the place are said (<see cref="PointsBackAsync"/>). And a push goes to a host: an address
    /// that is a folder or "file:" is no address of the repository a pull request is into and is in neither of
    /// the two forms that are taken (https, ssh), so it is given no permit. A git that receives on this machine
    /// would read the person's own hooks. A test sends to a bare repository of its own by exchanging the address
    /// in what a process was made ready with, never through a permit.
    /// </para>
    /// </summary>
    internal static async Task<(PushTarget? Target, string? Why)> PushTargetAsync(PullRequestHeadsOptions options, string repo, string remote, PrBinding binding, CancellationToken ct = default)
    {
        var into = $"{binding.BaseRepository} on {binding.Address.Host}, the repository the pull request is into";
        var gate = await GateAsync(options, repo, "prepare publication");
        if (gate.Status != null) return (null, gate.Why);
        if (PullRequestRefs.RemoteProblem(remote) is { } unnamed) return (null, unnamed);
        var listed = await GitAsync(options, repo, ["remote"], ct);
        if (!listed.Ok || !listed.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Contains(remote, StringComparer.Ordinal))
            return (null, $"This checkout has no remote named {remote} now.");
        if (await options.Addresses.OfAsync(options, repo, remote, ct) is not { } addresses) return (null, $"Git couldn't say what addresses the remote {remote} has.");
        // The addresses themselves are never said: one may carry a password.
        if (addresses.Fetch is not [var fetch] || !Is(fetch, binding))
            return (null, $"The remote the pull request's commits came through ({remote}) is not {into}, by the address this checkout has for it now (remote.{remote}.url, as the settings' rewriting of addresses leaves it). Nothing is prepared to be sent through it. Point the remote at that repository again, or fetch the pull request through a remote that is it.");
        if (await SettingsAsync(options, repo, ct) is not { } settings) return (null, "This checkout's settings couldn't be read, so where a push would go can't be told. Nothing is prepared to be sent.");
        if (addresses.Push.Count == 0 || addresses.Push.Any(a => !Is(a, binding)))
        {
            // Which setting does it: the remote's own push address, or a rewriting that matches what the remote has.
            var own = settings.Where(s => s.Key == $"remote.{remote}.pushurl").ToList();
            var raw = (own.Count > 0 ? own : settings.Where(s => s.Key == $"remote.{remote}.url").ToList()).Select(s => s.Value).ToList();
            var keys = new List<string>();
            if (own.Count > 0) keys.Add($"remote.{remote}.pushurl in {ScopeWords(own[0].Scope)}");
            foreach (var table in own.Count > 0 ? new[] { "insteadof" } : ["pushinsteadof", "insteadof"])
                foreach (var scope in settings.Where(s => Rewrites(s.Key, table) && s.Value.Length > 0 && raw.Any(a => a.StartsWith(s.Value, StringComparison.Ordinal))).Select(s => s.Scope).Distinct())
                    keys.Add($"a url.*.{(table == "insteadof" ? "insteadOf" : "pushInsteadOf")} rule in {ScopeWords(scope)}");
            return (null, $"A push through the remote {remote} would not go to {into}, or not only there. What sends it elsewhere: {(keys.Count > 0 ? string.Join("; ", keys) : "the settings, in a way that couldn't be made out")}. Nothing is prepared to be sent. "
                + "Take that setting away or change it so that a push through this remote goes to that repository (git remote get-url --push --all shows where it goes now), then ask again.");
        }

        if (addresses.Push.Count > 1)
        {
            // A push address of the remote's own set more than once; or none, and the remote's address set more than once, to each of which a push goes.
            var own = settings.Where(s => s.Key == $"remote.{remote}.pushurl").ToList();
            var (key, set) = own.Count > 0 ? ("pushurl", own) : ("url", settings.Where(s => s.Key == $"remote.{remote}.url").ToList());
            var where = set.Count == addresses.Push.Count ? $"remote.{remote}.{key}, set {set.Count} times in {string.Join(" and ", set.Select(s => ScopeWords(s.Scope)).Distinct())}" : $"remote.{remote}.{key}";
            return (null, $"The remote {remote} has {addresses.Push.Count} push addresses ({where}), each of them {into}. A push through it is sent once to each, and what is prepared here is one push to one address. Nothing is prepared to be sent. "
                + $"Leave one (git config --get-all remote.{remote}.{key} shows them, git config --replace-all remote.{remote}.{key} ADDRESS leaves the one you give), then ask again.");
        }

        var written = addresses.Push[0].Trim();
        if (!HttpsAddress().IsMatch(written) && !SshAddress().IsMatch(written))
            return (null, $"The push address of the remote {remote} is {into}, but it is written in a way that isn't taken here (a part before the host with characters an address doesn't have there). Nothing is prepared to be sent. Write the remote's address plainly and ask again.");
        // How it is reached and its host in small letters, as git needs the first (it has no program for "HTTPS") and as a host is the same in any.
        var address = Small(written);
        var https = HttpsAddress().Match(address);
        var shown = https.Success ? "https://" + https.Groups["rest"].Value : address;

        // Where the candidate's objects are, for the repository the push is started in (SendingAsync).
        var (format, objects, borrowed) = await ObjectsAsync(options, repo, ct);
        if (objects == null) return (null, borrowed + " Nothing is prepared to be sent.");

        // What the git that sends will read: the person's own settings and the system's, in a repository of the
        // app's own. It is asked there, now, so that what is said here is said of what that git reads.
        var (host, unmade) = await SendingAsync(options, format!, objects, ct);
        if (host == null) return (null, unmade + " Nothing is prepared to be sent.");
        using var asking = host;
        // The person's own settings are trusted; a file or a folder of hooks they name inside the repository is not.
        if (await PointsBackAsync(options, repo, host, ct) is { } back) return (null, back);
        if (await SettingsAsync(options, host.Folder, ct, before: host.Named) is not { } personal) return (null, "Your own settings couldn't be read where the push is started, so how it would reach the host can't be told. Nothing is prepared to be sent.");

        var remarks = new List<string>
        {
            https.Success
                ? "The push address is over https, as the remote's own is under the settings at this look: it is sent with the credential the person has for https on that host, as their own settings (git's global file) and the system's name it. Nothing is asked for by a prompt: where no credential is stored, the push fails and says so."
                : "The push address is over ssh, as the remote's own is under the settings at this look (the remote's address, or the person's rewriting of https addresses to ssh ones): it is sent with the ssh credential the person has, by the ssh their own settings (git's global file) name. Nothing is asked for by a prompt.",
        };
        var pins = new List<(string Key, string Value)>();
        if (https.Success)
        {
            // Whether the host's certificate is checked, asked as git matches such settings to an address, where the push is started.
            var verify = await GitAsync(options, host.Folder, [.. host.Named, "config", "--get-urlmatch", "http.sslVerify", shown], ct);
            if (verify.ExitCode is not (0 or 1)) return (null, "Git couldn't say whether the host's certificate is checked for that address, so nothing is prepared to be sent.");
            if (verify.Ok && verify.Text.Trim().ToLowerInvariant() is "false" or "no" or "off" or "0")
            {
                var where = personal.Where(s => s.Key.StartsWith("http.", StringComparison.Ordinal) && s.Key.EndsWith(".sslverify", StringComparison.Ordinal)).Select(s => s.Scope).Distinct().Select(ScopeWords).ToList();
                return (null, $"The settings turn off the check of the host's certificate for {binding.Address.Host} (http.sslVerify, or http.ADDRESS.sslVerify for an address that is this one's beginning{(where.Count > 0 ? ", in " + string.Join(" and ", where) : "")}). "
                    + "A push that doesn't check who it is talking to is not prepared. Take that setting away (git config --global --unset, where it is set), or where the host has a certificate of your own give git that certificate instead (http.sslCAInfo), then ask again.");
            }
            pins.AddRange([("http.sslVerify", "true"), ($"http.{shown}.sslVerify", "true")]);
            if (https.Groups["user"].Success) pins.Add(($"http.https://{https.Groups["user"].Value}@{https.Groups["rest"].Value}.sslVerify", "true"));
            var proxy = await GitAsync(options, host.Folder, [.. host.Named, "config", "--get-urlmatch", "http.proxy", shown], ct);
            if (proxy.Ok && proxy.Text.Trim().Length > 0)
                remarks.Add("The push goes through a proxy (http.proxy), from your own settings (global): your own way to the host, which sees where the push goes. It is not refused.");
            if (new[] { "https_proxy", "HTTPS_PROXY", "all_proxy", "ALL_PROXY" }.Any(v => !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(v))))
                remarks.Add("The push goes through a proxy that the environment LlamaTree was started with names (a proxy variable): your own way to the host, which sees where the push goes. It is not refused.");
        }
        else
        {
            if (personal.Any(s => s.Key == "core.sshcommand"))
                remarks.Add("ssh is started as core.sshCommand says, from your own settings (global): your own way to the host. It is not refused.");
            if (new[] { "GIT_SSH", "GIT_SSH_COMMAND" }.Any(v => !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(v))))
                remarks.Add("ssh is started as the environment LlamaTree was started with says (GIT_SSH, GIT_SSH_COMMAND): your own way to the host. It is not refused.");
        }

        // What this repository's own settings say of the way to the host is not read where the push is started.
        // It is said, by key and never by value, because the person may rely on it: the push can then fail to sign in.
        var mine = personal.Select(s => s.Key).ToHashSet(StringComparer.Ordinal);
        var unused = settings.Where(s => s.Scope is "local" or "worktree" && OfTheWay(s.Key)).Select(s => KeyShown(s.Key)).Distinct(StringComparer.Ordinal).ToList();
        if (unused.Count > 0)
            remarks.Add($"This repository's own settings say something of the way to the host ({string.Join(", ", unused.Take(12))}{(unused.Count > 12 ? ", …" : "")}): this repository's own settings — not used for sending. "
                + "The push is started with your own settings (git's global file) and the system's, and with none of a repository's. Where signing in to the host or reaching it relied on one of these (a credential helper, an ssh command or key, a certificate, a proxy), "
                + "the push will fail to sign in or to connect: put that setting in your own settings (git config --global), then ask again.");
        // The same for what the person's own file gives only to some folders or branches (includeIf), which the folder the push is started in is not one of.
        var elsewhere = settings.Where(s => s.Scope is "global" or "system" && OfTheWay(s.Key) && !mine.Contains(s.Key)).Select(s => KeyShown(s.Key)).Distinct(StringComparer.Ordinal).ToList();
        if (elsewhere.Count > 0)
            remarks.Add($"Your own settings give this folder something of the way to the host that they don't give everywhere ({string.Join(", ", elsewhere.Take(12))}{(elsewhere.Count > 12 ? ", …" : "")}; a file included only for some folders or branches, includeIf): "
                + "it is not read where the push is started, which is a folder of LlamaTree's own. Where signing in to the host relied on it, the push will fail to sign in: give the setting without that condition, then ask again.");

        // The stand-in: new for this answer, with a "/" in it (so it is nobody's short name for a remote) and in the form of an address of a kind git has no program for, should the settings below ever not be given.
        var stand = $"llamatree-permit://{Guid.NewGuid():N}/";
        pins.InsertRange(0,
        [
            ($"url.{address}.insteadOf", stand), ($"url.{address}.pushInsteadOf", stand),
            ("push.followTags", "false"), ("push.recurseSubmodules", "no"), ("push.pushOption", ""), ("push.gpgSign", "false"), ("push.negotiate", "false"),
        ]);
        if (await StandsAsync(options, host.Folder, pins, stand, address, ct, host.Named) is { } not)
            return (null, $"A push to {into} couldn't be pinned to its address: {not} Nothing is prepared to be sent.");
        return (new PushTarget(address, shown, https.Success ? "https" : "ssh", stand, pins, remarks, format!, objects, repo), null);
    }

    [GeneratedRegex(@"^(?<how>[A-Za-z][A-Za-z0-9+.-]*://)?(?<before>[^@/]*@)?(?<host>[^/:]+)(?<rest>.*)$", RegexOptions.Singleline)]
    private static partial Regex AddressParts();

    /// <summary>An address with how it is reached ("https://") and its host in small letters; what stands before the host and what follows it as they are.</summary>
    private static string Small(string address) =>
        AddressParts().Match(address) is { Success: true } m ? m.Groups["how"].Value.ToLowerInvariant() + m.Groups["before"].Value + m.Groups["host"].Value.ToLowerInvariant() + m.Groups["rest"].Value : address;

    /// <summary>
    /// Whether a setting says something of the way to a host: how its certificate is checked, a proxy, headers,
    /// cookies, redirects, which account and by what program (everything under "http." and "credential.", a
    /// remote's proxy, the commands for ssh, for a proxy and for asking a password). Keys as git lists them: the
    /// first and last part in small letters.
    /// </summary>
    private static bool OfTheWay(string key) =>
        key.StartsWith("http.", StringComparison.Ordinal) || key.StartsWith("credential.", StringComparison.Ordinal)
        || key is "core.sshcommand" or "core.gitproxy" or "core.askpass" or "ssh.variant"
        || key.StartsWith("remote.", StringComparison.Ordinal) && (key.EndsWith(".proxy", StringComparison.Ordinal) || key.EndsWith(".proxyauthmethod", StringComparison.Ordinal));

    /// <summary>A setting's key for a person to read: its first and last part, with "*" for what stands between (an address, which may carry a name or a password).</summary>
    private static string KeyShown(string key)
    {
        var (first, last) = (key.IndexOf('.'), key.LastIndexOf('.'));
        return first < 0 ? key : first == last ? key : key[..first] + ".*" + key[last..];
    }

    // ---------------------------------------------------------------- the repository a push is started in

    /// <summary>
    /// A repository of the app's own that a push is started in, made for one question or one push and removed
    /// when it is disposed (<see cref="SendingAsync"/>).
    /// </summary>
    internal sealed class SendingRepository(string folder) : IDisposable
    {
        /// <summary>Its folder: a bare repository.</summary>
        public string Folder { get; } = folder;

        /// <summary>What stands ahead of a git command that is to run in it, whatever the person's settings say of bare repositories ("safe.bareRepository").</summary>
        public IReadOnlyList<string> Named { get; } = ["--git-dir=" + folder.Replace('\\', '/')];

        public void Dispose() => Remove(Folder);
    }

    /// <summary>Removes a sending repository's folder, and only such a one: a folder named by 32 hexadecimal digits in a folder named "send". Whatever keeps it there is left to the next sweep.</summary>
    private static void Remove(string folder)
    {
        try
        {
            var info = new DirectoryInfo(folder);
            if (!info.Exists || info.Parent?.Name != "send" || info.Name.Length != 32 || !info.Name.All(Uri.IsHexDigit) || info.Attributes.HasFlag(FileAttributes.ReparsePoint)) return;
            foreach (var file in info.EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint }))
                if (file.Attributes.HasFlag(FileAttributes.ReadOnly)) file.Attributes = FileAttributes.Normal;
            info.Delete(true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or NotSupportedException) { }
    }

    /// <summary>
    /// A repository of the app's own for one push: a new bare repository in a folder for this account alone under
    /// the safe root (<see cref="Nothing"/>), made by git with no template (so nothing of the person's is copied
    /// into it: no hook, no settings), naming its objects as <paramref name="format"/> says, which reaches the
    /// objects in <paramref name="objects"/> (the person's repository's object folders) through a file of its own
    /// (objects/info/alternates) and holds nothing else.
    /// <para>
    /// Why: the git that sends reads the settings of the repository it is started in, and whoever can write into
    /// the person's repository can write those at any moment (a rule that rewrites the address the push is given,
    /// a remote by that name with a program to receive, a worktree's settings, a file that is included, a command
    /// for ssh, a credential helper). Started here, the only repository settings git reads are the ones git
    /// itself wrote into this folder when it made it. The person's own settings (git's global file) and the
    /// system's are read as ever: their credential helper, proxy, certificates and ssh command are theirs.
    /// </para>
    /// <para>
    /// Repositories left behind by a push that was never finished are removed here when they are a day old.
    /// </para>
    /// </summary>
    internal static Task<(SendingRepository? Repository, string? Why)> SendingAsync(PullRequestHeadsOptions options, string format, IReadOnlyList<string> objects, CancellationToken ct = default) =>
        OwnAsync(options, format, objects, "A repository of LlamaTree's own to start the push in couldn't be made", ct);

    /// <summary>
    /// A bare repository of the app's own under the safe root, made as <see cref="SendingAsync"/> says. With
    /// <paramref name="objects"/> it reaches those object folders; with none (null) it reaches nothing: it holds
    /// only what is written into it (<see cref="TrueStore"/>). The folder all of them lie in is looked at for a
    /// link before anything is done to it, and again after: an access list is never set through a link.
    /// </summary>
    private static async Task<(SendingRepository? Repository, string? Why)> OwnAsync(PullRequestHeadsOptions options, string format, IReadOnlyList<string>? objects, string No, CancellationToken ct)
    {
        string root, folder;
        try
        {
            Nothing(options);
            root = Path.Combine(Path.GetFullPath(options.SafeRoot ?? Path.Combine(SessionStore.AppDataFolder, "engineering", "git-nothing")), "send");
            var maker = new JournalFiles();
            if (Linked(root)) return (null, No + ": its folder is a link.");
            maker.MakeFolder(root);
            if (Linked(root)) return (null, No + ": its folder is a link.");
            foreach (var old in new DirectoryInfo(root).EnumerateDirectories().Where(d => d.CreationTimeUtc < DateTime.UtcNow.AddDays(-1)).Take(20)) Remove(old.FullName);
            folder = Path.Combine(root, Guid.NewGuid().ToString("N"));
            maker.MakeFolder(folder);
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { return (null, No + ": " + ex.Message); }
        var made = new SendingRepository(folder);
        try
        {
            if (format is not ("sha1" or "sha256")) return Fail(No + ": this repository names its objects in a way that is not known here.");
            var init = await GitAsync(options, root, ["init", "--quiet", "--bare", "--template=", "--object-format=" + format, "--", folder], ct);
            if (!init.Ok) return Fail(No + ": " + init.Error.Trim());
            if (objects == null) return (made, null);
            var info = Path.Combine(folder, "objects", "info");
            Directory.CreateDirectory(info);
            // One object folder to a line, as git reads the file; a path here has no line feed, and none begins with "#" or a quote (each is a whole path from a drive or from "/").
            if (objects.Count == 0 || objects.Any(o => !Path.IsPathFullyQualified(o) || o.IndexOfAny(['\n', '\r', '"']) >= 0 || o.StartsWith('#'))) return Fail(No + ": where this repository keeps its objects can't be written down for git.");
            await File.WriteAllTextAsync(Path.Combine(info, "alternates"), string.Concat(objects.Select(o => o.Replace('\\', '/') + "\n")), new UTF8Encoding(false), ct);
            return (made, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or NotSupportedException) { return Fail(No + ": " + ex.Message); }
        catch (OperationCanceledException) { made.Dispose(); throw; }

        (SendingRepository?, string?) Fail(string why) { made.Dispose(); return (null, why); }
    }

    /// <summary>
    /// A store of the app's own that holds only objects whose bytes were held to their ids here: a bare repository
    /// under the safe root (<see cref="OwnAsync"/>) that borrows from nowhere (no objects/info/alternates), into
    /// which each object is written by this code, from the very bytes that were hashed
    /// (<see cref="TakeAsync"/>). A git command that judges is run in it (<see cref="GitAsync"/>) and not in the
    /// person's repository: an object that was not hashed is not there, so git fails and nothing is decided.
    /// <para>
    /// Why: git reads an object from where a file says it is, and which copy it reads when there are several (a
    /// loose file, an older or a newer pack, a folder the repository borrows from) depends on what it read before.
    /// So bytes hashed in one git and a judgment made by another are not of the same bytes by anything but luck.
    /// Here they are: the judging git can read no other copy than the one that was hashed.
    /// </para>
    /// Removed when disposed. Bounded: no more than four times <see cref="MaxTrueObjects"/> objects and
    /// <see cref="MaxTrueBytes"/> bytes in all.
    /// </summary>
    internal sealed class TrueStore : IDisposable
    {
        private readonly SendingRepository repository;
        private readonly Dictionary<string, (string Type, byte[] Bytes)> held = new(StringComparer.Ordinal);
        private long bytes;

        private readonly string format;

        internal TrueStore(SendingRepository repository, string format) => (this.repository, this.format) = (repository, format);

        public void Dispose() => repository.Dispose();

        /// <summary>An object as the store holds it: the bytes that were held to its id. Null when it is not there.</summary>
        public (string Type, byte[] Bytes)? Held(string id) => held.TryGetValue(id, out var one) ? one : null;

        /// <summary>
        /// Writes an object of this code's own making into the store (a text to be compared, never anything of
        /// the person's repository) and gives its id, named as the store names objects; null when it can't be written.
        /// </summary>
        public string? Put(string type, byte[] content)
        {
            using var hash = IncrementalHash.CreateHash(format == "sha1" ? HashAlgorithmName.SHA1 : HashAlgorithmName.SHA256);
            hash.AppendData(Encoding.ASCII.GetBytes($"{type} {content.Length}\0"));
            hash.AppendData(content);
            var id = Convert.ToHexStringLower(hash.GetHashAndReset());
            if (held.ContainsKey(id)) return id;
            try
            {
                var file = Path.Combine(repository.Folder, "objects", id[..2], id[2..]);
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                using (var to = new FileStream(file, FileMode.Create, FileAccess.Write, FileShare.None))
                using (var packed = new System.IO.Compression.ZLibStream(to, System.IO.Compression.CompressionLevel.Fastest))
                {
                    packed.Write(Encoding.ASCII.GetBytes($"{type} {content.Length}\0"));
                    packed.Write(content);
                }
                held[id] = (type, content);
                return id;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or NotSupportedException) { return null; }
        }

        /// <summary>Git in the store and nowhere else.</summary>
        public Task<GitResult> GitAsync(PullRequestHeadsOptions options, IEnumerable<string> args, CancellationToken ct, int? max = null, string? stdin = null) =>
            PullRequestHeads.GitAsync(options, repository.Folder, [.. repository.Named, .. args], ct, max: max, stdin: stdin);

        /// <summary>
        /// The objects <paramref name="ids"/> name, read from <paramref name="repo"/>, each held to its id
        /// (<see cref="TrueObjectsAsync"/>) and then written into the store from those bytes; null with why when
        /// one can't be. One that is in the store already is not read again: it is given as it was kept.
        /// </summary>
        public async Task<(IReadOnlyDictionary<string, (string Type, byte[] Bytes)>? Objects, string? Problem)> TakeAsync(PullRequestHeadsOptions options, string repo, IEnumerable<string> ids, CancellationToken ct)
        {
            var wanted = ids.Distinct(StringComparer.Ordinal).ToList();
            var (read, problem) = await TrueObjectsAsync(options, repo, wanted.Where(id => !held.ContainsKey(id)), ct);
            if (read == null) return (null, problem);
            try
            {
                foreach (var (id, (type, content)) in read)
                {
                    if (held.Count >= 4 * MaxTrueObjects || (bytes += content.Length) > MaxTrueBytes)
                        return (null, $"More than {4 * MaxTrueObjects} commits, folders and files, or more than {MaxTrueBytes >> 20} MB of them, would have to be read to hold each to its id, which is more than is looked through, so nothing is decided by them.");
                    var file = Path.Combine(repository.Folder, "objects", id[..2], id[2..]);
                    Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                    await using (var to = new FileStream(file, FileMode.Create, FileAccess.Write, FileShare.None))
                    await using (var packed = new System.IO.Compression.ZLibStream(to, System.IO.Compression.CompressionLevel.Fastest))
                    {
                        packed.Write(Encoding.ASCII.GetBytes($"{type} {content.Length}\0"));
                        packed.Write(content);
                    }
                    held[id] = (type, content);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or NotSupportedException)
            {
                return (null, "What was read couldn't be kept where it is judged, so nothing is decided by it: " + ex.Message);
            }
            return (wanted.ToDictionary(id => id, id => held[id], StringComparer.Ordinal), null);
        }
    }

    /// <summary>A new <see cref="TrueStore"/> that names its objects as <paramref name="repo"/> does; null with why when it can't be made.</summary>
    internal static async Task<(TrueStore? Store, string? Why)> StoreAsync(PullRequestHeadsOptions options, string repo, CancellationToken ct = default)
    {
        var format = await GitAsync(options, repo, ["rev-parse", "--show-object-format"], ct);
        if (!format.Ok) return (null, "Git couldn't say how this repository names its objects, so nothing is decided by it.");
        var (made, why) = await OwnAsync(options, format.Text.Trim(), null, "A store of LlamaTree's own to judge in couldn't be made", ct);
        return made == null ? (null, why + ", so nothing is decided.") : (new TrueStore(made, format.Text.Trim()), null);
    }

    /// <summary>
    /// Why no push is prepared from <paramref name="repo"/> while the person's own settings (git's global file) or
    /// the system's point back into it; null when they don't. Those files are the person's and are trusted; a
    /// file or a folder inside the person's repository or a checkout of it is one a worker can write at any
    /// moment, and what the settings read from there is then the worker's word in the person's name. Refused:
    /// a file to include ("include.path", and the path of every "includeIf", whether or not its condition holds
    /// here) that lies there; any setting that was read from a file lying there; and a folder of hooks
    /// ("core.hooksPath") that lies there or is not a whole path (it is then the hooks folder of whichever
    /// repository git runs in). Asked as git lists its settings with where each is from, in the person's
    /// repository and, when given, in the repository the push is started in (<paramref name="host"/>). The key
    /// and the place are said; a setting's value is said only where it is that place.
    /// </summary>
    internal static async Task<string?> PointsBackAsync(PullRequestHeadsOptions options, string repo, SendingRepository? host, CancellationToken ct = default)
    {
        const string Unread = "Whether your own settings name a file or a folder of hooks inside this repository couldn't be asked, so nothing is prepared to be sent.";
        var common = await GitAsync(options, repo, ["rev-parse", "--path-format=absolute", "--git-common-dir"], ct);
        var trees = await GitAsync(options, repo, ["worktree", "list", "--porcelain"], ct, max: 1 << 20);
        if (!common.Ok || common.Text.Trim().Length == 0 || !trees.Ok || trees.Truncated) return Unread;
        var places = new List<string>();
        var comparison = OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        void Place(string path)
        {
            try
            {
                places.Add(Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)));
                places.Add(Path.TrimEndingDirectorySeparator(JournalPaths.Final(path)));
            }
            catch (Exception ex) when (ex is IOException or ArgumentException or NotSupportedException or UnauthorizedAccessException) { }
        }
        Place(common.Text.Trim());
        foreach (var line in trees.Text.Replace("\r", "").Split('\n'))
            if (line.StartsWith("worktree ", StringComparison.Ordinal)) Place(line["worktree ".Length..]);
        bool Under(string path) => places.Any(p => path.Equals(p, comparison) || path.StartsWith(p + Path.DirectorySeparatorChar, comparison));
        bool Inside(string path)
        {
            try
            {
                if (Under(Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)))) return true;
                try { return Under(Path.TrimEndingDirectorySeparator(JournalPaths.Final(path))); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
        }
        static string Cut(string text) => text.Length > 200 ? text[..200] + "…" : text;
        const string Then = " A file or a folder there can be written by whoever works in the repository, and what your settings read from it would be theirs in your name. Nothing is prepared to be sent. Take that setting away or point it outside the repository and its checkouts, then ask again.";

        foreach (var (folder, before) in new (string? Folder, IReadOnlyList<string> Before)[] { (repo, []), (host?.Folder, host?.Named ?? []) })
        {
            if (folder == null) continue;
            var listed = await GitAsync(options, folder, [.. before, "config", "--show-scope", "--show-origin", "--null", "--list"], ct, max: 4 << 20);
            if (!listed.Ok || listed.Truncated) return Unread;
            // A scope, a NUL, where it is from, a NUL; then a key, a line feed, the value, a NUL.
            var parts = listed.Text.Split('\0');
            for (var i = 0; i + 2 < parts.Length; i += 3)
            {
                var (scope, origin) = (parts[i], parts[i + 1]);
                if (scope is not ("global" or "system")) continue;
                var (key, value) = parts[i + 2].Split('\n', 2) is [var k, var v] ? (k, v) : (parts[i + 2], "");
                var from = origin.StartsWith("file:", StringComparison.Ordinal) ? origin[5..] : null;
                if (from != null && Inside(from))
                    return $"A file that {ScopeWords(scope)} include (include.path, or the path of an includeIf) lies inside this repository or a checkout of it: {Cut(from)}." + Then;
                var include = key == "include.path" || key.StartsWith("includeif.", StringComparison.Ordinal) && key.EndsWith(".path", StringComparison.Ordinal);
                if (!include && key != "core.hookspath") continue;
                var shown = key == "core.hookspath" ? "core.hooksPath" : key == "include.path" ? key : "includeIf." + Cut(key["includeif.".Length..]);
                string? target;
                try
                {
                    var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                    target = value.StartsWith("~/", StringComparison.Ordinal) ? Path.Combine(home, value[2..])
                        : value.StartsWith("%(prefix)/", StringComparison.Ordinal) || Path.IsPathFullyQualified(value) ? value
                        : include && from != null && Path.GetDirectoryName(Path.GetFullPath(from)) is { } beside ? Path.GetFullPath(value, beside) : null;
                }
                catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { target = null; }
                if (!include && target == null)
                    return $"Among {ScopeWords(scope)}, {shown} names a folder of hooks that is not a whole path ({Cut(value)}): it is then the folder of that name in whichever repository git runs in, this one included." + Then;
                if (target != null && Inside(target))
                    return $"Among {ScopeWords(scope)}, {shown} names {(include ? "a file to include" : "a folder of hooks")} inside this repository or a checkout of it: {Cut(value)}." + Then;
            }
        }
        return null;
    }

    /// <summary>
    /// How <paramref name="repo"/> names its objects and the folders it keeps them in, for a repository that is to
    /// reach them (<see cref="SendingAsync"/>): its own object folder and, where it borrows objects
    /// (objects/info/alternates), the folders it borrows from when each lies inside the repository itself. One
    /// that lies outside it is a folder the trust check never looked at and anybody may own: no push is
    /// prepared from such a repository, and the person is told which file says so and how to make the repository
    /// whole. A borrowed folder that borrows again is refused the same way. Never said: a path.
    /// </summary>
    private static async Task<(string? Format, IReadOnlyList<string>? Objects, string? Why)> ObjectsAsync(PullRequestHeadsOptions options, string repo, CancellationToken ct)
    {
        var asked = await GitAsync(options, repo, ["rev-parse", "--show-object-format", "--path-format=absolute", "--git-common-dir", "--git-path", "objects"], ct);
        if (!asked.Ok || asked.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) is not [var format, var common, var own])
            return (null, null, "Git couldn't say where this repository keeps its objects, so a push of them can't be started.");
        const string Borrowed = "This repository borrows objects from a folder outside itself (objects/info/alternates in its git folder). The push is started in a repository of LlamaTree's own that reads this repository's objects and no others, "
            + "and a folder outside the repository is one that was never looked at here. Make the repository whole (git repack -a -d, then take that file away) and ask again.";
        try
        {
            var (inside, folders) = (Path.TrimEndingDirectorySeparator(Path.GetFullPath(common)) + Path.DirectorySeparatorChar, new List<string> { Path.GetFullPath(own) });
            bool Within(string path) => (Path.TrimEndingDirectorySeparator(path) + Path.DirectorySeparatorChar).StartsWith(inside, OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);
            if (!Within(folders[0])) return (null, null, "This repository keeps its objects outside its own git folder, so a push of them is not started.");
            var list = Path.Combine(folders[0], "info", "alternates");
            if (File.Exists(list))
                foreach (var line in await File.ReadAllLinesAsync(list, ct))
                {
                    if (line.Length == 0 || line.StartsWith('#')) continue;
                    if (line.StartsWith('"')) return (null, null, Borrowed);
                    var folder = Path.GetFullPath(line, folders[0]);
                    if (!Within(folder) || new DirectoryInfo(folder).Attributes.HasFlag(FileAttributes.ReparsePoint) || File.Exists(Path.Combine(folder, "info", "alternates"))) return (null, null, Borrowed);
                    if (Directory.Exists(folder)) folders.Add(folder);
                }
            return (format, folders, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException)
        {
            return (null, null, "Where this repository keeps its objects couldn't be read, so a push of them can't be started.");
        }
    }

    /// <summary>
    /// Why git, started in <paramref name="repo"/> (with <paramref name="before"/> ahead of its command, which is
    /// how the repository a push is started in is named) with <paramref name="settings"/>, would not send a push to
    /// <paramref name="stand"/> to exactly <paramref name="address"/>; null when it would. Git itself is asked,
    /// under those very settings and without reaching a host, by both of its ways with an address: what it makes
    /// of the stand-in when it reads from it (<c>git ls-remote --get-url</c>, which applies "insteadOf"), and
    /// where a push to it goes (<c>git remote -v</c> of a remote made for the question in the command's settings
    /// alone, whose address is the stand-in: its push line, which applies "pushInsteadOf" and then "insteadOf").
    /// The address is never said in what is returned.
    /// </summary>
    internal static async Task<string?> StandsAsync(PullRequestHeadsOptions options, string repo, IReadOnlyList<(string Key, string Value)> settings, string stand, string address, CancellationToken ct = default, IReadOnlyList<string>? before = null)
    {
        var asked = await GitAsync(options, repo, [.. before ?? [], "ls-remote", "--get-url", "--end-of-options", stand], ct, settings: settings);
        if (!asked.Ok) return "git couldn't say what it would make of the address it is given.";
        if (asked.Text.Trim() != address) return "git, asked what it makes of the address it is given under the very settings it would be sent with, says another than the remote's push address.";
        // A remote that is in no file: it is there for this one command, by a name nobody has.
        var name = "llamatree-permit-" + Guid.NewGuid().ToString("N");
        var listed = await GitAsync(options, repo, [.. before ?? [], "remote", "-v"], ct, max: 4 << 20, settings: [.. settings, ($"remote.{name}.url", stand)]);
        if (!listed.Ok || listed.Truncated) return "git couldn't say where a push to the address it is given would go.";
        const string Push = " (push)";
        var pushes = listed.Text.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.StartsWith(name + "\t", StringComparison.Ordinal) && l.EndsWith(Push, StringComparison.Ordinal))
            .Select(l => l[(name.Length + 1)..^Push.Length]).ToList();
        return pushes is [var one] && one == address ? null
            : "git, asked where a push to the address it is given would go under the very settings it would be sent with, says another than the remote's push address (a url.*.pushInsteadOf or url.*.insteadOf rule takes it there).";
    }

    // ---------------------------------------------------------------- a preparation that is being worked at

    private string LockOf(string runId, string id) => Path.Combine(folder, $"pr-{runId}.{id}.lock");

    private const string Another = "Another window is at this very preparation.";
    private const string NoTurn = "The folder the windows keep their locks in was busy or couldn't be written, so the preparation couldn't be taken and nothing was started. Nothing says another window is at it: try again.";

    /// <summary>
    /// The folder's one turn: whoever takes or lets go of a preparation's lock has it for that moment, so a lock's
    /// file can be removed when it is let go of without another window having just opened it. Waited for without
    /// holding up a thread; null when it couldn't be had in two seconds, or the folder can't be written.
    /// </summary>
    private async Task<IDisposable?> TurnAsync()
    {
        for (var tries = 0; tries < 200; tries++)
        {
            if (TurnNow(1) is { } turn) return turn;
            await Task.Delay(10).ConfigureAwait(false);
        }
        return null;
    }

    /// <summary>The turn for a caller that can't wait as a task does (letting go of a lock, the one-off <see cref="Hold"/>): asked a few times, a tenth of a second at most, and outside every lock of this class.</summary>
    private IDisposable? TurnNow(int tries = 20)
    {
        try
        {
            Directory.CreateDirectory(folder);
            for (var n = 0; n < tries; n++)
            {
                if (files.Lock(Path.Combine(folder, "pr.turn.lock")) is { } turn) return turn;
                if (n + 1 < tries) Thread.Sleep(5);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException) { }
        return null;
    }

    /// <summary>Takes the preparation's lock within <paramref name="turn"/>, which is let go of here; why not, when it isn't taken.</summary>
    private (IDisposable? Held, string? Why) Take(string runId, string id, IDisposable? turn)
    {
        if (!PullRequestRefs.Run(runId) || !PullRequestRefs.Id(id)) { turn?.Dispose(); throw new ArgumentException("A preparation is named by the app's own ids."); }
        if (turn == null) return (null, NoTurn);
        var key = runId + "/" + id;
        using (turn)
            lock (held)
            {
                if (held.ContainsKey(key)) return (null, Another);
                try
                {
                    return files.Lock(LockOf(runId, id)) is { } taken ? (held[key] = new Holding(this, key, LockOf(runId, id), taken), null) : (null, Another);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException) { return (null, NoTurn); }
            }
    }

    /// <summary>
    /// Holds the preparation <paramref name="id"/> of <paramref name="runId"/> as one this window is at, until what
    /// is returned is disposed (or the process ends). Null when a window holds it already, this one included, or
    /// when the folder's turn couldn't be had at once (<see cref="HoldAsync"/> waits for it and says which). The
    /// lock's file is removed again when it is let go of.
    /// </summary>
    public IDisposable? Hold(string runId, string id) => Take(runId, id, TurnNow()).Held;

    /// <summary>As <see cref="Hold"/>, waiting for the folder's turn as a task does, and saying why when it isn't held: another window is at it, or the folder couldn't be had.</summary>
    public async Task<(IDisposable? Held, string? Why)> HoldAsync(string runId, string id) => Take(runId, id, await TurnAsync());

    private bool HeldHere(string runId, string id)
    {
        lock (held) return held.ContainsKey(runId + "/" + id);
    }

    /// <summary>
    /// Has this window hold <paramref name="id"/> from now until <see cref="Saved"/>: what an operation made under
    /// that id is nobody's to clear up before the run that names it was saved. Null when it is held; else why not,
    /// in words that say what happened.
    /// </summary>
    internal async Task<string?> KeepAsync(string runId, string id) =>
        HeldHere(runId, id) ? null : (await HoldAsync(runId, id)).Why is { } why && !HeldHere(runId, id) ? why : null;

    /// <summary>
    /// The run that names what was made under <paramref name="id"/> was saved (or what was made is given up): the
    /// preparation is let go of, and from then on what a sweep is told is referenced decides what stays.
    /// </summary>
    public void Saved(string runId, string id)
    {
        Holding? mine;
        lock (held) held.TryGetValue(runId + "/" + id, out mine);
        mine?.Dispose();
    }

    /// <summary>Lets go of everything this window holds.</summary>
    public void Dispose()
    {
        List<Holding> all;
        lock (held) all = [.. held.Values];
        foreach (var one in all) one.Dispose();
    }

    private sealed class Holding(PullRequestHeads owner, string key, string path, IDisposable file) : IDisposable
    {
        private int let;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref let, 1) != 0) return;
            lock (owner.held) owner.held.Remove(key);
            // Let go of and removed in the folder's one turn: nobody opens the file between the two. Where the turn
            // can't be had at once the lock is let go of all the same, and its file stays for whoever takes it next.
            using var turn = owner.TurnNow();
            file.Dispose();
            if (turn == null) return;
            try { File.Delete(path); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    // ---------------------------------------------------------------- fetching

    /// <summary>
    /// Fetches the head and base <paramref name="source"/> names into refs of LlamaTree's own and confirms them: each
    /// ref is at exactly the commit that was observed, each is a commit, and its tree and parents are read. Kept then
    /// as the run's own (under <see cref="PullRequestRefs.HeadName"/> and <see cref="PullRequestRefs.BaseName"/>,
    /// where <see cref="CandidateBuilder.RefOf"/> puts a run's commits), and the refs the fetch wrote are removed
    /// again, each only while it is still what this fetch made it. An id that already keeps other commits is refused
    /// (<see cref="HeadsStatus.AlreadyPinned"/>): the same commits under the same id are the answer there already
    /// was. What was fetched stays held by this window until <see cref="Saved"/>. Never throws for what git does.
    /// </summary>
    /// <param name="id">The preparation's id (<see cref="PullRequestRefs.Id"/>), new for each go.</param>
    /// <param name="beforeFetch">For a test: called after everything was checked and before git fetches.</param>
    public async Task<HeadsFetch> FetchAsync(string repo, string runId, string id, PullRequestSource source, CancellationToken ct = default, Func<Task>? beforeFetch = null)
    {
        static HeadsFetch Not(string status, string message, string? head = null, string? @base = null) => new(status, message, null, head, @base);

        // Names first: nothing is started for one that isn't a name.
        if (!PullRequestRefs.Run(runId) || !PullRequestRefs.Id(id)) return Not(HeadsStatus.Refused, "A preparation is named by the app's own ids.");
        if (source.Problem is { } problem) return Not(HeadsStatus.Refused, problem);
        // Then trust: before the first command that reads this repository's settings.
        var gate = await GateAsync(options, repo, "fetch the pull request's commits");
        if (gate.Status != null) return Not(gate.Status, gate.Why!);

        var had = HeldHere(runId, id);
        if (!had && (await HoldAsync(runId, id)).Why is { } busy) return Not(HeadsStatus.Busy, busy);
        var kept = false;
        try
        {
            // An id keeps what it was first given: other commits under it are another preparation, with an id of its own.
            foreach (var (name, commit) in new[] { (PullRequestRefs.HeadName(id), source.Head), (PullRequestRefs.BaseName(id), source.Base) })
                if (await ObjectAtAsync(options, repo, CandidateBuilder.RefOf(runId, name), ct) is { } there && there != commit)
                    return Not(HeadsStatus.AlreadyPinned, $"The preparation {id} already keeps {GitIds.Short(there)} as its {(name.EndsWith("head", StringComparison.Ordinal) ? "head" : "base")}. What a name was given doesn't move: a pull request that moved is fetched under an id of its own.");

            if (await ShallowAsync(options, repo, ct) is { } shallow) return Not(HeadsStatus.Refused, shallow);

            // The remote is one the checkout's settings name, with one address: a name they don't have would be taken by git for an address.
            var remotes = await GitAsync(options, repo, ["remote"], ct);
            if (!remotes.Ok) return Not(HeadsStatus.Failed, "Git couldn't list this checkout's remotes: " + remotes.Error.Trim());
            if (!remotes.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Contains(source.Remote, StringComparer.Ordinal))
                return Not(HeadsStatus.NoRemote, $"This checkout has no remote named {source.Remote}.");
            var urls = await GitAsync(options, repo, ["remote", "get-url", "--all", "--end-of-options", source.Remote], ct);
            if (!urls.Ok || urls.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Length != 1)
                return Not(HeadsStatus.NoRemote, $"The remote {source.Remote} doesn't have exactly one address to fetch from.");
            foreach (var name in new[] { source.HeadRef, source.BaseRef })
                if (!(await GitAsync(options, repo, ["check-ref-format", name], ct)).Ok) return Not(HeadsStatus.Refused, "Git doesn't take that for a ref's name.");

            if (beforeFetch != null) await beforeFetch();

            var (inHead, inBase) = (PullRequestRefs.Incoming(runId, id, "head"), PullRequestRefs.Incoming(runId, id, "base"));
            // Only the two refs named, into the two refs named, both or neither. Nothing else of the checkout's is
            // written: no FETCH_HEAD, no tag, no remote-tracking branch (an empty --refmap leaves the remote's own
            // refspecs out), nothing pruned, no submodule fetched, no cleanup started, no bundle taken from an address
            // the remote suggests. Each source begins "refs/" and follows --end-of-options, so whatever a branch is
            // called, it is a ref's name to git.
            var fetched = await GitAsync(options, repo,
            [
                "fetch", "--quiet", "--no-tags", "--no-write-fetch-head", "--no-recurse-submodules", "--no-auto-maintenance", "--no-prune", "--no-show-forced-updates",
                "--atomic", "--refmap=", "--end-of-options", source.Remote, $"+{source.HeadRef}:{inHead}", $"+{source.BaseRef}:{inBase}",
            ], ct, FetchWithin, network: true);
            if (!fetched.Ok)
            {
                if (fetched.TimedOut) return Not(HeadsStatus.TimedOut, fetched.Error);
                // Whether a ref is no longer there is asked of the remote itself, not read out of what git printed.
                var there = await GitAsync(options, repo, ["ls-remote", "--refs", "--end-of-options", source.Remote, source.HeadRef, source.BaseRef], ct, FetchWithin, network: true);
                var names = there.Ok ? there.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line.Split('\t') is [_, var name] ? name.Trim() : "").ToHashSet(StringComparer.Ordinal) : null;
                return names != null && (!names.Contains(source.HeadRef) || !names.Contains(source.BaseRef))
                    ? Not(HeadsStatus.Gone, $"{(names.Contains(source.HeadRef) ? source.BaseRef : source.HeadRef)} is no longer on {source.Remote}: nothing was fetched, and what was observed of the pull request no longer stands.")
                    : Not(HeadsStatus.Failed, "Git couldn't fetch the pull request's commits: " + fetched.Error.Trim());
            }

            // What the fetch made, read as it is: the object each ref names, before anything is made of it.
            var (rawHead, rawBase) = (await ObjectAtAsync(options, repo, inHead, ct), await ObjectAtAsync(options, repo, inBase, ct));
            try
            {
                if (rawHead == null || rawBase == null) return Not(HeadsStatus.Failed, "Git fetched, and what it fetched can't be read back.", rawHead, rawBase);
                if (rawHead != source.Head || rawBase != source.Base)
                    return Not(HeadsStatus.Moved, $"{(rawHead != source.Head ? "The pull request's branch" : "The branch it is into")} moved after it was observed ({GitIds.Short(rawHead != source.Head ? source.Head : source.Base)} then, {GitIds.Short(rawHead != source.Head ? rawHead : rawBase)} now). Nothing is kept of this fetch, and what was reserved on the observation no longer stands: observe the pull request again.", rawHead, rawBase);
                foreach (var commit in new[] { rawHead, rawBase })
                    if ((await GitAsync(options, repo, ["cat-file", "-t", commit], ct)) is not { Ok: true } type || type.Text.Trim() != "commit")
                        return Not(HeadsStatus.NotCommit, $"{GitIds.Short(commit)} is not a commit.", rawHead, rawBase);

                var (head, headProblem) = await PinAsync(options, repo, runId, PullRequestRefs.HeadName(id), rawHead, ct);
                var (@base, baseProblem) = head == null ? (null, null) : await PinAsync(options, repo, runId, PullRequestRefs.BaseName(id), rawBase, ct);
                if (head == null || @base == null)
                    return (headProblem ?? baseProblem) == HeadsStatus.AlreadyPinned
                        ? Not(HeadsStatus.AlreadyPinned, $"The preparation {id} was given other commits meanwhile. What a name was given doesn't move.", rawHead, rawBase)
                        : Not(HeadsStatus.Failed, "The pull request's commits are here, and couldn't be confirmed and kept for the run.", rawHead, rawBase);
                var common = await GitAsync(options, repo, ["merge-base", rawHead, rawBase], ct);
                if (common.ExitCode is not (0 or 1)) return Not(HeadsStatus.Failed, "Git couldn't say what the two commits build on: " + common.Error.Trim(), rawHead, rawBase);
                var pins = new PullRequestPins(runId, id, source, head, @base, common.Ok && GitIds.Full(common.Text.Trim()) ? common.Text.Trim() : null);
                kept = true;
                return new HeadsFetch(HeadsStatus.Fetched, $"The pull request's head {GitIds.Short(rawHead)} and base {GitIds.Short(rawBase)} are here as they were observed.", pins, rawHead, rawBase);
            }
            finally
            {
                // The fetch's own refs go again, each only while it is still what this fetch made it.
                if (rawHead != null) await GitAsync(options, repo, ["update-ref", "--no-deref", "-d", inHead, rawHead], CancellationToken.None);
                if (rawBase != null) await GitAsync(options, repo, ["update-ref", "--no-deref", "-d", inBase, rawBase], CancellationToken.None);
            }
        }
        finally
        {
            // What was fetched stays this window's until the run that names it is saved; a go that kept nothing is let go of.
            if (!had && !kept) Saved(runId, id);
        }
    }

    /// <summary>The object <paramref name="name"/> names, as it is (a tag stays a tag); null when it can't be read.</summary>
    internal static async Task<string?> ObjectAtAsync(PullRequestHeadsOptions options, string repo, string name, CancellationToken ct) =>
        await GitAsync(options, repo, ["rev-parse", "--verify", "-q", name], ct) is { Ok: true } r && GitIds.Full(r.Text.Trim()) ? r.Text.Trim() : null;

    /// <summary>How many objects, and how many bytes of them, one look reads to hold them to their ids (<see cref="TrueObjectsAsync"/>); past either, nothing is decided and that is said.</summary>
    internal const int MaxTrueObjects = 4000, MaxTrueBytes = 64 << 20;

    /// <summary>
    /// The objects <paramref name="ids"/> name, each read as its bytes and held to its id: the kind, the length
    /// and the bytes are hashed here the way the repository names its objects (SHA-1 or SHA-256), and what
    /// doesn't come out as the id it was asked by is refused, with a reason of its own. Null with why when one
    /// isn't here, isn't what its id says, the repository names objects in a way that isn't hashed here, or it
    /// is more than is read (<see cref="MaxTrueObjects"/>, <see cref="MaxTrueBytes"/>).
    /// <para>
    /// Why: git reads an object from where a file says it is (a loose file by its name, a pack by its index) and
    /// does not hash it again, so whoever can write into the repository's folder can put other bytes under an
    /// id, have a candidate judged by them, and put the true bytes back before anything is sent. No setting
    /// turns that off. What a judgment rests on is therefore read through here: a commit's tree and parents
    /// (<see cref="CommitAsync"/>, and so <see cref="TreeAsync"/> and <see cref="ParentsAsync"/>), every commit
    /// between a head and its candidate, and every tree and file in which the two differ
    /// (<see cref="PullRequestCombinations.HistoryAsync"/>), and for each commit between them the folders in
    /// which it differs from the one it is made on (<see cref="PullRequestCombinations.ScopeProblemAsync"/>).
    /// Git's own judgments of these (what differs, the diff that is shown) are made in a store that holds only
    /// the bytes that were hashed (<see cref="TrueStore"/>), so that hashing and judging are of the same bytes.
    /// What is not: the trees and files a candidate has
    /// unchanged from its head (the repository sent to has those already, under their true ids), and what a
    /// merge reads beside them. Sending needs none of this: whoever receives names every object by its bytes,
    /// so bytes under a false id arrive under their true one and the branch can't be set to an id that isn't there.
    /// </para>
    /// </summary>
    internal static async Task<(IReadOnlyDictionary<string, (string Type, byte[] Bytes)>? Objects, string? Problem)> TrueObjectsAsync(PullRequestHeadsOptions options, string repo, IEnumerable<string> ids, CancellationToken ct = default)
    {
        var wanted = ids.Distinct(StringComparer.Ordinal).ToList();
        var objects = new Dictionary<string, (string Type, byte[] Bytes)>(StringComparer.Ordinal);
        if (wanted.Count == 0) return (objects, null);
        if (!wanted.All(GitIds.Full) || wanted.Any(id => id.Length != wanted[0].Length)) return (null, "An object is named by its full id, and all of them the same way.");
        if (wanted.Count > MaxTrueObjects) return (null, $"More than {MaxTrueObjects} commits, folders and files would have to be read to hold each to its id, which is more than is looked through, so nothing is decided by them.");
        var format = await GitAsync(options, repo, ["rev-parse", "--show-object-format"], ct);
        var named = format.Ok ? format.Text.Trim() : "";
        if (named is not ("sha1" or "sha256") || (named == "sha1") != (wanted[0].Length == 40))
            return (null, format.Ok ? $"This repository names its objects in a way that isn't hashed here ({(named.Length > 20 ? named[..20] : named)}), so no object can be held to its id and nothing is decided by it." : "Git couldn't say how this repository names its objects, so nothing is decided by it.");
        var read = await GitAsync(options, repo, ["cat-file", "--batch"], ct, max: MaxTrueBytes + (wanted.Count << 8), stdin: string.Join("\n", wanted) + "\n");
        if (read.Truncated) return (null, $"What would have to be read to hold each commit, folder and file to its id is more than {MaxTrueBytes >> 20} MB, which is more than is looked through, so nothing is decided by it.");
        if (!read.Ok) return (null, "Git couldn't give the objects to be held to their ids, so nothing is decided by them.");
        var (all, at) = (read.Output, 0);
        foreach (var id in wanted)
        {
            var end = Array.IndexOf(all, (byte)'\n', at);
            if (end < 0) return (null, "Git's answer about the objects can't be read, so nothing is decided by them.");
            var said = Encoding.ASCII.GetString(all, at, end - at).Split(' ');
            if (said is [_, "missing"] || said is not [var echoed, var type, var size] || echoed != id || type is not ("commit" or "tree" or "blob" or "tag")
                || !int.TryParse(size, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var length) || end + 1 + length >= all.Length || all[end + 1 + length] != (byte)'\n')
                return (null, said is [_, "missing"] ? $"The object {GitIds.Short(id)} isn't in this repository, so nothing is decided by it." : "Git's answer about the objects can't be read, so nothing is decided by them.");
            var bytes = all.AsSpan(end + 1, length).ToArray();
            using var hash = IncrementalHash.CreateHash(named == "sha1" ? HashAlgorithmName.SHA1 : HashAlgorithmName.SHA256);
            hash.AppendData(Encoding.ASCII.GetBytes($"{type} {length}\0"));
            hash.AppendData(bytes);
            if (Convert.ToHexStringLower(hash.GetHashAndReset()) != id)
                return (null, $"The {(type == "tree" ? "folder" : type == "blob" ? "file" : type)} {GitIds.Short(id)} is not what its id says: the bytes this repository gives for it come out as another id. A file among the repository's objects was written by something other than git, or is damaged, "
                    + "and what is sent would not be what is looked at here, so nothing is decided by it. (git fsck --full says which.)");
            objects[id] = (type, bytes);
            at = end + 1 + length + 1;
        }
        return (objects, null);
    }

    /// <summary>The tree and the parents a commit's own bytes name, in order; null when they aren't a commit's.</summary>
    internal static (string Tree, IReadOnlyList<string> Parents)? Header((string Type, byte[] Bytes) commit)
    {
        if (commit.Type != "commit") return null;
        var lines = Encoding.Latin1.GetString(commit.Bytes).Split('\n');
        if (lines.Length == 0 || !lines[0].StartsWith("tree ", StringComparison.Ordinal) || !GitIds.Full(lines[0][5..])) return null;
        var parents = lines.Skip(1).TakeWhile(l => l.StartsWith("parent ", StringComparison.Ordinal)).Select(l => l[7..]).ToList();
        return parents.All(GitIds.Full) ? (lines[0][5..], parents) : null;
    }

    /// <summary>The tree and parents of <paramref name="commit"/> as its own bytes say them, the bytes held to its id (<see cref="TrueObjectsAsync"/>); null with why when it can't be read so.</summary>
    internal static async Task<((string Tree, IReadOnlyList<string> Parents)? Commit, string? Problem)> CommitAsync(PullRequestHeadsOptions options, string repo, string commit, CancellationToken ct = default)
    {
        if (!GitIds.Full(commit)) return (null, "A commit is named by its full id.");
        var (objects, problem) = await TrueObjectsAsync(options, repo, [commit], ct);
        if (objects == null) return (null, problem);
        return Header(objects[commit]) is { } header ? (header, null) : (null, $"{GitIds.Short(commit)} is not a commit.");
    }

    /// <summary>The parents of <paramref name="commit"/>, in order, as the commit's own bytes say them and those held to its id (<see cref="CommitAsync"/>); null when it can't be read so.</summary>
    internal static async Task<IReadOnlyList<string>?> ParentsAsync(PullRequestHeadsOptions options, string repo, string commit, CancellationToken ct = default) =>
        (await CommitAsync(options, repo, commit, ct)).Commit?.Parents;

    /// <summary>
    /// Keeps <paramref name="commit"/> as the run's own under <paramref name="name"/> (the ref
    /// <see cref="CandidateBuilder.RefOf"/> names, written with no hook run), with its tree and parents read. A name
    /// once given to a commit never moves: for the same commit the answer is the one there was, for another it is
    /// refused (<see cref="HeadsStatus.AlreadyPinned"/> as the problem). Null with another problem when git can't.
    /// </summary>
    internal static async Task<(PinnedCommit? Pin, string? Problem)> PinAsync(PullRequestHeadsOptions options, string repo, string runId, string name, string commit, CancellationToken ct = default)
    {
        if (await TreeAsync(options, repo, commit, ct) is not { } tree || await ParentsAsync(options, repo, commit, ct) is not { } parents) return (null, HeadsStatus.Failed);
        var at = CandidateBuilder.RefOf(runId, name);
        var kept = await ObjectAtAsync(options, repo, at, ct);
        if (kept == null)
        {
            // Only where there is none yet. One that turned up meanwhile is read again and held to the same rule.
            var set = await GitAsync(options, repo, ["update-ref", "--no-deref", at, commit, Zero], ct);
            kept = set.Ok ? commit : await ObjectAtAsync(options, repo, at, ct);
            if (kept == null) return (null, HeadsStatus.Failed);
        }
        return kept == commit ? (new PinnedCommit(commit, tree, parents, at), null) : (null, HeadsStatus.AlreadyPinned);
    }

    // ---------------------------------------------------------------- clearing up

    [GeneratedRegex(@"(?<![0-9a-f])[0-9a-f]{40}(?:[0-9a-f]{24})?(?![0-9a-f])")]
    private static partial Regex ObjectId();

    // A ref of LlamaTree's own wherever it stands in a text: its name is of letters, digits and "_", "-", ".", "/".
    [GeneratedRegex(@"refs/llamatree/[A-Za-z0-9_./-]+")]
    private static partial Regex OwnRef();

    private static readonly JsonSerializerOptions Walk = new() { ReferenceHandler = ReferenceHandler.IgnoreCycles, IncludeFields = true, MaxDepth = 256 };

    /// <summary>
    /// What a sweep is to leave: every commit and every ref of LlamaTree's own that <paramref name="run"/> or one of
    /// <paramref name="records"/> names anywhere, with whatever else is given (<paramref name="more"/>: commits or
    /// refs' names). The run and each record are gone through whole, as they are written out: every text in them is
    /// searched for full object ids and for refs under refs/llamatree/, so that a field nobody listed here (an
    /// attempt's inputs, an operation's input, a diagnosis and its goes, a probe, a decision's binding, a landing)
    /// counts as much as one that was. Records are whatever else is kept and names commits: approved actions, pins,
    /// combinations, approved merges, carried changes, evidence. Where one can't be gone through, the answer holds
    /// <see cref="Everything"/> and a sweep removes nothing.
    /// <para>
    /// What this does not find, so that nobody relies on it: an id that is shortened (only the full forty or
    /// sixty-four characters count) or written in capitals; anything a record keeps out of what it writes (a member
    /// marked not to be written, or one that isn't public); and a commit named only by something that isn't its id.
    /// Whatever keeps commits in such a way gives them in <paramref name="more"/>.
    /// </para>
    /// </summary>
    public static IReadOnlySet<string> Referenced(EngineeringRun? run, IEnumerable<object?>? records = null, IEnumerable<string>? more = null)
    {
        var named = new HashSet<string>(StringComparer.Ordinal);
        void Text(string text)
        {
            foreach (Match id in ObjectId().Matches(text)) named.Add(id.Value);
            foreach (Match name in OwnRef().Matches(text)) named.Add(name.Value.TrimEnd('.', '/'));
        }
        void Gather(JsonNode? node)
        {
            switch (node)
            {
                case JsonObject o:
                    foreach (var (key, value) in o) { Text(key); Gather(value); }
                    break;
                case JsonArray a:
                    foreach (var item in a) Gather(item);
                    break;
                case JsonValue v when v.TryGetValue<string>(out var text):
                    Text(text);
                    break;
            }
        }
        foreach (var thing in new object?[] { run }.Concat(records ?? []))
        {
            if (thing == null) continue;
            try { Gather(JsonSerializer.SerializeToNode(thing, thing.GetType(), Walk)); }
            catch (Exception ex) when (ex is NotSupportedException or JsonException or InvalidOperationException) { named.Add(Everything); }
        }
        foreach (var other in more ?? []) if (!string.IsNullOrEmpty(other)) named.Add(other);
        return named;
    }

    /// <summary>When the ref <paramref name="name"/> was last written, by its own file or by the file refs are packed into; null when neither says (another way of keeping refs).</summary>
    private static DateTime? WrittenAt(string commonDir, string name)
    {
        try
        {
            var loose = Path.Combine(commonDir, name.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(loose)) return File.GetLastWriteTimeUtc(loose);
            var packed = Path.Combine(commonDir, "packed-refs");
            // A ref that is only in the packed file was written before that file was: it is at least that old.
            return File.Exists(packed) && !Directory.Exists(Path.Combine(commonDir, "reftable")) ? File.GetLastWriteTimeUtc(packed) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return null; }
    }

    /// <summary>
    /// Removes the refs made here for <paramref name="runId"/> that nothing needs any more, and says of each what
    /// was done. A ref is removed only when all of this holds, looked at again at the moment it goes:
    /// <list type="bullet">
    /// <item>it is one of this code's own for that run, by its whole name (<see cref="PullRequestRefs.Owner"/>): any other ref is not looked at;</item>
    /// <item>no window is at its preparation or has made something under its id that isn't said to be saved yet (<see cref="Hold"/>, <see cref="Saved"/>): the preparation's lock is taken for as long as its refs are gone through, and its file removed after;</item>
    /// <item>neither its name nor the commit it points at is in what <paramref name="referenced"/> answers (<see cref="Referenced"/>), asked while that lock is held and not before, and the answer isn't <see cref="Everything"/> (as it is taken to be when it can't be had);</item>
    /// <item>it was written longer ago than <paramref name="grace"/> (<see cref="SweepGrace"/>), and when it was written can be read;</item>
    /// <item>it still points at the commit it was seen at.</item>
    /// </list>
    /// Nothing is run, and nothing removed, in a repository that isn't trusted.
    /// </summary>
    /// <param name="referenced">Asked once for each preparation, under its lock: the full commit ids and refs' names that are still relied on, read then.</param>
    /// <param name="beforeRemoving">For a test: called with each ref's name just before it is removed.</param>
    public async Task<IReadOnlyList<RefSwept>> SweepAsync(string repo, string runId, Func<Task<IReadOnlyCollection<string>>> referenced, CancellationToken ct = default,
        TimeSpan? grace = null, DateTime? now = null, Func<string, Task>? beforeRemoving = null)
    {
        var swept = new List<RefSwept>();
        if (!PullRequestRefs.Run(runId)) return swept;
        var gate = await GateAsync(options, repo, "clear up what a pull request's preparation left");
        if (gate.Status != null) return [new RefSwept("refs/llamatree/", null, false, gate.Why!)];
        var listed = await GitAsync(options, repo, ["for-each-ref", "--format=%(objectname) %(refname)", PullRequestRefs.IncomingRoot + runId + "/", PullRequestRefs.DisposableRoot + runId + "/", CandidateBuilder.RefRoot + runId + "/"], ct, max: 4 << 20);
        var common = await GitAsync(options, repo, ["rev-parse", "--path-format=absolute", "--git-common-dir"], ct);
        if (!listed.Ok || listed.Truncated || !common.Ok) return swept;
        var (after, at) = (grace ?? SweepGrace, now ?? DateTime.UtcNow);
        var mine = listed.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line.Trim().Split(' ', 2))
            .Where(p => p.Length == 2 && GitIds.Full(p[0])).Select(p => (Commit: p[0], Ref: p[1], Id: PullRequestRefs.Owner(runId, p[1]))).Where(r => r.Id != null);
        foreach (var preparation in mine.GroupBy(r => r.Id!, StringComparer.Ordinal))
        {
            var (taken, why) = HeldHere(runId, preparation.Key) ? (null, "A window is still at that preparation.") : await HoldAsync(runId, preparation.Key);
            if (taken == null)
            {
                swept.AddRange(preparation.Select(r => new RefSwept(r.Ref, r.Commit, false, why == Another ? "A window is still at that preparation." : why!)));
                continue;
            }
            using (taken)
            {
                // Asked now, with the preparation held: what a window saved a moment ago is in the answer, and
                // nothing can be made under this id between the answer and the removal.
                IReadOnlyCollection<string> named;
                try { named = await referenced(); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or JsonException or NotSupportedException) { named = [Everything]; }
                foreach (var r in preparation)
                {
                    if (named.Contains(Everything)) { swept.Add(new(r.Ref, r.Commit, false, "What is still referenced couldn't be read whole, so nothing is removed.")); continue; }
                    if (named.Contains(r.Ref) || named.Contains(r.Commit)) { swept.Add(new(r.Ref, r.Commit, false, "It is still referenced.")); continue; }
                    if (after > TimeSpan.Zero)
                    {
                        if (WrittenAt(common.Text.Trim(), r.Ref) is not { } written) { swept.Add(new(r.Ref, r.Commit, false, "When it was made can't be read, so it is left.")); continue; }
                        if (at - written < after) { swept.Add(new(r.Ref, r.Commit, false, $"It was made less than {(int)Math.Ceiling(after.TotalMinutes)} minutes ago: what made it may not be saved yet.")); continue; }
                    }
                    if (beforeRemoving != null) await beforeRemoving(r.Ref);
                    var gone = await GitAsync(options, repo, ["update-ref", "--no-deref", "-d", r.Ref, r.Commit], ct);
                    swept.Add(new(r.Ref, r.Commit, gone.Ok, gone.Ok ? "Nothing needed it any more." : "It was no longer what it was seen to be, so it was left."));
                }
            }
        }
        return swept;
    }
}
