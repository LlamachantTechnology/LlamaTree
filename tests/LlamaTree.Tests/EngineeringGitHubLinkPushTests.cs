using System.Net;
using LlamaTree.Git;
using LlamaTree.Git.GitHub;
using LlamaTree.Teams.Engineering.PullRequests;
using static LlamaTree.Tests.GitHubSamples;

namespace LlamaTree.Tests;

/// <summary>
/// What the second review of linking a pull request found: a branch is said to have no pull request only when where
/// it is pushed is known for a fact (settings that name the remote, and git's own record of the branch there), every
/// list one could be in was read, and the answer says which those were; a setting that couldn't be read is not a
/// setting that isn't there; a link is validated by what it binds, whatever the push settings are today; and what can
/// be read is asked only while the checkout still reaches the pull request's repository, and no further than the
/// first answer that makes the rest pointless. In the non-parallel collection because the trust store is the process's.
/// </summary>
[Collection(nameof(GitUndoTests))]
public sealed class EngineeringGitHubLinkPushTests : IDisposable
{
    private readonly TempRepo repo = new();
    private readonly RepoTrustStore previousStore = RepoTrust.Store;
    private readonly FakeCredentials credentials = new();

    public EngineeringGitHubLinkPushTests()
    {
        RepoTrust.Store = new RepoTrustStore(null);
        RepoTrust.ClearCache();
        repo.Commit(("a.txt", "one\n"));
    }

    public void Dispose()
    {
        repo.Dispose();
        RepoTrust.Store = previousStore;
        RepoTrust.ClearCache();
    }

    private void Remote(string name, string address) => repo.Git("remote", "add", name, address.Contains(':') ? address : $"https://github.com/{address}.git");

    /// <summary>What <c>git push -u remote branch</c> leaves behind: the branch's upstream, and git's record of the branch on the remote.</summary>
    private void Track(string branch, string remote, string? under = null)
    {
        repo.Git("config", $"branch.{branch}.remote", remote);
        repo.Git("config", $"branch.{branch}.merge", "refs/heads/" + (under ?? branch));
        Record(branch, remote, under);
    }

    /// <summary>What any push of the branch to the remote leaves behind: git's record of it there.</summary>
    private void Record(string branch, string remote, string? under = null) => repo.Git("update-ref", $"refs/remotes/{remote}/{under ?? branch}", "HEAD");

    private PrLocal Local(string? branch = "fix") => new(repo.Root, branch, "repo-identity-1", "run1");

    private PullRequestLinker Linker(FakeGitHub github, PullRequestLinker.GitRead? git = null) => new(new GitHubClient(github, credentials), git);

    /// <summary>Git as it is, but for a question with one of <paramref name="failing"/> in it, which fails as git does when it can't read its settings.</summary>
    private static PullRequestLinker.GitRead Failing(params string[] failing) => (root, args, ct) =>
        args.Any(failing.Contains) ? Task.FromResult(new GitResult(128, [], "fatal: bad config line 3 in file .git/config")) : GitService.RunAsync(root, args, ct: ct);

    private static string[] Lists(FakeGitHub github) => [.. github.Paths.Where(p => p.Contains("/pulls?state=open"))];

    // ---- 1: absent only where the branch is known to be pushed ----

    [Fact]
    public async Task A_branch_with_no_upstream_that_was_pushed_by_hand_to_another_remote_is_not_said_to_have_no_pull_request()
    {
        // A clone of up/repo; git switch -c fix; git remote add me …alice/repo; git push me fix (no -u). alice:fix into up/repo is open.
        Remote("origin", "up/repo");
        Remote("me", "alice/repo");
        Record("fix", "me");
        var github = Network().On(OpenFrom("up", "repo", "alice", "fix"), List(Pull(7, Alice, single: false))).WithEveryOtherListEmpty();

        var remote = await PullRequestLinker.RemoteAsync(repo.Root, "fix");
        var result = await Linker(github).DiscoverAsync(Local());

        Assert.Equal(("up", null, null, PrReason.PushMapping), (remote.Host?.Owner, remote.Push, remote.PushBranch, remote.PushReason));
        Assert.Equal((PrOutcome.Incomplete, PrReason.PushMapping, false), (result.Outcome, result.Reason, result.KnownAbsent));
        Assert.Null(result.Link);
        // The address still works.
        Assert.Equal(PrOutcome.Found, (await Linker(github).FromUrlAsync(Local(), "https://github.com/up/repo/pull/7")).Outcome);
    }

    [Fact]
    public async Task Where_a_branch_is_pushed_is_known_only_from_a_setting_that_names_the_remote_and_gits_record_of_the_branch_there()
    {
        Remote("origin", "alice/repo");
        var github = Network().WithEveryOtherListEmpty();
        async Task<(string?, string, bool)> Asked()
        {
            var remote = await PullRequestLinker.RemoteAsync(repo.Root, "fix");
            var result = await Linker(github).DiscoverAsync(Local());
            return (remote.PushReason, result.Outcome, result.KnownAbsent);
        }

        // No upstream at all: origin is only where git would push it, were it pushed.
        Assert.Equal((PrReason.PushMapping, PrOutcome.Incomplete, false), await Asked());
        // An upstream that is a branch here.
        repo.Git("config", "branch.fix.remote", ".");
        repo.Git("config", "branch.fix.merge", "refs/heads/main");
        Assert.Equal((PrReason.PushMapping, PrOutcome.Incomplete, false), await Asked());
        // An upstream on origin by its settings, and no record that the branch is there (the settings were written by hand, or the push never happened).
        repo.Git("config", "branch.fix.remote", "origin");
        repo.Git("config", "branch.fix.merge", "refs/heads/fix");
        Assert.Equal((PrReason.PushMapping, PrOutcome.Incomplete, false), await Asked());
        Assert.Empty(github.Seen);
        // Both: now it is known, and only now is there known to be none.
        Record("fix", "origin");
        Assert.Equal((null, PrOutcome.Absent, true), await Asked());

        // A push remote without an upstream is as good, with the record.
        repo.Git("config", "--unset", "branch.fix.remote");
        repo.Git("config", "--unset", "branch.fix.merge");
        Assert.Equal((PrReason.PushMapping, PrOutcome.Incomplete, false), await Asked());
        repo.Git("config", "remote.pushDefault", "origin");
        Assert.Equal((null, PrOutcome.Absent, true), await Asked());
        repo.Git("update-ref", "-d", "refs/remotes/origin/fix");
        Assert.Equal((PrReason.PushMapping, PrOutcome.Incomplete, false), await Asked());
    }

    [Fact]
    public async Task The_checkouts_other_GitHub_remotes_are_looked_in_too_and_the_answer_says_what_was_looked_for_and_where()
    {
        // Pushed to up/repo itself, by its settings and git's record. There is also a remote for alice's fork.
        Remote("origin", "up/repo");
        Remote("me", "gh:alice/repo");
        repo.Git("config", "url.https://github.com/.insteadOf", "gh:");
        Track("fix", "origin");
        var github = Network().WithEveryOtherListEmpty();

        var absent = await Linker(github).DiscoverAsync(Local());

        Assert.Equal((PrOutcome.Absent, PrReason.NoneOpen, true), (absent.Outcome, absent.Reason, absent.KnownAbsent));
        Assert.Equal(["up:fix", "alice:fix"], absent.LookedFor);
        Assert.Equal(["up/repo", "alice/repo"], absent.LookedIn);
        Assert.Equal([OpenFrom("up", "repo", "up", "fix"), OpenFrom("alice", "repo", "up", "fix"), OpenFrom("up", "repo", "alice", "fix"), OpenFrom("alice", "repo", "alice", "fix")], Lists(github));
        // Said in words, with what it doesn't cover.
        Assert.Contains("from up:fix, alice:fix into up/repo, alice/repo", absent.Message);
        Assert.Contains("Not looked in", absent.Message);

        // A pull request from the other remote's branch of that name is one to offer, though the branch isn't known to be pushed there.
        var found = await Linker(Network().On(OpenFrom("up", "repo", "alice", "fix"), List(Pull(7, Alice, single: false))).WithEveryOtherListEmpty()).DiscoverAsync(Local());
        Assert.Equal((PrOutcome.Found, 7, Alice.Node), (found.Outcome, found.Link?.Number, found.Link?.HeadRepositoryId));
        Assert.Empty(found.LookedIn);

        // One of those lists unread: neither none nor only one.
        var hidden = await Linker(Network().On(OpenFrom("alice", "repo", "alice", "fix"), HttpStatusCode.NotFound).WithEveryOtherListEmpty()).DiscoverAsync(Local());
        Assert.Equal((PrOutcome.AccessUnknown, false), (hidden.Outcome, hidden.KnownAbsent));
        // A remote whose repository can't be read: the same.
        Remote("gone", "ghost/repo");
        var unread = await Linker(Network().WithEveryOtherListEmpty()).DiscoverAsync(Local());
        Assert.Equal((PrOutcome.AccessUnknown, false), (unread.Outcome, unread.KnownAbsent));
    }

    [Fact]
    public async Task More_GitHub_remotes_than_are_looked_through_leave_the_branch_unknown()
    {
        Remote("origin", "up/repo");
        Track("fix", "origin");
        foreach (var n in Enumerable.Range(0, PullRequestLinker.MaxRemotes)) Remote("r" + n, $"owner{n}/repo");
        var github = Network().WithEveryOtherListEmpty();

        var result = await Linker(github).DiscoverAsync(Local());

        Assert.Equal((PrOutcome.Incomplete, PrReason.Truncated, false), (result.Outcome, result.Reason, result.KnownAbsent));
        Assert.Empty(Lists(github));
        // Remotes that are not on GitHub, and two names for one repository, are not counted.
        using var other = new TempRepo();
        other.Commit(("a.txt", "one\n"));
        other.Git("remote", "add", "origin", "https://github.com/up/repo.git");
        other.Git("config", "branch.fix.remote", "origin");
        other.Git("config", "branch.fix.merge", "refs/heads/fix");
        other.Git("update-ref", "refs/remotes/origin/fix", "HEAD");
        foreach (var n in Enumerable.Range(0, 6))
        {
            other.Git("remote", "add", "azure" + n, $"https://dev.azure.com/org/project/_git/repo{n}");
            other.Git("remote", "add", "again" + n, n % 2 == 0 ? "git@github.com:UP/Repo.git" : "ssh://git@github.com/up/repo");
        }
        Assert.Equal(PrOutcome.Absent, (await Linker(Network().WithEveryOtherListEmpty()).DiscoverAsync(Local() with { Root = other.Root })).Outcome);
    }

    // ---- 2: a setting that couldn't be read ----

    [Theory]
    [InlineData("branch.fix.pushRemote")]
    [InlineData("remote.pushDefault")]
    [InlineData("remote.origin.push")]
    [InlineData("branch.fix.merge")]
    [InlineData("push.default")]
    public async Task A_push_setting_that_couldnt_be_read_is_not_taken_for_one_that_isnt_set(string setting)
    {
        Remote("origin", "alice/repo");
        Track("fix", "origin");
        var github = Network().WithEveryOtherListEmpty();
        Assert.Equal(PrOutcome.Absent, (await Linker(github).DiscoverAsync(Local())).Outcome);

        var remote = await PullRequestLinker.RemoteAsync(repo.Root, "fix", Failing(setting));
        var result = await Linker(github, Failing(setting)).DiscoverAsync(Local());

        Assert.Equal((PrOutcome.Found, "alice", null, PrReason.SettingsUnread), (remote.Outcome, remote.Host?.Owner, remote.Push, remote.PushReason));
        Assert.Equal((PrOutcome.Incomplete, PrReason.SettingsUnread, false), (result.Outcome, result.Reason, result.KnownAbsent));
        // Nothing of what git said of its failure is repeated.
        Assert.DoesNotContain("bad config", Everything(remote, result));
        // What doesn't go by where the branch is pushed still works.
        Assert.Equal(PrOutcome.Found, (await Linker(github, Failing(setting)).FromUrlAsync(Local(), "https://github.com/up/repo/pull/7")).Outcome);
    }

    [Fact]
    public async Task The_branchs_remote_or_the_list_of_remotes_not_being_readable_is_said_and_nothing_is_asked()
    {
        Remote("origin", "alice/repo");
        Track("fix", "origin");
        var github = Network().WithEveryOtherListEmpty();

        var remote = await PullRequestLinker.RemoteAsync(repo.Root, "fix", Failing("branch.fix.remote"));
        var pasted = await Linker(github, Failing("branch.fix.remote")).FromUrlAsync(Local(), "https://github.com/up/repo/pull/7");
        Assert.Equal((PrOutcome.Incomplete, PrReason.SettingsUnread, null), (remote.Outcome, remote.Reason, remote.Host));
        Assert.Equal((PrOutcome.Incomplete, PrReason.SettingsUnread), (pasted.Outcome, pasted.Reason));
        Assert.Empty(github.Seen);

        var listless = await Linker(github, Failing("-v")).DiscoverAsync(Local());
        Assert.Equal((PrOutcome.Incomplete, PrReason.SettingsUnread, false), (listless.Outcome, listless.Reason, listless.KnownAbsent));
        Assert.Empty(Lists(github));
    }

    // ---- 3 and 4: only one, and none, are said of lists that were read ----

    [Fact]
    public async Task One_pull_request_found_while_a_list_went_unread_is_one_found_so_far_and_not_the_one()
    {
        // A fork that doesn't say what it is a fork of, with one open pull request into itself: its parent's list was never read.
        Remote("origin", "alice/repo");
        Track("fix", "origin");
        var orphan = Repo(Alice);
        orphan["fork"] = true;
        var github = Network().On("/repos/alice/repo", orphan).On("/repos/alice/repo/pulls/3", Pull(3, Alice, into: Alice))
            .On(OpenFrom("alice", "repo", "alice", "fix"), List(Pull(3, Alice, into: Alice, single: false)));

        var result = await Linker(github).DiscoverAsync(Local());

        Assert.Equal((PrOutcome.Incomplete, PrReason.Unread, false), (result.Outcome, result.Reason, result.KnownAbsent));
        Assert.Null(result.Link);
        Assert.Equal(3, Assert.Single(result.Candidates).Number);
        Assert.Contains("so far", result.Message);
        // The person can still take that one.
        Assert.Equal(PrOutcome.Found, (await Linker(github).ChooseAsync(Local(), result.Candidates[0].Address)).Outcome);
    }

    [Fact]
    public async Task A_list_with_more_than_was_read_leaves_the_one_that_was_seen_as_one_found_so_far()
    {
        Remote("origin", "alice/repo");
        Track("fix", "origin");
        var github = Network().On(OpenFrom("alice", "repo", "alice", "fix"), List()).On(OpenFrom("up", "repo", "alice", "fix"),
            _ => FakeGitHub.Answer(List(Pull(7, Alice, single: false)).ToJsonString(), HttpStatusCode.OK, ("Link", "<https://api.github.com/repositories/101/pulls?page=2>; rel=\"next\"")));

        var result = await Linker(github).DiscoverAsync(Local());

        Assert.Equal((PrOutcome.Incomplete, PrReason.Truncated, 7), (result.Outcome, result.Reason, Assert.Single(result.Candidates).Number));
        Assert.Null(result.Link);
    }

    // ---- 5: a link is validated by what it binds ----

    [Fact]
    public async Task A_link_validates_the_same_whatever_the_push_settings_are_today()
    {
        Remote("origin", "up/repo");
        Remote("me", "alice/repo");
        Track("fix", "origin");
        var github = Network();
        var link = (await Linker(github).FromUrlAsync(Local(), "https://github.com/up/repo/pull/7")).Link!;
        async Task Validates(string when, PullRequestLinker.GitRead? git = null)
        {
            var fake = Network();
            var validated = await Linker(fake, git).ValidateAsync(Local(), link);
            Assert.True(validated.Outcome == PrOutcome.Found, $"{when}: {validated.Outcome} {validated.Reason} {validated.Message}");
            Assert.Equal(link.Fingerprint, validated.Link!.Fingerprint);
            // Only the repository it is into and the pull request are read: nothing of where the branch is pushed.
            Assert.Equal(["/repos/up/repo", "/repos/up/repo/pulls/7"], fake.Paths);
            var again = await Linker(Network(), git).FromUrlAsync(Local(), "https://github.com/up/repo/pull/7");
            Assert.True(again.Link == link, $"{when}, linked again: {again.Outcome} {again.Reason}");
        }

        await Validates("as it was found");
        repo.Git("config", "branch.fix.pushRemote", "me");
        await Validates("pushed elsewhere now");
        // A fork that was renamed or made private, or a remote that is not there at all.
        Remote("gone", "ghost/repo");
        repo.Git("config", "branch.fix.pushRemote", "gone");
        await Validates("pushed to a repository that can't be read");
        repo.Git("config", "branch.fix.pushRemote", "nowhere");
        await Validates("pushed to a remote that isn't there");
        repo.Git("config", "remote.me.push", "refs/heads/*:refs/heads/mine/*");
        repo.Git("config", "push.default", "nothing");
        await Validates("under a refspec");
        await Validates("with push settings that can't be read", Failing("branch.fix.pushRemote", "remote.pushDefault", "push.default", "branch.fix.merge"));
    }

    [Fact]
    public async Task A_pull_request_into_a_repository_that_only_another_remote_names_is_found_and_validated_through_that_remote()
    {
        // Fetched from up/repo; the pull request is inside alice's fork, which the checkout knows as the remote "me". No push settings at all.
        Remote("origin", "up/repo");
        Remote("gone", "ghost/repo");
        Remote("me", "alice/repo");
        var github = Network().On("/repos/alice/repo/pulls/3", Pull(3, Alice, into: Alice));

        var found = await Linker(github).FromUrlAsync(Local(), "https://github.com/alice/repo/pull/3");
        Assert.True(found.Outcome == PrOutcome.Found, $"{found.Outcome} {found.Reason} {found.Message}");
        var validated = await Linker(github).ValidateAsync(Local(), found.Link!);
        Assert.Equal((PrOutcome.Found, found.Link!.Fingerprint), (validated.Outcome, validated.Link?.Fingerprint));

        // With that remote gone from the checkout, it is not this checkout's any more; and that a remote couldn't be read is said, not "another repository".
        repo.Git("remote", "remove", "me");
        var lost = await Linker(github).ValidateAsync(Local(), found.Link!);
        Assert.Equal(PrOutcome.AccessUnknown, lost.Outcome);
        repo.Git("remote", "remove", "gone");
        Assert.Equal((PrOutcome.Incomplete, PrReason.RepositoryChanged), ((await Linker(github).ValidateAsync(Local(), found.Link!)).Outcome, (await Linker(github).ValidateAsync(Local(), found.Link!)).Reason));
        Assert.Equal((PrOutcome.Unsupported, PrReason.OtherRepository), ((await Linker(github).FromUrlAsync(Local(), "https://github.com/alice/repo/pull/3")).Outcome, (await Linker(github).FromUrlAsync(Local(), "https://github.com/alice/repo/pull/3")).Reason));
    }

    // ---- 6: what can be read ----

    [Fact]
    public async Task What_can_be_read_is_asked_only_while_the_checkout_still_reaches_the_pull_requests_repository_by_id()
    {
        Remote("origin", "up/repo");
        var github = Network();
        var binding = (await Linker(github).FromUrlAsync(Local(), "https://github.com/up/repo/pull/7")).Binding!;

        // The remote names another repository now.
        repo.Git("remote", "set-url", "origin", "https://github.com/other/thing.git");
        var elsewhere = Network();
        var moved = await Linker(elsewhere).ProbeAsync(Local(), binding);
        Assert.All(moved, c => Assert.Equal((CapabilityState.Unknown, PrReason.RepositoryChanged), (c.State, c.Reason)));
        Assert.Equal(["/repos/other/thing"], elsewhere.Paths);

        // The same name, and another repository behind it.
        repo.Git("remote", "set-url", "origin", "https://github.com/up/repo.git");
        var replaced = Network().On("/repos/up/repo", Repo((901, "R_kgDOreplaced", "up", "repo")));
        Assert.All(await Linker(replaced).ProbeAsync(Local(), binding), c => Assert.Equal((CapabilityState.Unknown, PrReason.RepositoryChanged), (c.State, c.Reason)));
        Assert.Equal(["/repos/up/repo"], replaced.Paths);

        // The repository can't be read at all: nothing more is asked, and the reason is that.
        var hidden = Network().On("/repos/up/repo", HttpStatusCode.NotFound);
        Assert.All(await Linker(hidden).ProbeAsync(Local(), binding), c => Assert.Equal((CapabilityState.Unknown, PrReason.NotVisible), (c.State, c.Reason)));
        Assert.Single(hidden.Paths);
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests, GitHubStatus.RateLimited, CapabilityState.Unknown)]
    [InlineData(HttpStatusCode.Unauthorized, GitHubStatus.Unauthorized, CapabilityState.Denied)]
    public async Task What_can_be_read_stops_at_the_first_rate_limit_or_rejected_credential(HttpStatusCode code, string status, string first)
    {
        Remote("origin", "up/repo");
        var binding = (await Linker(Network()).FromUrlAsync(Local(), "https://github.com/up/repo/pull/7")).Binding!;
        var github = Network().On($"/repos/up/repo/commits/{HeadA}/check-runs?per_page=1", code);
        var before = (credentials.Lookups.Count, credentials.Forgotten.Count);

        var facts = await Linker(github).ProbeAsync(Local(), binding);

        var by = facts.ToDictionary(f => f.Capability);
        Assert.Equal((CapabilityState.Available, GitHubStatus.Ok), (by[GitHubCapability.MetadataRead].State, by[GitHubCapability.MetadataRead].Reason));
        Assert.Equal((first, status), (by[GitHubCapability.ChecksRead].State, by[GitHubCapability.ChecksRead].Reason));
        // Not tried after that: not known, for that reason. Never "denied" for something that wasn't asked.
        Assert.Equal((CapabilityState.Unknown, status), (by[GitHubCapability.ReviewRead].State, by[GitHubCapability.ReviewRead].Reason));
        Assert.Contains("Not tried", by[GitHubCapability.ReviewRead].Message);
        Assert.Equal(["/repos/up/repo", "/repos/up/repo/pulls/7", $"/repos/up/repo/commits/{HeadA}/check-runs?per_page=1"], github.Paths);
        // The credential was asked for once per request sent, and never again after it was turned down.
        Assert.Equal(3, credentials.Lookups.Count - before.Item1);
        Assert.Equal(code == HttpStatusCode.Unauthorized ? 1 : 0, credentials.Forgotten.Count - before.Item2);
    }

    // ---- 8: the addresses git has for a remote ----

    [Fact]
    public async Task A_remotes_push_address_and_gits_rewriting_of_addresses_decide_which_repository_a_branch_is_pushed_to()
    {
        async Task<(string?, string?, string?, string?)> Asked()
        {
            var remote = await PullRequestLinker.RemoteAsync(repo.Root, "fix");
            return (remote.Host is { } h ? h.Owner + "/" + h.Repo : null, remote.Push is { } p ? p.Owner + "/" + p.Repo : null, remote.PushBranch, remote.PushReason);
        }
        Remote("origin", "https://github.com/up/repo.git");
        Track("fix", "origin");
        Assert.Equal(("up/repo", "up/repo", "fix", null), await Asked());

        // A push address of the remote's own.
        repo.Git("config", "remote.origin.pushurl", "git@github.com:alice/repo.git");
        Assert.Equal(("up/repo", "alice/repo", "fix", null), await Asked());
        // Two of them: which one a pull request would be from isn't known.
        repo.Git("config", "--add", "remote.origin.pushurl", "ssh://git@github.com/bob/repo");
        Assert.Equal(("up/repo", null, null, PrReason.PushMapping), await Asked());
        repo.Git("config", "--unset-all", "remote.origin.pushurl");

        // Addresses rewritten for pushing only.
        repo.Git("config", "url.ssh://git@github.com/alice/.pushInsteadOf", "https://github.com/up/");
        Assert.Equal(("up/repo", "alice/repo", "fix", null), await Asked());
        repo.Git("config", "--unset", "url.ssh://git@github.com/alice/.pushInsteadOf");

        // Addresses rewritten for both, from a short form that is no address by itself.
        repo.Git("remote", "set-url", "origin", "gh:bob/repo");
        Assert.Equal((null, null, null, null), await Asked());
        repo.Git("config", "url.git@github.com:.insteadOf", "gh:");
        Assert.Equal(("bob/repo", "bob/repo", "fix", null), await Asked());

        // Rewritten to somewhere that is not GitHub.
        repo.Git("config", "url.https://dev.azure.com/org/project/_git/.pushInsteadOf", "gh:bob/");
        Assert.Equal(("bob/repo", null, null, PrReason.AzureDevOps), await Asked());
    }
}
