using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LlamaTree.Sessions;

namespace LlamaTree.Git;

/// <summary>
/// A setting of the repository's own that can make git run a program. Also a checked-out submodule whose settings
/// weren't read, as "gitdir" (its git dir is outside the repository, or behind a link) or "submodule" (past the limits).
/// </summary>
/// <param name="Where">Which of the repository's files it's in: "local", "worktree", "worktree name", "submodule name", or "hook".</param>
internal sealed record RiskyKey(string Key, string? Value, string Where);

/// <summary>What <see cref="RepoTrust"/> found in one repository (all its worktrees and submodules share it).</summary>
/// <param name="CommonDir">The repository's common git dir; trust is kept under it.</param>
/// <param name="Hash">
/// Of <paramref name="Keys"/> and their values, and of the git dir each checked-out submodule's settings were read from:
/// trust holds only while this is unchanged.
/// </param>
/// <param name="Overrides">Config given to every git call while the repository isn't trusted: its own filter drivers turned off (see <see cref="RepoTrust.OverridesForAsync"/>).</param>
internal sealed record RepoSettings(string CommonDir, IReadOnlyList<RiskyKey> Keys, string Hash, IReadOnlyList<(string Key, string Value)> Overrides)
{
    public bool Risky => Keys.Count > 0;

    /// <summary>
    /// Whether the repository's config names a program for git-lfs to run (lfs.extension.*.clean, lfs.customtransfer.*.path,
    /// lfs.standalonetransferagent). Only then are the person's own filter drivers turned off as well: see
    /// <see cref="RepoTrust.OverridesForAsync"/>.
    /// </summary>
    public bool LfsPrograms => Keys.Any(k => k.Where != "hook" && RepoTrust.Split(k.Key).Section == "lfs");
}

/// <summary>What the page is told: the risky settings and whether the person trusts them. Null when there are none.</summary>
internal sealed record RepoTrustInfo(string Repo, string Hash, bool Trusted, IReadOnlyList<RiskyKey> Keys);

/// <summary>Git refused to run a command the person started because the repository's own settings aren't trusted yet.</summary>
internal sealed class RepoTrustRequiredException(string message) : InvalidOperationException(message);

/// <summary>
/// Git wasn't run: the person's own filter drivers have to be turned off in this repository (it has git-lfs program
/// settings that aren't trusted) and git couldn't say which there are.
/// </summary>
internal sealed class RepoFiltersUnknownException(string message) : InvalidOperationException(message);

/// <summary>
/// The repositories the person trusts, kept in repo-trust.json under the app data folder: each by its common git dir,
/// with the hash of the risky settings it had when trusted. Only trust is kept; "Not now" is the page's to remember.
/// </summary>
internal sealed class RepoTrustStore
{
    internal sealed record Entry(string Hash, DateTimeOffset Trusted);

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    private readonly string? path;
    private readonly Lock gate = new();
    private readonly Dictionary<string, Entry> entries;

    /// <param name="path">Where it's kept; null keeps it in memory only (tests).</param>
    public RepoTrustStore(string? path)
    {
        this.path = path;
        entries = path == null ? [] : Load(path);
    }

    /// <summary>Trusted with exactly these settings; a repository whose settings changed since is asked about again.</summary>
    public bool IsTrusted(string repo, string hash)
    {
        lock (gate) return entries.TryGetValue(Key(repo), out var e) && e.Hash == hash;
    }

    public void Trust(string repo, string hash)
    {
        lock (gate)
        {
            entries[Key(repo)] = new Entry(hash, DateTimeOffset.UtcNow);
            Save();
        }
    }

    public void Revoke(string repo)
    {
        lock (gate)
        {
            if (entries.Remove(Key(repo))) Save();
        }
    }

    /// <summary>The same folder however it's spelt: full path, no trailing separator, and case-folded where the file system is.</summary>
    internal static string Key(string repo)
    {
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(repo)).Replace('\\', '/');
        return OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? full.ToLowerInvariant() : full;
    }

    private static Dictionary<string, Entry> Load(string path)
    {
        try
        {
            if (File.Exists(path) && JsonSerializer.Deserialize<Dictionary<string, Entry>>(File.ReadAllText(path), Options) is { } read)
                return read.Where(x => !string.IsNullOrEmpty(x.Key) && x.Value is { Hash.Length: > 0 }).ToDictionary(x => x.Key, x => x.Value);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            // A damaged file loses the trust: each repository asks again, which is the safe way round.
        }
        return [];
    }

    private void Save()
    {
        if (path == null) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            // Flushed to the disk, then swapped in. No older copy is kept: it could hold trust since taken back.
            Platform.JsonFile.Write(path, JsonSerializer.Serialize(entries, Options), keepBackup: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Kept for this run; written next time something changes.
        }
    }
}

/// <summary>
/// Per-repository trust in a repository's own settings. A repository's .git/config (or a file it includes, a worktree's
/// config.worktree, a submodule's config, its hooks folder) can name programs for git to run. The person's global and
/// system config are theirs and always apply; the repository's own are found here by reading its config files, which
/// runs nothing. Until the person trusts the repository:
/// <list type="bullet">
/// <item>every git call the app makes in it gets <see cref="OverridesForAsync"/>: the filter drivers the repository
/// defines are turned off, the one kind of setting an automatic call (status, on start, on change, every 15 s) would
/// still run. The person's own global and system drivers stay on, with one exception: a repository whose config names
/// a program for git-lfs to run (<see cref="RepoSettings.LfsPrograms"/>). Their filter.lfs is theirs, but the git-lfs
/// it starts would read that program from the repository's config (security finding N-M6), so there every driver is
/// off until the repository is trusted, and an LFS file shows as changed meanwhile. Anywhere else that would only
/// make every LFS file look modified, for nothing: a hook or a credential helper gives git-lfs no program to run;</item>
/// <item>commands the person starts that would run the others (fetch, pull, push, commit, stage, undo, switching
/// branches, adding a worktree) are refused with <see cref="RepoTrustRequiredException"/>, and the page asks.</item>
/// </list>
/// Repositories with none of these settings behave exactly as before.
/// <para>
/// All of it needs git 2.31 (<see cref="GitService.MinimumVersion"/>). On an older one the overrides would be ignored
/// and the settings never found, so <see cref="GitService.RunAsync"/> runs nothing in a repository and says why.
/// </para>
/// </summary>
internal static class RepoTrust
{
    private static RepoTrustStore? store;

    /// <summary>Where trust is kept (repo-trust.json in the app data folder); tests put an in-memory one here.</summary>
    internal static RepoTrustStore Store
    {
        // Made once even when several git calls ask at the same time: a second copy would lose trust given to the first.
        get => LazyInitializer.EnsureInitialized(ref store, () => new RepoTrustStore(Path.Combine(SessionStore.AppDataFolder, "repo-trust.json")));
        set => store = value;
    }

    /// <param name="Marker">Whether <c>dir/.git</c> existed when this was read: a folder that becomes its own repository is looked up again.</param>
    private sealed record Location(string GitDir, string CommonDir, bool Marker);

    private sealed record Cached(string Stamp, RepoSettings Settings);

    private static readonly ConcurrentDictionary<string, Location> Locations = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, Cached> Settings = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, (DateTime At, IReadOnlyList<string> Drivers)> AllDrivers = new(StringComparer.Ordinal);

    /// <summary>Forgets every repository read so far (tests).</summary>
    internal static void ClearCache()
    {
        Locations.Clear();
        Settings.Clear();
        AllDrivers.Clear();
        SubmoduleScans.Clear();
        Gitlinks.Clear();
    }

    /// <summary>
    /// The risky settings of the repository containing <paramref name="dir"/>, or null when it isn't in one. Read again only
    /// when one of the files it came from (or the folders that hold them) changed, so the 15 s loop costs a few file stats.
    /// </summary>
    public static async Task<RepoSettings?> GetSettingsAsync(string dir, CancellationToken ct = default)
    {
        if (await LocateAsync(dir, ct) is not { } loc) return null;
        var key = RepoTrustStore.Key(loc.CommonDir);
        await FindSubmodulesAsync(dir, loc, ct);   // a few file stats unless an index or a submodule's .git changed
        if (Settings.TryGetValue(key, out var hit) && hit.Stamp == Stamp(loc.CommonDir)) return hit.Settings;
        var settings = await ReadAsync(dir, loc.CommonDir, ct);
        // Stamped after reading, from the files this read found, so an included file it added is watched from now on.
        Settings[key] = new Cached(Stamp(loc.CommonDir), settings);
        return settings;
    }

    /// <summary>For the page: null when the repository has no risky settings (or <paramref name="dir"/> isn't in one).</summary>
    public static async Task<RepoTrustInfo?> DescribeAsync(string dir, CancellationToken ct = default)
    {
        var s = await GetSettingsAsync(dir, ct);
        return s is { Risky: true } ? new RepoTrustInfo(s.CommonDir, s.Hash, Store.IsTrusted(s.CommonDir, s.Hash), s.Keys) : null;
    }

    /// <summary>
    /// The config every git call in <paramref name="dir"/> gets: none once trusted, or when the repository has no risky
    /// settings. Otherwise <see cref="RepoSettings.Overrides"/>; and, only when the repository has
    /// <see cref="RepoSettings.LfsPrograms"/>, the same for every other filter driver git would find there (the person's
    /// global and system ones: see <see cref="FilterDriversAsync"/>).
    /// </summary>
    /// <exception cref="RepoFiltersUnknownException">Those other drivers couldn't be listed, so they can't be turned off: git must not be run.</exception>
    public static async Task<IReadOnlyList<(string Key, string Value)>> OverridesForAsync(string dir, CancellationToken ct = default)
    {
        try
        {
            var s = await GetSettingsAsync(dir, ct);
            if (s is not { Risky: true } || Store.IsTrusted(s.CommonDir, s.Hash)) return [];
            if (!s.LfsPrograms) return s.Overrides;
            var all = await FilterDriversAsync(dir, (await LocateAsync(dir, ct))?.GitDir, s.CommonDir, ct);
            return all.Count == 0 ? s.Overrides : s.Overrides.Concat(TurnedOff(all)).Distinct().ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            return [];   // git itself is missing, or the folder is unreadable: the call will fail on its own
        }
    }

    /// <summary>
    /// Why the person's <paramref name="action"/> ("fetch", say) can't run in <paramref name="dir"/> yet, or null if it can:
    /// the repository has risky settings they haven't trusted. With a git too old to turn settings off
    /// (<see cref="GitService.UnsupportedAsync"/>) no repository's settings can be read or trusted, so every one is refused.
    /// </summary>
    public static async Task<string?> RefusalAsync(string dir, string action)
    {
        if (await GitService.UnsupportedAsync() is { } old) return old;
        var s = await GetSettingsAsync(dir);
        if (s is not { Risky: true } || Store.IsTrusted(s.CommonDir, s.Hash)) return null;
        return $"This repository's own settings can run programs ({ShortList(s.Keys)}), so LlamaTree didn't {action}. Trust the repository to {action}.";
    }

    /// <summary>Trusts (or stops trusting) the repository containing <paramref name="dir"/>, given the hash the person was shown.</summary>
    /// <returns>False if its settings have changed since <paramref name="hash"/> (the person has to look again).</returns>
    public static async Task<bool> SetAsync(string dir, bool trusted, string? hash)
    {
        var s = await GetSettingsAsync(dir) ?? throw new InvalidOperationException("This folder isn't a Git repository.");
        if (!trusted)
        {
            Store.Revoke(s.CommonDir);
            return true;
        }
        if (!s.Risky) return true;
        if (hash != s.Hash) return false;
        Store.Trust(s.CommonDir, s.Hash);
        return true;
    }

    /// <summary>"core.sshcommand, credential.helper and 2 more": a few names for a message.</summary>
    internal static string ShortList(IReadOnlyList<RiskyKey> keys, int max = 4)
    {
        var names = keys.Select(k => k.Where == "hook" ? "hook " + k.Key : k.Key).Distinct().ToList();
        return names.Count <= max ? string.Join(", ", names) : string.Join(", ", names.Take(max)) + $" and {names.Count - max} more";
    }

    /// <summary>How long <see cref="FilterDriversAsync"/>'s answer is used for: the person's own config has no one place to watch for changes.</summary>
    internal static readonly TimeSpan DriversAge = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Every filter driver git would use in <paramref name="dir"/>, wherever it's defined: the repository's config, and the
    /// person's global and system config with what those include. Asked of git itself (config --list, which reads the
    /// files and runs nothing), since only git knows where they all are; asked again after <see cref="DriversAge"/>. Used
    /// only for an untrusted repository with <see cref="RepoSettings.LfsPrograms"/>. If git can't say (it failed, or took
    /// too long), there is no answer, not an empty one and not the last one: a driver left out of the list would be
    /// left running, so <see cref="GitService.RunAsync"/> runs nothing (<see cref="RepoFiltersUnknownException"/>).
    /// Kept per folder and branch, not per repository: a linked worktree can have drivers the main one hasn't (its
    /// config.worktree, or an includeIf in the person's config that goes by folder), and so can one branch
    /// (includeIf "onbranch:"), so switching branch in the same folder asks again rather than using the last answer.
    /// When HEAD can't be read, nothing is kept.
    /// </summary>
    private static async Task<IReadOnlyList<string>> FilterDriversAsync(string dir, string? gitDir, string commonDir, CancellationToken ct)
    {
        var head = gitDir == null ? null : ReadHead(gitDir);
        var key = head == null ? null : RepoTrustStore.Key(commonDir) + "\n" + RepoTrustStore.Key(dir) + "\n" + head;
        if (key != null && AllDrivers.TryGetValue(key, out var hit) && DateTime.UtcNow - hit.At < DriversAge) return hit.Drivers;
        var r = await GitService.RunUnguardedAsync(dir, ["config", "--list", "-z", "--name-only"], ct: ct, timeout: TimeSpan.FromSeconds(20));
        if (!r.Ok)
            throw new RepoFiltersUnknownException("LlamaTree couldn't read which filters Git would use here (git config --list" +
                (r.Error.Length > 0 ? ": " + (r.Error.Length > 300 ? r.Error[..300] + "…" : r.Error) : " failed") +
                "). This repository's git-lfs settings can run programs and aren't trusted, so your own filters have to be turned off here, " +
                "and without that list they can't be: LlamaTree didn't run git.");
        var drivers = FilterDrivers(r.Text.Split('\0', StringSplitOptions.RemoveEmptyEntries));
        if (key != null) AllDrivers[key] = (DateTime.UtcNow, drivers);
        return drivers;
    }

    /// <summary>What <paramref name="gitDir"/>'s HEAD says ("ref: refs/heads/main", or a commit when detached), or null if it can't be read.</summary>
    internal static string? ReadHead(string gitDir)
    {
        try { return File.ReadAllText(Path.Combine(gitDir, "HEAD")).Trim(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>The filter drivers among config keys (as <c>git config --list --name-only</c> names them) that run a program.</summary>
    internal static IReadOnlyList<string> FilterDrivers(IEnumerable<string> keys) =>
        keys.Select(Split).Where(k => k.Section == "filter" && k.Sub != null && k.Name is "clean" or "smudge" or "process")
            .Select(k => k.Sub!).Distinct(StringComparer.Ordinal).ToList();

    // ---- Finding the repository

    private static async Task<Location?> LocateAsync(string dir, CancellationToken ct)
    {
        string full;
        try { full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(dir)); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return null; }
        if (!Directory.Exists(full)) return null;
        var marker = Path.Exists(Path.Combine(full, ".git"));
        if (Locations.TryGetValue(full, out var known) && known.Marker == marker && Directory.Exists(known.CommonDir)) return known;
        var r = await GitService.RunUnguardedAsync(full, ["rev-parse", "--path-format=absolute", "--git-dir", "--git-common-dir"], ct: ct,
            timeout: TimeSpan.FromSeconds(20));
        var lines = r.Ok ? r.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) : [];
        if (lines.Length < 2) return null;   // not in a repository (not cached: it may become one)
        var loc = new Location(Path.GetFullPath(lines[0]), Path.GetFullPath(lines[1]), marker);
        Locations[full] = loc;
        return loc;
    }

    /// <summary>
    /// The repository's own config files: its config, each worktree's config.worktree and each submodule's config, both
    /// those kept under modules and those <see cref="FindSubmodulesAsync"/> last found checked out in a work tree.
    /// </summary>
    private static List<(string File, string Where)> ConfigFiles(string commonDir)
    {
        var list = new List<(string, string)> { (Path.Combine(commonDir, "config"), "local"), (Path.Combine(commonDir, "config.worktree"), "worktree") };
        foreach (var wt in SafeDirectories(Path.Combine(commonDir, "worktrees")))
            list.Add((Path.Combine(wt, "config.worktree"), "worktree " + Path.GetFileName(wt)));
        void Modules(string folder, string prefix, int depth)
        {
            if (depth > 4) return;
            foreach (var m in SafeDirectories(folder))
            {
                var name = prefix + Path.GetFileName(m);
                if (File.Exists(Path.Combine(m, "config"))) list.Add((Path.Combine(m, "config"), "submodule " + name));
                Modules(Path.Combine(m, "modules"), name + "/", depth + 1);
                // A submodule in a subfolder (libs/foo) is kept as modules/libs/foo: look below folders without a config too.
                if (!File.Exists(Path.Combine(m, "config"))) Modules(m, name + "/", depth + 1);
            }
        }
        Modules(Path.Combine(commonDir, "modules"), "", 0);
        if (SubmoduleScans.TryGetValue(RepoTrustStore.Key(commonDir), out var found)) list.AddRange(found.Configs);
        return list;
    }

    // ---- Submodules checked out in the work trees

    /// <summary>Submodules looked at per repository, checked out or not; past this the rest are reported as not read.</summary>
    internal static int MaxSubmodules = 500;

    /// <summary>The most of an index's listing that's read, and how long git gets to list it; past either, its submodules are reported as not listed. Tests lower these.</summary>
    internal static int MaxGitlinkBytes = 64 << 20;

    /// <inheritdoc cref="MaxGitlinkBytes"/>
    internal static TimeSpan GitlinkTimeout = TimeSpan.FromSeconds(20);

    /// <summary>How far submodules of submodules are followed; a checked-out one below this is reported as not read.</summary>
    private const int MaxSubmoduleDepth = 4;

    /// <summary>What the last look through the work trees found (see <see cref="FindSubmodulesAsync"/>).</summary>
    /// <param name="Watched">
    /// What it came from: the index files, the .git entries, each git dir and the files that name another (a .git file,
    /// gitdir, commondir, there or not). It stands while <paramref name="Stamp"/> still describes them.
    /// </param>
    /// <param name="Unread">Submodules whose settings weren't read, reported like settings so the person is asked about them.</param>
    /// <param name="GitDirs">
    /// Each submodule read, with its git dir and the one that holds its config. Part of the trust hash: a submodule
    /// pointed at another git dir is asked about again, even if that one's settings read the same.
    /// </param>
    private sealed record Submodules(string Stamp, List<string> Watched, List<(string File, string Where)> Configs, List<RiskyKey> Unread, List<string> GitDirs);

    private static readonly ConcurrentDictionary<string, Submodules> SubmoduleScans = new(StringComparer.Ordinal);

    /// <summary>The submodule paths each index lists, kept until that index file changes.</summary>
    private static readonly ConcurrentDictionary<string, (string Stamp, List<string> Paths)> Gitlinks = new(StringComparer.Ordinal);

    /// <summary>
    /// Finds the config of every submodule checked out in one of the repository's work trees: <c>sub/.git</c> as a folder
    /// (an extracted archive, a copied project, a repository added with git add), or the git dir a <c>sub/.git</c> file
    /// names. Git goes into these whenever a command looks at a submodule's files, whether or not they're also under
    /// modules, so their settings count as the repository's. Which paths are submodules comes from each index, listed by
    /// git from the repository's own git dir; nothing is run inside a submodule. A git dir outside the work tree and the
    /// repository isn't read, nor one reached through a link, nor those past the limits: each is reported instead.
    /// </summary>
    private static async Task FindSubmodulesAsync(string dir, Location loc, CancellationToken ct)
    {
        var key = RepoTrustStore.Key(loc.CommonDir);
        if (SubmoduleScans.TryGetValue(key, out var known) && known.Stamp == ScanStamp(loc.CommonDir, known.Watched)) return;
        var watched = new List<string>();
        var configs = new List<(string, string)>();
        var unread = new List<RiskyKey>();
        var gitDirs = new List<string>();
        // Compared exactly, as PathText.IsInside does: a/.git and A/.git are two repositories on Linux, on a case-sensitive
        // volume and in a case-sensitive Windows folder. At worst one spelt two ways is read twice.
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var left = MaxSubmodules;

        async Task WalkAsync(string top, string root, string gitDir, string prefix, int depth)
        {
            var index = Path.Combine(gitDir, "index");
            watched.Add(index);
            if (await GitlinksAsync(loc.CommonDir, index, ct) is not { } links)
            {
                // Git failed, took too long or listed more than is read. Whatever is checked out below may have settings
                // of its own, so it's reported, for the repository's own index too: a listing cut short or too slow
                // doesn't stop the person's commands (stage, commit, stash) from going into those submodules.
                unread.Add(depth > 1
                    ? new RiskyKey("submodule", "its own submodules couldn't be listed", "submodule " + prefix.TrimEnd('/'))
                    : new RiskyKey("submodule", $"the submodules of {root} couldn't be listed", "submodule"));
                return;
            }
            foreach (var path in links)
            {
                var where = "submodule " + prefix + path;
                if (left <= 0)
                {
                    unread.Add(new RiskyKey("submodule", $"more than {MaxSubmodules} submodules, the rest weren't read", "submodule"));
                    return;
                }
                left--;
                if (Resolve(path, root) is not { } folder || !IsInside(folder, root)) continue;
                var dotGit = Path.Combine(folder, ".git");
                watched.Add(dotGit);
                if (!Path.Exists(dotGit)) continue;   // not checked out: git doesn't go in
                if (depth > MaxSubmoduleDepth)
                {
                    unread.Add(new RiskyKey("submodule", "nested too deeply to read", where));
                    continue;
                }
                if (IsLink(dotGit) || IsBelowLink(folder, root))
                {
                    unread.Add(new RiskyKey("gitdir", "reached through a link", where));
                    continue;
                }
                var real = dotGit;
                if (!Directory.Exists(dotGit))
                {
                    if (FirstLine(dotGit) is not { } line || !line.StartsWith("gitdir:", StringComparison.Ordinal)) continue;   // no repository to git either
                    if (Resolve(line[7..].Trim(), folder) is not { } named) continue;
                    real = named;
                }
                bool Ours(string gitDir) => IsInside(gitDir, top) || IsInside(gitDir, loc.CommonDir);
                if (!Ours(real))
                {
                    unread.Add(new RiskyKey("gitdir", real, where));
                    continue;
                }
                // Inside by its spelling only: a link among its folders (.git/linked/x, say) leads anywhere. Looked at
                // before anything is read through it.
                bool Linked(string gitDir) => IsBelowLink(gitDir, top) || IsBelowLink(gitDir, loc.CommonDir);
                if (Linked(real))
                {
                    unread.Add(new RiskyKey("gitdir", "reached through a link", where));
                    continue;
                }
                // A git dir that shares another's (a worktree of the submodule) keeps its config there. The file that says
                // so is watched whether or not it's there yet: once it's written or changed, git reads another config.
                var pointer = Path.Combine(real, "commondir");
                watched.Add(pointer);
                watched.Add(real);
                var common = real;
                if (FirstLine(pointer) is { Length: > 0 } shared)
                {
                    if (Resolve(shared, real) is not { } named || !Ours(named))
                    {
                        unread.Add(new RiskyKey("gitdir", Resolve(shared, real) ?? shared, where));
                        continue;
                    }
                    if (Linked(named))
                    {
                        unread.Add(new RiskyKey("gitdir", "its common dir is reached through a link", where));
                        continue;
                    }
                    common = named;
                    watched.Add(common);
                }
                gitDirs.Add($"{where}\0{real}\0{common}");
                if (!seen.Add(real)) continue;
                configs.Add((Path.Combine(common, "config"), where));
                configs.Add((Path.Combine(real, "config.worktree"), where));
                await WalkAsync(top, folder, real, prefix + path + "/", depth + 1);
            }
        }

        foreach (var (root, gitDir) in WorkTrees(dir, loc, watched)) await WalkAsync(root, root, gitDir, "", 1);
        // Stamped after looking, as the settings are: something that changed meanwhile is looked at again next time.
        SubmoduleScans[key] = new Submodules(ScanStamp(loc.CommonDir, watched), watched, configs, unread, gitDirs);
    }

    /// <summary>Each work tree of the repository with its own git dir (which holds its index), from the files git keeps about them.</summary>
    private static List<(string Root, string GitDir)> WorkTrees(string dir, Location loc, List<string> watched)
    {
        var list = new List<(string Root, string GitDir)>();
        if (Path.GetFileName(loc.CommonDir) == ".git" && Path.GetDirectoryName(loc.CommonDir) is { } main) list.Add((main, loc.CommonDir));
        foreach (var wt in SafeDirectories(Path.Combine(loc.CommonDir, "worktrees")))
        {
            var pointer = Path.Combine(wt, "gitdir");   // holds the path of that work tree's .git file
            watched.Add(pointer);
            if (FirstLine(pointer) is { Length: > 0 } dotGit && Path.GetDirectoryName(Resolve(dotGit, wt)) is { } root) list.Add((root, wt));
        }
        // Neither of those (core.worktree, or a submodule opened as a project): the work tree this folder is in.
        if (!list.Any(x => IsSame(x.GitDir, loc.GitDir)))
            for (var d = Path.GetFullPath(dir); d != null; d = Path.GetDirectoryName(d))
                if (Path.Exists(Path.Combine(d, ".git"))) { list.Add((d, loc.GitDir)); break; }
        return list;
    }

    /// <summary>
    /// The paths an index lists as submodules (mode 160000), or null if git couldn't list them all (it failed, the
    /// listing passed <see cref="MaxGitlinkBytes"/>, or it took longer than <see cref="GitlinkTimeout"/>). Run in the repository's
    /// own git dir with the index named, so a submodule's index is read as a file under the repository's config, never
    /// the submodule's; and the git dir as the work tree, so core.worktree can't narrow the listing to a folder.
    /// </summary>
    private static async Task<List<string>?> GitlinksAsync(string commonDir, string index, CancellationToken ct)
    {
        if (!File.Exists(index)) return [];
        var stamp = Probe([index]);
        if (Gitlinks.TryGetValue(index, out var hit) && hit.Stamp == stamp) return hit.Paths;
        // Load-bearing: GitService.SafeConfig gives this call -c core.fsmonitor=false. Reading an index asks the file system
        // monitor, so without it a core.fsmonitor in the repository's own config (untrusted here) would be run by this listing.
        var r = await GitService.RunUnguardedAsync(commonDir, ["--git-dir", commonDir, "--work-tree", commonDir, "ls-files", "--stage", "-z"], ct: ct,
            maxOutputBytes: MaxGitlinkBytes, environment: new Dictionary<string, string?> { ["GIT_INDEX_FILE"] = index }, timeout: GitlinkTimeout);
        if (!r.Ok || r.Truncated) return null;   // the caller reports it: a listing that failed, was cut short or ran out of time hides submodules
        var paths = new List<string>();
        foreach (var entry in r.Text.Split('\0'))
            if (entry.StartsWith("160000 ", StringComparison.Ordinal) && entry.IndexOf('\t') is > 0 and var tab) paths.Add(entry[(tab + 1)..]);
        Gitlinks[index] = (stamp, paths);
        return paths;
    }

    /// <summary>The watched files as they are now, and the worktrees git lists (a new one has an index of its own).</summary>
    private static string ScanStamp(string commonDir, List<string> watched) =>
        Probe(watched) + string.Join('\n', SafeDirectories(Path.Combine(commonDir, "worktrees")));

    /// <summary>
    /// Each path with a file's time and size, "d" for a folder or "-" for nothing there. A folder's time isn't used:
    /// a submodule's .git changes with every file git writes in it.
    /// </summary>
    private static string Probe(IEnumerable<string> paths)
    {
        var sb = new StringBuilder();
        foreach (var p in paths)
        {
            sb.Append(p).Append('|');
            try
            {
                var info = new FileInfo(p);
                if (info.Exists) sb.Append(info.LastWriteTimeUtc.Ticks).Append('|').Append(info.Length);
                else sb.Append(Directory.Exists(p) ? 'd' : '-');
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { sb.Append('?'); }
            sb.Append('\n');
        }
        return sb.ToString();
    }

    /// <summary>The first line of a small file git keeps a path in (a .git file, gitdir, commondir); null if it can't be read.</summary>
    private static string? FirstLine(string file)
    {
        try
        {
            if (!File.Exists(file)) return null;
            using var reader = new StreamReader(file);
            var buffer = new char[4096];
            return new string(buffer, 0, reader.ReadBlock(buffer)).Split('\n')[0].Trim();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>A path git wrote, relative to <paramref name="folder"/> unless it's a full one; null if it isn't a path.</summary>
    private static string? Resolve(string path, string folder)
    {
        try { return Path.GetFullPath(Path.IsPathRooted(path) ? path : Path.Combine(folder, path)); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return null; }
    }

    private static bool IsSame(string a, string b) => RepoTrustStore.Key(a) == RepoTrustStore.Key(b);

    /// <summary>A symbolic link or junction (not a cloud folder's placeholder, which is also a reparse point). One that can't be looked at counts.</summary>
    private static bool IsLink(string path)
    {
        try { return (Directory.Exists(path) ? new DirectoryInfo(path) : (FileSystemInfo)new FileInfo(path)).LinkTarget != null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return true; }
    }

    /// <summary>Whether <paramref name="folder"/>, or a folder between it and <paramref name="root"/>, is a link.</summary>
    private static bool IsBelowLink(string folder, string root)
    {
        for (var d = folder; d != null && IsInside(d, root); d = Path.GetDirectoryName(d))
            if (IsLink(d)) return true;
        return false;
    }

    private static IEnumerable<string> SafeDirectories(string folder)
    {
        try
        {
            return Directory.Exists(folder)
                ? Directory.EnumerateDirectories(folder).Where(d => !new DirectoryInfo(d).Attributes.HasFlag(FileAttributes.ReparsePoint)).Order(StringComparer.Ordinal).ToList()
                : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
    }

    /// <summary>Hooks git would run for the person's commands: anything in the hooks folder but git's own samples.</summary>
    private static List<string> HookFiles(string commonDir)
    {
        try
        {
            var hooks = Path.Combine(commonDir, "hooks");
            return Directory.Exists(hooks)
                ? Directory.EnumerateFiles(hooks).Where(f => !f.EndsWith(".sample", StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal).ToList()
                : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
    }

    /// <summary>
    /// Size and time of every file and folder the settings come from (or would, once created). Equal stamps: nothing to
    /// read again.
    /// </summary>
    private static string Stamp(string commonDir)
    {
        var files = ConfigFiles(commonDir).Select(f => f.File).ToList();
        files.AddRange(HookFiles(commonDir));
        files.Add(Path.Combine(commonDir, "hooks"));
        files.Add(Path.Combine(commonDir, "worktrees"));
        files.Add(Path.Combine(commonDir, "modules"));
        if (IncludedFiles.TryGetValue(RepoTrustStore.Key(commonDir), out var included)) files.AddRange(included);
        var sb = new StringBuilder();
        foreach (var f in files.Distinct(StringComparer.Ordinal))
        {
            sb.Append(f).Append('|');
            try
            {
                var info = new FileInfo(f);
                if (info.Exists) sb.Append(info.LastWriteTimeUtc.Ticks).Append('|').Append(info.Length);
                else if (Directory.Exists(f)) sb.Append('d').Append(Directory.GetLastWriteTimeUtc(f).Ticks);
                else sb.Append('-');
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { sb.Append('?'); }
            sb.Append('\n');
        }
        if (SubmoduleScans.TryGetValue(RepoTrustStore.Key(commonDir), out var found))
        {
            foreach (var u in found.Unread) sb.Append(u.Where).Append('|').Append(u.Key).Append('|').Append(u.Value).Append('\n');
            foreach (var g in found.GitDirs) sb.Append(g).Append('\n');
        }
        return sb.ToString();
    }

    /// <summary>The files a repository's config includes, per repository, so their changes are noticed too.</summary>
    private static readonly ConcurrentDictionary<string, List<string>> IncludedFiles = new(StringComparer.Ordinal);

    // ---- Reading the settings

    private static async Task<RepoSettings> ReadAsync(string dir, string commonDir, CancellationToken ct)
    {
        var keys = new List<RiskyKey>();
        var included = new List<string>();
        var read = new HashSet<string>(StringComparer.Ordinal);   // exactly: a/.git/config and A/.git/config can be two files (see FindSubmodulesAsync)
        var queue = new Queue<(string File, string Where)>(ConfigFiles(commonDir).Where(f => File.Exists(f.File)));
        while (queue.Count > 0)
        {
            var (file, where) = queue.Dequeue();
            if (!read.Add(Path.GetFullPath(file))) continue;
            // --file reads that one file (and what it includes), never the person's global or system config. Reading runs nothing.
            var r = await GitService.RunUnguardedAsync(dir, ["config", "--file", file, "--includes", "--list", "-z", "--show-origin"], ct: ct,
                timeout: TimeSpan.FromSeconds(20));
            if (!r.Ok) continue;
            foreach (var (origin, key, value) in ParseList(r.Text))
            {
                if (origin != null && !string.Equals(Path.GetFullPath(origin), Path.GetFullPath(file), StringComparison.Ordinal))
                    included.Add(Path.GetFullPath(origin));
                if (IsInclude(key) && value is { Length: > 0 } target)
                {
                    var path = ResolveInclude(target, origin ?? file);
                    if (path != null && IsInside(path, commonDir))
                    {
                        // Inside the repository: read it whatever its condition, so a key can't wait behind includeIf.
                        if (File.Exists(path)) { queue.Enqueue((path, where)); included.Add(path); }
                        continue;
                    }
                    keys.Add(new RiskyKey(key, value, where));   // settings from outside the repository: reported
                    continue;
                }
                if (IsRisky(key, value)) keys.Add(new RiskyKey(key, value, where));
            }
        }
        foreach (var hook in HookFiles(commonDir))
        {
            string digest;
            try { digest = Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(hook, ct)))[..16]; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { digest = "?"; }
            keys.Add(new RiskyKey(Path.GetFileName(hook), digest, "hook"));
        }
        SubmoduleScans.TryGetValue(RepoTrustStore.Key(commonDir), out var found);
        if (found != null) keys.AddRange(found.Unread);
        keys =keys.DistinctBy(k => (k.Key, k.Value, k.Where)).OrderBy(k => k.Where == "hook" ? 1 : 0).ThenBy(k => k.Key, StringComparer.Ordinal).ToList();
        IncludedFiles[RepoTrustStore.Key(commonDir)] = included.Distinct(StringComparer.Ordinal).ToList();
        return new RepoSettings(commonDir, keys, Hash(keys, found?.GitDirs ?? []), Overrides(keys));
    }

    /// <summary>Parses <c>git config --list -z --show-origin</c>: origin NUL, then key, a newline and the value (none for a bare key) NUL.</summary>
    internal static IEnumerable<(string? Origin, string Key, string? Value)> ParseList(string text)
    {
        var parts = text.Split('\0');
        for (var i = 0; i + 1 < parts.Length; i += 2)
        {
            var origin = parts[i].StartsWith("file:", StringComparison.Ordinal) ? parts[i][5..] : null;
            var entry = parts[i + 1];
            var nl = entry.IndexOf('\n');
            yield return nl < 0 ? (origin, entry, null) : (origin, entry[..nl], entry[(nl + 1)..]);
        }
    }

    private static bool IsInclude(string key)
    {
        var (section, sub, name) = Split(key);
        return name == "path" && (section == "include" && sub == null || section == "includeif" && sub != null);
    }

    /// <summary>An include's file as git finds it: ~ is the home folder, and a relative path is relative to the including file.</summary>
    private static string? ResolveInclude(string target, string includingFile)
    {
        try
        {
            if (target.StartsWith("~/", StringComparison.Ordinal))
                return Path.GetFullPath(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), target[2..]));
            return Path.GetFullPath(Path.IsPathRooted(target) ? target : Path.Combine(Path.GetDirectoryName(Path.GetFullPath(includingFile))!, target));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return null; }
    }

    private static bool IsInside(string path, string folder)
    {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) + Path.DirectorySeparatorChar;
        var comparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return Path.GetFullPath(path).StartsWith(root, comparison);
    }

    /// <summary>Section and name lower-cased, as git lists them; the subsection (a driver or remote name) as written.</summary>
    internal static (string Section, string? Sub, string Name) Split(string key)
    {
        var first = key.IndexOf('.');
        var last = key.LastIndexOf('.');
        if (first < 0) return (key.ToLowerInvariant(), null, "");
        var section = key[..first].ToLowerInvariant();
        var name = key[(last + 1)..].ToLowerInvariant();
        return (section, last > first ? key[(first + 1)..last] : null, name);
    }

    private static readonly HashSet<string> CoreKeys = ["sshcommand", "askpass", "editor", "pager", "hookspath", "gitproxy", "alternaterefscommand"];

    /// <summary>
    /// Whether this setting, in a repository's own config, can make git run a program. Settings that switch the thing off
    /// (an empty helper list, core.fsmonitor = false, a protocol set to never) aren't risky.
    /// </summary>
    internal static bool IsRisky(string key, string? value)
    {
        var (section, sub, name) = Split(key);
        var v = value?.Trim() ?? "";
        static bool IsFalse(string v) => v.Length == 0 || v.Equals("false", StringComparison.OrdinalIgnoreCase) || v.Equals("no", StringComparison.OrdinalIgnoreCase)
            || v.Equals("off", StringComparison.OrdinalIgnoreCase) || v == "0";
        return section switch
        {
            "filter" => sub != null && name is "clean" or "smudge" or "process" && v.Length > 0,
            "diff" => sub != null ? name is "textconv" or "command" && v.Length > 0 : name == "external" && v.Length > 0,
            "merge" => sub != null && name == "driver" && v.Length > 0,
            "core" => sub == null && (CoreKeys.Contains(name) && v.Length > 0 || name == "fsmonitor" && !IsFalse(v)),
            "credential" => name == "helper" && v.Length > 0,
            "gpg" => name == "program" && v.Length > 0 || sub != null && sub.Equals("ssh", StringComparison.OrdinalIgnoreCase) && name == "defaultkeycommand" && v.Length > 0,
            "remote" => sub != null && name is "uploadpack" or "receivepack" or "vcs" && v.Length > 0,
            "url" => sub != null && name is "insteadof" or "pushinsteadof" && RunsLocally(sub),
            "protocol" => name == "allow" && !v.Equals("never", StringComparison.OrdinalIgnoreCase),
            "sequence" => sub == null && name == "editor" && v.Length > 0,
            "uploadpack" => sub == null && name == "packobjectshook" && v.Length > 0,
            "submodule" => sub != null && name == "update" && v.StartsWith('!'),
            "hook" => sub != null && name == "command" && v.Length > 0,
            // Read by git-lfs, which the person's own filter.lfs starts: a filter to pass files through, a program
            // to transfer with (and what it's told), and which such program does every transfer.
            "lfs" => v.Length > 0 && (name == "standalonetransferagent" || sub != null
                && (sub.StartsWith("extension.", StringComparison.OrdinalIgnoreCase) && name is "clean" or "smudge"
                    || sub.StartsWith("customtransfer.", StringComparison.OrdinalIgnoreCase) && name is "path" or "args")),
            _ => false,
        };
    }

    /// <summary>A URL that runs a command (ext::, fd::) or reaches another repository on this computer, whose own config then applies.</summary>
    private static bool RunsLocally(string url) =>
        url.StartsWith("ext::", StringComparison.OrdinalIgnoreCase) || url.StartsWith("fd::", StringComparison.OrdinalIgnoreCase)
        || url.StartsWith("file:", StringComparison.OrdinalIgnoreCase) || url.StartsWith('/') || url.StartsWith('\\') || url.StartsWith('.')
        || url.StartsWith('~') || url.Length >= 2 && char.IsAsciiLetter(url[0]) && url[1] == ':' && (url.Length == 2 || url[2] is '/' or '\\');

    /// <param name="gitDirs">Where each checked-out submodule's settings were read from (see <see cref="Submodules"/>). With none, the hash is as it was before these counted.</param>
    private static string Hash(IReadOnlyList<RiskyKey> keys, IReadOnlyList<string> gitDirs)
    {
        var sb = new StringBuilder();
        foreach (var k in keys) sb.Append(k.Where).Append('\0').Append(k.Key).Append('\0').Append(k.Value ?? "\u0001").Append('\n');
        foreach (var g in gitDirs.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)) sb.Append("gitdir\0").Append(g).Append('\n');
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())));
    }

    /// <summary>
    /// What turns the risky settings off for the app's own git calls. Each filter driver the repository defines is
    /// emptied (git then reads and writes the file as it is) and made not required, which an automatic status would
    /// otherwise run; <see cref="OverridesForAsync"/> adds the person's own drivers, which could start a program
    /// (git-lfs) that takes its orders from the repository. The rest are never reached by an automatic call (no network, no hooks, no editor, no merge; diffs
    /// pass --no-ext-diff and --no-textconv; fsmonitor and the pager are off for every call), and the person's own
    /// commands that would reach them are refused until the repository is trusted.
    /// </summary>
    internal static IReadOnlyList<(string Key, string Value)> Overrides(IReadOnlyList<RiskyKey> keys) =>
        TurnedOff(keys.Select(k => Split(k.Key)).Where(k => k.Section == "filter" && k.Sub != null).Select(k => k.Sub!).Distinct(StringComparer.Ordinal));

    /// <summary>The config that empties each of these filter drivers and makes it not required.</summary>
    internal static IReadOnlyList<(string Key, string Value)> TurnedOff(IEnumerable<string> drivers)
    {
        var list = new List<(string, string)>();
        foreach (var driver in drivers)
        {
            list.Add(($"filter.{driver}.clean", ""));
            list.Add(($"filter.{driver}.smudge", ""));
            list.Add(($"filter.{driver}.process", ""));
            list.Add(($"filter.{driver}.required", "false"));
        }
        return list;
    }
}
