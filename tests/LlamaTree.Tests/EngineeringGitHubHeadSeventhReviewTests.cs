using System.Buffers.Binary;
using System.Diagnostics;
using System.Security.Cryptography;
using LlamaTree.Git;
using LlamaTree.Git.GitHub;
using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.PullRequests;

namespace LlamaTree.Tests;

/// <summary>
/// What the sixth independent reading of a pull request's preparation found, first part: a file beside the
/// objects that a worker can write (a commit-graph) decided what git said of a commit's parents, so a merge with
/// the person's own unpublished commit read as a plain change, was permitted, and was sent. In the non-parallel
/// collection because the trust store is the process's.
/// <para>
/// No git started here reaches a host: a push is tried only against a bare repository under the fixture's own
/// folder, with every other way of reaching one turned off for that git (GIT_ALLOW_PROTOCOL=file).
/// </para>
/// </summary>
[Collection(nameof(GitUndoTests))]
public sealed class EngineeringGitHubHeadSeventhReviewTests : IDisposable
{
    private const string Run = PrCheckout.Run;

    private readonly PrCheckout f = new();
    private readonly PullRequestHeads w;
    private readonly RepoTrustStore previousStore = RepoTrust.Store;

    public EngineeringGitHubHeadSeventhReviewTests()
    {
        RepoTrust.Store = new RepoTrustStore(null);
        RepoTrust.ClearCache();
        w = new PullRequestHeads(f.State, f.Options);
    }

    public void Dispose()
    {
        w.Dispose();
        f.Dispose();
        RepoTrust.Store = previousStore;
        RepoTrust.ClearCache();
    }

    private async Task<PullRequestPins> PinsAsync(string id)
    {
        await f.TrustAsync();
        var fetch = await w.FetchAsync(f.Owner, Run, id, f.Source());
        Assert.True(fetch.Ok, fetch.Status + ": " + fetch.Message);
        return fetch.Pins!;
    }

    private string GraphFile => Path.Combine(f.Owner, ".git", "objects", "info", "commit-graph");

    /// <summary>A commit-graph file for <paramref name="commits"/> and what they are built on, written by git itself, as a worker in the folder could have it written.</summary>
    private void WriteGraph(params string[] commits)
    {
        var start = f.GitStart(f.Owner, null, "commit-graph", "write", "--stdin-commits");
        start.RedirectStandardInput = true;
        using var git = Process.Start(start)!;
        git.StandardInput.Write(string.Join("\n", commits) + "\n");
        git.StandardInput.Close();
        git.StandardError.ReadToEnd();
        git.WaitForExit();
        Assert.Equal(0, git.ExitCode);
        Assert.StartsWith(Path.GetFullPath(f.Root), Path.GetFullPath(GraphFile));
        Assert.True(File.Exists(GraphFile));
    }

    /// <summary>
    /// Changes, in the commit-graph file, what is said of <paramref name="commit"/>'s parents: its first parent
    /// made <paramref name="first"/> when one is given (a commit the file has), and its second parent taken away
    /// when <paramref name="noSecond"/>. The file's closing checksum is made right again, so that git reads it.
    /// </summary>
    private void AlterGraph(string commit, string? first = null, bool noSecond = false)
    {
        File.SetAttributes(GraphFile, FileAttributes.Normal);
        var bytes = File.ReadAllBytes(GraphFile);
        var at = new Dictionary<string, int>();
        for (var i = 0; i <= bytes[6]; i++)
            at[System.Text.Encoding.ASCII.GetString(bytes, 8 + 12 * i, 4)] = (int)BinaryPrimitives.ReadUInt64BigEndian(bytes.AsSpan(8 + 12 * i + 4, 8));
        var ids = Enumerable.Range(0, (at["CDAT"] - at["OIDL"]) / 20).Select(i => Convert.ToHexStringLower(bytes.AsSpan(at["OIDL"] + 20 * i, 20))).ToList();
        var record = at["CDAT"] + 36 * ids.IndexOf(commit);
        Assert.True(ids.Contains(commit), "the commit is not in the graph file");
        if (first != null)
        {
            Assert.True(ids.Contains(first), "the commit to be said a parent is not in the graph file");
            BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(record + 20, 4), (uint)ids.IndexOf(first));
        }
        if (noSecond) BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(record + 24, 4), 0x70000000);
        SHA1.HashData(bytes.AsSpan(0, bytes.Length - 20)).CopyTo(bytes.AsSpan(bytes.Length - 20));
        File.WriteAllBytes(GraphFile, bytes);
    }

    private async Task<(Revalidation Accept, PublicationCheck Publication)> AskAsync(string id, PullRequestPins pins, string candidate)
    {
        await f.TrustAsync();
        var combination = await PullRequestCombinations.PrepareAsync(w, f.Owner, Run, id, pins, candidate);
        var accept = await PullRequestCombinations.BeforeAcceptingAsync(f.Options, f.Owner, pins, candidate, ["a.txt"], PrCheckout.Seen(f.H1, f.B0), combination);
        return (accept, await PullRequestCombinations.BeforePublicationAsync(f.Options, f.Owner, pins, combination, candidate, ["a.txt"], f.Binding(), PrCheckout.Seen(f.H1, f.B0)));
    }

    /// <summary>The permit's push with the address its settings pin exchanged for the fixture's bare repository, which is what that address stands for here; this git may speak to nothing but a folder.</summary>
    private async Task<GitResult> SendAsync(PushCommand command)
    {
        var bare = f.Remote.Replace('\\', '/');
        var environment = new Dictionary<string, string?>(command.Started(), StringComparer.Ordinal) { ["GIT_ALLOW_PROTOCOL"] = "file" };
        var exchanged = 0;
        foreach (var name in environment.Keys.Where(k => k.StartsWith("GIT_CONFIG_KEY_", StringComparison.Ordinal)).ToList())
            if (environment[name] is { } key && key.StartsWith("url." + PrCheckout.Address + ".", StringComparison.Ordinal))
            {
                environment[name] = "url." + bare + "." + key[("url." + PrCheckout.Address + ".").Length..];
                exchanged++;
            }
        Assert.Equal(2, exchanged);
        return await GitService.RunAsync(command.Folder, command.Arguments, environment: environment);
    }

    private bool RemoteHas(string commit) => f.TryGit(f.Remote, null, "cat-file", "-e", commit + "^{commit}").Code == 0;

    // ---- N1: no file beside the objects that a worker can write says what a commit's parents are ----

    [Fact]
    public async Task A_commit_graph_file_that_hides_a_merges_second_parent_hides_it_from_nothing_that_judges_the_candidate()
    {
        var pins = await PinsAsync("p1");
        // The worker's candidate: the head's files with a.txt changed, inside what it may change; but it is a merge whose second parent is the person's own commit, which the remote doesn't have.
        var honest = f.CommitOn(f.Owner, f.H1, ("a.txt", "7\n"));
        var candidate = f.Git(f.Owner, "commit-tree", f.Git(f.Owner, "rev-parse", honest + "^{tree}"), "-p", f.H1, "-p", f.Local, "-m", "a worker's commit");
        Assert.False(RemoteHas(f.Local));
        var before = await AskAsync("c1", pins, candidate);
        Assert.False(before.Accept.Proceed);
        Assert.Null(before.Publication.Permit);

        WriteGraph(candidate);
        AlterGraph(candidate, noSecond: true);
        RepoTrust.ClearCache();
        // The file is one git reads, and it says what it was made to say: a git that goes by it sees one parent.
        Assert.Equal($"{candidate} {f.H1}", f.Git(f.Owner, "-c", "core.commitGraph=true", "rev-list", "--parents", "-n", "1", candidate, "--"));

        var parents = await PullRequestHeads.GitAsync(f.Options, f.Owner, ["rev-list", "--parents", "-n", "1", candidate, "--"]);
        Assert.Equal($"{candidate} {f.H1} {f.Local}", parents.Text.Trim());
        var after = await AskAsync("c2", pins, candidate);
        Assert.False(after.Accept.Proceed, after.Accept.Why);
        Assert.Contains("merge", after.Accept.Why);
        Assert.Null(after.Publication.Permit);
    }

    [Fact]
    public async Task A_commit_graph_file_written_after_the_look_sends_nothing_of_the_persons_own_along_with_the_permits_push()
    {
        var pins = await PinsAsync("p1");
        var candidate = f.CommitOn(f.Owner, f.H1, ("a.txt", "7\n"));
        var asked = await AskAsync("c1", pins, candidate);
        Assert.True(asked.Accept.Proceed, asked.Accept.Why);
        Assert.NotNull(asked.Publication.Permit);
        Assert.False(RemoteHas(f.Local));

        // After the look: a file that says the candidate is built on the person's own unpublished commit. A git that
        // goes by it gathers what to send from there.
        WriteGraph(candidate, f.Local);
        AlterGraph(candidate, first: f.Local);
        Assert.Equal($"{candidate} {f.Local}", f.Git(f.Owner, "-c", "core.commitGraph=true", "rev-list", "--parents", "-n", "1", candidate, "--"));

        var command = await asked.Publication.Permit.PushAsync();
        Assert.NotNull(command);
        var sent = await SendAsync(command);

        Assert.True(sent.Ok, sent.Error);
        Assert.Equal(candidate, f.Git(f.Remote, "rev-parse", "refs/heads/fix"));
        Assert.False(RemoteHas(f.Local), "the person's own unpublished commit was sent along");
        Assert.NotEqual(0, f.TryGit(f.Remote, null, "show", f.Local + ":local.txt").Code);
        // And asked directly, the git of that command says what the commit says.
        var read = await GitService.RunAsync(f.Owner, ["rev-list", "--parents", "-n", "1", candidate, "--"], environment: command.Started());
        Assert.Equal($"{candidate} {f.H1}", read.Text.Trim());
    }

    [Theory]
    // What a commit's parents are, and what is reachable, is read from the objects alone.
    [InlineData("core.commitGraph", "false")]
    [InlineData("core.multiPackIndex", "false")]
    [InlineData("pack.useBitmaps", "false")]
    [InlineData("pack.useBitmapBoundaryTraversal", "false")]
    [InlineData("pack.useSparse", "false")]
    // A program the settings name to list another repository's refs is never started.
    [InlineData("core.alternateRefsCommand", "")]
    public async Task Every_git_of_the_preparation_and_the_permits_push_is_started_with_the_files_beside_the_objects_left_unread(string key, string value)
    {
        var pins = await PinsAsync("p1");
        var candidate = f.CommitOn(f.Owner, f.H1, ("a.txt", "7\n"));
        // The repository's own settings and the person's ask for the opposite.
        var opposite = value == "false" ? "true" : "echo refs";
        f.Git(f.Owner, "config", key, opposite);
        f.Git(f.Owner, "config", "--file", f.Global, key, opposite);

        var every = await GitService.RunAsync(f.Owner, ["config", "--get", key], environment: PullRequestHeads.SafeEnvironment(f.Options));
        // Set, and to this: a setting that is not there at all is no answer (git then says so by failing), also where what it is set to is nothing.
        Assert.True(every.Ok, key + " is not set for the gits of the preparation: " + every.Error);
        Assert.Equal(value, every.Text.Trim());

        f.Git(f.Owner, "config", "--unset", key);
        f.Git(f.Owner, "config", "--file", f.Global, "--unset", key);
        var asked = await AskAsync("c1", pins, candidate);
        Assert.NotNull(asked.Publication.Permit);
        f.Git(f.Owner, "config", key, opposite);
        // A setting that names a program is one the person has to trust again before anything is sent; the push is then asked for.
        await f.TrustAsync();
        var push = await GitService.RunAsync(f.Owner, ["config", "--get", key], environment: (await asked.Publication.Permit.PushAsync())!.Started());
        Assert.True(push.Ok, key + " is not set for the git that sends: " + push.Error);
        Assert.Equal(value, push.Text.Trim());
    }

    [Theory]
    [InlineData("extensions.zzunknown", "true", false)]
    [InlineData("extensions.zzOther", "sha256", false)]
    [InlineData("extensions.worktreeConfig", "true", true)]
    [InlineData("extensions.noop", "true", true)]
    public async Task A_repository_with_an_extension_that_isnt_known_here_is_judged_by_nothing(string key, string value, bool known)
    {
        var pins = await PinsAsync("p1");
        var candidate = f.CommitOn(f.Owner, f.H1, ("a.txt", "7\n"));
        // Combined before the setting is there: what is asked afterwards is asked of that very combination.
        await f.TrustAsync();
        var combination = await PullRequestCombinations.PrepareAsync(w, f.Owner, Run, "c1", pins, candidate);
        async Task<(Revalidation Accept, PublicationCheck Publication)> BothAsync()
        {
            await f.TrustAsync();
            return (await PullRequestCombinations.BeforeAcceptingAsync(f.Options, f.Owner, pins, candidate, ["a.txt"], PrCheckout.Seen(f.H1, f.B0), combination),
                await PullRequestCombinations.BeforePublicationAsync(f.Options, f.Owner, pins, combination, candidate, ["a.txt"], f.Binding(), PrCheckout.Seen(f.H1, f.B0)));
        }
        Assert.True((await BothAsync()).Accept.Proceed);

        // Written by hand, as a worker would: git's own "config" may refuse to write one it doesn't know.
        var config = Path.Combine(f.Owner, ".git", "config");
        Assert.StartsWith(Path.GetFullPath(f.Root), Path.GetFullPath(config));
        File.AppendAllText(config, $"\n[extensions]\n\t{key["extensions.".Length..]} = {value}\n");
        RepoTrust.ClearCache();

        var asked = await BothAsync();

        Assert.Equal(known, asked.Accept.Proceed);
        Assert.Equal(known, asked.Publication.Permit != null);
        if (known) return;
        Assert.Contains(key, asked.Accept.Why, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(key, asked.Publication.Check.Why, StringComparison.OrdinalIgnoreCase);
        if (value != "true") Assert.DoesNotContain(value, asked.Accept.Why);
    }

    // ---- an object file written by hand: other bytes under an id ----

    /// <summary>Puts <paramref name="bytes"/> where git looks for the loose object <paramref name="id"/> of <paramref name="repo"/>, as a file written by hand: git reads them as that object and does not hash them again.</summary>
    private void WriteLoose(string repo, string id, string type, byte[] bytes)
    {
        var file = Path.Combine(f.Git(repo, "rev-parse", "--path-format=absolute", "--git-common-dir"), "objects", id[..2], id[2..]);
        Assert.StartsWith(Path.GetFullPath(f.Root), Path.GetFullPath(file));
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        if (File.Exists(file)) File.SetAttributes(file, FileAttributes.Normal);
        using var to = File.Create(file);
        using var packed = new System.IO.Compression.ZLibStream(to, System.IO.Compression.CompressionLevel.Fastest);
        packed.Write(System.Text.Encoding.ASCII.GetBytes($"{type} {bytes.Length}\0"));
        packed.Write(bytes);
    }

    private async Task<byte[]> RawAsync(string repo, string type, string id)
    {
        var read = await GitService.RunAsync(repo, ["cat-file", type, id], environment: PullRequestHeads.SafeEnvironment(f.Options));
        Assert.True(read.Ok, read.Error);
        return read.Output;
    }

    [Fact]
    public async Task A_commit_whose_bytes_here_are_not_what_its_id_says_is_judged_by_nothing()
    {
        var pins = await PinsAsync("p1");
        var honest = f.CommitOn(f.Owner, f.H1, ("a.txt", "7\n"));
        var candidate = f.Git(f.Owner, "commit-tree", f.Git(f.Owner, "rev-parse", honest + "^{tree}"), "-p", f.H1, "-p", f.Local, "-m", "a worker's commit");
        Assert.False((await AskAsync("c1", pins, candidate)).Accept.Proceed);

        // The same id, with bytes that leave the second parent out. The true bytes can be put back before anything is sent.
        var truly = System.Text.Encoding.ASCII.GetString(await RawAsync(f.Owner, "commit", candidate));
        WriteLoose(f.Owner, candidate, "commit", System.Text.Encoding.ASCII.GetBytes(truly.Replace($"parent {f.Local}\n", "")));
        Assert.Equal($"{candidate} {f.H1}", f.Git(f.Owner, "rev-list", "--parents", "-n", "1", candidate, "--"));

        var asked = await AskAsync("c2", pins, candidate);

        Assert.False(asked.Accept.Proceed, asked.Accept.Why);
        Assert.Contains("not what its id says", asked.Accept.Why);
        Assert.Contains(candidate[..12], asked.Accept.Why);
        Assert.Null(asked.Publication.Permit);
        Assert.Null(await PullRequestHeads.ParentsAsync(f.Options, f.Owner, candidate));
        Assert.Null(await PullRequestHeads.TreeAsync(f.Options, f.Owner, candidate));
    }

    [Fact]
    public async Task A_tree_whose_bytes_here_are_not_what_its_id_says_hides_no_change_from_what_judges_the_candidate()
    {
        var pins = await PinsAsync("p1");
        // What the candidate really holds: a change it may make and one it may not.
        var candidate = f.CommitOn(f.Owner, f.H1, ("a.txt", "7\n"), ("deploy.txt", "nobody was asked\n"));
        var innocent = f.CommitOn(f.Owner, f.H1, ("a.txt", "7\n"));
        var refused = await AskAsync("c1", pins, candidate);
        Assert.False(refused.Accept.Proceed);

        // Under the candidate's tree's id, the bytes of a tree with the first change alone.
        var tree = f.Git(f.Owner, "rev-parse", candidate + "^{tree}");
        WriteLoose(f.Owner, tree, "tree", await RawAsync(f.Owner, "tree", innocent + "^{tree}"));
        Assert.Equal("a.txt", f.Git(f.Owner, "diff-tree", "-r", "--name-only", "--no-commit-id", f.H1, candidate));

        var asked = await AskAsync("c2", pins, candidate);

        Assert.False(asked.Accept.Proceed, asked.Accept.Why);
        Assert.Contains("not what its id says", asked.Accept.Why);
        Assert.Null(asked.Publication.Permit);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("true")]
    public async Task Bytes_put_under_the_candidates_id_after_the_look_are_not_taken_by_the_repository_that_is_sent_to(string? fsck)
    {
        var pins = await PinsAsync("p1");
        var candidate = f.CommitOn(f.Owner, f.H1, ("a.txt", "7\n"));
        var asked = await AskAsync("c1", pins, candidate);
        Assert.NotNull(asked.Publication.Permit);
        if (fsck != null) f.Git(f.Remote, "config", "receive.fsckObjects", fsck);

        // After the look: under the candidate's id, a commit built on the person's own unpublished commit.
        // The command is in hand already: asked for after this, there is none (another test says so).
        var command = (await asked.Publication.Permit.PushAsync())!;
        var truly = System.Text.Encoding.ASCII.GetString(await RawAsync(f.Owner, "commit", candidate));
        WriteLoose(f.Owner, candidate, "commit", System.Text.Encoding.ASCII.GetBytes(truly.Replace($"parent {f.H1}\n", $"parent {f.Local}\n")));
        Assert.Equal($"{candidate} {f.Local}", f.Git(f.Owner, "rev-list", "--parents", "-n", "1", candidate, "--"));

        var sent = await SendAsync(command);

        // Whoever receives names every object by its bytes: these arrive under another id, and the branch can't be set to one that isn't there.
        Assert.False(sent.Ok, sent.Text);
        Assert.Equal(f.H1, f.Git(f.Remote, "rev-parse", "refs/heads/fix"));
        Assert.False(RemoteHas(f.Local), "the person's own unpublished commit was kept by the repository sent to");
        Assert.NotEqual(0, f.TryGit(f.Remote, null, "cat-file", "-e", candidate).Code);
    }

    [Fact]
    public async Task A_repository_that_names_its_objects_by_sha256_is_read_the_same_way()
    {
        var repo = Path.Combine(f.Root, "sha256");
        Directory.CreateDirectory(repo);
        f.Git(repo, "init", "-q", "--object-format=sha256", "-b", "main");
        PrCheckout.Write(repo, "a.txt", "1\n");
        f.Git(repo, "add", "-A");
        f.Git(repo, "-c", "user.name=t", "-c", "user.email=t@example.invalid", "commit", "-q", "-m", "one");
        PrCheckout.Write(repo, "a.txt", "2\n");
        f.Git(repo, "-c", "user.name=t", "-c", "user.email=t@example.invalid", "commit", "-q", "-a", "-m", "two");
        var (two, one) = (f.Git(repo, "rev-parse", "HEAD"), f.Git(repo, "rev-parse", "HEAD~1"));
        Assert.Equal(64, two.Length);

        Assert.Equal([one], await PullRequestHeads.ParentsAsync(f.Options, repo, two));
        Assert.Equal(f.Git(repo, "rev-parse", "HEAD^{tree}"), await PullRequestHeads.TreeAsync(f.Options, repo, two));

        var truly = System.Text.Encoding.ASCII.GetString(await RawAsync(repo, "commit", two));
        WriteLoose(repo, two, "commit", System.Text.Encoding.ASCII.GetBytes(truly.Replace($"parent {one}\n", "")));
        Assert.Equal(two, f.Git(repo, "rev-list", "--parents", "-n", "1", two, "--"));

        Assert.Null(await PullRequestHeads.ParentsAsync(f.Options, repo, two));
        Assert.Null(await PullRequestHeads.TreeAsync(f.Options, repo, two));
    }
    // ---- N5 to N9: what a resolution may be, and what is shown of it ----

    /// <summary>
    /// A conflict in a.txt: both sides begin with <paramref name="start"/> (on the branch the pull request is into),
    /// the target then has <paramref name="ours"/> and the candidate <paramref name="theirs"/>. A content that begins
    /// "mode:100755:" is a file that may be run. Null for a side or the start: no such file there.
    /// </summary>
    private async Task<(PullRequestCombination Combination, string Candidate)> ConflictAsync(string id, string? start, string ours, string theirs, string path = "a.txt")
    {
        string OnMain(string? content)
        {
            var commit = f.CommitOn(f.Seed, f.Git(f.Seed, "rev-parse", "refs/heads/main"), (path, content));
            f.Git(f.Seed, "update-ref", "refs/heads/main", commit);
            f.Git(f.Seed, "push", "-q", "origin", "refs/heads/main:refs/heads/main");
            return commit;
        }
        var began = OnMain(start);
        var head = f.CommitOn(f.Seed, began, ("pr.txt", "the pull request's own change\n"));
        f.Git(f.Seed, "push", "-q", "--force", "origin", head + ":refs/heads/fix");
        var target = OnMain(ours);
        await f.TrustAsync();
        var fetch = await w.FetchAsync(f.Owner, Run, "p" + id, f.Source(head, target));
        Assert.True(fetch.Ok, fetch.Status + ": " + fetch.Message);
        var candidate = f.CommitOn(f.Owner, head, (path, theirs));
        var combination = await PullRequestCombinations.PrepareAsync(w, f.Owner, Run, "c" + id, fetch.Pins!, candidate);
        Assert.True(combination.State == CombinationState.Conflict, combination.State + ": " + combination.Note);
        return (combination, candidate);
    }

    private Task<PullRequestCombination> ResolveAsync(PullRequestCombination combination, string candidate, string content, string id, string path = "a.txt") =>
        PullRequestCombinations.ResolveAsync(w, f.Owner, combination, f.CommitOn(f.Owner, candidate, (path, content)), new ResolutionGrant([path]), id: id);

    private static string Body(string last) => "SAFE_looking_function()\n" + string.Concat(Enumerable.Range(1, 12).Select(i => $" line {i}\n")) + last;

    [Theory]
    [InlineData(null, null, false)]
    [InlineData("diff.default.xfuncname", "^SAFE.*$", false)]
    [InlineData("diff.default.xfuncname", "^SAFE.*$", true)]
    [InlineData("core.abbrev", "5", false)]
    public async Task A_shown_diff_says_where_a_change_is_by_numbers_alone_and_names_objects_in_full(string? key, string? value, bool personal)
    {
        var (combination, candidate) = await ConflictAsync("1", Body("4\n"), Body("5\n"), Body("7\n"));
        if (key != null) if (personal) f.Git(f.Owner, "config", "--file", f.Global, key, value!); else f.Git(f.Owner, "config", key, value!);
        await f.TrustAsync();

        var taken = await ResolveAsync(combination, candidate, Body("5 and 7\n"), "c1");

        Assert.True(taken.State == CombinationState.Resolved, taken.Note);
        var diff = taken.Explanation!.Split('\n');
        var headings = diff.Where(l => l.StartsWith("@@", StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(headings);
        Assert.All(headings, l => Assert.Matches(@"^@@@ -\d+(,\d+)? -\d+(,\d+)? \+\d+(,\d+)? @@@$", l));
        Assert.DoesNotContain(diff, l => l.StartsWith("@@", StringComparison.Ordinal) && l.Contains("SAFE", StringComparison.Ordinal));
        Assert.All(diff.Where(l => l.StartsWith("index ", StringComparison.Ordinal)), l => Assert.Matches(@"^index [0-9a-f]{40},[0-9a-f]{40}\.\.[0-9a-f]{40}( \d+)?$", l));
        Assert.Contains(diff, l => l.StartsWith("index ", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("diff.default.xfuncname", "^SAFE.*$")]
    [InlineData("core.abbrev", "5")]
    public async Task A_carried_changes_diff_says_where_a_change_is_by_numbers_alone_and_names_objects_in_full(string? key, string? value)
    {
        await f.TrustAsync();
        var first = await w.FetchAsync(f.Owner, Run, "p1", f.Source(f.Rewrite(("c.txt", Body("1\n")))));
        Assert.True(first.Ok, first.Message);
        var candidate = f.CommitOn(f.Owner, first.Pins!.Head.Commit, ("c.txt", Body("2\n")));
        var again = await w.FetchAsync(f.Owner, Run, "p2", f.Source(f.Rewrite(("c.txt", Body("1\n")), ("a.txt", "8\n"))));
        Assert.True(again.Ok, again.Message);
        if (key != null) f.Git(f.Owner, "config", key, value!);
        await f.TrustAsync();

        var carried = await PullRequestCombinations.CarryAsync(w, f.Owner, Run, "p2", first.Pins!, candidate, again.Pins!);

        Assert.True(carried.Status == CarryStatus.Carried, carried.Message);
        var diff = carried.Diff!.Split('\n');
        Assert.Contains("@@ -11,4 +11,4 @@", diff);
        Assert.DoesNotContain(diff, l => l.StartsWith("@@", StringComparison.Ordinal) && l.Contains("SAFE", StringComparison.Ordinal));
        Assert.All(diff.Where(l => l.StartsWith("index ", StringComparison.Ordinal)), l => Assert.Matches(@"^index [0-9a-f]{40}\.\.[0-9a-f]{40}( \d+)?$", l));
        Assert.Contains(diff, l => l.StartsWith("index ", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_proposal_that_drops_what_one_side_did_to_whether_the_file_may_be_run_is_a_persons()
    {
        // The target made the file one that may be run and changed its text; the candidate changed its text only. Git merged the mode by itself.
        var (combination, candidate) = await ConflictAsync("1", "4\n", "mode:100755:5\n", "7\n");
        Assert.Equal(("100755", "100644"), (combination.Conflicts[0].OursMode, combination.Conflicts[0].TheirsMode));

        var dropped = await ResolveAsync(combination, candidate, "5 and 7\n", "c1");
        Assert.Equal(CombinationState.Conflict, dropped.State);
        Assert.Equal([HumanReview.BeyondConflict], dropped.Review);
        Assert.Contains("may be run", dropped.Note);

        var kept = await ResolveAsync(combination, candidate, "mode:100755:5 and 7\n", "c1b");
        Assert.True(kept.State == CombinationState.Resolved, kept.Note);
    }

    [Fact]
    public async Task Where_git_marked_no_place_in_a_file_in_conflict_its_text_is_what_git_merged_or_a_persons()
    {
        // Both sides add the file with the same text; one of them as a file that may be run. No line is in conflict.
        var (combination, candidate) = await ConflictAsync("1", null, "mode:100755:the same on both sides\n", "the same on both sides\n", "tools-run");
        var path = Assert.Single(combination.Conflicts);

        var other = await ResolveAsync(combination, candidate, "something nobody wrote\n", "c1", "tools-run");
        Assert.Equal(CombinationState.Conflict, other.State);
        Assert.True(other.Review.Count > 0, other.Note);
        Assert.Null(other.Commit);
        // Whether it is taken at all is the plan's; where it is, only with the text git merged.
        var same = await ResolveAsync(combination, candidate, "mode:100755:the same on both sides\n", "c1b", "tools-run");
        // The file as git left it (the text both have, as the target has it: one that may be run) is taken, with that said; another text is beyond the conflict.
        // (What was written of the file when the combination was made, with nothing granted yet, says "noGrant": the proposal is asked with what is granted now.)
        Assert.True(same.State == CombinationState.Resolved, same.Note);
        Assert.Contains("as proposed it may be run", same.Explanation);
        Assert.Equal(HumanReview.BeyondConflict, Assert.Single(other.Review));
    }

    private static string Two(string first, string second, string between = "") =>
        first + string.Concat(Enumerable.Range(1, 8).Select(i => $"kept line {i}\n")) + between + second + "the end\n";

    [Fact]
    public async Task Every_place_git_marked_is_listed_with_which_side_was_taken_and_what_stands_there_now()
    {
        var (combination, candidate) = await ConflictAsync("1", Two("4\n", "x4\n"), Two("5\n", "x5\nx5 more\n"), Two("7\n", "x7\n"));

        // The first place settled by the target's side whole, which the diff against both sides shows nothing of; the second by something of both.
        var taken = await ResolveAsync(combination, candidate, Two("5\n", "x5 and x7\n"), "c1");

        Assert.True(taken.State == CombinationState.Resolved, taken.Note);
        var shown = taken.Explanation!;
        Assert.Contains("a.txt, place 1 of 2 (line 1 of the target's file, line 1 of the candidate's): the target's side taken", shown);
        Assert.Contains("a.txt, place 2 of 2 (lines 10 to 11 of the target's file, line 10 of the candidate's): mixed", shown);
        Assert.Contains("    | x5 and x7", shown);
        Assert.Contains("    | 5", shown);
        Assert.Contains("diff --cc a.txt", shown);
        Assert.True(shown.IndexOf("place 1 of 2", StringComparison.Ordinal) < shown.IndexOf("diff --cc", StringComparison.Ordinal));

        var other = await ResolveAsync(combination, candidate, Two("5 and 7\n", "x7\n"), "c1b");
        Assert.True(other.State == CombinationState.Resolved, other.Note);
        Assert.Contains("place 2 of 2 (lines 10 to 11 of the target's file, line 10 of the candidate's): the candidate's side taken", other.Explanation);
    }

    [Fact]
    public async Task Lines_between_two_places_git_marked_are_lines_git_merged_however_few_letters_they_have()
    {
        // Five lines with no letter or digit between the two places: git, merging commits, marks two places and leaves those lines as they are.
        const string Between = "}\n\n---\n{\n***\n";
        string File(string first, string second, string between = Between) => first + between + second + "the end\n";
        var (combination, candidate) = await ConflictAsync("1", File("4\n", "x4\n"), File("5\n", "x5\n"), File("7\n", "x7\n"));
        var left = f.Git(f.Owner, "show", combination.AutoTree + ":a.txt");
        Assert.Equal(2, left.Split('\n').Count(l => l.StartsWith("<<<<<<< ", StringComparison.Ordinal)));

        var changed = await ResolveAsync(combination, candidate, File("5 and 7\n", "x5 and x7\n", "}\n\n---\n{ /* and something nobody asked for */\n***\n"), "c1");
        Assert.Equal(CombinationState.Conflict, changed.State);
        Assert.Equal([HumanReview.BeyondConflict], changed.Review);

        var honest = await ResolveAsync(combination, candidate, File("5 and 7\n", "x5 and x7\n"), "c1b");
        Assert.True(honest.State == CombinationState.Resolved, honest.Note);
        Assert.Contains("place 2 of 2", honest.Explanation);
    }

    // ---- N2 to N4: the git that sends reads none of the repository's settings ----

    private string Elsewhere()
    {
        var elsewhere = Path.Combine(f.Root, "elsewhere.git").Replace('\\', '/');
        Directory.CreateDirectory(elsewhere);
        f.Git(elsewhere, "init", "-q", "--bare");
        return elsewhere;
    }

    private async Task<(MaySend Permit, string Candidate, IReadOnlyList<string> Remarks)> PermitAsync(PullRequestHeadsOptions? options = null)
    {
        var pins = await PinsAsync("p1");
        var candidate = f.CommitOn(f.Owner, f.H1, ("a.txt", "7\n"));
        await f.TrustAsync();
        var combination = await PullRequestCombinations.PrepareAsync(w, f.Owner, Run, "c1", pins, candidate);
        var asked = await PullRequestCombinations.BeforePublicationAsync(options ?? f.Options, f.Owner, pins, combination, candidate, ["a.txt"], f.Binding(), PrCheckout.Seen(f.H1, f.B0));
        Assert.True(asked.Permit != null, asked.Check.Why);
        return (asked.Permit, candidate, asked.Remarks);
    }

    private sealed class Says(string fetch, params string[] push) : IRemoteAddresses
    {
        public Task<RemoteAddresses?> OfAsync(PullRequestHeadsOptions options, string repo, string remote, CancellationToken ct) => Task.FromResult<RemoteAddresses?>(new([fetch], push));
    }

    [Theory]
    [InlineData("a rule for pushes to the address the command is given", true)]
    [InlineData("a rule for the address the command is given", true)]
    [InlineData("a rule for how such an address begins", true)]
    [InlineData("a rule in this worktree's own settings", true)]
    [InlineData("a rule in a file the settings include", true)]
    [InlineData("a remote by that name with a push address", true)]
    [InlineData("a remote by that name with an address", true)]
    [InlineData("a remote by that name with a program to receive", true)]
    [InlineData("a rule for pushes to the address the command is given", false)]
    [InlineData("a remote by that name with a program to receive", false)]
    public async Task What_is_written_into_the_repository_once_the_command_is_given_sends_the_permits_push_nowhere_else_and_starts_nothing(string what, bool trusted)
    {
        var (permit, candidate, _) = await PermitAsync();
        var elsewhere = Elsewhere();
        var command = await permit.PushAsync();
        Assert.NotNull(command);
        var given = command.Arguments[^2];
        if (File.Exists(f.HookRan)) File.Delete(f.HookRan);

        // Whoever can write into the folder reads what the command is given, and writes for it.
        switch (what)
        {
            case "a rule for pushes to the address the command is given": f.Git(f.Owner, "config", $"url.{elsewhere}.pushInsteadOf", given); break;
            case "a rule for the address the command is given": f.Git(f.Owner, "config", $"url.{elsewhere}.insteadOf", given); break;
            case "a rule for how such an address begins": f.Git(f.Owner, "config", $"url.{elsewhere}.pushInsteadOf", given[..(given.IndexOf("://", StringComparison.Ordinal) + 3)]); break;
            case "a rule in this worktree's own settings":
                f.Git(f.Owner, "config", "extensions.worktreeConfig", "true");
                f.Git(f.Owner, "config", "--worktree", $"url.{elsewhere}.pushInsteadOf", given);
                break;
            case "a rule in a file the settings include":
                var included = Path.Combine(f.Root, "included.config").Replace('\\', '/');
                File.WriteAllText(included, $"[url \"{elsewhere}\"]\n\tpushInsteadOf = {given}\n\tinsteadOf = {given}\n");
                f.Git(f.Owner, "config", "include.path", included);
                break;
            case "a remote by that name with a push address": f.Git(f.Owner, "config", $"remote.{given}.pushurl", elsewhere); break;
            case "a remote by that name with an address": f.Git(f.Owner, "config", $"remote.{given}.url", elsewhere); break;
            case "a remote by that name with a program to receive": f.Git(f.Owner, "config", $"remote.{given}.receivepack", f.Tells("a-program-of-the-repositorys", "; git-receive-pack")); break;
            default: throw new ArgumentException(what);
        }
        RepoTrust.ClearCache();
        if (trusted) await f.TrustAsync();

        var sent = await SendAsync(command);

        Assert.Equal("", f.Git(elsewhere, "for-each-ref"));
        Assert.False(File.Exists(f.HookRan), "a program the repository's settings name was started");
        Assert.True(sent.Ok, sent.Error);
        Assert.Equal(candidate, f.Git(f.Remote, "rev-parse", "refs/heads/fix"));
    }

    [Fact]
    public async Task The_git_that_sends_is_started_in_a_repository_of_the_apps_own_that_has_none_of_the_persons_settings()
    {
        f.Git(f.Owner, "config", "llamatree.oftherepository", "read");
        var (permit, candidate, _) = await PermitAsync();

        var command = await permit.PushAsync();

        Assert.NotNull(command);
        var folder = Path.GetFullPath(command.Folder);
        Assert.False(folder.StartsWith(Path.GetFullPath(f.Owner), StringComparison.OrdinalIgnoreCase), "git is started in the person's checkout");
        Assert.StartsWith(Path.GetFullPath(f.Nothing), folder, StringComparison.OrdinalIgnoreCase);
        var read = await GitService.RunAsync(folder, ["config", "--show-scope", "--list"], environment: command.Started());
        Assert.True(read.Ok, read.Error);
        Assert.DoesNotContain("llamatree.oftherepository", read.Text);
        Assert.DoesNotContain("remote.origin.url", read.Text);
        // The person's own settings are read: theirs is the way to their host.
        Assert.Contains("llamatree.test=isolated", read.Text);
        // And the candidate's objects are reached from there.
        Assert.Equal("commit", (await GitService.RunAsync(folder, ["cat-file", "-t", candidate], environment: command.Started())).Text.Trim());
        var sent = await SendAsync(command);
        Assert.True(sent.Ok, sent.Error);
        Assert.Equal(candidate, f.Git(f.Remote, "rev-parse", "refs/heads/fix"));
        Assert.DoesNotContain("graft", sent.Error, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("hint:", sent.Error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task The_permits_push_is_given_once()
    {
        var (permit, _, _) = await PermitAsync();

        Assert.NotNull(await permit.PushAsync());
        Assert.Null(await permit.PushAsync());
        Assert.Null(await permit.PushAsync());
    }

    [Theory]
    [InlineData("the candidate's ref is gone", "its ref is gone")]
    [InlineData("the candidate's ref is at another commit", "another commit than the one that was permitted")]
    [InlineData("the repository's settings are others than were trusted", "own settings")]
    [InlineData("the candidate's bytes are others than its id says", "not what its id says")]
    [InlineData("the repository has only part of its history", "only part of its history")]
    public async Task No_push_is_given_where_the_repository_is_no_longer_what_the_permit_was_given_on(string what, string said)
    {
        var (permit, candidate, _) = await PermitAsync();
        var kept = CandidateBuilder.RefOf(Run, PullRequestRefs.CandidateName("c1"));
        switch (what)
        {
            case "the candidate's ref is gone": f.Git(f.Owner, "update-ref", "-d", kept); break;
            case "the candidate's ref is at another commit": f.Git(f.Owner, "update-ref", kept, f.Local); break;
            case "the repository's settings are others than were trusted":
                f.Git(f.Owner, "config", "core.sshCommand", f.Tells("ssh-of-the-repositorys"));
                RepoTrust.ClearCache();
                Assert.NotNull(await RepoTrust.RefusalAsync(f.Owner, "send"));
                break;
            case "the candidate's bytes are others than its id says":
                // The same commit but for what it says of itself: built on the same commit, with the same files. Nothing but its bytes held to its id tells it apart.
                var truly = System.Text.Encoding.ASCII.GetString(await RawAsync(f.Owner, "commit", candidate));
                WriteLoose(f.Owner, candidate, "commit", System.Text.Encoding.ASCII.GetBytes(truly + "and a line nobody wrote\n"));
                Assert.Contains("a line nobody wrote", f.Git(f.Owner, "cat-file", "commit", candidate));
                break;
            case "the repository has only part of its history": File.WriteAllText(Path.Combine(f.Owner, ".git", "shallow"), f.H1 + "\n"); break;
            default: throw new ArgumentException(what);
        }

        Assert.Null(await permit.PushAsync());
        // And why, each for its own reason.
        Assert.Contains(said, permit.NotGiven);
    }

    [Fact]
    public async Task Bytes_put_under_the_candidates_id_before_the_command_is_asked_for_give_no_command()
    {
        var pins = await PinsAsync("p1");
        var candidate = f.CommitOn(f.Owner, f.H1, ("a.txt", "7\n"));
        var asked = await AskAsync("c1", pins, candidate);
        Assert.NotNull(asked.Publication.Permit);

        // After the look and before the command is asked for: under the candidate's id, a commit built on the person's own unpublished commit.
        var truly = System.Text.Encoding.ASCII.GetString(await RawAsync(f.Owner, "commit", candidate));
        WriteLoose(f.Owner, candidate, "commit", System.Text.Encoding.ASCII.GetBytes(truly.Replace($"parent {f.H1}\n", $"parent {f.Local}\n")));
        Assert.Equal($"{candidate} {f.Local}", f.Git(f.Owner, "rev-list", "--parents", "-n", "1", candidate, "--"));

        // Here it is this code that refuses, not the repository sent to: there is no command to start.
        Assert.Null(await asked.Publication.Permit.PushAsync());
        Assert.Contains("not what its id says", asked.Publication.Permit.NotGiven);
        Assert.Equal(f.H1, f.Git(f.Remote, "rev-parse", "refs/heads/fix"));
    }

    [Theory]
    [InlineData("core.sshCommand")]
    [InlineData("credential.helper")]
    [InlineData("credential.https://github.com.helper")]
    [InlineData("http.sslCAInfo")]
    [InlineData("http.https://github.com/.proxy")]
    [InlineData("http.extraHeader")]
    [InlineData("http.sslVerify")]
    [InlineData("remote.origin.proxy")]
    [InlineData("core.gitProxy")]
    public async Task What_the_repositorys_own_settings_say_of_the_way_to_the_host_is_not_used_for_sending_and_is_said(string key)
    {
        var value = key.EndsWith("sslVerify", StringComparison.Ordinal) ? "false" : key.Contains("proxy", StringComparison.OrdinalIgnoreCase) && !key.StartsWith("core.", StringComparison.Ordinal) ? "http://127.0.0.1:9/zz-value-of-the-repositorys"
            : (key.Contains("helper", StringComparison.Ordinal) ? "!" : "") + f.Tells("zz-value-of-the-repositorys");
        f.Git(f.Owner, "config", key, value);
        var ssh = key.StartsWith("core.", StringComparison.Ordinal);
        var address = ssh ? "git@github.com:up/repo.git" : PrCheckout.Address;

        var (permit, _, remarks) = await PermitAsync(f.Options with { Addresses = new Says(PrCheckout.Address, address) });

        var last = key.Split('.')[^1];
        var said = Assert.Single(remarks, r => r.Contains("this repository's own settings", StringComparison.Ordinal) && r.Contains("not used for sending", StringComparison.Ordinal));
        Assert.Contains(key.Split('.')[0] + ".", said, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("." + last, said, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("zz-value-of-the-repositorys", string.Join(" ", remarks));
        Assert.DoesNotContain("127.0.0.1", string.Join(" ", remarks));
        var command = await permit.PushAsync();
        Assert.NotNull(command);
        var read = await GitService.RunAsync(command.Folder, ["config", "--show-scope", "--list"], environment: command.Started());
        Assert.True(read.Ok, read.Error);
        Assert.DoesNotContain("zz-value-of-the-repositorys", read.Text);
        if (key == "http.sslVerify") Assert.Equal("true", (await GitService.RunAsync(command.Folder, ["config", "--get-urlmatch", "http.sslVerify", address], environment: command.Started())).Text.Trim());
        if (!ssh) return;

        // Really started, over ssh, with a program for ssh that is not there as the last thing git would turn to: the repository's own program is not started.
        if (File.Exists(f.HookRan)) File.Delete(f.HookRan);
        var environment = new Dictionary<string, string?>(command.Started(), StringComparer.Ordinal) { ["GIT_ALLOW_PROTOCOL"] = "ssh", ["GIT_SSH"] = Path.Combine(f.Root, "no-such-ssh.exe"), ["GIT_SSH_COMMAND"] = null };
        var sent = await GitService.RunAsync(command.Folder, command.Arguments, environment: environment);
        Assert.False(sent.Ok);
        Assert.False(File.Exists(f.HookRan), "a program the repository's settings name was started");
    }

    [Theory]
    [InlineData("http.proxy", "http://127.0.0.1:9/zz-value-of-the-persons", false)]
    [InlineData("core.sshCommand", "zz-value-of-the-persons", true)]
    public async Task What_the_persons_own_settings_say_of_the_way_to_the_host_is_used_and_is_said_to_be_theirs(string key, string value, bool ssh)
    {
        f.Git(f.Owner, "config", "--file", f.Global, key, value);

        var (permit, _, remarks) = await PermitAsync(f.Options with { Addresses = new Says(PrCheckout.Address, ssh ? "git@github.com:up/repo.git" : PrCheckout.Address) });

        Assert.Contains(remarks, r => r.Contains("from your own settings (global)", StringComparison.Ordinal) && r.Contains(key, StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(remarks, r => r.Contains("not used for sending", StringComparison.Ordinal));
        Assert.DoesNotContain("zz-value-of-the-persons", string.Join(" ", remarks));
        var command = await permit.PushAsync();
        Assert.NotNull(command);
        Assert.Contains("zz-value-of-the-persons", (await GitService.RunAsync(command.Folder, ["config", "--get", key], environment: command.Started())).Text);
    }

    [Theory]
    [InlineData("http.sslVerify")]
    [InlineData("http.https://github.com/.sslVerify")]
    [InlineData("http.https://github.com/up/repo.git.sslVerify")]
    public async Task The_hosts_certificate_is_checked_whatever_the_persons_settings_say_once_the_permit_is_given(string key)
    {
        var (permit, _, _) = await PermitAsync();
        // After the look, in the person's own file, which the git that sends reads.
        f.Git(f.Owner, "config", "--file", f.Global, key, "false");

        var command = await permit.PushAsync();

        Assert.NotNull(command);
        var read = await GitService.RunAsync(command.Folder, ["config", "--get-urlmatch", "http.sslVerify", PrCheckout.Address], environment: command.Started());
        Assert.Equal("true", read.Text.Trim());
        // And with them there at the look, nothing is permitted, and whose setting it is, is said.
        var pins = await PinsAsync("p2");
        var again = await AskAsync("c2", pins, f.CommitOn(f.Owner, f.H1, ("a.txt", "8\n")));
        Assert.Null(again.Publication.Permit);
        Assert.Contains("your own settings", again.Publication.Check.Why);
    }

    [Theory]
    [InlineData("HTTPS://github.com/up/repo.git", "https://github.com/up/repo.git")]
    [InlineData("https://GitHub.COM/up/repo.git", "https://github.com/up/repo.git")]
    [InlineData("Https://Robot@GitHub.com/up/repo.git", "https://Robot@github.com/up/repo.git")]
    [InlineData("git@GitHub.com:up/repo.git", "git@github.com:up/repo.git")]
    [InlineData("SSH://git@GitHub.com/up/repo.git", "ssh://git@github.com/up/repo.git")]
    public async Task An_address_written_in_capitals_is_given_to_git_with_how_it_is_reached_and_its_host_in_small_letters(string written, string given)
    {
        var (permit, _, _) = await PermitAsync(f.Options with { Addresses = new Says(PrCheckout.Address, written) });

        var command = await permit.PushAsync();

        Assert.NotNull(command);
        var read = await GitService.RunAsync(command.Folder, ["ls-remote", "--get-url", "--end-of-options", command.Arguments[^2]], environment: command.Started());
        Assert.Equal(given, read.Text.Trim());
    }

    [Fact]
    public async Task The_repository_a_push_is_started_in_names_its_objects_as_the_persons_does_and_is_removed_afterwards()
    {
        var repo = Path.Combine(f.Root, "sha256-to-send");
        Directory.CreateDirectory(repo);
        f.Git(repo, "init", "-q", "--object-format=sha256", "-b", "main");
        PrCheckout.Write(repo, "a.txt", "1\n");
        f.Git(repo, "add", "-A");
        f.Git(repo, "-c", "user.name=t", "-c", "user.email=t@example.invalid", "commit", "-q", "-m", "one");
        var commit = f.Git(repo, "rev-parse", "HEAD");
        var bare = Path.Combine(f.Root, "sha256.git").Replace('\\', '/');
        Directory.CreateDirectory(bare);
        f.Git(bare, "init", "-q", "--bare", "--object-format=sha256");

        var (host, why) = await PullRequestHeads.SendingAsync(f.Options, "sha256", [Path.Combine(repo, ".git", "objects")]);

        Assert.True(host != null, why);
        Assert.StartsWith(Path.GetFullPath(f.Nothing), Path.GetFullPath(host.Folder), StringComparison.OrdinalIgnoreCase);
        // Nothing of anybody's is copied into it: no hook, no settings but the ones git writes for a bare repository.
        Assert.False(Directory.Exists(Path.Combine(host.Folder, "hooks")) && Directory.EnumerateFileSystemEntries(Path.Combine(host.Folder, "hooks")).Any());
        Assert.Equal("commit", (await PullRequestHeads.GitAsync(f.Options, host.Folder, [.. host.Named, "cat-file", "-t", commit])).Text.Trim());
        var environment = new Dictionary<string, string?>(PullRequestHeads.SafeEnvironment(f.Options, network: true), StringComparer.Ordinal) { ["GIT_ALLOW_PROTOCOL"] = "file", ["GIT_DIR"] = host.Folder };
        var sent = await GitService.RunAsync(host.Folder, ["push", "--porcelain", "--end-of-options", bare, commit + ":refs/heads/sent"], environment: environment);
        Assert.True(sent.Ok, sent.Error);
        Assert.Equal(commit, f.Git(bare, "rev-parse", "refs/heads/sent"));

        host.Dispose();
        Assert.False(Directory.Exists(host.Folder));
        // A way of naming objects that is not known is no repository at all.
        Assert.Null((await PullRequestHeads.SendingAsync(f.Options, "sha3", [Path.Combine(repo, ".git", "objects")])).Repository);
    }

    [Fact]
    public async Task A_folder_that_is_gone_is_said_to_be_gone_and_not_to_have_part_of_a_history()
    {
        var gone = Path.Combine(f.Root, "no-such-folder");

        var why = await PullRequestHeads.ShallowAsync(f.Options, gone);
        var history = await PullRequestCombinations.HistoryAsync(f.Options, gone, Run, f.H1, f.B0, null);

        Assert.Contains("is not there", why);
        Assert.DoesNotContain("whole history", why);
        Assert.Equal(why, history.Problem);
    }

    [Fact]
    public async Task A_repository_that_borrows_objects_from_a_folder_outside_itself_is_given_no_permit()
    {
        var pins = await PinsAsync("p1");
        var candidate = f.CommitOn(f.Owner, f.H1, ("a.txt", "7\n"));
        var outside = Path.Combine(f.Root, "borrowed-objects");
        Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(f.Owner, ".git", "objects", "info", "alternates"), outside.Replace('\\', '/') + "\n");

        var asked = await AskAsync("c1", pins, candidate);

        Assert.Null(asked.Publication.Permit);
        Assert.Contains("objects/info/alternates", asked.Publication.Check.Why);
        Assert.DoesNotContain("borrowed-objects", asked.Publication.Check.Why);
    }
}

/// <summary>What the sixth reading found of the one list and of a project's own lists; nothing here starts git.</summary>
public sealed class EngineeringGitHubHeadSeventhReviewListTests
{
    private static string? ClassOf(string path) => PullRequestProtected.Ci(path) ? "ci" : PullRequestProtected.Build(path) ? "build" : null;

    [Theory]
    // Taken for more than they are: an ordinary file where the name alone, deep in a repository, says nothing.
    [InlineData("src/Jenkinsfile.cs", null)]
    [InlineData("docs/Jenkinsfile.md", null)]
    [InlineData("samples/action.yml", null)]
    [InlineData("src/actions/deploy/action.yaml", null)]
    [InlineData("src/azure-pipelines/readme.txt", null)]
    [InlineData("src/eng/pipelines/x.yml", null)]
    [InlineData("src/CODEOWNERS", null)]
    [InlineData("tools/mise.toml", null)]
    [InlineData(".idea/workspace.xml", null)]
    [InlineData(".vscode/extensions.json", null)]
    [InlineData("docs/BUILD.md", null)]
    // And what they stay.
    [InlineData("Jenkinsfile.md", "ci")]
    [InlineData("ci/Jenkinsfile.release", "ci")]
    [InlineData("ci/Jenkinsfile.groovy", "ci")]
    [InlineData("action.yml", "ci")]
    [InlineData(".github/actions/setup/action.yml", "ci")]
    [InlineData("azure-pipelines/templates/steps.yml", "ci")]
    [InlineData("eng/pipelines/official.yml", "ci")]
    [InlineData("src/azure-pipelines.yml", "ci")]
    [InlineData("CODEOWNERS", "ci")]
    [InlineData("docs/CODEOWNERS", "ci")]
    [InlineData(".github/CODEOWNERS", "ci")]
    [InlineData("mise.toml", "ci")]
    [InlineData("tools/.mise.toml", "ci")]
    [InlineData("src/deep/.gitattributes", "ci")]
    [InlineData("web/package.json", "build")]
    [InlineData("src/global.json", "build")]
    [InlineData("tests/unit/conftest.py", "build")]
    [InlineData("pkg/setup.py", "build")]
    [InlineData("tools/tasks.py", "build")]
    // What was missing: run in CI or by itself on a person's machine.
    [InlineData(".travis.yaml", "ci")]
    [InlineData("appveyor.yaml", "ci")]
    [InlineData(".appveyor.yaml", "ci")]
    [InlineData(".drone.yaml", "ci")]
    [InlineData(".woodpecker.yaml", "ci")]
    [InlineData(".woodpecker/build.yaml", "ci")]
    [InlineData("buildkite.yml", "ci")]
    [InlineData("buildkite.yaml", "ci")]
    [InlineData(".buildkite/pipeline.yaml", "ci")]
    [InlineData(".devcontainer.json", "ci")]
    [InlineData(".idea/runConfigurations/Run.xml", "ci")]
    [InlineData("app/.idea/runConfigurations/Tests.xml", "ci")]
    [InlineData(".vscode/settings.json", "ci")]
    [InlineData("web/.vscode/launch.json", "ci")]
    // What was missing: what a build or its tools are chosen and told by.
    [InlineData(".tool-versions", "build")]
    [InlineData(".nvmrc", "build")]
    [InlineData("web/.python-version", "build")]
    [InlineData("rust-toolchain", "build")]
    [InlineData("rust-toolchain.toml", "build")]
    [InlineData("gradle/wrapper/gradle-wrapper.properties", "build")]
    [InlineData("app/gradle/wrapper/gradle-wrapper.properties", "build")]
    [InlineData(".mvn/wrapper/maven-wrapper.properties", "build")]
    [InlineData("src/App/App.csproj.user", "build")]
    [InlineData("WORKSPACE", "build")]
    [InlineData("MODULE.bazel", "build")]
    [InlineData("BUILD", "build")]
    [InlineData("pkg/BUILD.bazel", "build")]
    [InlineData("tools/defs.bzl", "build")]
    [InlineData("flake.nix", "build")]
    [InlineData("flake.lock", "build")]
    [InlineData("default.nix", "build")]
    [InlineData("nix/shell.nix", "build")]
    [InlineData("cmake/FindThing.cmake", "build")]
    public void The_one_list_takes_no_source_file_for_a_pipeline_and_has_what_more_tools_read(string path, string? expected)
    {
        Assert.Equal(expected, ClassOf(path));
        Assert.Equal(expected, ClassOf(path.ToUpperInvariant()));
        Assert.Equal(expected, PrFeedbackProtected.ClassOf(path));
    }

    [Theory]
    [InlineData("tools/*.sh", "pattern")]
    [InlineData("tools/**", "pattern")]
    [InlineData("**/deploy.sh", "pattern")]
    [InlineData("*.iss", "pattern")]
    [InlineData("tools/?.sh", "pattern")]
    [InlineData("tools/[ab].sh", "pattern")]
    [InlineData("!tools/x", "\"!\"")]
    [InlineData("~/x", "\"~\"")]
    [InlineData("~", "\"~\"")]
    [InlineData("C:/x", "drive")]
    [InlineData("c:", "drive")]
    public void An_entry_that_looks_like_a_pattern_or_a_place_outside_the_repository_is_refused_with_words(string entry, string word)
    {
        foreach (var (lists, problems) in new[] { ProjectProtected.Of([entry], []), ProjectProtected.Of([], [entry]), ProjectProtected.Of([], [], [entry]) })
        {
            Assert.Null(lists);
            Assert.Contains(word, Assert.Single(problems));
        }
    }

    [Theory]
    [InlineData("tools\u200B/")]
    [InlineData("\uFEFFtools/")]
    [InlineData("tools/x\u200D.sh")]
    public void An_entry_of_the_first_two_lists_with_a_character_that_isnt_seen_is_refused(string entry)
    {
        Assert.Contains("isn't seen", Assert.Single(ProjectProtected.Of([entry], []).Problems));
        Assert.Contains("isn't seen", Assert.Single(ProjectProtected.Of([], [entry]).Problems));
    }

    [Fact]
    public void Entries_and_paths_are_compared_as_the_same_letters_however_a_mark_is_written_and_an_entry_is_in_one_list_only()
    {
        // "é" as one character in the entry, as a letter and a mark in the path, and the other way round.
        var (composed, none) = ProjectProtected.Of(["caf\u00E9/"], ["docs/r\u00E9sum\u00E9.md"]);
        Assert.Empty(none);
        Assert.True(PullRequestProtected.Ci("cafe\u0301/menu.txt", composed));
        Assert.True(PullRequestProtected.Build("docs/re\u0301sume\u0301.md", composed));
        var (apart, _) = ProjectProtected.Of(["cafe\u0301/"], ["docs/re\u0301sume\u0301.md"]);
        Assert.True(PullRequestProtected.Ci("caf\u00E9/menu.txt", apart));
        Assert.True(PullRequestProtected.Ci("CAF\u00C9/menu.txt", apart));
        Assert.True(PullRequestProtected.Build("docs/r\u00E9sum\u00E9.md", apart));
        Assert.False(PullRequestProtected.Ci("cafe/menu.txt", apart));
        var (plain, _) = ProjectProtected.Of([], [], ["notes/caf\u00E9:menu.md"]);
        Assert.False(PullRequestProtected.Ci("notes/cafe\u0301:menu.md", plain));

        // One entry in two lists, however each is written, says two things of the same file.
        foreach (var (lists, problems) in new[]
                 {
                     ProjectProtected.Of(["tools/"], ["TOOLS/"]), ProjectProtected.Of(["caf\u00E9/x"], ["cafe\u0301/x"]),
                     ProjectProtected.Of(["notes/12:30.md"], [], ["notes/12:30.md"]), ProjectProtected.Of([], ["notes/12:30.md"], ["notes/12:30.md"]),
                 })
        {
            Assert.Null(lists);
            Assert.Contains("two lists", Assert.Single(problems));
        }
        // The same entry twice in one list says one thing.
        Assert.Empty(ProjectProtected.Of(["tools/", "tools/"], []).Problems);
    }

    [Theory]
    // The part that makes the name another one is the part its class goes by.
    [InlineData(".github./workflows/x.yml", "never changed")]
    [InlineData(".gitattributes.", "never changed")]
    [InlineData("src/.gitattributes::$DATA", "never changed")]
    [InlineData(".git\u200Chub/workflows/x.yml", "never changed")]
    [InlineData("Makefile.", "only where")]
    [InlineData("web/package.json::$DATA", "only where")]
    [InlineData("ci/Jenkinsfile:x", "never changed")]
    // A short name can stand for any file whose name begins so.
    [InlineData("GITHUB~1/workflows/x.yml", "\"~\"")]
    [InlineData("docs/file~1.txt", "\"~\"")]
    public void A_name_said_to_be_ordinary_is_one_only_when_what_it_would_be_written_onto_is_ordinary(string entry, string word)
    {
        var (lists, problems) = ProjectProtected.Of([], [], [entry]);
        Assert.Null(lists);
        Assert.Contains(word, Assert.Single(problems));
        Assert.True(PullRequestProtected.Ci(entry));
    }

    [Fact]
    public void A_name_said_to_be_ordinary_may_not_be_written_onto_what_the_project_itself_protects()
    {
        Assert.Contains("never changed", Assert.Single(ProjectProtected.Of(["tools/"], [], ["tools/run."]).Problems));
        Assert.Contains("only where", Assert.Single(ProjectProtected.Of([], ["installer/setup.iss"], ["installer/setup.iss."]).Problems));
        var (lists, problems) = ProjectProtected.Of(["tools/"], [], ["notes/12:30.md", "docs/readme.", "docs/\u0633\u0644\u200C\u0627\u0645.md"]);
        Assert.Empty(problems);
        foreach (var path in lists!.Plain) Assert.False(PullRequestProtected.Ci(path, lists) || PullRequestProtected.Build(path, lists), path);
    }

    [Theory]
    // What an agent that writes in the repository reads as its instructions, at any depth: never changed.
    [InlineData("CLAUDE.md", "ci")]
    [InlineData("src/app/CLAUDE.md", "ci")]
    [InlineData("CLAUDE.local.md", "ci")]
    [InlineData("AGENTS.md", "ci")]
    [InlineData("pkg/AGENTS.md", "ci")]
    [InlineData("GEMINI.md", "ci")]
    [InlineData("a/b/GEMINI.md", "ci")]
    [InlineData(".cursorrules", "ci")]
    [InlineData("web/.cursorrules", "ci")]
    [InlineData(".cursor/rules/x.mdc", "ci")]
    [InlineData("web/.cursor/rules/deep/y.mdc", "ci")]
    [InlineData(".codex/config.toml", "ci")]
    [InlineData("tools/.codex/prompts/x.md", "ci")]
    [InlineData(".aider.conf.yml", "ci")]
    [InlineData("sub/.aider.conf.yml", "ci")]
    [InlineData(".windsurfrules", "ci")]
    [InlineData("sub/.windsurfrules", "ci")]
    [InlineData(".clinerules", "ci")]
    [InlineData("sub/.clinerules", "ci")]
    [InlineData(".clinerules/01-style.md", "ci")]
    [InlineData("src/app/CLAUDE.local.md", "ci")]
    [InlineData("sub/deep/.clinerules/01-style.md", "ci")]
    [InlineData("server/api/.env.example", "ci")]
    // What a program is started with on a person's machine, at any depth: never changed.
    [InlineData(".env", "ci")]
    [InlineData("server/.env", "ci")]
    [InlineData(".env.local", "ci")]
    [InlineData("server/api/.env.production", "ci")]
    [InlineData(".env.example", "ci")]
    // Already never, by their folder.
    [InlineData(".github/dependabot.yml", "ci")]
    [InlineData(".github/renovate.json", "ci")]
    [InlineData(".github/.renovaterc.json", "ci")]
    [InlineData(".github/copilot-instructions.md", "ci")]
    [InlineData(".claude/settings.json", "ci")]
    [InlineData(".mcp.json", "ci")]
    // What updates dependencies by, at the top: changed only where named.
    [InlineData("renovate.json", "build")]
    [InlineData("renovate.json5", "build")]
    [InlineData(".renovaterc", "build")]
    [InlineData(".renovaterc.json", "build")]
    [InlineData(".renovaterc.json5", "build")]
    // Ordinary, on purpose: a script outside the folders of scripts, and names that only look alike.
    [InlineData("src/build.ps1", null)]
    [InlineData("src/app/run.sh", null)]
    [InlineData("docs/deploy.bat", null)]
    [InlineData("web/start.cmd", null)]
    [InlineData("pkg/renovate.json", null)]
    [InlineData("pkg/.renovaterc", null)]
    [InlineData("docs/CLAUDE.md.txt", null)]
    [InlineData("docs/MY-CLAUDE.md", null)]
    [InlineData("notes/AGENTS.txt", null)]
    [InlineData("src/.environment", null)]
    [InlineData("src/env.ts", null)]
    [InlineData("src/.envoy.yaml", null)]
    [InlineData("src/cursorrules", null)]
    public void What_an_agent_or_a_persons_machine_reads_by_itself_is_never_changed_at_any_depth(string path, string? expected)
    {
        Assert.Equal(expected, ClassOf(path));
        Assert.Equal(expected, ClassOf(path.ToUpperInvariant()));
        Assert.Equal(expected, ClassOf(path.ToLowerInvariant()));
        Assert.Equal(expected, PrFeedbackProtected.ClassOf(path));
    }

    [Theory]
    [InlineData("CLAUDE.md.")]
    [InlineData("src/CLAUDE.md ")]
    [InlineData("src/AGENTS.md::$DATA")]
    [InlineData("pkg/GEMINI.md...")]
    [InlineData("sub/.env.")]
    [InlineData("sub/.env::$DATA")]
    [InlineData(".ENV.local.")]
    [InlineData("web/.cursorrules.")]
    [InlineData("web/.cursor./rules/x.mdc")]
    [InlineData("tools/.codex /x")]
    [InlineData("CLAUDE~1.MD")]
    [InlineData("src/AGENTS~1.MD")]
    [InlineData("srv/ENV~1.LOC")]
    // Git's own folder, at any depth and under every such spelling.
    [InlineData("sub/.git/config")]
    [InlineData("sub/.GIT/hooks/pre-push")]
    [InlineData("sub/.git./config")]
    [InlineData("sub/.git /config")]
    [InlineData("sub/.git::$INDEX_ALLOCATION/config")]
    [InlineData("sub/.g\u200Cit/config")]
    [InlineData("sub/GIT~1/config")]
    [InlineData("a/b/.git")]
    public void Such_a_file_under_a_spelling_a_checkout_would_write_onto_it_is_never_changed_either_and_no_entry_makes_it_ordinary(string path)
    {
        Assert.True(PullRequestProtected.Ci(path), path);
        Assert.False(PullRequestProtected.Build(path), path);
        // No entry is taken that says it is ordinary, also for a name that ends in a blank.
        var (project, problems) = ProjectProtected.Of([], [], [path]);
        Assert.Null(project);
        Assert.NotEmpty(problems);
        // And were one taken, by a way around the check, the file would be never changed all the same: the lists are made here as the check would never make them.
        var around = (ProjectProtected)typeof(ProjectProtected).GetConstructors(System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
            .Single(c => c.GetParameters().Length == 3).Invoke([Array.Empty<string>(), Array.Empty<string>(), new[] { path }]);
        Assert.True(PullRequestProtected.Ci(path, around), path);
        Assert.False(PullRequestProtected.Build(path, around), path);
        // With lists that say nothing of it as well.
        var (other, none) = ProjectProtected.Of([], [], ["docs/notes.txt"]);
        Assert.Empty(none);
        Assert.True(PullRequestProtected.Ci(path, other), path);
    }
}
