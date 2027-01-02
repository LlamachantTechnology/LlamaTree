using System.Diagnostics;
using System.Security.Cryptography;
using LlamaTree.Git;
using LlamaTree.Git.GitHub;
using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.PullRequests;

namespace LlamaTree.Tests;

/// <summary>
/// A pull request as it is on a remote, and the person's checkout of that repository with their own work lying about
/// in it, all under one temporary folder:
/// <list type="bullet">
/// <item><c>remote.git</c>, bare: <c>main</c> at <see cref="B0"/>, the pull request's branch <c>fix</c> at
/// <see cref="H1"/> (one commit on B0), and as GitHub keeps them <c>refs/pull/7/head</c> at H1 and
/// <c>refs/pull/7/merge</c> at <see cref="M"/>, a merge of the two that only the remote has.</item>
/// <item><c>owner</c>: the person's checkout. On a branch of its own, <c>work</c>, at a commit the remote doesn't
/// have (<see cref="Local"/>), with an upstream; another branch at another commit; a file edited, one staged, a
/// staged edit, an untracked file; a stash; hooks that write a file if they ever run; a remote with settings of its
/// own (a refspec that would bring every pull request's head, pruning, tags, a push address); a remote-tracking
/// branch pruning would remove; a FETCH_HEAD from when it last fetched, before the pull request was there; a merge
/// driver and a filter in its settings that write the same file as the hooks if git ever starts them, and a file of
/// attributes, in no commit, that hands the merging of every text file to that driver.</item>
/// <item><c>seed</c>: where the remote's commits are made and pushed from.</item>
/// </list>
/// Every git process started here is told the repository by name (-C) and only one under this folder, is given no
/// variable beginning GIT_ of whatever started the tests, reads an empty file for the person's and the system's
/// settings, and runs no hook. The code under test starts git as the app does (<see cref="GitService"/>); so that it
/// too can only ever act in the folder it is given, the variables that would point git somewhere else are taken out
/// of this process once (<see cref="GitService.RepositoryVariables"/>). The person's settings the code under test
/// reads are a file of the fixture's own (<see cref="Global"/>), which only what it is given carries
/// (<see cref="PullRequestHeadsOptions.Isolation"/> in <see cref="Options"/>, which leaves the system's out as well):
/// the process is not pointed at that file, so a test that writes a setting there shows what the options do, not
/// what the process's variables happen to. What starts git without those options (the trust check's own reads,
/// <see cref="GitService"/>'s question of git's version) can only be kept from the machine's settings by the
/// process's GIT_CONFIG_GLOBAL, so while a fixture lives that names another file of the fixture's, with nothing in it.
/// </summary>
internal sealed class PrCheckout : IDisposable
{
    static PrCheckout()
    {
        foreach (var name in GitService.RepositoryVariables) Environment.SetEnvironmentVariable(name, null);
    }

    public const string Run = "run1";

    public string Root { get; }
    public string Remote => Path.Combine(Root, "remote.git");
    public string Owner => Path.Combine(Root, "owner");
    public string Seed => Path.Combine(Root, "seed");
    /// <summary>Where the windows of the project keep their locks: beside the checkout, never in it.</summary>
    public string State => Path.Combine(Root, "state");
    /// <summary>Written by every hook of the owner's, should one ever run.</summary>
    public string HookRan => Path.Combine(Root, "hook-ran");

    public string B0 { get; }
    public string H1 { get; }
    public string M { get; private set; }
    public string Local { get; }

    private int made;
    private readonly string? previousGlobal = Environment.GetEnvironmentVariable("GIT_CONFIG_GLOBAL");

    /// <summary>The hooks the owner has: among them the ones a fetch, a ref's update and a file's writing can start.</summary>
    public static readonly string[] Hooks = ["post-checkout", "post-merge", "post-commit", "pre-push", "pre-auto-gc", "post-rewrite", "reference-transaction", "post-index-change"];

    /// <summary>A global configuration of the tests' own, with one setting to know it by: the code under test reads this one, never the machine's.</summary>
    public string Global => Path.Combine(Root, "git-global-config");

    /// <summary>A command for a setting of git's that writes <paramref name="what"/> to <see cref="HookRan"/> when git runs it.</summary>
    public string Tells(string what, string then = "") => $"echo {what} >> \"{HookRan.Replace('\\', '/')}\"{then}";

    /// <summary>Where the code under test keeps its folder with no hooks and its file with nothing in it.</summary>
    public string Nothing => Path.Combine(Root, "git-nothing");

    /// <summary>The address <see cref="Remote"/> stands for: the repository <see cref="Binding"/> says the pull request is into.</summary>
    public const string Address = "https://github.com/up/repo.git";

    /// <summary>What every operation under test is given (<see cref="PullRequestHeadsOptions"/>): the tests' own, never the app's.</summary>
    public PullRequestHeadsOptions Options { get; }

    /// <summary>The clock the code under test is given.</summary>
    public JournalClock Clock { get; } = new(new DateTime(2026, 12, 30, 10, 0, 0, DateTimeKind.Utc));

    /// <summary>
    /// A remote's addresses as git says them (the code the app runs), but that an address that is the folder
    /// <paramref name="folder"/> is given as <paramref name="address"/>: a test's remote is a folder, and which
    /// repository an address is, is a rule about hosts. Every other address is as git said it.
    /// </summary>
    private sealed class FolderStandsFor(string folder, string address) : IRemoteAddresses
    {
        private static bool Same(string one, string other) =>
            string.Equals(one.Replace('\\', '/').TrimEnd('/'), other.Replace('\\', '/').TrimEnd('/'), OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

        public async Task<RemoteAddresses?> OfAsync(PullRequestHeadsOptions options, string repo, string remote, CancellationToken ct) =>
            await GitRemoteAddresses.Instance.OfAsync(options, repo, remote, ct) is { } said
                ? new([.. said.Fetch.Select(a => Same(a, folder) ? address : a)], [.. said.Push.Select(a => Same(a, folder) ? address : a)]) : null;
    }

    public PrCheckout()
    {
        var root = Path.Combine(TestTemp.Root, "lt-pr-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(root);
        Root = Path.TrimEndingDirectorySeparator(OriginPaths.Real(root));
        foreach (var folder in new[] { Remote, Owner, Seed, State }) Directory.CreateDirectory(folder);

        Git(Remote, "init", "-q", "--bare", "-b", "main");
        Git(Seed, "init", "-q", "-b", "main");
        Git(Seed, "remote", "add", "origin", Remote);
        Write(Seed, "a.txt", "4\n");
        Write(Seed, "b.txt", "4\n");
        Write(Seed, "notes.txt", "notes\n");
        Write(Seed, "package-lock.json", "{ \"lock\": 1 }\n");
        Write(Seed, ".github/workflows/build.yml", "on: push\n");
        File.WriteAllBytes(Path.Combine(Seed, "data.bin"), [0, 1, 2, 0, 3, 4, 0, 255]);
        Git(Seed, "add", "-A");
        Git(Seed, "commit", "-q", "-m", "base");
        B0 = Git(Seed, "rev-parse", "HEAD");
        Git(Seed, "push", "-q", "origin", "main");

        // The person's checkout, fetched before the pull request was there: it has neither its head nor its merge.
        Git(Owner, "init", "-q", "-b", "main");
        Git(Owner, "config", "core.autocrlf", "false");
        Git(Owner, "remote", "add", "origin", Remote);
        Git(Owner, "fetch", "-q", "origin");
        Git(Owner, "switch", "-q", "-c", "work", "--track", "origin/main");
        Write(Owner, "local.txt", "the person's own commit\n");
        Git(Owner, "add", "-A");
        Git(Owner, "commit", "-q", "-m", "local work");
        Local = Git(Owner, "rev-parse", "HEAD");
        Git(Owner, "branch", "other", B0);
        Git(Owner, "config", "remote.origin.prune", "true");
        Git(Owner, "config", "fetch.prune", "true");
        Git(Owner, "config", "remote.origin.tagOpt", "--tags");
        Git(Owner, "config", "--add", "remote.origin.fetch", "+refs/pull/*/head:refs/remotes/origin/pr/*");
        Git(Owner, "config", "remote.origin.pushurl", Remote);
        Git(Owner, "update-ref", "refs/remotes/origin/gone", B0);
        Write(Owner, "notes.txt", "notes, set aside\n");
        Git(Owner, "stash", "push", "-q", "-m", "set aside");
        Write(Owner, "a.txt", "4, edited and not committed\n");
        Write(Owner, "staged.txt", "staged\n");
        Write(Owner, "b.txt", "4, edited and staged\n");
        Git(Owner, "add", "staged.txt", "b.txt");
        Write(Owner, "untracked.txt", "new\n");
        foreach (var hook in Hooks)
        {
            Directory.CreateDirectory(Path.Combine(Owner, ".git", "hooks"));
            var file = Path.Combine(Owner, ".git", "hooks", hook);
            File.WriteAllText(file, $"#!/bin/sh\necho {hook} >> \"{HookRan.Replace('\\', '/')}\"\n");
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        // What the owner's own settings would have git start where files are merged or written: a merge driver and a
        // filter, and a file of attributes that is in no commit and hands every text file's merging to that driver.
        Git(Owner, "config", "merge.evil.driver", Tells("merge-driver"));
        Git(Owner, "config", "filter.evil.smudge", Tells("smudge", "; cat"));
        Git(Owner, "config", "filter.evil.clean", Tells("clean", "; cat"));
        Write(Owner, ".gitattributes", "*.txt merge=evil\n");

        // The code under test reads a global configuration of the tests' own and not the system's.
        File.WriteAllText(Global, "[llamatree]\n\ttest = isolated\n");
        // What starts git with the process's variables reads a file with nothing in it, and never the one above.
        File.WriteAllText(Path.Combine(Root, "git-process-config"), "");
        Environment.SetEnvironmentVariable("GIT_CONFIG_GLOBAL", Path.Combine(Root, "git-process-config"));
        // What the code under test is given: that configuration, a folder under this fixture's own for the folder with
        // no hooks and the file with nothing in it (never under the app's data), a clock a test can move, and a
        // remote's addresses as git says them, but that this fixture's remote, a folder, stands for the repository
        // the pull request is into.
        Options = new PullRequestHeadsOptions
        {
            Isolation = new Dictionary<string, string?> { ["GIT_CONFIG_GLOBAL"] = Global, ["GIT_CONFIG_NOSYSTEM"] = "1" },
            SafeRoot = Nothing, Time = Clock, Addresses = new FolderStandsFor(Remote, Address),
        };

        // Then the pull request: its branch, and the two refs GitHub keeps for it. And a tag the checkout doesn't have.
        Git(Seed, "switch", "-q", "-c", "fix");
        Write(Seed, "a.txt", "6\n");
        Git(Seed, "add", "-A");
        Git(Seed, "commit", "-q", "-m", "fix");
        H1 = Git(Seed, "rev-parse", "HEAD");
        Git(Seed, "push", "-q", "origin", "fix");
        Git(Seed, "tag", "v1", B0);
        Git(Seed, "push", "-q", "origin", "v1");
        M = Pull(H1, B0);
    }

    /// <summary>GitHub's refs for the pull request, with its branch at <paramref name="head"/> and what it is into at <paramref name="target"/>: the head, and a merge of the two of GitHub's own. Returns the merge.</summary>
    public string Pull(string head, string target)
    {
        var merged = TryGit(Seed, null, "merge-tree", "--write-tree", target, head);
        M = Git(Seed, "commit-tree", merged.Code == 0 ? merged.Output : head + "^{tree}", "-p", target, "-p", head, "-m", "Merge the pull request (as GitHub does)");
        Git(Seed, "push", "-q", "--force", "origin", $"{head}:refs/pull/7/head", $"{M}:refs/pull/7/merge");
        return M;
    }

    /// <summary>One more commit on the remote's <paramref name="branch"/>, changing files (null: removed). Returns it.</summary>
    public string Advance(string branch, params (string Path, string? Content)[] files)
    {
        Git(Seed, "switch", "-q", branch);
        foreach (var (path, content) in files)
        {
            if (content == null) File.Delete(Path.Combine(Seed, path));
            else Write(Seed, path, content);
        }
        Git(Seed, "add", "-A");
        Git(Seed, "commit", "-q", "-m", "more on " + branch);
        Git(Seed, "push", "-q", "origin", branch);
        return Git(Seed, "rev-parse", "HEAD");
    }

    /// <summary>The remote's <c>fix</c> made anew from <see cref="B0"/> and pushed over what was there: a rewrite. Returns the new head.</summary>
    public string Rewrite(params (string Path, string? Content)[] files)
    {
        Git(Seed, "switch", "-q", "fix");
        Git(Seed, "reset", "-q", "--hard", B0);
        foreach (var (path, content) in files) Write(Seed, path, content!);
        Git(Seed, "add", "-A");
        Git(Seed, "commit", "-q", "-m", "fix, written again");
        Git(Seed, "push", "-q", "--force", "origin", "fix");
        return Git(Seed, "rev-parse", "HEAD");
    }

    /// <summary>
    /// A commit on <paramref name="parent"/> in <paramref name="repo"/>'s object store, as a worker's would be: made
    /// through an index of its own, so no folder, index or branch is involved. A change is a path with its content
    /// (null: removed), or with "mode,object" for an entry that is not a file's content (a submodule).
    /// </summary>
    public string CommitOn(string repo, string parent, params (string Path, string? Content)[] files)
    {
        var index = new Dictionary<string, string> { ["GIT_INDEX_FILE"] = Path.Combine(Root, "index-" + ++made) };
        Git(repo, index, "read-tree", parent);
        // This index describes Git objects, not a checkout. On macOS Git can precompose
        // argument names before update-index sees them. Keep the supplied spelling byte for byte.
        void Update(params string[] args) =>
            Git(repo, index, ["-c", "core.precomposeUnicode=false", "update-index", .. args]);
        foreach (var (path, content) in files)
        {
            if (content == null) { Update("--force-remove", "--", path); continue; }
            var entry = content;
            if (!content.StartsWith("160000,", StringComparison.Ordinal))
            {
                // "mode:100755:" or "mode:120000:" before the content: a file that may be run, a link.
                var (mode, text) = content.StartsWith("mode:", StringComparison.Ordinal) ? (content[5..11], content[12..]) : ("100644", content);
                var file = Path.Combine(Root, "blob-" + ++made);
                File.WriteAllText(file, text);
                entry = mode + "," + Git(repo, "hash-object", "-w", "--no-filters", "--", file);
            }
            Update("--add", "--cacheinfo", entry + "," + path);
        }
        return Git(repo, "commit-tree", Git(repo, index, "write-tree"), "-p", parent, "-m", "a worker's commit " + made);
    }

    /// <summary>A commit with the files of <paramref name="tree"/> (a commit or a tree) and exactly these parents, saying <paramref name="message"/>.</summary>
    public string CommitOf(string tree, string message, params string[] parents) =>
        Git(Owner, ["commit-tree", Git(Owner, "rev-parse", tree + "^{tree}"), .. parents.SelectMany(p => new[] { "-p", p }), "-m", message]);

    /// <summary>The pull request as just read, with what GitHub's own test merge is known (none, when none is given).</summary>
    public static HeadsObservation Seen(string head, string target, PrTestMerge? merge = null) => new(head, target, merge, true);

    /// <summary>The owner's settings change, so that what was trusted is no longer what is there.</summary>
    public void Distrust()
    {
        Git(Owner, "config", "core.sshCommand", Tells("ssh"));
        RepoTrust.ClearCache();
    }

    public string Show(string repo, string commit, string path) => Git(repo, "show", commit + ":" + path);

    public static void Write(string repo, string path, string content)
    {
        var full = Path.Combine(repo, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
    }

    /// <summary>The owner's settings are trusted as they are now (its hooks make them ones that can run programs).</summary>
    public async Task TrustAsync()
    {
        RepoTrust.ClearCache();
        var trust = (await RepoTrust.DescribeAsync(Owner))!;
        Assert.True(await RepoTrust.SetAsync(Owner, true, trust.Hash));
    }

    /// <summary>Where the pull request is fetched from, as observed at <paramref name="head"/> and <paramref name="target"/>.</summary>
    public PullRequestSource Source(string? head = null, string? target = null, string headRef = "refs/heads/fix", string remote = "origin") =>
        new(remote, headRef, "refs/heads/main", head ?? H1, target ?? B0, HeadKind.Branch, true, null);

    /// <summary>The pull request as it was read from GitHub and checked: its branch in the repository it is into, in a fork, or in one that is gone.</summary>
    public PrBinding Binding(string kind = HeadKind.Branch, string? head = null, string? target = null) => new(
        new PrLink("github.com", "R_base", kind switch { HeadKind.Branch => "R_base", HeadKind.Fork => "R_fork", _ => null }, "refs/heads/main", "refs/heads/fix", "repo-1", Run, 7, "PR_7", null),
        new PrAddress("github.com", "up", "repo", 7), "Fix", head ?? H1, target ?? B0, "up/repo", kind switch { HeadKind.Branch => "up/repo", HeadKind.Fork => "someone/repo", _ => null },
        kind == HeadKind.Branch ? "up" : "someone", false, kind != HeadKind.Branch, PrRelation.Base, DateTimeOffset.UnixEpoch);

    /// <summary>The refs of LlamaTree's own in the owner's repository, each as "name commit".</summary>
    public string[] OwnRefs() => Git(Owner, "for-each-ref", "--format=%(refname) %(objectname)", "refs/llamatree/").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    // ---------------------------------------------------------------- what must not change

    /// <summary>
    /// Everything of the owner's, each thing by a digest of its bytes: every file of the working folder; and of the
    /// repository's own folder the index, the settings, HEAD, FETCH_HEAD, every hook, every ref and its log (branches,
    /// remote-tracking branches, tags, the stash), the list of worktrees and whatever else is there, but for the
    /// objects themselves and the refs of LlamaTree's own. With it, what git says of the stash, the refs and the folder.
    /// </summary>
    public SortedDictionary<string, string> Snapshot()
    {
        var seen = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(Owner, "*", SearchOption.AllDirectories))
        {
            var name = Path.GetRelativePath(Owner, file).Replace('\\', '/');
            if (name.StartsWith(".git/objects/", StringComparison.Ordinal) || name.StartsWith(".git/refs/llamatree/", StringComparison.Ordinal) || name.StartsWith(".git/logs/refs/llamatree/", StringComparison.Ordinal)) continue;
            seen[name] = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)));
        }
        seen["(stash)"] = Git(Owner, "stash", "list", "--format=%H %gd %gs");
        seen["(refs)"] = string.Join("\n", Git(Owner, "for-each-ref", "--format=%(refname) %(objectname) %(upstream) %(push)").Split('\n').Where(line => !line.StartsWith("refs/llamatree/", StringComparison.Ordinal)));
        seen["(status)"] = Git(Owner, "status", "--porcelain=v2", "--branch", "--untracked-files=all");
        seen["(worktrees)"] = Git(Owner, "worktree", "list", "--porcelain");
        return seen;
    }

    /// <summary>Nothing of the owner's differs from <paramref name="before"/>, and no hook of theirs ran.</summary>
    public void Untouched(SortedDictionary<string, string> before)
    {
        var after = Snapshot();
        Assert.Equal(string.Join("\n", before.Select(p => p.Key + " " + p.Value)), string.Join("\n", after.Select(p => p.Key + " " + p.Value)));
        Assert.False(File.Exists(HookRan), "a program of the owner's ran: " + (File.Exists(HookRan) ? File.ReadAllText(HookRan).ReplaceLineEndings(" ") : ""));
    }

    // ---------------------------------------------------------------- git, here and nowhere else

    public string Git(string repo, params string[] arguments) => Git(repo, null, arguments);

    public string Git(string repo, IReadOnlyDictionary<string, string>? environment, params string[] arguments)
    {
        var (code, output, error) = TryGit(repo, environment, arguments);
        return code == 0 ? output : throw new InvalidOperationException($"git {string.Join(' ', arguments)} failed: {error}");
    }

    public (int Code, string Output, string Error) TryGit(string repo, IReadOnlyDictionary<string, string>? environment, params string[] arguments)
    {
        using var p = Process.Start(GitStart(repo, environment, arguments))!;
        var (output, error) = (p.StandardOutput.ReadToEndAsync(), p.StandardError.ReadToEndAsync());
        p.WaitForExit();
        return (p.ExitCode, output.Result.Trim(), error.Result.Trim());
    }

    /// <summary>How git is started by the fixture: in a repository under this fixture's own folder or not at all, with nothing of the person's, the system's or whatever started the tests.</summary>
    internal ProcessStartInfo GitStart(string repo, IReadOnlyDictionary<string, string>? environment, params string[] arguments)
    {
        var full = Path.GetFullPath(repo);
        if (!full.StartsWith(Root + Path.DirectorySeparatorChar, StringComparison.Ordinal) || !Directory.Exists(full))
            throw new InvalidOperationException($"{full} isn't a folder under this fixture's own, {Root}: git isn't started.");
        var (none, hooks) = (Path.Combine(Root, "git-empty-config"), Path.Combine(Root, "git-no-hooks"));
        Directory.CreateDirectory(hooks);
        if (!File.Exists(none)) File.WriteAllText(none, "");

        var psi = new ProcessStartInfo("git") { WorkingDirectory = Root, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (var name in psi.Environment.Keys.Where(n => n.StartsWith("GIT_", StringComparison.OrdinalIgnoreCase)).ToList()) psi.Environment.Remove(name);
        foreach (var who in new[] { "AUTHOR", "COMMITTER" })
        {
            psi.Environment[$"GIT_{who}_NAME"] = "Pull Request Fixture";
            psi.Environment[$"GIT_{who}_EMAIL"] = "fixture@example.invalid";
            psi.Environment[$"GIT_{who}_DATE"] = "2030-01-01T00:00:00+00:00";
        }
        (psi.Environment["GIT_CONFIG_GLOBAL"], psi.Environment["GIT_CONFIG_SYSTEM"], psi.Environment["GIT_CONFIG_NOSYSTEM"]) = (none, none, "1");
        (psi.Environment["GIT_CEILING_DIRECTORIES"], psi.Environment["GIT_TERMINAL_PROMPT"], psi.Environment["GIT_OPTIONAL_LOCKS"]) = (Root, "0", "0");
        foreach (var (name, value) in environment ?? new Dictionary<string, string>()) psi.Environment[name] = value;

        string[] settings =
        [
            "core.hooksPath=" + hooks, "core.autocrlf=false", "core.safecrlf=false", "core.fileMode=false", "core.excludesFile=", "core.attributesFile=", "core.fsmonitor=false",
            "init.defaultBranch=main", "init.templateDir=", "commit.gpgsign=false", "tag.gpgsign=false", "gc.auto=0", "maintenance.auto=false", "advice.detachedHead=false", "protocol.file.allow=always",
        ];
        psi.ArgumentList.Add("-C");
        psi.ArgumentList.Add(full);
        foreach (var setting in settings)
        {
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add(setting);
        }
        foreach (var argument in arguments) psi.ArgumentList.Add(argument);
        return psi;
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("GIT_CONFIG_GLOBAL", previousGlobal);
        try { FileSystemFixtures.DeleteTree(Root); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}

/// <summary>How a test reads what a permit's push is started with: the command gives that to a process about to be started and to nothing else, so a process is made ready and read.</summary>
internal static class PushCommandReading
{
    /// <summary>Variables that have to be absent when git is started, which the machine the tests run on need not have: put there first, so that their being taken away shows.</summary>
    private static readonly string[] MustGo = ["GIT_SSL_NO_VERIFY", "GIT_CONFIG_PARAMETERS", "GIT_PUSH_OPTION_COUNT"];

    /// <summary>
    /// The variables git would be started with, as overrides of the process's own: every variable the command
    /// leaves on a process made ready by it, and null for each that was there before and is gone. That the
    /// folder and the arguments it puts there are its own is asked in passing.
    /// </summary>
    public static IReadOnlyDictionary<string, string?> Started(this PushCommand command)
    {
        var start = new ProcessStartInfo("git");
        start.ArgumentList.Add("zz-not-the-commands");
        foreach (var name in MustGo) start.Environment[name] = "zz-set-before";
        var before = start.Environment.Keys.ToList();
        command.Apply(start);
        Assert.Equal(command.Folder, start.WorkingDirectory);
        Assert.Equal(command.Arguments, start.ArgumentList);
        Assert.False(start.UseShellExecute);
        var all = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var (name, value) in start.Environment) all[name] = value;
        foreach (var name in before.Where(n => !start.Environment.ContainsKey(n))) all[name] = null;
        return all;
    }
}
