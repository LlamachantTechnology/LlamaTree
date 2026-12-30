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
        var truly = System.Text.Encoding.ASCII.GetString(await RawAsync(f.Owner, "commit", candidate));
        WriteLoose(f.Owner, candidate, "commit", System.Text.Encoding.ASCII.GetBytes(truly.Replace($"parent {f.H1}\n", $"parent {f.Local}\n")));
        Assert.Equal($"{candidate} {f.Local}", f.Git(f.Owner, "rev-list", "--parents", "-n", "1", candidate, "--"));

        var sent = await SendAsync(asked.Publication.Permit.Push()!);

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
}
