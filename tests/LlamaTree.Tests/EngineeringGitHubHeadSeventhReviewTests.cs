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
        var environment = new Dictionary<string, string?>(command.Environment, StringComparer.Ordinal) { ["GIT_ALLOW_PROTOCOL"] = "file" };
        var exchanged = 0;
        foreach (var name in environment.Keys.Where(k => k.StartsWith("GIT_CONFIG_KEY_", StringComparison.Ordinal)).ToList())
            if (environment[name] is { } key && key.StartsWith("url." + PrCheckout.Address + ".", StringComparison.Ordinal))
            {
                environment[name] = "url." + bare + "." + key[("url." + PrCheckout.Address + ".").Length..];
                exchanged++;
            }
        Assert.Equal(2, exchanged);
        return await GitService.RunAsync(f.Owner, command.Arguments, environment: environment);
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

        var command = asked.Publication.Permit.Push();
        Assert.NotNull(command);
        var sent = await SendAsync(command);

        Assert.True(sent.Ok, sent.Error);
        Assert.Equal(candidate, f.Git(f.Remote, "rev-parse", "refs/heads/fix"));
        Assert.False(RemoteHas(f.Local), "the person's own unpublished commit was sent along");
        Assert.NotEqual(0, f.TryGit(f.Remote, null, "show", f.Local + ":local.txt").Code);
        // And asked directly, the git of that command says what the commit says.
        var read = await GitService.RunAsync(f.Owner, ["rev-list", "--parents", "-n", "1", candidate, "--"], environment: command.Environment);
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
        Assert.True(every.Ok || value.Length == 0, every.Error);
        Assert.Equal(value, every.Text.Trim());

        f.Git(f.Owner, "config", "--unset", key);
        f.Git(f.Owner, "config", "--file", f.Global, "--unset", key);
        var asked = await AskAsync("c1", pins, candidate);
        Assert.NotNull(asked.Publication.Permit);
        f.Git(f.Owner, "config", key, opposite);
        var push = await GitService.RunAsync(f.Owner, ["config", "--get", key], environment: asked.Publication.Permit.Push()!.Environment);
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
}
