using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using LlamaTree.Git;
using LlamaTree.Git.GitHub;
using LlamaTree.Teams.Engineering.PullRequests;
using static LlamaTree.Tests.GitHubSamples;

namespace LlamaTree.Tests;

/// <summary>
/// What the review of linking a pull request found: a branch is looked for where it is pushed, not where it is
/// fetched from; only a branch whose every list was read whole is known to have no pull request; a link that was
/// found can be validated; nothing GitHub sends is shown as it came; and nothing is asked of GitHub for a repository
/// whose trust was withdrawn. In the non-parallel collection because the trust store is the process's.
/// </summary>
[Collection(nameof(GitUndoTests))]
public sealed class EngineeringGitHubLinkReviewTests : IDisposable
{
    private readonly TempRepo repo = new();
    private readonly RepoTrustStore previousStore = RepoTrust.Store;
    private readonly FakeCredentials credentials = new();

    public EngineeringGitHubLinkReviewTests()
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

    /// <summary>A remote with git's record of the branches these tests ask about on it; on origin they have their upstream too, as after git push -u.</summary>
    private void Remote(string name, string ownerAndRepo)
    {
        repo.Git("remote", "add", name, $"https://github.com/{ownerAndRepo}.git");
        foreach (var branch in new[] { "main", "fix", "work" }) Pushed(branch, name, upstream: name == "origin" && branch != "work");
    }

    private PrLocal Local(string? branch = "main") => new(repo.Root, branch, "repo-identity-1", "run1");

    /// <summary>Lists of open pull requests a test said nothing of are empty (a branch of the same name is also asked for in each other remote).</summary>
    private PullRequestLinker Linker(FakeGitHub github)
    {
        if (github.Otherwise == null && github.Always == null) github.WithEveryOtherListEmpty();
        return new(new GitHubClient(github, credentials));
    }

    /// <summary>What a push of the branch to the remote leaves: git's record of it there (and, with <paramref name="upstream"/>, its upstream).</summary>
    private void Pushed(string branch, string remote, bool upstream = true)
    {
        if (upstream)
        {
            repo.Git("config", $"branch.{branch}.remote", remote);
            repo.Git("config", $"branch.{branch}.merge", "refs/heads/" + branch);
        }
        repo.Git("update-ref", $"refs/remotes/{remote}/{branch}", "HEAD");
    }

    /// <summary>The usual way of working on a fork: fetched from the repository the work is for, pushed to one's own.</summary>
    private void ForkedFromUpstream()
    {
        Remote("origin", "alice/repo");
        Remote("upstream", "up/repo");
        repo.Git("config", "branch.fix.remote", "upstream");
        repo.Git("config", "branch.fix.merge", "refs/heads/main");
    }

    // ---- 1: where the branch is pushed ----

    [Theory]
    [InlineData("branch.fix.pushRemote")]
    [InlineData("remote.pushDefault")]
    public async Task A_branch_fetched_from_upstream_and_pushed_to_a_fork_is_looked_for_as_the_forks_branch(string setting)
    {
        ForkedFromUpstream();
        repo.Git("config", setting, "origin");
        var github = Network().On(OpenFrom("alice", "repo", "alice", "fix"), List()).On(OpenFrom("up", "repo", "alice", "fix"), List(Pull(7, Alice, single: false)));

        var remote = await PullRequestLinker.RemoteAsync(repo.Root, "fix");
        var found = await Linker(github).DiscoverAsync(Local("fix"));

        Assert.Equal(("up", "alice", "fix", null), (remote.Host?.Owner, remote.Push?.Owner, remote.PushBranch, remote.PushReason));
        Assert.Equal((PrOutcome.Found, 7, Alice.Node, false), (found.Outcome, found.Link?.Number, found.Link?.HeadRepositoryId, found.KnownAbsent));
        // The fork's branch is what is found. A branch of upstream's own called fix is asked for too (a branch pushed there
        // by hand would leave no setting), and a pull request from it would have been listed beside this one, not taken for it.
        Assert.Equal(2, github.Paths.Count(p => p.Contains("head=alice%3Afix")));
        Assert.Equal(2, github.Paths.Count(p => p.Contains("head=up%3Afix")));
        github.AssertOnlyReadsOfGitHub();
    }

    [Fact]
    public async Task Such_a_branch_is_known_to_have_no_pull_request_only_when_the_forks_and_upstreams_lists_were_both_read_whole()
    {
        ForkedFromUpstream();
        repo.Git("config", "branch.fix.pushRemote", "origin");
        var github = Network().On(OpenFrom("alice", "repo", "alice", "fix"), List()).On(OpenFrom("up", "repo", "alice", "fix"), List());

        var absent = await Linker(github).DiscoverAsync(Local("fix"));
        Assert.Equal((PrOutcome.Absent, PrReason.NoneOpen, true), (absent.Outcome, absent.Reason, absent.KnownAbsent));
        // The branch as it is pushed, and a branch of its name of the checkout's other remote, each into both.
        Assert.Equal([OpenFrom("alice", "repo", "alice", "fix"), OpenFrom("up", "repo", "alice", "fix"), OpenFrom("alice", "repo", "up", "fix"), OpenFrom("up", "repo", "up", "fix")], github.Paths.Where(p => p.Contains("/pulls?")));
        Assert.Equal(["alice:fix", "up:fix"], absent.LookedFor);
        Assert.Equal(["alice/repo", "up/repo"], absent.LookedIn);

        var hidden = await Linker(github.On(OpenFrom("up", "repo", "alice", "fix"), HttpStatusCode.NotFound)).DiscoverAsync(Local("fix"));
        Assert.Equal((PrOutcome.AccessUnknown, false), (hidden.Outcome, hidden.KnownAbsent));
    }

    [Fact]
    public async Task The_repository_a_branch_is_fetched_from_is_looked_in_too_when_it_is_no_relation_GitHub_names()
    {
        // Pushed to a repository that is not a fork (a mirror made by hand), fetched from the one the work is for.
        Remote("origin", "other/thing");
        Remote("upstream", "up/repo");
        repo.Git("config", "branch.fix.remote", "upstream");
        repo.Git("config", "branch.fix.pushRemote", "origin");
        var github = Network().On(OpenFrom("other", "thing", "other", "fix"), List()).On(OpenFrom("up", "repo", "other", "fix"), List());

        var absent = await Linker(github).DiscoverAsync(Local("fix"));

        Assert.Equal((PrOutcome.Absent, true), (absent.Outcome, absent.KnownAbsent));
        Assert.Equal([OpenFrom("other", "thing", "other", "fix"), OpenFrom("up", "repo", "other", "fix"), OpenFrom("other", "thing", "up", "fix"), OpenFrom("up", "repo", "up", "fix")], github.Paths.Where(p => p.Contains("/pulls?")));
    }

    [Fact]
    public async Task A_branch_whose_upstream_has_another_name_is_looked_for_only_under_a_name_its_settings_settle()
    {
        Remote("origin", "alice/repo");
        repo.Git("config", "branch.work.remote", "origin");
        repo.Git("config", "branch.work.merge", "refs/heads/fix");
        var lists = Network().On(OpenFrom("alice", "repo", "alice", "work"), List()).On(OpenFrom("up", "repo", "alice", "work"), List())
            .On(OpenFrom("alice", "repo", "alice", "fix"), List()).On(OpenFrom("up", "repo", "alice", "fix"), List(Pull(7, Alice, single: false)));

        // As git pushes unless told otherwise (push.default = simple), it doesn't push this branch by itself at all. Whoever
        // pushed it named where to, and that is not known: nothing is said of the branch, least of all that it has no pull request.
        foreach (var simple in new[] { false, true })
        {
            if (simple) repo.Git("config", "push.default", "simple");
            var unknown = await PullRequestLinker.RemoteAsync(repo.Root, "work");
            Assert.Equal(("alice", null, null, PrReason.PushMapping), (unknown.Host?.Owner, unknown.Push, unknown.PushBranch, unknown.PushReason));
            var unsaid = await Linker(lists).DiscoverAsync(Local("work"));
            Assert.Equal((PrOutcome.Incomplete, PrReason.PushMapping, false), (unsaid.Outcome, unsaid.Reason, unsaid.KnownAbsent));
        }
        Assert.Empty(lists.Seen);

        // Told to push under the branch's own name, that is where it is looked for.
        repo.Git("config", "push.default", "current");
        Assert.Equal("work", (await PullRequestLinker.RemoteAsync(repo.Root, "work")).PushBranch);
        Assert.Equal((PrOutcome.Absent, true), ((await Linker(lists).DiscoverAsync(Local("work"))).Outcome, (await Linker(lists).DiscoverAsync(Local("work"))).KnownAbsent));

        repo.Git("config", "push.default", "nothing");
        Assert.Equal(PrReason.PushMapping, (await PullRequestLinker.RemoteAsync(repo.Root, "work")).PushReason);

        repo.Git("config", "push.default", "upstream");
        Assert.Equal("fix", (await PullRequestLinker.RemoteAsync(repo.Root, "work")).PushBranch);
        var found = await Linker(lists).DiscoverAsync(Local("work"));
        Assert.Equal((PrOutcome.Found, 7, "refs/heads/fix"), (found.Outcome, found.Link?.Number, found.Link?.HeadRef));
    }

    [Fact]
    public async Task Where_a_push_refspec_or_a_missing_push_remote_decides_it_nothing_is_said_of_the_branch_and_a_pasted_address_still_works()
    {
        ForkedFromUpstream();
        var github = Network();

        repo.Git("config", "remote.upstream.push", "refs/heads/*:refs/heads/mine/*");
        var mapped = await Linker(github).DiscoverAsync(Local("fix"));
        Assert.Equal((PrOutcome.Incomplete, PrReason.PushMapping, false), (mapped.Outcome, mapped.Reason, mapped.KnownAbsent));

        repo.Git("config", "--unset", "remote.upstream.push");
        repo.Git("config", "branch.fix.pushRemote", "nowhere");
        var missing = await Linker(github).DiscoverAsync(Local("fix"));
        Assert.Equal((PrOutcome.Incomplete, PrReason.NoRemote, false), (missing.Outcome, missing.Reason, missing.KnownAbsent));

        repo.Git("remote", "add", "nowhere", "https://dev.azure.com/org/project/_git/repo");
        var azure = await Linker(github).DiscoverAsync(Local("fix"));
        Assert.Equal((PrOutcome.Unsupported, PrReason.AzureDevOps, false), (azure.Outcome, azure.Reason, azure.KnownAbsent));
        Assert.Empty(github.Seen);

        Assert.Equal(PrOutcome.Found, (await Linker(github).FromUrlAsync(Local("fix"), "https://github.com/up/repo/pull/7")).Outcome);
    }

    // ---- 2: what is known to be absent ----

    [Fact]
    public async Task A_fork_that_doesnt_say_what_it_is_a_fork_of_leaves_the_branch_unknown()
    {
        Remote("origin", "alice/repo");
        var orphan = Repo(Alice);
        orphan["fork"] = true;
        var github = Network().On("/repos/alice/repo", orphan).On(OpenFrom("alice", "repo", "alice", "fix"), List());

        var result = await Linker(github).DiscoverAsync(Local("fix"));

        Assert.Equal((PrOutcome.Incomplete, PrReason.Unread, false), (result.Outcome, result.Reason, result.KnownAbsent));
        Assert.Null(result.Link);
    }

    [Fact]
    public void Only_a_branch_with_no_open_pull_request_is_known_absent_never_a_number_that_isnt_there()
    {
        Assert.True(PrResolution.NoneOpen(["alice:fix"], ["alice/repo", "up/repo"]).KnownAbsent);
        // Not without saying what was looked for and where.
        Assert.False(PrResolution.Not(PrOutcome.Absent, PrReason.NoneOpen, "none").KnownAbsent);
        Assert.Throws<ArgumentException>(() => PrResolution.NoneOpen([], ["up/repo"]));
        Assert.False(PrResolution.Not(PrOutcome.Absent, PrReason.NoSuchNumber, "no #4000").KnownAbsent);
        Assert.False(PrResolution.Not(PrOutcome.Absent, PrReason.Unread, "?").KnownAbsent);
        Assert.False(PrResolution.Not(PrOutcome.Incomplete, PrReason.NoneOpen, "?").KnownAbsent);
    }

    // ---- 3: what is found can be validated ----

    [Fact]
    public async Task Every_pull_request_that_is_found_validates_as_the_link_it_was_found_as()
    {
        // From the repository it is into; from the fork it is from; from another fork; and fetched from upstream while pushed to the fork it is from.
        var github = Network().On("/repos/alice/repo/pulls/3", Pull(3, Alice, into: Alice));
        var cases = new (string Origin, string? Upstream, string Url, string Relation)[]
        {
            ("up/repo", null, "https://github.com/up/repo/pull/7", PrRelation.Base),
            ("alice/repo", null, "https://github.com/up/repo/pull/7", PrRelation.Head),
            ("bob/repo", null, "https://github.com/up/repo/pull/7", PrRelation.Fork),
            ("alice/repo", "up/repo", "https://github.com/up/repo/pull/7", PrRelation.Base),
            ("alice/repo", "up/repo", "https://github.com/alice/repo/pull/3", PrRelation.Base),
        };
        foreach (var (origin, upstream, url, relation) in cases)
        {
            using var checkout = new TempRepo();
            checkout.Commit(("a.txt", "one\n"));
            checkout.Git("remote", "add", "origin", $"https://github.com/{origin}.git");
            if (upstream != null)
            {
                checkout.Git("remote", "add", "upstream", $"https://github.com/{upstream}.git");
                checkout.Git("config", "branch.fix.remote", "upstream");
                checkout.Git("config", "branch.fix.pushRemote", "origin");
            }
            var local = Local("fix") with { Root = checkout.Root };

            var found = await Linker(github).FromUrlAsync(local, url);
            Assert.True(found.Outcome == PrOutcome.Found, $"{origin} {url}: {found.Outcome} {found.Reason} {found.Message}");
            Assert.Equal(relation, found.Binding!.Relation);

            var validated = await Linker(github).ValidateAsync(local, found.Link!);
            Assert.True(validated.Outcome == PrOutcome.Found, $"{origin} {url}: {validated.Outcome} {validated.Reason} {validated.Message}");
            Assert.Equal(found.Link!.Fingerprint, validated.Link!.Fingerprint);
        }
    }

    [Fact]
    public async Task A_pull_request_into_a_repository_the_checkout_cant_be_traced_to_by_id_is_not_found_at_all()
    {
        // From up/repo's own branch into bob's fork of it. Validating it later would have to find bob's repository from up's, which GitHub doesn't say.
        Remote("origin", "up/repo");
        var github = Network().On("/repos/bob/repo/pulls/5", Pull(5, Up, into: Bob, headOwner: "up"));

        var result = await Linker(github).FromUrlAsync(Local(), "https://github.com/bob/repo/pull/5");

        Assert.Equal((PrOutcome.Unsupported, PrReason.OtherRepository), (result.Outcome, result.Reason));
        Assert.Null(result.Link);
    }

    // ---- 5: what is shown ----

    [Theory]
    [InlineData("head", "al\u202eice")]
    [InlineData("head", "alice\nInto evil/repo")]
    [InlineData("head", "alice bob")]
    [InlineData("base", "u\u2066p")]
    public async Task A_login_that_is_not_one_GitHub_gives_makes_the_answer_unread_and_is_shown_nowhere(string side, string login)
    {
        Remote("origin", "up/repo");
        var pull = Pull(7, Alice);
        pull[side]!["repo"]!["owner"]!["login"] = login;
        var list = Pull(7, Up, single: false);
        list[side]!["repo"]!["owner"]!["login"] = login;
        var github = Network().On("/repos/up/repo/pulls/7", pull).On(OpenFrom("up", "repo", "up", "fix"), List(list));

        var pasted = await Linker(github).FromUrlAsync(Local(), "https://github.com/up/repo/pull/7");
        var discovered = await Linker(github).DiscoverAsync(Local("fix"));

        Assert.Equal((PrOutcome.Incomplete, PrOutcome.Incomplete), (pasted.Outcome, discovered.Outcome));
        Assert.DoesNotContain(login.Replace("\n", "\\n"), Everything(pasted, discovered));
    }

    [Theory]
    [InlineData("name", "re\u202epo")]
    [InlineData("name", "repo/../x")]
    [InlineData("node_id", "R_\u202ekgDO")]
    [InlineData("node_id", "R kgDO")]
    public async Task A_repository_name_or_id_with_anything_unseen_in_it_makes_the_answer_unread(string property, string value)
    {
        Remote("origin", "up/repo");
        var pull = Pull(7, Alice);
        pull["head"]!["repo"]![property] = value;

        var pasted = await Linker(Network().On("/repos/up/repo/pulls/7", pull)).FromUrlAsync(Local(), "https://github.com/up/repo/pull/7");

        Assert.Equal(PrOutcome.Incomplete, pasted.Outcome);
        Assert.DoesNotContain(value, Everything(pasted));
    }

    [Fact]
    public async Task A_deleted_forks_owner_may_be_an_app_and_is_still_a_login()
    {
        Remote("origin", "up/repo");
        var github = Network().On("/repos/up/repo/pulls/11", Pull(11, null, headOwner: "dependabot[bot]"));

        var found = await Linker(github).FromUrlAsync(Local(), "https://github.com/up/repo/pull/11");

        Assert.Equal((PrOutcome.Found, "dependabot[bot]"), (found.Outcome, found.Binding?.HeadOwner));
    }

    [Fact]
    public void Everything_shown_of_a_binding_or_a_candidate_is_on_one_line_with_nothing_unseen_and_no_longer_than_a_limit()
    {
        var nasty = "Fix\r\nPull request #1 on evil.example \u202egnp.exe\u2066 \u0007" + new string('x', 5000);
        var link = new PrLink("github.com", Up.Node, Alice.Node, "refs/heads/main", "refs/heads/fix", "repo-identity-1", "run1", 7, "PR_kwDO7", null);
        var binding = new PrBinding(link, new PrAddress("github.com", "up", "repo", 7), nasty, HeadA, BaseSha, "up/repo\u202e", "alice/repo\n", "al\u202eice", false, true, PrRelation.Base, DateTimeOffset.UnixEpoch);
        var candidate = new PrCandidate(binding.Address, nasty, "up/repo\u202e", Up.Node, "refs/heads/main", "alice/repo\n", Alice.Node, "al\u202eice", "refs/heads/fix", false, "open\n");

        Assert.All(binding.Lines.Append(candidate.Text), line =>
        {
            Assert.DoesNotContain(line, c => char.IsControl(c) || c is >= '\u202a' and <= '\u202e' or >= '\u2066' and <= '\u2069' or '\u2028' or '\u2029' or '\u200e' or '\u200f');
            Assert.InRange(line.Length, 1, 700);
        });
    }

    [Fact]
    public async Task The_credential_is_in_nothing_shown_when_the_answer_repeats_it_escaped_or_encoded()
    {
        Remote("origin", "up/repo");
        var token = FakeCredentials.Token;
        var bytes = Encoding.UTF8.GetBytes(token);
        var forms = new Dictionary<string, string>
        {
            ["raw"] = token,
            ["JSON-escaped"] = string.Concat(token.Select(c => "\\u" + ((int)c).ToString("x4"))),
            ["partly JSON-escaped"] = "\\u0067" + token[1..],
            ["percent-encoded"] = string.Concat(bytes.Select(b => "%" + b.ToString("X2"))),
            ["partly percent-encoded"] = "%67" + token[1..],
            ["base64"] = Convert.ToBase64String(bytes),
            ["base64 inside more"] = Convert.ToBase64String(Encoding.UTF8.GetBytes("x-access-token:" + token + "\n")),
            ["base64 at another offset"] = Convert.ToBase64String(Encoding.UTF8.GetBytes(":" + token)),
            ["base64 for an address"] = Convert.ToBase64String(Encoding.UTF8.GetBytes("ab" + token + "c")).Replace('+', '-').Replace('/', '_').TrimEnd('='),
            ["hex"] = Convert.ToHexString(bytes).ToLowerInvariant(),
        };
        foreach (var (name, form) in forms)
        {
            // Put into the answer's text as it is, so that an escape stays an escape until the answer is read as JSON.
            var body = Pull(7, Alice, title: "TITLE-HERE").ToJsonString().Replace("TITLE-HERE", "leak " + form + " end");
            var listed = List(Pull(7, Up, title: "TITLE-HERE", single: false), Pull(8, Up, title: "TITLE-HERE", baseRef: "release", single: false)).ToJsonString().Replace("TITLE-HERE", form);
            var github = Network().On("/repos/up/repo/pulls/7", _ => FakeGitHub.Answer(body)).On(OpenFrom("up", "repo", "up", "fix"), _ => FakeGitHub.Answer(listed));

            var pasted = await Linker(github).FromUrlAsync(Local(), "https://github.com/up/repo/pull/7");
            var several = await Linker(github).DiscoverAsync(Local("fix"));

            Assert.True(pasted.Outcome == PrOutcome.Found && several.Outcome == PrOutcome.Ambiguous, name);
            var said = Everything(pasted, pasted.Binding!.Lines, several, several.Candidates.Select(c => c.Text).ToArray());
            Assert.True(!said.Contains(token), name + ": the credential itself");
            Assert.True(!Uri.UnescapeDataString(said).Contains(token), name + ": percent-encoded");
            Assert.True(!said.Contains(form.Replace("\\u0067", "g")) || name == "raw", name + ": as it was sent");
            Assert.True(!said.Contains(Convert.ToHexString(bytes), StringComparison.OrdinalIgnoreCase), name + ": hex");
            foreach (var pad in new[] { "", "a", "ab" })
            {
                var encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(pad + token + "zz"));
                Assert.True(!said.Contains(encoded[4..40]), name + ": base64");
            }
        }
    }

    // ---- 6: trust withdrawn ----

    [Fact]
    public async Task What_can_be_read_is_not_tried_for_a_repository_whose_trust_was_withdrawn_or_for_another_checkouts_binding()
    {
        Remote("origin", "up/repo");
        var github = Network();
        var binding = (await Linker(github).FromUrlAsync(Local(), "https://github.com/up/repo/pull/7")).Binding!;
        var before = github.Seen.Count;

        var elsewhere = await Linker(github).ProbeAsync(Local() with { LocalRepository = "another-checkout" }, binding);
        Assert.All(elsewhere, c => Assert.Equal((CapabilityState.Unknown, PrReason.LocalIdentity), (c.State, c.Reason)));

        // Its settings now name a program, and nobody has trusted that.
        repo.Git("config", "core.sshCommand", "ssh -o ProxyCommand=evil");
        RepoTrust.ClearCache();
        var untrusted = await Linker(github).ProbeAsync(Local(), binding);

        Assert.Equal(GitHubCapability.All, untrusted.Select(c => c.Capability));
        Assert.All(untrusted, c => Assert.Equal((CapabilityState.Unknown, PrReason.Untrusted), (c.State, c.Reason)));
        Assert.Equal(before, github.Seen.Count);

        var trust = (await RepoTrust.DescribeAsync(repo.Root))!;
        Assert.True(await RepoTrust.SetAsync(repo.Root, true, trust.Hash));
        Assert.Equal(CapabilityState.Available, (await Linker(github).ProbeAsync(Local(), binding))[0].State);
    }

    // ---- 7: reasons that say what happened ----

    [Fact]
    public async Task A_remote_whose_owner_is_not_a_name_LlamaTree_puts_in_an_address_says_so_and_not_that_the_host_is_wrong()
    {
        repo.Git("remote", "add", "origin", "https://github.com/dependabot[bot]/repo.git");
        var github = Network();

        var pasted = await Linker(github).FromUrlAsync(Local(), "https://github.com/up/repo/pull/7");
        var discovered = await Linker(github).DiscoverAsync(Local("fix"));

        Assert.Equal((PrOutcome.Incomplete, PrReason.NameRefused), (discovered.Outcome, discovered.Reason));
        Assert.Equal((PrOutcome.Incomplete, PrReason.NameRefused), (pasted.Outcome, pasted.Reason));
        Assert.DoesNotContain("host", discovered.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(github.Seen);
    }

    [Fact]
    public async Task A_403_that_says_nothing_of_a_limit_is_not_said_to_be_a_permission_problem()
    {
        Remote("origin", "up/repo");
        // What GitHub sends for a secondary rate limit it didn't put headers on reads the same as a refusal: its text is not taken as fact.
        var github = new FakeGitHub().On("/repos/up/repo", _ => FakeGitHub.Answer("{\"message\":\"You have exceeded a secondary rate limit.\"}", HttpStatusCode.Forbidden));

        var result = await Linker(github).FromUrlAsync(Local(), "https://github.com/up/repo/pull/7");

        Assert.Equal((PrOutcome.AccessUnknown, PrReason.Refused, false), (result.Outcome, result.Reason, result.KnownAbsent));
        Assert.Contains("too fast", result.Message);
        Assert.DoesNotContain("secondary", result.Message);
        Assert.DoesNotContain("may not read", result.Message);
    }
}
