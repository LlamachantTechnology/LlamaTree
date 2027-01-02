using System.Diagnostics;
using LlamaTree.Git;
using LlamaTree.Git.GitHub;
using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.PullRequests;

namespace LlamaTree.Tests;

/// <summary>
/// What a run of mutations on the permit's code found that no test asked: each test here fails with the one
/// protection it names taken away (tried so, one at a time). In the non-parallel collection because the trust
/// store is the process's.
/// <para>
/// No git started here reaches a host: a push is tried only against a bare repository under the fixture's own
/// folder, with every other way of reaching one turned off for that git (GIT_ALLOW_PROTOCOL=file).
/// </para>
/// </summary>
[Collection(nameof(GitUndoTests))]
public sealed class EngineeringGitHubHeadEighthReviewPermitTests : IDisposable
{
    private const string Run = PrCheckout.Run;

    private readonly PrCheckout f = new();
    private readonly PullRequestHeads w;
    private readonly RepoTrustStore previousStore = RepoTrust.Store;

    public EngineeringGitHubHeadEighthReviewPermitTests()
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

    /// <summary>A clock that is the fixture's until it is armed: from then on the first asking of how much time has passed is answered as it is, and every later one as if <paramref name="then"/> had passed since.</summary>
    private sealed class PassesWhileAsked(TimeProvider inner, TimeSpan then) : TimeProvider
    {
        private int asked = -1;

        public void Arm() => asked = 0;
        public override DateTimeOffset GetUtcNow() => inner.GetUtcNow();
        public override long TimestampFrequency => inner.TimestampFrequency;
        public override long GetTimestamp() => inner.GetTimestamp() + (asked < 0 || asked++ == 0 ? 0 : (long)(then.TotalSeconds * TimestampFrequency));
    }

    private async Task<PullRequestPins> PinsAsync(string id)
    {
        await f.TrustAsync();
        var fetch = await w.FetchAsync(f.Owner, Run, id, f.Source());
        Assert.True(fetch.Ok, fetch.Status + ": " + fetch.Message);
        return fetch.Pins!;
    }

    private async Task<PublicationCheck> AskAsync(PullRequestPins pins, string candidate, PullRequestHeadsOptions? options = null, string id = "c1")
    {
        await f.TrustAsync();
        var combination = await PullRequestCombinations.PrepareAsync(w, f.Owner, Run, id, pins, candidate);
        return await PullRequestCombinations.BeforePublicationAsync(options ?? f.Options, f.Owner, pins, combination, candidate, ["a.txt"], f.Binding(), PrCheckout.Seen(f.H1, f.B0));
    }

    private async Task<(MaySend Permit, string Candidate, PullRequestPins Pins)> PermitAsync(PullRequestHeadsOptions? options = null)
    {
        var pins = await PinsAsync("p1");
        var candidate = f.CommitOn(f.Owner, f.H1, ("a.txt", "7\n"));
        var asked = await AskAsync(pins, candidate, options);
        Assert.True(asked.Permit != null, asked.Check.Why);
        return (asked.Permit, candidate, pins);
    }

    private string GitFolder(string repo) => f.Git(repo, "rev-parse", "--path-format=absolute", "--git-common-dir");

    private string Objects(string repo) => Path.Combine(GitFolder(repo), "objects");

    private string Send => Path.Combine(f.Nothing, "send");

    private void WriteLoose(string repo, string id, string type, byte[] bytes)
    {
        var file = Path.Combine(Objects(repo), id[..2], id[2..]);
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

    private void Junction(string link, string to)
    {
        Assert.StartsWith(Path.GetFullPath(f.Root), Path.GetFullPath(link));
        using var made = Process.Start(new ProcessStartInfo("cmd.exe", ["/c", "mklink", "/J", Path.GetFullPath(link), Path.GetFullPath(to)]) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true })!;
        made.StandardOutput.ReadToEnd();
        made.WaitForExit();
        Assert.Equal(0, made.ExitCode);
        Assert.True(new DirectoryInfo(link).Attributes.HasFlag(FileAttributes.ReparsePoint));
    }

    /// <summary>
    /// The permit's push with the address its settings pin exchanged for the fixture's bare repository; this git
    /// may speak to nothing but a folder. To show what one protection does by itself, the test (never the product)
    /// may take an argument away (<paramref name="without"/>), a setting the command pins
    /// (<paramref name="unpinned"/>), or give a variable another value (<paramref name="more"/>).
    /// </summary>
    private async Task<GitResult> SendAsync(PushCommand command, string? without = null, string? unpinned = null, IReadOnlyDictionary<string, string?>? more = null)
    {
        var bare = f.Remote.Replace('\\', '/');
        var environment = new Dictionary<string, string?>(command.Started(), StringComparer.Ordinal) { ["GIT_ALLOW_PROTOCOL"] = "file" };
        var (exchanged, taken) = (0, 0);
        foreach (var name in environment.Keys.Where(k => k.StartsWith("GIT_CONFIG_KEY_", StringComparison.Ordinal)).ToList())
        {
            if (environment[name] is not { } key) continue;
            if (key.StartsWith("url." + PrCheckout.Address + ".", StringComparison.Ordinal))
            {
                environment[name] = "url." + bare + "." + key[("url." + PrCheckout.Address + ".").Length..];
                exchanged++;
            }
            else if (unpinned != null && string.Equals(key, unpinned, StringComparison.OrdinalIgnoreCase))
            {
                (environment[name], environment["GIT_CONFIG_VALUE_" + name["GIT_CONFIG_KEY_".Length..]]) = ("llamatree.takenaway", "by the test");
                taken++;
            }
        }
        Assert.Equal(2, exchanged);
        if (unpinned != null) Assert.True(taken > 0, unpinned + " is not pinned by the command");
        if (without != null) Assert.Contains(without, command.Arguments);
        foreach (var (name, value) in more ?? new Dictionary<string, string?>()) environment[name] = value;
        return await GitService.RunAsync(command.Folder, [.. command.Arguments.Where(a => a != without)], environment: environment);
    }

    private string Sent() => f.Git(f.Remote, "rev-parse", "refs/heads/fix");

    // ---- asked again when the push is given ----

    [Fact]
    public async Task No_push_is_given_once_the_commit_the_pull_request_goes_into_is_no_longer_what_its_id_says()
    {
        var pins = await PinsAsync("p1");
        // Every object as a file of its own, so that the bytes written under an id below are the ones git reads.
        var packs = Path.Combine(Objects(f.Owner), "pack");
        foreach (var pack in Directory.Exists(packs) ? Directory.GetFiles(packs, "*.pack") : [])
        {
            var aside = Path.Combine(f.Root, Path.GetFileName(pack));
            File.SetAttributes(pack, FileAttributes.Normal);
            File.Move(pack, aside);
            foreach (var beside in Directory.GetFiles(packs, Path.GetFileNameWithoutExtension(pack) + ".*")) { File.SetAttributes(beside, FileAttributes.Normal); File.Delete(beside); }
            var start = f.GitStart(f.Owner, null, "unpack-objects", "-q");
            start.RedirectStandardInput = true;
            using var git = Process.Start(start)!;
            using (var from = File.OpenRead(aside)) from.CopyTo(git.StandardInput.BaseStream);
            git.StandardInput.Close();
            git.StandardOutput.ReadToEnd();
            var error = git.StandardError.ReadToEnd();
            git.WaitForExit();
            Assert.True(git.ExitCode == 0, error);
        }
        var candidate = f.CommitOn(f.Owner, f.H1, ("a.txt", "7\n"));
        var asked = await AskAsync(pins, candidate);
        Assert.True(asked.Permit != null, asked.Check.Why);

        // After the look: under the id of the commit the pull request goes into, the same commit with another message. Nothing built on it changes.
        var truly = System.Text.Encoding.UTF8.GetString(await RawAsync(f.Owner, "commit", pins.Base.Commit));
        WriteLoose(f.Owner, pins.Base.Commit, "commit", System.Text.Encoding.UTF8.GetBytes(truly + "and a line nobody wrote\n"));
        Assert.Contains("a line nobody wrote", f.Git(f.Owner, "cat-file", "commit", pins.Base.Commit));

        Assert.Null(await asked.Permit.PushAsync());
        Assert.Contains("not what its id says", asked.Permit.NotGiven);
    }

    [Fact]
    public async Task A_permit_that_no_longer_stands_is_said_to_be_that_before_anything_is_asked_of_the_repository()
    {
        var (permit, _, _) = await PermitAsync();
        // Two things are so: the time is over, and the candidate's ref is gone. The first is said, and the repository is not asked.
        f.Git(f.Owner, "update-ref", "-d", CandidateBuilder.RefOf(Run, PullRequestRefs.CandidateName("c1")));
        f.Clock.Pass(MaySend.Life + TimeSpan.FromSeconds(1));

        Assert.Null(await permit.PushAsync());
        Assert.Contains("no longer good", permit.NotGiven);
    }

    [Fact]
    public async Task A_permit_whose_time_runs_out_while_the_repository_is_asked_again_gives_no_push()
    {
        var clock = new PassesWhileAsked(f.Clock, MaySend.Life + TimeSpan.FromSeconds(1));
        var (permit, _, _) = await PermitAsync(f.Options with { Time = clock });
        Assert.True(permit.StillGood());

        // Good when the push is asked for; no longer when the repository has been asked again.
        clock.Arm();
        var command = await permit.PushAsync();

        Assert.Null(command);
        Assert.Contains("no longer good", permit.NotGiven);
        Assert.False(Directory.Exists(Send) && Directory.EnumerateDirectories(Send).Any(), "a repository to push from was left behind");
    }

    // ---- how much is read to hold objects to their ids ----

    [Fact]
    public async Task More_objects_than_are_looked_through_are_not_read_and_that_is_the_reason_said()
    {
        await f.TrustAsync();
        var many = Enumerable.Range(1, PullRequestHeads.MaxTrueObjects + 1).Select(i => i.ToString("x40")).ToList();

        var (objects, problem) = await PullRequestHeads.TrueObjectsAsync(f.Options, f.Owner, many);

        Assert.Null(objects);
        Assert.Contains($"More than {PullRequestHeads.MaxTrueObjects}", problem);
        // One fewer is asked of git, which has none of them: another reason.
        var (fewer, other) = await PullRequestHeads.TrueObjectsAsync(f.Options, f.Owner, many.Skip(1));
        Assert.Null(fewer);
        Assert.DoesNotContain("More than", other);
    }

    [Fact]
    public async Task More_bytes_than_are_looked_through_are_not_judged_and_that_is_the_reason_said()
    {
        await f.TrustAsync();
        // One file a megabyte larger than is read, of nothing but zeros (which git stores in a few bytes).
        var large = Path.Combine(f.Root, "large.bin");
        using (var file = File.Create(large)) file.SetLength(PullRequestHeads.MaxTrueBytes + (1 << 20));
        var id = f.Git(f.Owner, "hash-object", "-w", "--no-filters", "--", large);
        File.Delete(large);

        var (objects, problem) = await PullRequestHeads.TrueObjectsAsync(f.Options, f.Owner, [id]);

        Assert.Null(objects);
        Assert.Contains($"more than {PullRequestHeads.MaxTrueBytes >> 20} MB", problem);
    }

    // ---- where the repository keeps its objects ----

    [Theory]
    [InlineData("a folder inside that borrows from another in turn")]
    [InlineData("a folder inside that is a link to one outside")]
    [InlineData("a line in quotes")]
    public async Task A_repository_that_borrows_objects_by_a_way_that_leads_outside_itself_is_given_no_permit(string how)
    {
        if (!OperatingSystem.IsWindows() && how.Contains("link", StringComparison.Ordinal)) return;
        var pins = await PinsAsync("p1");
        var candidate = f.CommitOn(f.Owner, f.H1, ("a.txt", "7\n"));
        var outside = Path.Combine(f.Root, "borrowed-objects");
        Directory.CreateDirectory(outside);
        var inside = Path.Combine(GitFolder(f.Owner), "more-objects");
        string line;
        switch (how)
        {
            case "a folder inside that borrows from another in turn":
                Directory.CreateDirectory(Path.Combine(inside, "info"));
                File.WriteAllText(Path.Combine(inside, "info", "alternates"), outside.Replace('\\', '/') + "\n");
                line = inside.Replace('\\', '/');
                break;
            case "a folder inside that is a link to one outside":
                Junction(inside, outside);
                line = inside.Replace('\\', '/');
                break;
            default:
                // Git reads a line in quotes as a path written the way C writes a text.
                line = "\"" + outside.Replace('\\', '/') + "\"";
                break;
        }
        File.WriteAllText(Path.Combine(Objects(f.Owner), "info", "alternates"), line + "\n");
        try
        {
            var asked = await AskAsync(pins, candidate);

            Assert.Null(asked.Permit);
            Assert.Contains("objects/info/alternates", asked.Check.Why);
            Assert.DoesNotContain("borrowed-objects", asked.Check.Why);
        }
        finally
        {
            if (how.Contains("link", StringComparison.Ordinal)) Directory.Delete(inside);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task No_push_is_given_where_the_repository_keeps_its_objects_elsewhere_than_when_it_was_looked_at(bool inside)
    {
        var (permit, candidate, _) = await PermitAsync();
        // After the look the repository borrows from a second folder of objects, inside itself or outside, and keeps the candidate there.
        // It reads the candidate as before, and git started beside it would follow it there: into a folder nobody looked at.
        var more = inside ? Path.Combine(GitFolder(f.Owner), "more-objects") : Path.Combine(f.Root, "borrowed-objects");
        var (from, to) = (Path.Combine(Objects(f.Owner), candidate[..2], candidate[2..]), Path.Combine(more, candidate[..2], candidate[2..]));
        Assert.True(File.Exists(from), "the candidate is not a file of its own here");
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        File.SetAttributes(from, FileAttributes.Normal);
        File.Move(from, to);
        File.WriteAllText(Path.Combine(Objects(f.Owner), "info", "alternates"), more.Replace('\\', '/') + "\n");
        Assert.Equal("commit", f.Git(f.Owner, "cat-file", "-t", candidate));

        Assert.Null(await permit.PushAsync());

        Assert.Contains("objects/info/alternates", permit.NotGiven);
        Assert.Contains(inside ? "other folders than when the permit was given" : "outside itself", permit.NotGiven);
        Assert.False(Directory.Exists(Send) && Directory.EnumerateDirectories(Send).Any(), "a repository to push from was left behind");
    }

    // ---- what the push takes along, and what it is started with ----

    [Fact]
    public async Task No_tag_of_the_persons_arrives_with_the_permits_push_whatever_their_settings_say_of_tags()
    {
        f.Git(f.Owner, "config", "--file", f.Global, "push.followTags", "true");
        var (permit, candidate, _) = await PermitAsync();
        // Two tags with a message of their own, which "follow tags" is about. One at a commit the candidate is built on, there before the push is asked for;
        // one at the candidate itself, which can only come after: with it there no push is given at all (a commit the candidate adds is then on a ref that is not the run's).
        void Tag(string name, string at) => f.Git(f.Owner, "-c", "user.name=t", "-c", "user.email=t@example.invalid", "tag", "-a", "-m", "a tag of the person's", name, at);
        Tag("zz-at-an-ancestor", f.H1);
        var before = f.Git(f.Remote, "for-each-ref", "refs/tags");
        Assert.DoesNotContain("zz-at-", before);

        using var command = await permit.PushAsync();
        Assert.True(command != null, permit.NotGiven);
        Tag("zz-at-the-candidate", candidate);
        var sent = await SendAsync(command);

        Assert.True(sent.Ok, sent.Error);
        Assert.Equal(candidate, Sent());
        Assert.Equal(before, f.Git(f.Remote, "for-each-ref", "refs/tags"));
        Assert.DoesNotContain(command.Arguments, a => a is "--tags" or "--follow-tags" or "--mirror" or "--all");
    }

    /// <summary>
    /// Two protections against one thing, each shown by itself: the test first takes both away from the command
    /// it was given and sees the thing happen (so that it would see it), then takes one away, or neither, and sees
    /// it not happen.
    /// </summary>
    [Theory]
    [InlineData("a hook of the person's", "neither")]
    [InlineData("a hook of the person's", "the argument")]
    [InlineData("a hook of the person's", "the setting")]
    [InlineData("a signed push", "neither")]
    [InlineData("a signed push", "the argument")]
    [InlineData("a signed push", "the setting")]
    public async Task What_the_persons_settings_would_add_to_a_push_is_kept_out_by_an_argument_and_by_a_setting_each_by_itself(string what, string takenAway)
    {
        var ran = Path.Combine(f.Root, "pre-push-ran");
        string argument, setting;
        if (what == "a hook of the person's")
        {
            // A folder of hooks of the person's own, outside every repository: theirs to have, and no reason to refuse.
            var hooks = Path.Combine(f.Root, "the-persons-hooks");
            Directory.CreateDirectory(hooks);
            var hook = Path.Combine(hooks, "pre-push");
            File.WriteAllText(hook, $"#!/bin/sh\necho ran >> \"{ran.Replace('\\', '/')}\"\nexit 1\n");
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(hook, File.GetUnixFileMode(hook) | UnixFileMode.UserExecute);
            f.Git(f.Owner, "config", "--file", f.Global, "core.hooksPath", hooks.Replace('\\', '/'));
            (argument, setting) = ("--no-verify", "core.hooksPath");
        }
        else
        {
            // Every push signed, by a program that is not there: the repository sent to here takes no signed push, so git stops before it would start one.
            f.Git(f.Owner, "config", "--file", f.Global, "push.gpgSign", "true");
            f.Git(f.Owner, "config", "--file", f.Global, "gpg.program", Path.Combine(f.Root, "no-such-gpg.exe").Replace('\\', '/'));
            (argument, setting) = ("--no-signed", "push.gpgSign");
        }
        var (permit, candidate, _) = await PermitAsync();
        using var command = await permit.PushAsync();
        Assert.NotNull(command);

        // With both taken away it happens: the hook runs and stops the push, or git asks for a signed push and is refused.
        var bare = await SendAsync(command, without: argument, unpinned: setting);
        Assert.False(bare.Ok, "with both protections taken away the push went through: this test would see nothing");
        Assert.Equal(f.H1, Sent());
        if (what == "a hook of the person's") Assert.True(File.Exists(ran), "the hook did not run with both protections taken away: " + bare.Error);
        else Assert.Contains("sign", bare.Error, StringComparison.OrdinalIgnoreCase);
        if (File.Exists(ran)) File.Delete(ran);

        var sent = await SendAsync(command, without: takenAway == "the argument" ? argument : null, unpinned: takenAway == "the setting" ? setting : null);

        Assert.True(sent.Ok, sent.Error);
        Assert.Equal(candidate, Sent());
        Assert.False(File.Exists(ran), "a hook of the person's ran");
    }

    [Fact]
    public async Task The_permits_push_asks_the_host_nothing_before_it_sends_whatever_the_persons_settings_say()
    {
        f.Git(f.Owner, "config", "--file", f.Global, "push.negotiate", "true");
        var (permit, candidate, _) = await PermitAsync();
        using var command = await permit.PushAsync();
        Assert.NotNull(command);
        string Trace(string name) => Path.Combine(f.Root, name).Replace('\\', '/');

        var sent = await SendAsync(command, more: new Dictionary<string, string?> { ["GIT_TRACE"] = Trace("trace-pinned.txt") });

        Assert.True(sent.Ok, sent.Error);
        Assert.Equal(candidate, Sent());
        Assert.Contains("push", File.ReadAllText(Trace("trace-pinned.txt")));
        Assert.DoesNotContain("negotiate-only", File.ReadAllText(Trace("trace-pinned.txt")));
        // And with the setting the command pins taken away by the test, git does ask first: so the trace would show it.
        f.Git(f.Remote, "update-ref", "refs/heads/fix", f.H1);
        await SendAsync(command, unpinned: "push.negotiate", more: new Dictionary<string, string?> { ["GIT_TRACE"] = Trace("trace-unpinned.txt") });
        Assert.Contains("negotiate-only", File.ReadAllText(Trace("trace-unpinned.txt")));
    }

    [Fact]
    public async Task The_repository_the_push_is_started_in_is_named_to_git_whatever_the_person_says_of_repositories_without_a_checkout()
    {
        // The person lets git use a repository without a checkout only where it is named.
        f.Git(f.Owner, "config", "--file", f.Global, "safe.bareRepository", "explicit");
        var (permit, candidate, _) = await PermitAsync();
        using var command = await permit.PushAsync();
        Assert.NotNull(command);
        Assert.Equal(Path.GetFullPath(command.Folder), Path.GetFullPath(command.Started()["GIT_DIR"]!));

        // Without the name (taken away by the test) git refuses to start there: so this would be seen.
        var unnamed = await SendAsync(command, more: new Dictionary<string, string?> { ["GIT_DIR"] = null });
        Assert.False(unnamed.Ok);
        Assert.Equal(f.H1, Sent());

        var sent = await SendAsync(command);

        Assert.True(sent.Ok, sent.Error);
        Assert.Equal(candidate, Sent());
    }

    [Fact]
    public async Task The_hosts_certificate_is_checked_for_an_address_with_a_users_name_whatever_is_set_for_that_very_address_afterwards()
    {
        const string Address = "https://someone@github.com/up/repo.git";
        var (permit, _, _) = await PermitAsync(f.Options with { Addresses = new Says(PrCheckout.Address, Address) });
        // After the look, in the person's own file, for exactly this address with the user's name in it: the closest a setting can be.
        f.Git(f.Owner, "config", "--file", f.Global, "http." + Address + ".sslVerify", "false");

        using var command = await permit.PushAsync();

        Assert.NotNull(command);
        var read = await GitService.RunAsync(command.Folder, ["config", "--get-urlmatch", "http.sslVerify", Address], environment: command.Started());
        Assert.Equal("true", read.Text.Trim());
    }

    // ---- the folder pushes are started under ----

    [Fact]
    public async Task What_a_command_was_given_to_start_in_is_removed_with_the_command()
    {
        var (permit, _, _) = await PermitAsync();
        var command = await permit.PushAsync();
        Assert.NotNull(command);
        Assert.True(Directory.Exists(command.Folder));
        Assert.Equal(Path.GetFullPath(Send), Path.GetDirectoryName(Path.GetFullPath(command.Folder)));

        command.Dispose();

        Assert.False(Directory.Exists(command.Folder));
        command.Dispose();
    }

    [Fact]
    public async Task A_repository_left_behind_a_day_ago_is_removed_when_the_next_is_made_and_nothing_else_is()
    {
        var objects = Objects(f.Owner);
        var (first, why) = await PullRequestHeads.SendingAsync(f.Options, "sha1", [objects]);
        Assert.True(first != null, why);
        var (old, young, other) = (Path.Combine(Send, new string('b', 32)), Path.Combine(Send, new string('c', 32)), Path.Combine(Send, "kept-by-its-name"));
        foreach (var folder in new[] { old, young, other })
        {
            Directory.CreateDirectory(Path.Combine(folder, "objects"));
            File.WriteAllText(Path.Combine(folder, "objects", "x"), "x");
            File.SetAttributes(Path.Combine(folder, "objects", "x"), FileAttributes.ReadOnly);
        }
        Directory.SetCreationTimeUtc(old, DateTime.UtcNow.AddDays(-2));
        Directory.SetCreationTimeUtc(other, DateTime.UtcNow.AddDays(-2));

        var (second, again) = await PullRequestHeads.SendingAsync(f.Options, "sha1", [objects]);

        Assert.True(second != null, again);
        Assert.False(Directory.Exists(old), "a repository left behind a day ago is still there");
        Assert.True(Directory.Exists(young), "a repository made just now was removed");
        Assert.True(Directory.Exists(other), "a folder that is no repository of a push was removed");
        Assert.True(Directory.Exists(first.Folder), "a repository in use was removed");
        first.Dispose();
        second.Dispose();
        File.SetAttributes(Path.Combine(other, "objects", "x"), FileAttributes.Normal);
        File.SetAttributes(Path.Combine(young, "objects", "x"), FileAttributes.Normal);
    }

    [Fact]
    public void Only_a_repository_of_a_push_is_ever_removed_and_never_through_a_link()
    {
        string Made(string folder)
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "x"), "x");
            File.SetAttributes(Path.Combine(folder, "x"), FileAttributes.ReadOnly);
            return folder;
        }
        var send = Path.Combine(f.Root, "removing", "send");
        var hex = new string('a', 32);

        // In a folder by another name; by a name that is too short, too long, or not of hexadecimal digits: left alone.
        foreach (var folder in new[] { Path.Combine(f.Root, "removing", "sent", hex), Path.Combine(send, hex[1..]), Path.Combine(send, hex + "a"), Path.Combine(send, new string('g', 32)) })
        {
            PullRequestHeads.Remove(Made(folder));
            Assert.True(File.Exists(Path.Combine(folder, "x")), folder);
            File.SetAttributes(Path.Combine(folder, "x"), FileAttributes.Normal);
        }
        // By the right name in the right folder: removed, with a file that may not be written.
        var right = Made(Path.Combine(send, hex));
        PullRequestHeads.Remove(right);
        Assert.False(Directory.Exists(right));
        // A link by the right name in the right folder: neither it nor what it stands for is touched.
        if (!OperatingSystem.IsWindows()) return;
        var theirs = Made(Path.Combine(f.Root, "removing", "someone-elses"));
        var link = Path.Combine(send, new string('d', 32));
        Junction(link, theirs);
        PullRequestHeads.Remove(link);
        Assert.True(Directory.Exists(link));
        Assert.True(File.Exists(Path.Combine(theirs, "x")));
        Assert.True(File.GetAttributes(Path.Combine(theirs, "x")).HasFlag(FileAttributes.ReadOnly), "a file behind the link was made writable");
        Directory.Delete(link);
        File.SetAttributes(Path.Combine(theirs, "x"), FileAttributes.Normal);
    }
}
