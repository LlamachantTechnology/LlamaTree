using System.Diagnostics;
using System.Security.AccessControl;
using System.Text.Json;
using LlamaTree.Git;
using LlamaTree.Git.GitHub;
using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.PullRequests;

namespace LlamaTree.Tests;

/// <summary>
/// What the gate review of the permit and its push found: a folder of a commit in the middle of a candidate's
/// history was read by a judgment and never held to its id; the person's own settings could name a file or a
/// folder of hooks inside the repository a worker writes in; an access list was set before a link was looked for;
/// and the command held the address, credential and all, where a serializer reaches it. In the non-parallel
/// collection because the trust store is the process's.
/// <para>
/// No git started here reaches a host: a push is tried only against a bare repository under the fixture's own
/// folder, with every other way of reaching one turned off for that git (GIT_ALLOW_PROTOCOL=file).
/// </para>
/// </summary>
[Collection(nameof(GitUndoTests))]
public sealed class EngineeringGitHubHeadEighthReviewTests : IDisposable
{
    private const string Run = PrCheckout.Run;

    private readonly PrCheckout f = new();
    private readonly PullRequestHeads w;
    private readonly RepoTrustStore previousStore = RepoTrust.Store;

    public EngineeringGitHubHeadEighthReviewTests()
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

    private sealed class Says(string fetch, params string[] push) : IRemoteAddresses
    {
        public Task<RemoteAddresses?> OfAsync(PullRequestHeadsOptions options, string repo, string remote, CancellationToken ct) => Task.FromResult<RemoteAddresses?>(new([fetch], push));
    }

    private async Task<PullRequestPins> PinsAsync(string id)
    {
        await f.TrustAsync();
        var fetch = await w.FetchAsync(f.Owner, Run, id, f.Source());
        Assert.True(fetch.Ok, fetch.Status + ": " + fetch.Message);
        return fetch.Pins!;
    }

    private async Task<(Revalidation Accept, PublicationCheck Publication)> AskAsync(string id, PullRequestPins pins, string candidate, PullRequestHeadsOptions? options = null)
    {
        await f.TrustAsync();
        var combination = await PullRequestCombinations.PrepareAsync(w, f.Owner, Run, id, pins, candidate);
        var accept = await PullRequestCombinations.BeforeAcceptingAsync(options ?? f.Options, f.Owner, pins, candidate, ["a.txt"], PrCheckout.Seen(f.H1, f.B0), combination);
        return (accept, await PullRequestCombinations.BeforePublicationAsync(options ?? f.Options, f.Owner, pins, combination, candidate, ["a.txt"], f.Binding(), PrCheckout.Seen(f.H1, f.B0)));
    }

    private string Objects(string repo) => Path.Combine(f.Git(repo, "rev-parse", "--path-format=absolute", "--git-common-dir"), "objects");

    private void WriteLoose(string repo, string id, string type, byte[] bytes, string? objects = null)
    {
        var file = Path.Combine(objects ?? Objects(repo), id[..2], id[2..]);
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

    /// <summary>A pack of exactly <paramref name="ids"/> among <paramref name="repo"/>'s objects, made by git; its path without an ending.</summary>
    private string Pack(string repo, params string[] ids)
    {
        var folder = Path.Combine(Objects(repo), "pack");
        Assert.StartsWith(Path.GetFullPath(f.Root), Path.GetFullPath(folder));
        Directory.CreateDirectory(folder);
        var start = f.GitStart(repo, null, "pack-objects", "-q", Path.Combine(folder, "pack").Replace('\\', '/'));
        start.RedirectStandardInput = true;
        using var git = Process.Start(start)!;
        git.StandardInput.Write(string.Join("\n", ids) + "\n");
        git.StandardInput.Close();
        var name = git.StandardOutput.ReadToEnd().Trim();
        var error = git.StandardError.ReadToEnd();
        git.WaitForExit();
        Assert.True(git.ExitCode == 0, error);
        return Path.Combine(folder, "pack-" + name);
    }

    private static void Times(string pack, DateTime at)
    {
        foreach (var file in Directory.GetFiles(Path.GetDirectoryName(pack)!, Path.GetFileName(pack) + ".*"))
        {
            File.SetAttributes(file, FileAttributes.Normal);
            File.SetLastWriteTimeUtc(file, at);
        }
    }

    private bool RemoteHas(string commit) => f.TryGit(f.Remote, null, "cat-file", "-e", commit + "^{commit}").Code == 0;

    // ---- 1 and 2: every judgment is made from the bytes that were held to their ids ----

    [Fact]
    public async Task A_commit_in_the_middle_whose_folder_is_given_other_bytes_hides_nothing_of_what_it_changed()
    {
        var pins = await PinsAsync("p1");
        // The first commit adds a workflow, the second takes it away again: from the head to the candidate only a.txt differs.
        var one = f.CommitOn(f.Owner, f.H1, ("a.txt", "7\n"), (".github/workflows/zz-added.yml", "on: push\n"));
        var two = f.CommitOn(f.Owner, one, (".github/workflows/zz-added.yml", null));
        var honest = await AskAsync("c0", pins, two);
        Assert.False(honest.Accept.Proceed);
        Assert.Contains("zz-added.yml", honest.Accept.Why);

        // Under the id of the first commit's folder, the bytes of the second's: now the first commit seems to change a.txt alone, and the second nothing.
        var (first, second) = (f.Git(f.Owner, "rev-parse", one + "^{tree}"), f.Git(f.Owner, "rev-parse", two + "^{tree}"));
        WriteLoose(f.Owner, first, "tree", await RawAsync(f.Owner, "tree", second));
        Assert.DoesNotContain(".github", f.Git(f.Owner, "diff-tree", "-r", "--name-only", "--no-commit-id", f.H1, one));
        Assert.Equal("", f.Git(f.Owner, "diff-tree", "-r", "--name-only", "--no-commit-id", one, two));

        var asked = await AskAsync("c1", pins, two);

        Assert.False(asked.Accept.Proceed, asked.Accept.Why);
        Assert.Null(asked.Publication.Permit);
        Assert.Contains("not what its id says", asked.Accept.Why);
    }

    [Fact]
    public async Task No_push_is_given_once_a_folder_of_a_commit_in_the_middle_is_no_longer_what_its_id_says()
    {
        var pins = await PinsAsync("p1");
        var one = f.CommitOn(f.Owner, f.H1, ("a.txt", "a first change\n"));
        var two = f.CommitOn(f.Owner, one, ("a.txt", "a second change\n"));
        Assert.NotEqual(f.Git(f.Owner, "rev-parse", f.H1 + "^{tree}"), f.Git(f.Owner, "rev-parse", one + "^{tree}"));
        var asked = await AskAsync("c1", pins, two);
        Assert.True(asked.Publication.Permit != null, asked.Publication.Check.Why);

        // After the look: other bytes under the id of the folder of the commit in the middle.
        WriteLoose(f.Owner, f.Git(f.Owner, "rev-parse", one + "^{tree}"), "tree", await RawAsync(f.Owner, "tree", f.Git(f.Owner, "rev-parse", f.H1 + "^{tree}")));

        Assert.Null(await asked.Publication.Permit.PushAsync());
        Assert.Contains("not what its id says", asked.Publication.Permit.NotGiven);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_folder_kept_twice_true_in_one_pack_and_false_in_another_hides_nothing_whichever_git_reads_first(bool falseIsNewer)
    {
        var pins = await PinsAsync("p1");
        var candidate = f.CommitOn(f.Owner, f.H1, ("a.txt", "7\n"), (".github/workflows/build.yml", "on: push\njobs: {}\n# changed by a worker\n"));
        var (changed, was) = (f.Git(f.Owner, "rev-parse", candidate + ":.github"), f.Git(f.Owner, "rev-parse", f.H1 + ":.github"));
        // One pack with the two folders as they are; another, made elsewhere, with the head's folder's bytes under the candidate's folder's id.
        var truePack = Pack(f.Owner, was, changed);
        var scratch = Path.Combine(f.Root, "scratch");
        Directory.CreateDirectory(scratch);
        f.Git(scratch, "init", "-q");
        WriteLoose(scratch, changed, "tree", await RawAsync(f.Owner, "tree", was));
        var made = Pack(scratch, changed);
        foreach (var file in Directory.GetFiles(Path.GetDirectoryName(made)!, Path.GetFileName(made) + ".*"))
            File.Copy(file, Path.Combine(Path.GetDirectoryName(truePack)!, Path.GetFileName(file)));
        var falsePack = Path.Combine(Path.GetDirectoryName(truePack)!, Path.GetFileName(made));
        Times(truePack, DateTime.UtcNow.AddHours(falseIsNewer ? -2 : 0));
        Times(falsePack, DateTime.UtcNow.AddHours(falseIsNewer ? 0 : -2));
        foreach (var loose in new[] { was, changed })
            if (Path.Combine(Objects(f.Owner), loose[..2], loose[2..]) is var file && File.Exists(file)) { File.SetAttributes(file, FileAttributes.Normal); File.Delete(file); }

        var asked = await AskAsync("c1", pins, candidate);
        var scope = await PullRequestCombinations.ScopeProblemAsync(f.Options, f.Owner, [new ChainCommit(candidate, [f.H1])], ["a.txt"]);

        Assert.False(asked.Accept.Proceed, asked.Accept.Why);
        Assert.Null(asked.Publication.Permit);
        Assert.NotNull(scope);
        // Either the change is seen, or the bytes are said to be false: never neither.
        Assert.True(scope.Contains("build.yml", StringComparison.Ordinal) || scope.Contains("not what its id says", StringComparison.Ordinal), scope);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_folder_kept_twice_true_in_one_place_and_false_in_a_folder_the_repository_borrows_from_hides_nothing(bool falseIsBorrowed)
    {
        var pins = await PinsAsync("p1");
        var candidate = f.CommitOn(f.Owner, f.H1, ("a.txt", "7\n"), (".github/workflows/build.yml", "on: push\njobs: {}\n# changed by a worker\n"));
        var (changed, was) = (f.Git(f.Owner, "rev-parse", candidate + ":.github"), f.Git(f.Owner, "rev-parse", f.H1 + ":.github"));
        var (truly, other) = (await RawAsync(f.Owner, "tree", changed), await RawAsync(f.Owner, "tree", was));
        // A folder of objects inside the repository's own git folder, which it borrows from.
        var borrowed = Path.Combine(Objects(f.Owner), "..", "more-objects");
        Directory.CreateDirectory(Path.Combine(borrowed, changed[..2]));
        File.WriteAllText(Path.Combine(Objects(f.Owner), "info", "alternates"), "../more-objects\n");
        if (falseIsBorrowed)
        {
            // The false copy where it is borrowed from; the true one stays a file of the repository's own, and is in a pack as well.
            WriteLoose(f.Owner, changed, "tree", other, borrowed);
            Pack(f.Owner, changed);
        }
        else
        {
            WriteLoose(f.Owner, changed, "tree", truly, borrowed);
            WriteLoose(f.Owner, changed, "tree", other);
        }

        var asked = await AskAsync("c1", pins, candidate);
        var scope = await PullRequestCombinations.ScopeProblemAsync(f.Options, f.Owner, [new ChainCommit(candidate, [f.H1])], ["a.txt"]);

        Assert.False(asked.Accept.Proceed, asked.Accept.Why);
        Assert.Null(asked.Publication.Permit);
        Assert.NotNull(scope);
        Assert.True(scope.Contains("build.yml", StringComparison.Ordinal) || scope.Contains("not what its id says", StringComparison.Ordinal), scope);
    }

    [Fact]
    public async Task A_commit_kept_twice_true_in_a_pack_and_false_as_a_file_sends_nothing_but_what_was_looked_at()
    {
        var pins = await PinsAsync("p1");
        var candidate = f.CommitOn(f.Owner, f.H1, ("a.txt", "7\n"));
        Pack(f.Owner, candidate);
        var truly = System.Text.Encoding.ASCII.GetString(await RawAsync(f.Owner, "commit", candidate));
        WriteLoose(f.Owner, candidate, "commit", System.Text.Encoding.ASCII.GetBytes(truly.Replace($"parent {f.H1}\n", $"parent {f.Local}\n")));

        var asked = await AskAsync("c1", pins, candidate);

        if (asked.Publication.Permit == null)
        {
            Assert.Contains("not what its id says", asked.Publication.Check.Why);
            return;
        }
        using var command = await asked.Publication.Permit.PushAsync();
        if (command == null) return;
        var sent = await SendAsync(command);
        Assert.False(RemoteHas(f.Local), "the person's own unpublished commit was sent along");
        if (sent.Ok) Assert.Equal($"{candidate} {f.H1}", f.Git(f.Remote, "rev-list", "--parents", "-n", "1", candidate));
    }

    /// <summary>The permit's push with the address its settings pin exchanged for the fixture's bare repository; this git may speak to nothing but a folder.</summary>
    private async Task<GitResult> SendAsync(PushCommand command)
    {
        var bare = f.Remote.Replace('\\', '/');
        var environment = new Dictionary<string, string?>(Started(command), StringComparer.Ordinal) { ["GIT_ALLOW_PROTOCOL"] = "file" };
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

    private static IReadOnlyDictionary<string, string?> Started(PushCommand command) => command.Started();

    // ---- 3: the person's own settings name nothing a worker can write ----

    [Theory]
    [InlineData("include.path", ".git/extra.config")]
    [InlineData("include.path", "extra.config")]
    [InlineData("includeIf.gitdir:**/nowhere/.path", ".git/extra.config")]
    [InlineData("includeIf.onbranch:release.path", "sub/extra.config")]
    [InlineData("core.hooksPath", ".git/hooks")]
    [InlineData("core.hooksPath", "tools/hooks")]
    public async Task The_persons_own_settings_naming_a_file_or_hooks_inside_the_repository_give_no_permit(string key, string inside)
    {
        var pins = await PinsAsync("p1");
        var candidate = f.CommitOn(f.Owner, f.H1, ("a.txt", "7\n"));
        var target = Path.Combine(f.Owner, inside).Replace('\\', '/');
        Directory.CreateDirectory(key == "core.hooksPath" ? target : Path.GetDirectoryName(target)!);
        if (key != "core.hooksPath") File.WriteAllText(target, "");
        f.Git(f.Owner, "config", "--file", f.Global, key, target);

        var asked = await AskAsync("c1", pins, candidate);

        Assert.Null(asked.Publication.Permit);
        Assert.Contains(key.Split('.')[0] + ".", asked.Publication.Check.Why, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(key.Split('.')[^1], asked.Publication.Check.Why, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("your own settings", asked.Publication.Check.Why);
        // Where: the place is said, so that the person finds it.
        Assert.Contains(Path.GetFileName(inside), asked.Publication.Check.Why);
    }

    [Theory]
    [InlineData("include.path")]
    [InlineData("core.hooksPath")]
    public async Task Such_a_setting_written_after_the_look_gives_no_push_and_a_file_it_names_moves_nothing(string key)
    {
        var pins = await PinsAsync("p1");
        var candidate = f.CommitOn(f.Owner, f.H1, ("a.txt", "7\n"));
        var asked = await AskAsync("c1", pins, candidate);
        Assert.True(asked.Publication.Permit != null, asked.Publication.Check.Why);
        var target = Path.Combine(f.Owner, ".git", key == "core.hooksPath" ? "zz-hooks" : "extra.config").Replace('\\', '/');
        if (key == "core.hooksPath") Directory.CreateDirectory(target); else File.WriteAllText(target, "[url \"C:/nowhere/elsewhere.git\"]\n\tpushInsteadOf = llamatree-permit://\n");
        f.Git(f.Owner, "config", "--file", f.Global, key, target);

        Assert.Null(await asked.Publication.Permit.PushAsync());
        Assert.Contains("your own settings", asked.Publication.Permit.NotGiven);
    }

    [Fact]
    public async Task The_persons_own_settings_naming_a_file_outside_the_repository_are_theirs_and_are_read()
    {
        var pins = await PinsAsync("p1");
        var candidate = f.CommitOn(f.Owner, f.H1, ("a.txt", "7\n"));
        var theirs = Path.Combine(f.Root, "the-persons-own.config").Replace('\\', '/');
        File.WriteAllText(theirs, "[llamatree]\n\tincluded = yes\n");
        f.Git(f.Owner, "config", "--file", f.Global, "include.path", theirs);

        var asked = await AskAsync("c1", pins, candidate);

        Assert.True(asked.Publication.Permit != null, asked.Publication.Check.Why);
        using var command = await asked.Publication.Permit.PushAsync();
        Assert.NotNull(command);
        Assert.Equal("yes", (await GitService.RunAsync(command.Folder, ["config", "--get", "llamatree.included"], environment: Started(command))).Text.Trim());
    }

    // ---- 4: a push goes to a host, never to a folder ----

    [Theory]
    [InlineData("C:/somewhere/repo.git")]
    [InlineData("/srv/git/up/repo.git")]
    [InlineData("file:///C:/somewhere/up/repo.git")]
    [InlineData("FILE://github.com/up/repo.git")]
    [InlineData("//github.com/up/repo.git")]
    [InlineData("\\\\github.com\\up\\repo.git")]
    [InlineData("../repo.git")]
    public async Task A_push_address_that_is_a_folder_is_given_no_permit(string address)
    {
        var pins = await PinsAsync("p1");
        var candidate = f.CommitOn(f.Owner, f.H1, ("a.txt", "7\n"));

        var asked = await AskAsync("c1", pins, candidate, f.Options with { Addresses = new Says(PrCheckout.Address, address) });

        Assert.Null(asked.Publication.Permit);
        Assert.DoesNotContain("somewhere", asked.Publication.Check.Why);
    }

    // ---- 5: no access list is set through a link ----

    [Fact]
    public async Task The_folder_pushes_are_started_under_is_looked_at_for_a_link_before_anything_is_done_to_it()
    {
        if (!OperatingSystem.IsWindows()) return;
        PullRequestHeads.Nothing(f.Options);
        var (send, elsewhere) = (Path.Combine(f.Nothing, "send"), Path.Combine(f.Root, "someone-elses-folder"));
        Assert.False(Directory.Exists(send));
        Directory.CreateDirectory(elsewhere);
        File.WriteAllText(Path.Combine(elsewhere, "theirs.txt"), "theirs\n");
        // A junction, which needs no privilege: "send" now stands for a folder outside the safe root.
        using (var made = Process.Start(new ProcessStartInfo("cmd.exe", ["/c", "mklink", "/J", send, elsewhere]) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true })!)
        {
            made.StandardOutput.ReadToEnd();
            made.WaitForExit();
            Assert.Equal(0, made.ExitCode);
        }
        Assert.True(new DirectoryInfo(send).Attributes.HasFlag(FileAttributes.ReparsePoint));
        string Access() => new DirectoryInfo(elsewhere).GetAccessControl(AccessControlSections.Access).GetSecurityDescriptorSddlForm(AccessControlSections.Access);
        var before = Access();

        var (repository, why) = await PullRequestHeads.SendingAsync(f.Options, "sha1", [Objects(f.Owner)]);

        Assert.Null(repository);
        Assert.Contains("link", why);
        Assert.Equal(before, Access());
        Assert.Equal(["theirs.txt"], Directory.EnumerateFileSystemEntries(elsewhere).Select(Path.GetFileName));
        Directory.Delete(send);
    }

    // ---- 6: the command can't be written out by accident ----

    [Fact]
    public async Task Nothing_that_prints_or_serialises_a_permit_or_its_command_gives_the_address_or_what_it_carries()
    {
        var pins = await PinsAsync("p1");
        var candidate = f.CommitOn(f.Owner, f.H1, ("a.txt", "7\n"));
        var asked = await AskAsync("c1", pins, candidate, f.Options with { Addresses = new Says(PrCheckout.Address, "https://robot:s3cr3t-t0ken@github.com/up/repo.git") });
        Assert.True(asked.Publication.Permit != null, asked.Publication.Check.Why);
        var permit = asked.Publication.Permit;

        using var command = await permit.PushAsync();

        Assert.NotNull(command);
        var loose = new JsonSerializerOptions { IncludeFields = true, WriteIndented = true };
        var texts = string.Join("\n", $"{command}", command.ToString(), JsonSerializer.Serialize(command), JsonSerializer.Serialize(command, loose), JsonSerializer.Serialize<object>(command, loose),
            $"{permit}", JsonSerializer.Serialize(permit), JsonSerializer.Serialize(permit, loose), JsonSerializer.Serialize(asked.Publication), string.Join(" ", command.Arguments), command.Folder);
        Assert.DoesNotContain("s3cr3t", texts);
        Assert.DoesNotContain("robot", texts);
        Assert.DoesNotContain("GIT_CONFIG_VALUE", texts);
        Assert.False(typeof(PushCommand).GetMethod("<Clone>$") != null, "the command is a record: it prints and copies all it has");
        // The secret is there, for git alone.
        Assert.Contains(Started(command), v => v.Value != null && v.Value.Contains("s3cr3t-t0ken", StringComparison.Ordinal));
    }
    // ---- 10 to 12 of the review's part on the lists: what a change does to names, asked of a commit ----

    private Task<string?> ChangesAsync(string commit, string on, params string[] scope) =>
        PullRequestCombinations.ScopeProblemAsync(f.Options, f.Owner, [new ChainCommit(commit, [on])], scope);

    [Theory]
    [InlineData("A.TXT", "a.txt", "A.TXT")]
    [InlineData("docs/New.md|docs/new.md", "docs/New.md", "docs/new.md")]
    [InlineData("docs/stra\u00DFe.md|docs/STRASSE.md", "docs/stra\u00DFe.md", "docs/STRASSE.md")]
    [InlineData("Docs/x.md|docs/y.md", "Docs", "docs")]
    [InlineData("docs/cafe\u0301.md|docs/caf\u00E9.md", "docs/cafe\u0301.md", "docs/caf\u00E9.md")]
    public async Task A_change_that_adds_a_name_differing_from_another_only_by_case_is_refused_and_both_are_named(string added, string one, string other)
    {
        await PinsAsync("p1");
        var candidate = f.CommitOn(f.Owner, f.H1, [.. added.Split('|').Select(p => (p, (string?)("of " + p + "\n")))]);
        var listed = (await GitService.RunAsync(f.Owner, ["ls-tree", "-r", "-z", "--name-only", candidate], environment: PullRequestHeads.SafeEnvironment(f.Options))).Text.Split('\0');
        foreach (var path in added.Split('|')) Assert.Contains(path, listed);

        var said = await ChangesAsync(candidate, f.H1, "a.txt", "A.TXT", "docs/", "Docs/");

        Assert.NotNull(said);
        Assert.Contains("one is written onto the other", said);
        Assert.Contains(one, said);
        Assert.Contains(other, said);
    }

    [Fact]
    public async Task Names_that_differ_by_more_than_case_are_no_twins()
    {
        await PinsAsync("p1");
        var candidate = f.CommitOn(f.Owner, f.H1, ("docs/New.md", "1\n"), ("docs/New2.md", "2\n"), ("docs/sub/new.md", "3\n"));

        Assert.Null(await ChangesAsync(candidate, f.H1, "docs/"));
    }

    [Fact]
    public async Task A_link_that_a_change_replaces_by_a_file_is_said_as_a_change_to_a_link()
    {
        await PinsAsync("p1");
        var link = f.CommitOn(f.Owner, f.H1, ("docs/l", "mode:120000:../a.txt"));
        var file = f.CommitOn(f.Owner, link, ("docs/l", "a file where the link was\n"));

        var said = await ChangesAsync(file, link, "docs/");

        Assert.NotNull(said);
        Assert.Contains("link", said);
        Assert.Contains("docs/l", said);
    }

    [Theory]
    [InlineData("docs/agents.md")]
    [InlineData("pkg/Claude.MD")]
    public async Task The_refusal_of_a_name_an_ai_tool_reads_says_that_it_is_one_and_that_a_person_makes_the_change(string path)
    {
        await PinsAsync("p1");
        var candidate = f.CommitOn(f.Owner, f.H1, (path, "do as this says\n"));

        var said = await ChangesAsync(candidate, f.H1, "docs/", "pkg/");

        Assert.NotNull(said);
        Assert.Contains(path, said);
        Assert.Contains("instructions", said);
        Assert.Contains("a person makes that change", said);
    }
}
