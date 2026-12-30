using System.Net;
using System.Text.Json.Nodes;
using LlamaTree.Git;
using LlamaTree.Git.GitHub;
using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.PullRequests;
using static LlamaTree.Tests.GitHubSamples;

namespace LlamaTree.Tests;

/// <summary>
/// Linking a pull request to the right repository and branch: the repository from the checkout's own git
/// configuration, once that is trusted; the pull request from an address the person pastes or from the ones GitHub
/// lists for the branch; and every fact a link stands on read from GitHub and checked before anything is offered for
/// confirmation. Each way of not finding one is an outcome of its own, and only one found carries a link. In the
/// non-parallel collection because the trust store is the process's.
/// </summary>
[Collection(nameof(GitUndoTests))]
public sealed class EngineeringGitHubLinkTests : IDisposable
{
    private readonly TempRepo repo = new();
    private readonly RepoTrustStore previousStore = RepoTrust.Store;
    private readonly FakeCredentials credentials = new();

    public EngineeringGitHubLinkTests()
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

    /// <summary>The checkout's origin is this repository on GitHub. Nothing is fetched: only its address is kept.</summary>
    private void Origin(string ownerAndRepo)
    {
        repo.Git("remote", "add", "origin", $"https://github.com/{ownerAndRepo}.git");
        // As after git push -u origin: the two branches these tests ask about have their upstream there, and git has its record of them there.
        foreach (var branch in new[] { "main", "fix" }) Pushed(repo, branch, "origin");
    }

    private static void Pushed(TempRepo repo, string branch, string remote)
    {
        repo.Git("config", $"branch.{branch}.remote", remote);
        repo.Git("config", $"branch.{branch}.merge", "refs/heads/" + branch);
        repo.Git("update-ref", $"refs/remotes/{remote}/{branch}", "HEAD");
    }

    private PrLocal Local(string? branch = "main", string localRepository = "repo-identity-1", string? run = "run1") => new(repo.Root, branch, localRepository, run);

    /// <summary>Lists of open pull requests a test said nothing of are empty (a branch of the same name is also asked for in each other remote).</summary>
    private PullRequestLinker Linker(FakeGitHub github, TimeProvider? time = null)
    {
        if (github.Otherwise == null && github.Always == null) github.WithEveryOtherListEmpty();
        return new(new GitHubClient(github, credentials, time));
    }

    private static void NothingToActOn(PrResolution r)
    {
        Assert.NotEqual(PrOutcome.Found, r.Outcome);
        Assert.Null(r.Binding);
        Assert.Null(r.Link);
        Assert.False(string.IsNullOrWhiteSpace(r.Message));
        Assert.Equal(GitHubCapability.All, r.Capabilities.Select(c => c.Capability));
        Assert.DoesNotContain(r.Capabilities, c => c.State == CapabilityState.Available);
    }

    // ---- the address a person pastes ----

    [Theory]
    [InlineData("https://github.com/up/repo/pull/7", "up", "repo", 7)]
    [InlineData("  https://github.com/up/repo/pull/7/  ", "up", "repo", 7)]
    [InlineData("https://github.com/up/repo/pull/7/files", "up", "repo", 7)]
    [InlineData("https://github.com/up/repo/pull/7/commits/1111111111111111111111111111111111111111", "up", "repo", 7)]
    [InlineData("https://github.com/up/repo/pull/7/checks?check_run_id=5", "up", "repo", 7)]
    [InlineData("https://github.com/up/repo/pull/7#issuecomment-1", "up", "repo", 7)]
    [InlineData("https://github.com/Up-Org_1/My.Repo-2/pull/2147483647", "Up-Org_1", "My.Repo-2", 2147483647)]
    public void A_pull_requests_page_is_read_as_its_repository_and_number(string url, string owner, string name, int number)
    {
        var address = PullRequestLinker.ParseUrl(url)!;

        Assert.Equal(("github.com", owner, name, number), (address.Host, address.Owner, address.Repo, address.Number));
        Assert.Equal($"https://github.com/{owner}/{name}/pull/{number}", address.Url);
    }

    [Theory]
    [InlineData("")]
    [InlineData("7")]
    [InlineData("up/repo#7")]
    [InlineData("http://github.com/up/repo/pull/7")]                    // not HTTPS
    [InlineData("https://token@github.com/up/repo/pull/7")]             // nothing that carries a credential
    [InlineData("https://github.com:8443/up/repo/pull/7")]
    [InlineData("https://github.com/up/repo/pull/0")]
    [InlineData("https://github.com/up/repo/pull/07")]
    [InlineData("https://github.com/up/repo/pull/2147483648")]
    [InlineData("https://github.com/up/repo/pull/7x")]
    [InlineData("https://github.com/up/repo/pulls/7")]
    [InlineData("https://github.com/up/repo/issues/7")]
    [InlineData("https://github.com/up/repo/pull/7/../8")]
    [InlineData("https://github.com/up/%72epo/pull/7")]
    [InlineData("https://github.com/up/repo/pull/7/unknown-tab")]
    [InlineData("https://github.com/up/pull/7")]
    [InlineData("https://dev.azure.com/org/project/_git/repo/pullrequest/7")]
    [InlineData("https://github.com/up/repo/pull/7\nhttps://github.com/up/repo/pull/8")]
    public void Anything_else_is_not_a_pull_requests_page(string url) => Assert.Null(PullRequestLinker.ParseUrl(url));

    [Fact]
    public void A_page_on_another_host_is_an_address_that_is_then_not_asked()
    {
        // Its shape is a pull request's; whether the host is one requests go to is the client's list to say.
        Assert.Equal("ghe.example.com", PullRequestLinker.ParseUrl("https://GHE.example.com/up/repo/pull/7")!.Host);
    }

    // ---- the repository here ----

    [Fact]
    public async Task The_repository_is_read_from_the_checkouts_own_remote()
    {
        Origin("up/repo");
        repo.Git("remote", "add", "mine", "git@github.com:alice/repo.git");
        repo.Git("config", "branch.fix.remote", "mine");

        var origin = await PullRequestLinker.RemoteAsync(repo.Root, "main");
        var fork = await PullRequestLinker.RemoteAsync(repo.Root, "fix");
        var none = await PullRequestLinker.RemoteAsync(repo.Root, null);

        Assert.Equal((PrOutcome.Found, "github.com", "up", "repo"), (origin.Outcome, origin.Host?.Host, origin.Host?.Owner, origin.Host?.Repo));
        Assert.Equal((PrOutcome.Found, "alice", "repo"), (fork.Outcome, fork.Host?.Owner, fork.Host?.Repo));
        Assert.Equal((PrOutcome.Found, "up"), (none.Outcome, none.Host?.Owner));
    }

    [Fact]
    public async Task A_checkout_with_no_remote_has_nothing_to_link_to_and_GitHub_is_not_asked()
    {
        var github = Network();

        var remote = await PullRequestLinker.RemoteAsync(repo.Root, "main");
        var pasted = await Linker(github).FromUrlAsync(Local(), "https://github.com/up/repo/pull/7");
        var discovered = await Linker(github).DiscoverAsync(Local());

        Assert.Equal((PrOutcome.Incomplete, PrReason.NoRemote, null), (remote.Outcome, remote.Reason, remote.Host));
        Assert.Equal((PrOutcome.Incomplete, PrReason.NoRemote), (pasted.Outcome, pasted.Reason));
        Assert.Equal((PrOutcome.Incomplete, PrReason.NoRemote), (discovered.Outcome, discovered.Reason));
        NothingToActOn(pasted);
        Assert.False(discovered.KnownAbsent);   // not knowing where to ask is not knowing there is none
        Assert.Empty(github.Seen);
        Assert.Empty(credentials.Lookups);
    }

    [Theory]
    [InlineData("https://dev.azure.com/llamachant/FSSWorkflow-Core/_git/FSSWorkflow-Core", PrReason.AzureDevOps)]
    [InlineData("git@ssh.dev.azure.com:v3/llamachant/FSSWorkflow-Core/FSSWorkflow-Core", PrReason.AzureDevOps)]
    [InlineData("https://gitlab.com/group/project.git", PrReason.UnknownHost)]
    [InlineData("https://ghe.example.com/up/repo.git", PrReason.UnknownHost)]
    [InlineData("https://github.com.evil.example/up/repo.git", PrReason.UnknownHost)]
    public async Task A_remote_on_Azure_DevOps_or_any_other_host_is_unsupported_and_nothing_is_sent_anywhere(string url, string reason)
    {
        repo.Git("remote", "add", "origin", url);
        var github = Network();

        var remote = await PullRequestLinker.RemoteAsync(repo.Root, "main");
        var pasted = await Linker(github).FromUrlAsync(Local(), "https://github.com/up/repo/pull/7");
        var discovered = await Linker(github).DiscoverAsync(Local());

        Assert.Equal((PrOutcome.Unsupported, reason, null), (remote.Outcome, remote.Reason, remote.Host));
        Assert.Equal((PrOutcome.Unsupported, reason), (pasted.Outcome, pasted.Reason));
        Assert.Equal((PrOutcome.Unsupported, reason), (discovered.Outcome, discovered.Reason));
        NothingToActOn(pasted);
        NothingToActOn(discovered);
        Assert.Empty(github.Seen);
        Assert.Empty(credentials.Lookups);
    }

    [Fact]
    public async Task A_repository_whose_own_settings_are_not_trusted_is_not_read_until_it_is()
    {
        Origin("up/repo");
        repo.Git("config", "core.sshCommand", "ssh -o ProxyCommand=evil");
        RepoTrust.ClearCache();
        var github = Network();

        var untrusted = await Linker(github).FromUrlAsync(Local(), "https://github.com/up/repo/pull/7");

        Assert.Equal((PrOutcome.Incomplete, PrReason.Untrusted), (untrusted.Outcome, untrusted.Reason));
        NothingToActOn(untrusted);
        Assert.Equal((PrOutcome.Incomplete, PrReason.Untrusted), ((await Linker(github).DiscoverAsync(Local())).Outcome, (await PullRequestLinker.RemoteAsync(repo.Root, "main")).Reason));
        Assert.Empty(github.Seen);
        Assert.Empty(credentials.Lookups);

        var trust = (await RepoTrust.DescribeAsync(repo.Root))!;
        Assert.True(await RepoTrust.SetAsync(repo.Root, true, trust.Hash));
        Assert.Equal(PrOutcome.Found, (await Linker(github).FromUrlAsync(Local(), "https://github.com/up/repo/pull/7")).Outcome);

        // Its settings change: what was trusted is no longer what is there, and it is asked about again.
        repo.Git("config", "core.sshCommand", "ssh -o ProxyCommand=other");
        RepoTrust.ClearCache();
        Assert.Equal(PrReason.Untrusted, (await Linker(github).ValidateAsync(Local(), FoundLink())).Reason);
    }

    private static PrLink FoundLink() => new("github.com", Up.Node, Alice.Node, "refs/heads/main", "refs/heads/fix", "repo-identity-1", "run1", 7, "PR_kwDO7", null);

    // ---- a pasted address ----

    [Fact]
    public async Task A_pasted_pull_request_is_read_checked_and_offered_for_confirmation_with_nothing_linked()
    {
        Origin("up/repo");
        var github = Network();
        var clock = new JournalClock(new DateTime(2030, 1, 15, 9, 0, 0, DateTimeKind.Utc));

        var found = await Linker(github, clock).FromUrlAsync(Local(), "https://github.com/up/repo/pull/7/files");

        Assert.Equal((PrOutcome.Found, PrReason.Verified), (found.Outcome, found.Reason));
        var binding = found.Binding!;
        Assert.Equal(FoundLink(), binding.Link);
        Assert.Equal((PrLinkState.Confirmed, null), (binding.Link.State, binding.Link.Problem));
        Assert.Same(binding.Link, found.Link);
        Assert.Equal(new PrAddress("github.com", "up", "repo", 7), binding.Address);
        Assert.Equal((HeadA, BaseSha, "up/repo", "alice/repo", "alice"), (binding.Head, binding.Base, binding.BaseRepository, binding.HeadRepository, binding.HeadOwner));
        Assert.Equal((false, true, false, PrRelation.Base, clock.GetUtcNow()), (binding.Draft, binding.Fork, binding.HeadGone, binding.Relation, binding.ReadAt));
        Assert.Equal("Refuse a booking inside another", binding.Title);
        // What is shown names both repositories by id as well as by name, both refs in full and both commits.
        var shown = string.Join("\n", binding.Lines);
        Assert.All(new[] { "#7", "up/repo", Up.Node, "alice/repo", Alice.Node, "refs/heads/main", "refs/heads/fix", HeadA[..12], BaseSha[..12], "a fork" }, part => Assert.Contains(part, shown));

        Assert.Equal(["/repos/up/repo", "/repos/up/repo/pulls/7"], github.Paths);
        github.AssertOnlyReadsOfGitHub();
        // Reading it shows that it can be read, and nothing else.
        Assert.Equal((CapabilityState.Available, GitHubStatus.Ok), (found.Capabilities[0].State, found.Capabilities[0].Reason));
        Assert.All(found.Capabilities.Skip(1), c => Assert.Equal((CapabilityState.Unknown, CapabilityFact.NotProbed), (c.State, c.Reason)));
    }

    [Fact]
    public async Task The_same_pull_request_found_again_is_the_same_link_and_not_a_second_one()
    {
        Origin("up/repo");
        var clock = new JournalClock(new DateTime(2030, 1, 15, 9, 0, 0, DateTimeKind.Utc));
        var first = await Linker(Network(), clock).FromUrlAsync(Local(), "https://github.com/up/repo/pull/7");
        clock.Pass(TimeSpan.FromHours(3));

        // Read later, with the head moved on, the title edited and marked a draft: what it is has not changed.
        var edited = Pull(7, Alice, headSha: HeadB, title: "Edited", draft: true);
        var later = Network().On("/repos/up/repo/pulls/7", edited).On("/repos/UP/Repo", Repo(Up)).On("/repos/UP/Repo/pulls/7", edited.DeepClone());
        // Asked for by its names spelled another way, and found from the branch instead of from its page.
        var second = await Linker(later, clock).ChooseAsync(Local(), new PrAddress("github.com", "UP", "Repo", 7));
        var discovered = await Linker(later.On(OpenFrom("alice", "repo", "alice", "fix"), List()).On(OpenFrom("up", "repo", "alice", "fix"), List(Pull(7, Alice, single: false))), clock)
            .DiscoverAsync(Local("fix") with { Root = WithBranchOn("fix", "alice/repo") });
        Assert.Equal(new PrAddress("github.com", "up", "repo", 7), second.Binding!.Address);   // as GitHub spells them

        Assert.Equal(first.Link!.Fingerprint, second.Link!.Fingerprint);
        Assert.Equal(first.Link.Fingerprint, discovered.Link!.Fingerprint);
        Assert.Equal((HeadB, true, "Edited"), (second.Binding!.Head, second.Binding.Draft, second.Binding.Title));
        Assert.NotEqual(first.Binding!.ReadAt, second.Binding.ReadAt);
    }

    /// <summary>A branch here whose remote is another repository on GitHub (a fork), as a checkout of someone's pull request has it.</summary>
    private string WithBranchOn(string branch, string ownerAndRepo)
    {
        repo.Git("remote", "add", "r-" + branch, $"https://github.com/{ownerAndRepo}.git");
        Pushed(repo, branch, "r-" + branch);
        return repo.Root;
    }

    // ---- two branches of one name ----

    [Fact]
    public async Task Two_forks_with_a_branch_called_fix_are_two_pull_requests_that_are_never_taken_for_each_other()
    {
        Origin("up/repo");
        var github = Network();

        var alices = await Linker(github).FromUrlAsync(Local(), "https://github.com/up/repo/pull/7");
        var bobs = await Linker(github).FromUrlAsync(Local(), "https://github.com/up/repo/pull/9");

        Assert.Equal((PrOutcome.Found, PrOutcome.Found), (alices.Outcome, bobs.Outcome));
        Assert.Equal(("refs/heads/fix", "refs/heads/fix"), (alices.Link!.HeadRef, bobs.Link!.HeadRef));
        Assert.Equal((Up.Node, Up.Node), (alices.Link.BaseRepositoryId, bobs.Link.BaseRepositoryId));
        Assert.Equal((Alice.Node, Bob.Node), (alices.Link.HeadRepositoryId, bobs.Link.HeadRepositoryId));
        Assert.NotEqual(alices.Link.Fingerprint, bobs.Link.Fingerprint);
        Assert.Equal((HeadA, HeadB), (alices.Binding!.Head, bobs.Binding!.Head));
    }

    [Fact]
    public async Task From_a_forks_checkout_only_that_forks_fix_is_found_whatever_else_GitHub_lists_under_the_name()
    {
        Origin("up/repo");
        WithBranchOn("fix", "alice/repo");
        // GitHub's list is asked for alice's fix. Should it answer with bob's as well (the filter is by name), bob's is still not alice's.
        var both = List(Pull(9, Bob, headSha: HeadB, single: false), Pull(7, Alice, single: false));
        var github = Network().On(OpenFrom("alice", "repo", "alice", "fix"), List()).On(OpenFrom("up", "repo", "alice", "fix"), both);

        var found = await Linker(github).DiscoverAsync(Local("fix"));

        Assert.Equal(PrOutcome.Found, found.Outcome);
        Assert.Equal((7, Alice.Node, PrRelation.Head), (found.Link!.Number, found.Link.HeadRepositoryId, found.Binding!.Relation));
        // It was looked for in the fork and in the repository it was forked from; so was a branch of that name of the
        // checkout's other remote (a branch pushed by hand leaves no setting); and then it was read by its number.
        Assert.Equal(["/repos/alice/repo", "/repos/up/repo", OpenFrom("alice", "repo", "alice", "fix"), OpenFrom("up", "repo", "alice", "fix"),
            OpenFrom("alice", "repo", "up", "fix"), OpenFrom("up", "repo", "up", "fix"), "/repos/up/repo/pulls/7"], github.Paths);

        // And from bob's checkout, the same list is bob's pull request.
        WithBranchOn("bobs", "bob/repo");
        repo.Git("config", "branch.fix.remote", "r-bobs");
        repo.Git("update-ref", "refs/remotes/r-bobs/fix", "HEAD");
        // With alice's fork still a remote here, her fix would be listed beside bob's and neither taken: a checkout of bob's alone.
        Assert.Equal(PrOutcome.Ambiguous, (await Linker(github.On(OpenFrom("bob", "repo", "bob", "fix"), List()).On(OpenFrom("up", "repo", "bob", "fix"), both)).DiscoverAsync(Local("fix"))).Outcome);
        repo.Git("remote", "remove", "r-fix");
        github.On(OpenFrom("bob", "repo", "bob", "fix"), List()).On(OpenFrom("up", "repo", "bob", "fix"), both);
        var bobs = await Linker(github).DiscoverAsync(Local("fix"));
        Assert.Equal((9, Bob.Node), (bobs.Link!.Number, bobs.Link.HeadRepositoryId));
        github.AssertOnlyReadsOfGitHub();
    }

    [Fact]
    public async Task One_branch_with_two_open_pull_requests_is_ambiguous_and_both_are_listed_with_neither_chosen()
    {
        Origin("up/repo");
        WithBranchOn("fix", "alice/repo");
        var github = Network()
            .On(OpenFrom("alice", "repo", "alice", "fix"), List(Pull(3, Alice, single: false, into: Alice, title: "Into my own main")))
            .On(OpenFrom("up", "repo", "alice", "fix"), List(Pull(7, Alice, single: false), Pull(8, Alice, baseRef: "release", single: false, draft: true)));

        var result = await Linker(github).DiscoverAsync(Local("fix"));

        Assert.Equal((PrOutcome.Ambiguous, PrReason.SeveralOpen), (result.Outcome, result.Reason));
        NothingToActOn(result);
        Assert.False(result.KnownAbsent);
        Assert.Equal([3, 7, 8], result.Candidates.Select(c => c.Number).Order());
        var eight = result.Candidates.Single(c => c.Number == 8);
        Assert.Equal(("up/repo", Up.Node, "refs/heads/release", "alice/repo", Alice.Node, "refs/heads/fix", true), (eight.BaseRepository, eight.BaseRepositoryId, eight.BaseRef, eight.HeadRepository, eight.HeadRepositoryId, eight.HeadRef, eight.Draft));
        Assert.Contains("#8", eight.Text);
        Assert.DoesNotContain(github.Paths, p => p.Contains("/pulls/"));   // none was read as if it were the one

        // The person chooses one: that one is read and offered.
        var chosen = await Linker(github.On("/repos/up/repo/pulls/8", Pull(8, Alice, baseRef: "release", draft: true))).ChooseAsync(Local("fix"), eight.Address);
        Assert.Equal((PrOutcome.Found, 8, "refs/heads/release", true), (chosen.Outcome, chosen.Link!.Number, chosen.Link.BaseRef, chosen.Binding!.Draft));
    }

    [Fact]
    public async Task A_branch_with_no_open_pull_request_is_known_to_have_none_only_when_every_list_was_read_whole()
    {
        Origin("up/repo");
        WithBranchOn("fix", "alice/repo");
        var github = Network().On(OpenFrom("alice", "repo", "alice", "fix"), List()).On(OpenFrom("up", "repo", "alice", "fix"), List());

        var absent = await Linker(github).DiscoverAsync(Local("fix"));
        Assert.Equal((PrOutcome.Absent, PrReason.NoneOpen, true), (absent.Outcome, absent.Reason, absent.KnownAbsent));
        NothingToActOn(absent);

        // The list of the repository it was forked from can't be read: there may be one there.
        var hidden = await Linker(github.On(OpenFrom("up", "repo", "alice", "fix"), HttpStatusCode.NotFound)).DiscoverAsync(Local("fix"));
        Assert.Equal((PrOutcome.AccessUnknown, false), (hidden.Outcome, hidden.KnownAbsent));

        // A list that goes on past what was read doesn't show there is one, or only one.
        var cut = await Linker(github.On(OpenFrom("up", "repo", "alice", "fix"), _ => FakeGitHub.Answer(List(Pull(7, Alice, single: false)).ToJsonString(), HttpStatusCode.OK, ("Link", "<https://api.github.com/x?page=2>; rel=\"next\""))))
            .DiscoverAsync(Local("fix"));
        Assert.Equal((PrOutcome.Incomplete, PrReason.Truncated, false), (cut.Outcome, cut.Reason, cut.KnownAbsent));
        NothingToActOn(cut);

        // And with no branch to ask about, nothing is asked.
        repo.Git("checkout", "-q", "--detach");
        var before = github.Seen.Count;
        var detached = await Linker(github).DiscoverAsync(Local(null));
        Assert.Equal((PrOutcome.Incomplete, PrReason.NoBranch, before), (detached.Outcome, detached.Reason, github.Seen.Count));
    }

    // ---- what GitHub won't say ----

    [Fact]
    public async Task A_repository_GitHub_answers_404_for_may_be_private_and_is_not_said_to_have_no_pull_request()
    {
        Origin("up/secret");
        var github = new FakeGitHub();

        var pasted = await Linker(github).FromUrlAsync(Local(), "https://github.com/up/secret/pull/7");
        var discovered = await Linker(github).DiscoverAsync(Local());

        Assert.Equal((PrOutcome.AccessUnknown, PrReason.NotVisible, false), (pasted.Outcome, pasted.Reason, pasted.KnownAbsent));
        Assert.Equal((PrOutcome.AccessUnknown, PrReason.NotVisible, false), (discovered.Outcome, discovered.Reason, discovered.KnownAbsent));
        NothingToActOn(pasted);
        NothingToActOn(discovered);
        Assert.Contains("private", pasted.Message);
        Assert.Equal((CapabilityState.Unknown, GitHubStatus.NotFound), (pasted.Capabilities[0].State, pasted.Capabilities[0].Reason));
    }

    [Fact]
    public async Task A_number_GitHub_answers_404_for_is_absent_only_if_the_repositorys_pull_requests_can_be_read()
    {
        Origin("up/repo");
        var github = Network();

        var absent = await Linker(github).FromUrlAsync(Local(), "https://github.com/up/repo/pull/4000");
        // That number is not there. That says nothing of whether the branch has a pull request: it is not "known absent".
        Assert.Equal((PrOutcome.Absent, PrReason.NoSuchNumber, false), (absent.Outcome, absent.Reason, absent.KnownAbsent));
        Assert.Equal(["/repos/up/repo", "/repos/up/repo/pulls/4000", "/repos/up/repo/pulls?state=all&per_page=1"], github.Paths);

        // The repository shows, its pull requests don't: a credential that may read the one and not the other.
        var hidden = await Linker(Network().On("/repos/up/repo/pulls?state=all&per_page=1", HttpStatusCode.NotFound)).FromUrlAsync(Local(), "https://github.com/up/repo/pull/4000");
        Assert.Equal((PrOutcome.AccessUnknown, PrReason.NotVisible, false), (hidden.Outcome, hidden.Reason, hidden.KnownAbsent));
        NothingToActOn(hidden);
    }

    [Fact]
    public async Task A_401_is_an_access_problem_and_the_credential_is_forgotten()
    {
        Origin("up/repo");
        var github = new FakeGitHub().On("/repos/up/repo", HttpStatusCode.Unauthorized);

        var result = await Linker(github).FromUrlAsync(Local(), "https://github.com/up/repo/pull/7");

        Assert.Equal((PrOutcome.AccessUnknown, PrReason.CredentialRejected, false), (result.Outcome, result.Reason, result.KnownAbsent));
        NothingToActOn(result);
        Assert.Single(credentials.Forgotten);
        Assert.Single(github.Seen);   // nothing more is asked with a credential that was turned down
        Assert.Equal((GitHubCapability.MetadataRead, CapabilityState.Denied, GitHubStatus.Unauthorized), (result.Capabilities[0].Capability, result.Capabilities[0].State, result.Capabilities[0].Reason));
        Assert.All(result.Capabilities.Skip(1), c => Assert.Equal(CapabilityState.Unknown, c.State));

        var forbidden = await Linker(new FakeGitHub().On("/repos/up/repo", HttpStatusCode.Forbidden)).DiscoverAsync(Local());
        Assert.Equal((PrOutcome.AccessUnknown, PrReason.Refused, CapabilityState.Denied), (forbidden.Outcome, forbidden.Reason, forbidden.Capabilities[0].State));
    }

    [Fact]
    public async Task No_answer_a_failing_GitHub_and_a_rate_limit_are_each_their_own_outcome()
    {
        Origin("up/repo");
        var clock = new JournalClock(new DateTime(2030, 1, 15, 9, 0, 0, DateTimeKind.Utc));
        var url = "https://github.com/up/repo/pull/7";

        var offline = await Linker(new FakeGitHub { Always = (_, _) => throw new HttpRequestException("No such host is known.") }).FromUrlAsync(Local(), url);
        var failing = await Linker(Network().On("/repos/up/repo/pulls/7", HttpStatusCode.ServiceUnavailable)).FromUrlAsync(Local(), url);
        var limited = await Linker(Network().On("/repos/up/repo/pulls/7", HttpStatusCode.TooManyRequests, ("retry-after", "120")), clock).FromUrlAsync(Local(), url);
        var discovering = await Linker(new FakeGitHub { Always = (_, _) => throw new HttpRequestException("No such host is known.") }).DiscoverAsync(Local());

        Assert.Equal((PrOutcome.Offline, PrReason.NoAnswer), (offline.Outcome, offline.Reason));
        Assert.Equal((PrOutcome.Offline, PrReason.ServerError), (failing.Outcome, failing.Reason));
        Assert.Equal((PrOutcome.RateLimited, PrReason.RateLimit, clock.GetUtcNow().AddMinutes(2)), (limited.Outcome, limited.Reason, limited.ResetAt));
        Assert.Equal(PrOutcome.Offline, discovering.Outcome);
        Assert.All(new[] { offline, failing, limited, discovering }, r =>
        {
            NothingToActOn(r);
            Assert.False(r.KnownAbsent);
        });
    }

    [Fact]
    public void Only_a_pull_request_that_was_found_carries_a_link_so_nothing_else_can_start_a_repair_or_a_second_link()
    {
        // The outcomes other than found are made without a binding, and found is made only with one.
        foreach (var outcome in PrOutcome.All.Where(o => o != PrOutcome.Found))
        {
            var not = PrResolution.Not(outcome, PrReason.Unread, "why");
            NothingToActOn(not);
            Assert.False(not.KnownAbsent);
        }
        Assert.Throws<ArgumentException>(() => PrResolution.Not(PrOutcome.Found, PrReason.Verified, "found"));
        Assert.Throws<ArgumentException>(() => PrResolution.Not("maybe", PrReason.Unread, "?"));

        // A binding whose link is not whole, or has no number read back, is not found either.
        var binding = new PrBinding(FoundLink(), new PrAddress("github.com", "up", "repo", 7), "t", HeadA, BaseSha, "up/repo", "alice/repo", "alice", false, true, PrRelation.Base, DateTimeOffset.UnixEpoch);
        Assert.Equal(PrOutcome.Found, PrResolution.Found(binding).Outcome);
        NothingToActOn(PrResolution.Found(binding with { Link = FoundLink() with { HeadRef = "fix" } }));
        NothingToActOn(PrResolution.Found(binding with { Link = FoundLink() with { Number = null, NodeId = null, PendingOperation = "operation-2" } }));
        Assert.Equal(PrReason.LocalIdentity, PrResolution.Found(binding with { Link = FoundLink() with { LocalRepository = @"C:\my repos\thing" } }).Reason);
    }

    [Fact]
    public async Task What_was_found_links_a_run_when_the_person_confirms_it_and_no_other_outcome_makes_a_command_at_all()
    {
        Origin("up/repo");
        WithBranchOn("fix", "alice/repo");
        var url = "https://github.com/up/repo/pull/7";
        var found = await Linker(Network()).FromUrlAsync(Local(), url);
        await using var run = new EngineeringCoordinator(Journals.NewRun(), Journals.Scheduler());
        Journals.Ok(await run.SendAsync(new SubmitPlan("p1", 0, Journals.Plan("a"))));

        // Finding it linked nothing. The person's yes is a command of the person's, naming the link by its fingerprint.
        Assert.Null(run.Run.References);
        var confirmation = found.Confirmation("link-1", 0)!;
        Assert.Equal((ReferenceActor.Person, found.Link!.Fingerprint, null), (confirmation.Actor, confirmation.Link, confirmation.Replaces));
        Journals.Ok(await run.SendAsync(confirmation));
        Assert.Equal((found.Link.Fingerprint, 1), (run.Run.References!.Link, run.Run.References.Revision));

        // Found again and confirmed again, it is the link the run has: not a second one.
        var again = await Linker(Network()).FromUrlAsync(Local(), url);
        Assert.True(Journals.Ok(await run.SendAsync(again.Confirmation("link-2", 1, found.Link.Fingerprint)!)).Replayed);
        Assert.Equal((found.Link.Fingerprint, 1), (run.Run.References.Link, run.Run.References.Revision));

        // Private, ambiguous, offline: nothing to confirm, so nothing to send. The run stays linked as it was (a command with no link would unlink it).
        var hidden = await Linker(new FakeGitHub()).FromUrlAsync(Local(), url);
        var offline = await Linker(new FakeGitHub { Always = (_, _) => throw new HttpRequestException("No such host is known.") }).FromUrlAsync(Local(), url);
        var several = await Linker(Network().On(OpenFrom("alice", "repo", "alice", "fix"), List()).On(OpenFrom("up", "repo", "alice", "fix"), List(Pull(7, Alice, single: false), Pull(8, Alice, baseRef: "release", single: false))))
            .DiscoverAsync(Local("fix"));
        Assert.Equal((PrOutcome.AccessUnknown, PrOutcome.Offline, PrOutcome.Ambiguous), (hidden.Outcome, offline.Outcome, several.Outcome));
        Assert.All(new[] { hidden, offline, several }, r => Assert.Null(r.Confirmation("link-3", 1, found.Link.Fingerprint)));
        Assert.Equal((found.Link.Fingerprint, 1), (run.Run.References.Link, run.Run.References.Revision));
    }

    // ---- what doesn't agree ----

    [Fact]
    public async Task A_repository_that_answers_a_redirect_was_renamed_or_moved_and_is_validated_again_not_followed()
    {
        Origin("up/repo");
        var github = new FakeGitHub().On("/repos/up/repo", HttpStatusCode.MovedPermanently, ("Location", "https://api.github.com/repositories/101"));

        var result = await Linker(github).FromUrlAsync(Local(), "https://github.com/up/repo/pull/7");

        Assert.Equal((PrOutcome.Incomplete, PrReason.Redirected), (result.Outcome, result.Reason));
        NothingToActOn(result);
        Assert.Single(github.Seen);
    }

    [Fact]
    public async Task A_repository_that_is_not_the_one_named_is_never_accepted_by_its_name()
    {
        Origin("up/repo");
        var url = "https://github.com/up/repo/pull/7";

        // The name now answers for another repository (the first was renamed away and the name taken again): the pull request there is into another id.
        var replaced = Pull(7, Alice);
        replaced["base"]!["repo"]!["node_id"] = "R_kgDOSomethingElse";
        var other = await Linker(Network().On("/repos/up/repo/pulls/7", replaced)).FromUrlAsync(Local(), url);
        Assert.Equal((PrOutcome.Incomplete, PrReason.RepositoryChanged), (other.Outcome, other.Reason));
        NothingToActOn(other);

        // The repository answers under another name than it was asked by.
        var renamed = Repo(Up);
        (renamed["name"], renamed["full_name"]) = ("renamed", "up/renamed");
        var moved = await Linker(Network().On("/repos/up/repo", renamed)).FromUrlAsync(Local(), url);
        Assert.Equal((PrOutcome.Incomplete, PrReason.RepositoryChanged), (moved.Outcome, moved.Reason));

        // The pull request's own page is somewhere else, or is another number's.
        foreach (var page in new[] { "https://evil.example/up/repo/pull/7", "https://github.com/up/repo/pull/8", "https://github.com/else/repo/pull/7", "http://github.com/up/repo/pull/7" })
        {
            var elsewhere = Pull(7, Alice);
            elsewhere["html_url"] = page;
            var result = await Linker(Network().On("/repos/up/repo/pulls/7", elsewhere)).FromUrlAsync(Local(), url);
            Assert.Equal((PrOutcome.Incomplete, PrReason.Unread), (result.Outcome, result.Reason));
            NothingToActOn(result);
        }
    }

    [Theory]
    [InlineData("head", "sha", "1111111")]                  // a commit by its full id only
    [InlineData("base", "sha", "")]
    [InlineData("head", "ref", "a..b")]
    [InlineData("base", "ref", "with space")]
    public async Task A_pull_request_whose_commits_or_refs_are_not_whole_is_not_offered(string side, string property, string value)
    {
        Origin("up/repo");
        var pull = Pull(7, Alice);
        pull[side]![property] = value;

        var result = await Linker(Network().On("/repos/up/repo/pulls/7", pull)).FromUrlAsync(Local(), "https://github.com/up/repo/pull/7");

        Assert.Equal(PrOutcome.Incomplete, result.Outcome);
        NothingToActOn(result);
    }

    [Theory]
    [InlineData("closed", false)]
    [InlineData("closed", true)]
    [InlineData("open", true)]
    [InlineData("locked", false)]
    public async Task A_pull_request_that_is_not_open_is_shown_and_not_linked(string state, bool merged)
    {
        Origin("up/repo");

        var result = await Linker(Network().On("/repos/up/repo/pulls/7", Pull(7, Alice, state: state, merged: merged))).FromUrlAsync(Local(), "https://github.com/up/repo/pull/7");

        Assert.Equal((PrOutcome.Unsupported, PrReason.NotOpen), (result.Outcome, result.Reason));
        NothingToActOn(result);
        Assert.False(result.KnownAbsent);
        Assert.Equal(7, Assert.Single(result.Candidates).Number);
    }

    [Fact]
    public async Task A_pull_request_whose_fork_is_gone_can_still_be_read_and_names_no_head_repository()
    {
        Origin("up/repo");
        var github = Network().On("/repos/up/repo/pulls/11", Pull(11, null, headOwner: "carol"));

        var found = await Linker(github).FromUrlAsync(Local(), "https://github.com/up/repo/pull/11");

        Assert.Equal(PrOutcome.Found, found.Outcome);
        Assert.Equal((null, null, "carol", true, true), (found.Link!.HeadRepositoryId, found.Binding!.HeadRepository, found.Binding.HeadOwner, found.Binding.Fork, found.Binding.HeadGone));
        Assert.Null(found.Link.Problem);
        Assert.Contains("gone", string.Join("\n", found.Binding.Lines));
    }

    [Fact]
    public async Task A_pull_request_is_linked_only_from_a_checkout_of_a_repository_it_belongs_to()
    {
        var url = "https://github.com/up/repo/pull/7";

        // From the fork it is from, and from another fork of the repository it is into.
        Origin("alice/repo");
        var mine = await Linker(Network()).FromUrlAsync(Local(), url);
        Assert.Equal((PrOutcome.Found, PrRelation.Head, Alice.Node), (mine.Outcome, mine.Binding!.Relation, mine.Link!.HeadRepositoryId));

        repo.Git("remote", "set-url", "origin", "https://github.com/bob/repo.git");
        var someoneElses = await Linker(Network()).FromUrlAsync(Local(), url);
        Assert.Equal((PrOutcome.Found, PrRelation.Fork), (someoneElses.Outcome, someoneElses.Binding!.Relation));
        Assert.Contains("someone else's", string.Join("\n", someoneElses.Binding.Lines));

        // From a checkout of something else altogether, it is not: whatever the address says.
        repo.Git("remote", "set-url", "origin", "https://github.com/other/thing.git");
        var unrelated = await Linker(Network()).FromUrlAsync(Local(), url);
        Assert.Equal((PrOutcome.Unsupported, PrReason.OtherRepository), (unrelated.Outcome, unrelated.Reason));
        NothingToActOn(unrelated);
    }

    [Theory]
    [InlineData("https://ghe.example.com/up/repo/pull/7", PrReason.HostNotAllowed)]
    [InlineData("https://github.com/up/repo/issues/7", PrReason.NotPullRequestUrl)]
    [InlineData("https://dev.azure.com/org/project/_git/repo/pullrequest/7", PrReason.NotPullRequestUrl)]
    [InlineData("fix", PrReason.NotPullRequestUrl)]
    public async Task An_address_on_a_host_that_is_not_asked_or_of_something_else_is_unsupported_and_sends_nothing(string url, string reason)
    {
        Origin("up/repo");
        var github = Network();

        var result = await Linker(github).FromUrlAsync(Local(), url);

        Assert.Equal((PrOutcome.Unsupported, reason), (result.Outcome, result.Reason));
        NothingToActOn(result);
        Assert.Empty(github.Seen);
        Assert.Empty(credentials.Lookups);
    }

    [Fact]
    public async Task A_repository_here_that_is_not_named_by_an_id_makes_no_link()
    {
        Origin("up/repo");

        var result = await Linker(Network()).FromUrlAsync(Local(localRepository: @"C:\my repos\thing"), "https://github.com/up/repo/pull/7");

        Assert.Equal((PrOutcome.Incomplete, PrReason.LocalIdentity), (result.Outcome, result.Reason));
        NothingToActOn(result);
    }

    // ---- links that are there already ----

    [Fact]
    public async Task A_link_kept_before_still_holds_when_GitHub_says_the_same_of_it()
    {
        // The link every other test of the facts reads, as it was kept.
        var kept = FactFixtures.Link();
        (long, string, string, string) up = (1, kept.BaseRepositoryId, "up", "repo"), fork = (2, kept.HeadRepositoryId!, "alice", "repo");
        Origin("alice/repo");
        var github = new FakeGitHub().On("/repos/alice/repo", Repo(fork, up)).On("/repos/up/repo", Repo(up)).On("/repos/up/repo/pulls/12", Pull(12, fork, into: up));
        github.On("/repos/up/repo/pulls/12", _ => { var p = Pull(12, fork, into: up); p["node_id"] = kept.NodeId; return FakeGitHub.Answer(p.ToJsonString()); });

        var held = await Linker(github).ValidateAsync(Local(), kept);

        Assert.Equal(PrOutcome.Found, held.Outcome);
        Assert.Equal(kept, held.Link);
        Assert.Equal(kept.Fingerprint, held.Link!.Fingerprint);
        Assert.Equal((new PrAddress("github.com", "up", "repo", 12), PrRelation.Head), (held.Binding!.Address, held.Binding.Relation));
        github.AssertOnlyReadsOfGitHub();
    }

    [Fact]
    public async Task A_link_whose_repository_or_pull_request_is_no_longer_the_one_it_names_needs_validating_again()
    {
        Origin("up/repo");
        var link = FoundLink();
        async Task<PrResolution> Validated(FakeGitHub github, PrLink? of = null) => await Linker(github).ValidateAsync(Local(), of ?? link);

        Assert.Equal(PrOutcome.Found, (await Validated(Network())).Outcome);

        // The name the checkout has now answers for a repository with another id: renamed, moved, or deleted and made again.
        var remade = Repo(Up);
        remade["node_id"] = "R_kgDORemade";
        var repository = await Validated(Network().On("/repos/up/repo", remade));
        Assert.Equal((PrOutcome.Incomplete, PrReason.RepositoryChanged), (repository.Outcome, repository.Reason));
        NothingToActOn(repository);

        // The number is now another pull request (its own id differs), is from another repository, or is into another branch.
        var another = Pull(7, Alice);
        another["node_id"] = "PR_kwDOAnother";
        Assert.Equal(PrReason.PullRequestChanged, (await Validated(Network().On("/repos/up/repo/pulls/7", another))).Reason);
        Assert.Equal(PrReason.PullRequestChanged, (await Validated(Network().On("/repos/up/repo/pulls/7", Pull(7, Bob)))).Reason);
        Assert.Equal(PrReason.PullRequestChanged, (await Validated(Network().On("/repos/up/repo/pulls/7", Pull(7, Alice, baseRef: "release")))).Reason);
        Assert.Equal(PrReason.PullRequestChanged, (await Validated(Network().On("/repos/up/repo/pulls/7", Pull(7, null)))).Reason);   // the fork was deleted since

        // Gone, or not to be seen: not known to be absent. Closed: said so.
        Assert.Equal(PrOutcome.AccessUnknown, (await Validated(new FakeGitHub())).Outcome);
        Assert.Equal((PrOutcome.Unsupported, PrReason.NotOpen), ((await Validated(Network().On("/repos/up/repo/pulls/7", Pull(7, Alice, state: "closed")))).Outcome, (await Validated(Network().On("/repos/up/repo/pulls/7", Pull(7, Alice, merged: true)))).Reason));

        // A link for another host, a pending one, or one that is not whole is not asked about at all.
        var github = Network();
        Assert.Equal(PrReason.HostNotAllowed, (await Validated(github, link with { Host = "ghe.example.com" })).Reason);
        Assert.Equal(PrReason.NotPending, (await Linker(github).ConfirmAsync(Local(), link, 7)).Reason);
        Assert.Equal(PrOutcome.Incomplete, (await Validated(github, link with { BaseRef = "main" })).Outcome);
        Assert.Equal(PrReason.LocalIdentity, (await Validated(github, link with { LocalRepository = "another-checkout" })).Reason);
        Assert.Empty(github.Seen);
    }

    [Fact]
    public async Task A_draft_that_was_made_is_confirmed_only_as_the_pull_request_the_pending_link_was_for()
    {
        var pending = FactFixtures.Link(FactFixtures.PendingLink);
        (long, string, string, string) up = (1, pending.BaseRepositoryId, "up", "repo");
        Origin("up/repo");
        FakeGitHub Hosted(JsonObject pull) => new FakeGitHub().On("/repos/up/repo", Repo(up)).On("/repos/up/repo/pulls/12", pull);

        var confirmed = await Linker(Hosted(Pull(12, up, headRef: "booking-overlap", into: up, draft: true))).ConfirmAsync(Local(), pending, 12);

        Assert.Equal(PrOutcome.Found, confirmed.Outcome);
        Assert.Equal(pending.Confirm(12, "PR_kwDO12"), confirmed.Link);
        Assert.Equal((PrLinkState.Confirmed, "operation-2"), (confirmed.Link!.State, confirmed.Link.PendingOperation));
        Assert.NotEqual(pending.Fingerprint, confirmed.Link.Fingerprint);

        // Number 12 is from another branch, or another repository: it is not the draft that was asked for.
        var wrongBranch = await Linker(Hosted(Pull(12, up, headRef: "fix", into: up))).ConfirmAsync(Local(), pending, 12);
        var wrongHead = await Linker(Hosted(Pull(12, Alice, headRef: "booking-overlap", into: up))).ConfirmAsync(Local(), pending, 12);
        Assert.Equal((PrReason.PullRequestChanged, PrReason.PullRequestChanged), (wrongBranch.Reason, wrongHead.Reason));
        NothingToActOn(wrongBranch);
        NothingToActOn(wrongHead);
        Assert.Equal(PrOutcome.Absent, (await Linker(Hosted(Pull(12, up, into: up)).On("/repos/up/repo/pulls?state=all&per_page=1", List())).ConfirmAsync(Local(), pending, 13)).Outcome);
    }

    // ---- what may be done ----

    [Fact]
    public async Task Each_capability_is_found_out_by_itself_and_reading_never_shows_that_anything_may_be_written()
    {
        Origin("up/repo");
        var github = Network();
        var binding = (await Linker(github).FromUrlAsync(Local(), "https://github.com/up/repo/pull/7")).Binding!;
        string checks = $"/repos/up/repo/commits/{HeadA}/check-runs?per_page=1", actions = $"/repos/up/repo/actions/runs?head_sha={HeadA}&per_page=1", reviews = "/repos/up/repo/pulls/7/reviews?per_page=1";
        JsonObject none = new() { ["total_count"] = 0 };
        async Task<Dictionary<string, CapabilityFact>> Probed(FakeGitHub g) => (await Linker(g).ProbeAsync(Local(), binding)).ToDictionary(c => c.Capability);

        // Everything that is read can be read: nothing that writes is known.
        var all = await Probed(Network().On(checks, none.DeepClone()).On(actions, none.DeepClone()).On(reviews, new JsonArray()));
        Assert.Equal(GitHubCapability.All, all.Keys);
        Assert.All(GitHubCapability.Reads, c => Assert.Equal(CapabilityState.Available, all[c].State));
        Assert.All(GitHubCapability.All.Except(GitHubCapability.Reads), c => Assert.Equal((CapabilityState.Unknown, CapabilityFact.NotProbed), (all[c].State, all[c].Reason)));

        // Checks are refused, reviews are read, the pull request is read: three answers, none taken from another.
        var mixed = Network().On(checks, HttpStatusCode.Forbidden).On(actions, none.DeepClone()).On(reviews, new JsonArray());
        var some = await Probed(mixed);
        Assert.Equal((CapabilityState.Available, CapabilityState.Denied, GitHubStatus.Forbidden, CapabilityState.Available), (some[GitHubCapability.MetadataRead].State, some[GitHubCapability.ChecksRead].State, some[GitHubCapability.ChecksRead].Reason, some[GitHubCapability.ReviewRead].State));
        // The repository first: that the checkout still reaches it, by its id.
        Assert.Equal(["/repos/up/repo", "/repos/up/repo/pulls/7", checks, actions, reviews], mixed.Paths);
        mixed.AssertOnlyReadsOfGitHub();

        // Checks are read and Actions runs are not: the one capability is not there, and says which half.
        var half = await Probed(Network().On(checks, none.DeepClone()).On(actions, HttpStatusCode.Forbidden).On(reviews, new JsonArray()));
        Assert.Equal(CapabilityState.Denied, half[GitHubCapability.ChecksRead].State);
        Assert.Contains("Actions", half[GitHubCapability.ChecksRead].Message);

        // Not found, asked too often and no answer tell nothing: unknown, each with why.
        var told = await Probed(Network().On(checks, HttpStatusCode.NotFound).On(reviews, HttpStatusCode.TooManyRequests).On("/repos/up/repo/pulls/7", HttpStatusCode.BadGateway));
        Assert.Equal((CapabilityState.Unknown, GitHubStatus.ServerError), (told[GitHubCapability.MetadataRead].State, told[GitHubCapability.MetadataRead].Reason));
        Assert.Equal((CapabilityState.Unknown, GitHubStatus.NotFound), (told[GitHubCapability.ChecksRead].State, told[GitHubCapability.ChecksRead].Reason));
        Assert.Equal((CapabilityState.Unknown, GitHubStatus.RateLimited), (told[GitHubCapability.ReviewRead].State, told[GitHubCapability.ReviewRead].Reason));
        Assert.All(GitHubCapability.All.Except(GitHubCapability.Reads), c => Assert.Equal(CapabilityState.Unknown, told[c].State));
    }

    // ---- the credential ----

    [Fact]
    public async Task The_credential_is_in_nothing_that_looking_for_a_pull_request_gives_back()
    {
        Origin("up/repo");
        WithBranchOn("fix", "alice/repo");
        var said = new List<object?>();
        // Each GitHub here repeats the Authorization header it was sent wherever text is read from.
        FakeGitHub Echoing(Func<string, FakeGitHub, FakeGitHub> with)
        {
            var github = Network();
            github.Always = (request, ct) =>
            {
                var sent = request.Headers.Authorization!.ToString();
                var routed = with(sent, Network().On(OpenFrom("alice", "repo", "alice", "fix"), List()));
                routed.Always = null;
                routed.WithEveryOtherListEmpty();
                return new HttpMessageInvoker(routed).SendAsync(new HttpRequestMessage(request.Method, request.RequestUri), ct);
            };
            return github;
        }
        var url = "https://github.com/up/repo/pull/7";
        var scenarios = new Func<string, FakeGitHub, FakeGitHub>[]
        {
            (sent, g) => g.On("/repos/up/repo/pulls/7", Pull(7, Alice, title: "t " + sent)).On(OpenFrom("up", "repo", "alice", "fix"), List(Pull(7, Alice, title: sent, single: false), Pull(8, Alice, title: sent, baseRef: "release", single: false))),
            (sent, g) => g.On("/repos/up/repo", _ => FakeGitHub.Answer("{\"message\":\"" + sent + "\"}", HttpStatusCode.Unauthorized)),
            (sent, g) => g.On("/repos/up/repo", _ => FakeGitHub.Answer("{\"message\":\"" + sent + "\"}", HttpStatusCode.NotFound)),
            (sent, g) => g.On("/repos/up/repo", _ => FakeGitHub.Answer(sent, HttpStatusCode.Found, ("Location", "https://evil.example/" + sent.Replace(' ', '/')))),
            (sent, g) => g.On("/repos/up/repo", _ => FakeGitHub.Answer(sent, HttpStatusCode.TooManyRequests, ("retry-after", sent))),
            (sent, g) => g.On("/repos/up/repo", _ => FakeGitHub.Answer("{\"node_id\":\"" + sent + "\"")),
            (sent, g) => g.On("/repos/up/repo", _ => throw new HttpRequestException("Connection failed while sending " + sent)),
            (sent, g) => g.On("/repos/up/repo/pulls/7", Pull(7, Alice, headRef: sent, state: "closed")),
            (sent, g) => { var p = Pull(7, Alice); p["html_url"] = "https://github.com/up/repo/pull/7?" + sent; return g.On("/repos/up/repo/pulls/7", p); },
        };
        foreach (var scenario in scenarios)
        {
            var github = Echoing(scenario);
            var pasted = await Linker(github).FromUrlAsync(Local(), url);
            said.Add(pasted);
            said.Add(await Linker(github).DiscoverAsync(Local("fix")));
            said.Add(await Linker(github).ValidateAsync(Local(), FoundLink()));
            if (pasted.Binding is { } binding)
            {
                said.Add(binding.Lines);
                said.Add(await Linker(github).ProbeAsync(Local(), binding));
            }
            Assert.NotEmpty(github.Seen);
            Assert.All(github.Seen, s => Assert.Equal("Bearer " + FakeCredentials.Token, s.Authorization));
            github.AssertOnlyReadsOfGitHub();
        }
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        said.Add(await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Linker(Network()).FromUrlAsync(Local(), url, stop.Token)));

        var everything = Everything([.. said]);
        Assert.Contains(PrOutcome.Found, everything);
        Assert.Contains(PrOutcome.Ambiguous, everything);
        Assert.DoesNotContain(FakeCredentials.Token, everything);
        Assert.DoesNotContain("ghp_", everything);
    }
}
