using System.Net;
using System.Text.Json.Nodes;
using LlamaTree.Git;
using LlamaTree.Git.GitHub;
using LlamaTree.Teams.Engineering.Journal;
using LlamaTree.Teams.Engineering.PullRequests;
using static LlamaTree.Tests.GitHubSamples;
using static LlamaTree.Tests.PrScene;

namespace LlamaTree.Tests;

/// <summary>
/// What the second review of the reading found: a list whose last kept page is full is asked about again; what GitHub
/// requires beyond checks and a number of approvals is carried, and what has no place makes the policy not known; a
/// project's list that is empty or names what can't be a check is not gone by; the one question asked of the GraphQL
/// API is told by its words, not by a repository's name; one reading is of one credential; a thread longer than was
/// read is not whole; and what GitHub leaves out is not known, never empty.
/// </summary>
public partial class EngineeringGitHubSnapshotTests
{
    /// <summary>The window that reads, as pages are kept for it: the fixtures' pull request is watched in the journal, and the window holds the watcher's lease.</summary>
    private static PullRequestWatchOwner Watched(TempFolder data, JournalClock clock, bool lease = true)
    {
        var journal = Journals.Open(data, clock);
        Assert.True(journal.Watch(Link, WatchState.Watching, PrPolicy.Observe).Ok);
        var owner = new PullRequestWatchOwner(journal, "window-1");
        if (lease) Assert.Null(owner.Take());
        return owner;
    }

    private static GitHubReads ReadsAs(PrScene scene, IGitCredentials credentials, IGitHubPageStore? store = null, GitHubReadOptions? options = null) =>
        new(new GitHubClient(scene.GitHub, credentials, new JournalClock(T0)), store, options);

    /// <summary>A credential store that gives one credential so many times and then another, or none.</summary>
    private sealed class Switching(int after, string? then) : IGitCredentials
    {
        private int asked;

        public Task<string?> FindAsync(RepoHost host, CancellationToken ct = default) => Task.FromResult(Interlocked.Increment(ref asked) <= after ? FakeCredentials.Token : then);

        public void Forget(RepoHost host) { }
    }

    // ---- 2: a full last page ----

    [Fact]
    public async Task A_list_whose_last_kept_page_is_full_is_read_again_so_a_page_that_came_after_it_is_found()
    {
        var scene = new PrScene();
        var more = false;
        var conditional = 0;
        var hundred = new JsonArray([.. Enumerable.Range(1, 100).Select(i => (JsonNode)Review(800 + i, 2001, "APPROVED", HeadA))]).ToJsonString();
        // A validator of the body alone: the hundred are the same when a hundred and first review is added, and only the Link header says there is more.
        const string etag = "\"bodyonly\"";
        scene.GitHub.On($"{R}/pulls/7/reviews?per_page=100", request =>
        {
            if (request.Headers.TryGetValues("If-None-Match", out var sent) && sent.First() == etag)
            {
                conditional++;
                var same = new HttpResponseMessage(HttpStatusCode.NotModified);
                same.Headers.TryAddWithoutValidation("ETag", etag);
                return same;
            }
            return more
                ? FakeGitHub.Answer(hundred, HttpStatusCode.OK, ("ETag", etag), ("Link", $"<https://api.github.com{R}/pulls/7/reviews?per_page=100&page=2>; rel=\"next\""))
                : FakeGitHub.Answer(hundred, HttpStatusCode.OK, ("ETag", etag));
        });
        scene.GitHub.On($"{R}/pulls/7/reviews?per_page=100&page=2", _ => FakeGitHub.Answer(new JsonArray(Review(999, 2002, "CHANGES_REQUESTED", HeadA)).ToJsonString()));
        var store = new HandPageStore();
        var reads = Reads(scene, store);
        var first = await reads.ReadAsync(Request(1));
        Assert.Equal(100, Read(first).Approvals.Count);
        more = true;

        var second = await reads.ReadAsync(Request(2));

        // The full page was asked for in full, with no validator: the same number of requests as before and one for the new page.
        Assert.Equal(0, conditional);
        Assert.Equal(101, Read(second).Approvals.Count);
        Assert.Contains(second.Snapshot!.Approvals, a => a.State == PrReviewState.ChangesRequested);
        Assert.Equal(first.Requests + 1, second.Requests);
        Assert.Equal(100, GitHubEndpoints.Reviews("up", "repo", 7)!.PerPage);
        Assert.Equal(50, GitHubEndpoints.Annotations("up", "repo", 12)!.PerPage);
    }

    // ---- 3: what GitHub requires beyond checks ----

    [Fact]
    public async Task What_a_ruleset_requires_of_reviews_is_carried_and_what_may_block_a_merge_otherwise_is_said_beside_it()
    {
        var scene = new PrScene();
        scene.Route($"{R}/rules/branches/main?per_page=100", () => new JsonArray(
            new JsonObject
            {
                ["type"] = "pull_request",
                ["parameters"] = new JsonObject
                {
                    ["required_approving_review_count"] = 1, ["require_code_owner_review"] = true, ["require_last_push_approval"] = true, ["required_review_thread_resolution"] = true, ["dismiss_stale_reviews_on_push"] = true,
                    ["allowed_merge_methods"] = new JsonArray("squash"),
                },
            },
            new JsonObject { ["type"] = "update" }, new JsonObject { ["type"] = "required_signatures" }, new JsonObject { ["type"] = "required_linear_history" }, new JsonObject { ["type"] = "deletion" }));

        var reading = await Reads(scene).ReadAsync(Request());

        // Everything was read and has a place: what GitHub requires is known.
        Assert.Equal(PrSourceState.Complete, Source(Read(reading), PrSource.Policy).State);
        var policy = reading.Observation!.HostPolicy!;
        Assert.Equal((1, true, true, true, true), (policy.RequiredApprovals, policy.CodeOwnerReview, policy.LastPushApproval, policy.ThreadResolution, policy.DismissStaleReviews));
        // No check and no review, and a merge may still be refused for them: said apart, so "the checks pass" is not taken for "it would merge".
        Assert.Equal(["pull_request:allowed_merge_methods", "required_linear_history", "required_signatures", "update"], policy.MayBlockMerge.Order(StringComparer.Ordinal));
        Assert.True(policy.BlocksMergeOtherwise);
        Assert.All(new[] { "update", "required_signatures", "required_linear_history" }, type => Assert.True(GitHubRules.MayBlockMerge.Contains(type) && GitHubRules.NoCheck.Contains(type) && GitHubRules.Understood(type)));
        Assert.DoesNotContain("deletion", GitHubRules.MayBlockMerge);

        // Nothing of the kind: nothing said, and no flag.
        var plain = (await Reads(new PrScene()).ReadAsync(Request())).Observation!.HostPolicy!;
        Assert.Equal((null, null, null, null, false), (plain.CodeOwnerReview, plain.LastPushApproval, plain.ThreadResolution, plain.DismissStaleReviews, plain.BlocksMergeOtherwise));
        Assert.Empty(plain.MayBlockMerge);
    }

    [Theory]
    [InlineData("pull_request", "required_reviewers")]
    [InlineData("pull_request", "a_parameter_added_later")]
    [InlineData("required_status_checks", "a_parameter_added_later")]
    public async Task A_parameter_of_a_rule_that_has_no_place_leaves_what_GitHub_requires_unknown(string type, string parameter)
    {
        var scene = new PrScene();
        scene.Route($"{R}/rules/branches/main?per_page=100", () => new JsonArray(new JsonObject
        {
            ["type"] = type,
            ["parameters"] = type == "pull_request"
                ? new JsonObject { ["required_approving_review_count"] = 1, [parameter] = new JsonArray(new JsonObject { ["minimum_approvals"] = 1 }) }
                : new JsonObject { ["strict_required_status_checks_policy"] = false, ["do_not_enforce_on_create"] = true, [parameter] = new JsonArray(new JsonObject { ["minimum_approvals"] = 1 }) },
        }));

        var policy = Source(Read(await Reads(scene).ReadAsync(Request())), PrSource.Policy);

        Assert.Equal((PrSourceState.Unsupported, "unknownRule"), (policy.State, policy.Reason));
        Assert.Contains(type + ":" + parameter, policy.Why);

        // Turned off, empty or nothing, it asks nothing.
        foreach (var off in new JsonNode?[] { false, null, new JsonArray(), 0 })
        {
            var quiet = new PrScene();
            quiet.Route($"{R}/rules/branches/main?per_page=100", () => new JsonArray(new JsonObject { ["type"] = type, ["parameters"] = new JsonObject { [parameter] = off?.DeepClone() } }));
            Assert.Equal(PrSourceState.Complete, Source(Read(await Reads(quiet).ReadAsync(Request())), PrSource.Policy).State);
        }
    }

    [Fact]
    public async Task What_a_branchs_protection_requires_of_reviews_is_carried_the_same_way_as_a_rulesets()
    {
        JsonObject On(bool on = true) => new() { ["enabled"] = on };
        var scene = new PrScene();
        scene.Route($"{R}/branches/main", () => new JsonObject { ["name"] = "main", ["protected"] = true });
        scene.Route($"{R}/branches/main/protection", () => new JsonObject
        {
            ["url"] = "https://api.github.com/repos/up/repo/branches/main/protection",
            ["required_pull_request_reviews"] = new JsonObject
            {
                ["url"] = "https://api.github.com/x", ["required_approving_review_count"] = 2, ["require_code_owner_reviews"] = true, ["require_last_push_approval"] = true, ["dismiss_stale_reviews"] = true,
                ["dismissal_restrictions"] = new JsonObject { ["users"] = new JsonArray() }, ["bypass_pull_request_allowances"] = new JsonObject { ["users"] = new JsonArray() },
            },
            ["required_conversation_resolution"] = On(), ["required_signatures"] = On(), ["required_linear_history"] = On(), ["lock_branch"] = On(false), ["enforce_admins"] = On(),
            ["restrictions"] = new JsonObject { ["users"] = new JsonArray() },
        });

        var reading = await Reads(scene).ReadAsync(Request());

        Assert.Equal(PrSourceState.Complete, Source(Read(reading), PrSource.Policy).State);
        var policy = reading.Observation!.HostPolicy!;
        Assert.Equal((2, true, true, true, true), (policy.RequiredApprovals, policy.CodeOwnerReview, policy.LastPushApproval, policy.ThreadResolution, policy.DismissStaleReviews));
        Assert.Equal(["protection:required_linear_history", "protection:required_signatures", "protection:restrictions"], policy.MayBlockMerge.Order(StringComparer.Ordinal));

        // Something asked of reviews that has no place here: not known.
        var other = new PrScene();
        other.Route($"{R}/branches/main", () => new JsonObject { ["name"] = "main", ["protected"] = true });
        other.Route($"{R}/branches/main/protection", () => new JsonObject { ["required_pull_request_reviews"] = new JsonObject { ["required_approving_review_count"] = 1, ["a_requirement_added_later"] = true } });
        var unknown = Source(Read(await Reads(other).ReadAsync(Request())), PrSource.Policy);
        Assert.Equal((PrSourceState.Unsupported, "unknownRule"), (unknown.State, unknown.Reason));
        Assert.Contains("protection:required_pull_request_reviews:a_requirement_added_later", unknown.Why);
    }

    [Fact]
    public async Task More_required_checks_than_are_kept_is_not_all_of_what_GitHub_requires()
    {
        var scene = new PrScene();
        scene.Route($"{R}/rules/branches/main?per_page=100", () => new JsonArray(new JsonObject
        {
            ["type"] = "required_status_checks",
            ["parameters"] = new JsonObject { ["required_status_checks"] = new JsonArray([.. Enumerable.Range(0, 501).Select(i => (JsonNode)new JsonObject { ["context"] = "check-" + i })]) },
        }));

        var reading = await Reads(scene).ReadAsync(Request());

        var policy = Source(Read(reading), PrSource.Policy);
        Assert.Equal((PrSourceState.Truncated, "checkLimit"), (policy.State, policy.Reason));
        Assert.Equal(500, reading.Observation!.HostPolicy!.RequiredChecks.Count);
    }

    // ---- 4: the project's list ----

    [Theory]
    [InlineData("empty")]
    [InlineData("blank")]
    [InlineData("space")]
    [InlineData("unseen")]
    [InlineData("padded")]
    [InlineData("long")]
    [InlineData("producerForNone")]
    public async Task A_projects_list_that_is_empty_or_names_what_cannot_be_a_check_is_not_gone_by(string how)
    {
        var list = how switch
        {
            "empty" => new PrProjectList([]),
            "blank" => new PrProjectList(["build", ""]),
            "space" => new PrProjectList(["build", " "]),
            "unseen" => new PrProjectList(["te\u200bst"]),
            "padded" => new PrProjectList([" build"]),
            "long" => new PrProjectList([new string('x', 301)]),
            _ => new PrProjectList(["build"]) { Producers = [new("test", PrProjectList.Workflows)] },
        };

        Assert.False(string.IsNullOrWhiteSpace(list.Problem));
        var snapshot = Read(await Reads(new PrScene()).ReadAsync(Request(1, list)));

        var source = Source(snapshot, PrSource.ProjectList);
        Assert.Equal((PrSourceState.Unsupported, "invalidList", null), (source.State, source.Reason, snapshot.ProjectList));
        Assert.DoesNotContain('\u200b', source.Why!);
        Assert.Null(new PrProjectList(["build", "test / unit (ubuntu-latest)"]).Problem);
    }

    // ---- 6: the one question, told by its words ----

    [Fact]
    public async Task A_repository_or_an_owner_with_the_word_mutation_in_its_name_is_asked_about_like_any_other()
    {
        var scene = new PrScene();
        var client = new GitHubClient(scene.GitHub, new FakeCredentials(), new JournalClock(T0));

        Assert.True((await client.ReviewThreadsAsync("github.com", "up", "mutation-testing", 7)).Ok);
        Assert.True((await client.ReviewThreadsAsync("github.com", "Mutations", "repo", 7, "Y3Vyc29yOm11dGF0aW9u")).Ok);

        Assert.Equal(2, scene.Asked.Count);
        Assert.All(scene.Asked, body =>
        {
            // The words asked are the constant ones, which are a query; the names are values beside them and are never part of the words.
            var sent = JsonNode.Parse(body)!.AsObject();
            Assert.Equal(["query", "variables"], sent.Select(p => p.Key));
            Assert.Equal(GitHubClient.ReviewThreadsQuery, (string)sent["query"]!);
            Assert.Equal(["owner", "name", "number", "after"], sent["variables"]!.AsObject().Select(p => p.Key));
        });
        Assert.Equal("mutation-testing", (string)JsonNode.Parse(scene.Asked[0])!["variables"]!["name"]!);
        Assert.StartsWith("query(", GitHubClient.ReviewThreadsQuery);
        Assert.DoesNotContain("mutation", GitHubClient.ReviewThreadsQuery, StringComparison.OrdinalIgnoreCase);
        scene.AssertOnlyReads();
    }

    // ---- 9: pages are kept under the lease or not at all ----

    [Fact]
    public async Task Pages_are_kept_in_the_journal_only_under_the_watchers_lease()
    {
        using var temp = new TempFolder();
        var clock = new JournalClock(T0);
        var journal = Journals.Open(temp, clock);
        var owner = new PullRequestWatchOwner(journal, "window-1");

        // Under the lease, for a pull request that is not watched, nothing is kept either: pages are kept for a watch.
        Assert.Null(owner.Take());
        var unwatched = await Reads(new PrScene(), new JournalPageStore(owner, new EngineeringTempStore(temp.Path, clock)), time: clock).ReadAsync(Request(1));
        Assert.Equal((PrReadOutcome.NotKept, IGitHubPageStore.Fenced, null), (unwatched.Outcome, unwatched.Reason, unwatched.Snapshot));
        Assert.Empty(Journals.Open(temp, clock).Read().State.Cursors);
        owner.Release();
        Assert.True(journal.Watch(Link, WatchState.Watching, PrPolicy.Observe).Ok);

        // With no owner, and with one that does not hold the lease, nothing is written.
        foreach (var store in new[] { new JournalPageStore(journal, new EngineeringTempStore(temp.Path, clock)), new JournalPageStore(owner, new EngineeringTempStore(temp.Path, clock)) })
        {
            var reading = await Reads(new PrScene(), store, time: clock).ReadAsync(Request(1));
            Assert.Equal((PrReadOutcome.NotKept, IGitHubPageStore.NotOwner, null), (reading.Outcome, reading.Reason, reading.Snapshot));
            Assert.Empty(Journals.Open(temp, clock).Read().State.Cursors);
            Assert.False(Directory.Exists(store.Temp.Folder) && Directory.GetFiles(store.Temp.Folder, "*.entry").Length > 0);
        }

        Assert.Null(owner.Take());
        Read(await Reads(new PrScene(), new JournalPageStore(owner, new EngineeringTempStore(temp.Path, clock)), time: clock).ReadAsync(Request(1)));
        Assert.Single(Journals.Open(temp, clock).Read().State.Cursors);
    }

    // ---- 10: one reading, one credential ----

    [Theory]
    [InlineData("ghp_ANOTHERllamatreeNOTaTOKEN9876543210zzzzQQ")]
    [InlineData(null)]
    public async Task A_reading_under_which_the_credential_changes_is_of_two_readers_and_none_of_it_is_kept(string? then)
    {
        var scene = new PrScene();
        var store = new HandPageStore();

        var reading = await ReadsAs(scene, new Switching(5, then), store).ReadAsync(Request(1));

        Assert.Equal((PrReadOutcome.Moved, "principal", null, null), (reading.Outcome, reading.Reason, reading.Snapshot, reading.Observation));
        Assert.Empty(store.Saved);
        // Nothing went out under the second: the first request that would have was not sent.
        Assert.Equal(["Bearer " + FakeCredentials.Token], scene.GitHub.Seen.Select(s => s.Authorization).Distinct());
        Assert.Equal(5, scene.GitHub.Seen.Count);
        Assert.DoesNotContain("ANOTHER", Everything(reading));
    }

    // ---- 12: a long thread ----

    [Fact]
    public async Task A_thread_with_more_comments_than_were_given_is_not_read_whole()
    {
        var scene = new PrScene();
        var thread = Thread("PRRT_1", false, false, 301, 302);
        thread["comments"]!["totalCount"] = 150;
        scene.Graph(() => Threads(thread));

        var reading = await Reads(scene).ReadAsync(Request());

        Short(Read(reading), PrSource.Threads, PrSourceState.Truncated, "commentLimit");
        Assert.Equal(PrCompleteness.Incomplete, reading.Snapshot!.Completeness);
        Assert.Equal(["301", "302"], reading.Observation!.Threads.Single().CommentIds);
    }

    // ---- 13: what is left out is not known ----

    [Fact]
    public async Task A_description_or_a_piece_of_diff_that_is_left_out_or_is_no_text_is_not_known_and_not_empty()
    {
        foreach (var body in new JsonNode?[] { null, 5, new JsonObject() })
        {
            var scene = new PrScene();
            scene.Route($"{R}/pulls/7", () =>
            {
                var pull = scene.PullNow();
                pull["body"] = body?.DeepClone();
                return pull;
            });
            scene.Route($"{R}/pulls/7/comments?per_page=100", () =>
            {
                var comment = ReviewComment(301, 2001, "x", HeadA);
                comment["diff_hunk"] = body?.DeepClone();
                return new JsonArray(comment);
            });
            var observed = (await Reads(scene).ReadAsync(Request())).Observation!;
            Assert.Null(observed.Pull.Body);
            Assert.Null(observed.ReviewComments.Single().DiffHunk);
        }

        // Left out altogether: the same.
        var without = new PrScene();
        without.Route($"{R}/pulls/7", () =>
        {
            var pull = without.PullNow();
            pull.Remove("body");
            return pull;
        });
        var none = (await Reads(without).ReadAsync(Request())).Observation!;
        Assert.Null(none.Pull.Body);
        Assert.All(none.ReviewComments, c => Assert.Null(c.DiffHunk));

        // An empty text is a text.
        var empty = new PrScene();
        empty.Route($"{R}/pulls/7", () =>
        {
            var pull = empty.PullNow();
            pull["body"] = "";
            return pull;
        });
        Assert.Equal(("", false), ((await Reads(empty).ReadAsync(Request())).Observation!.Pull.Body is { } said ? (said.Text, said.Cut) : default));
    }

    [Fact]
    public async Task A_check_a_status_or_a_requirement_with_no_name_has_no_digest_of_a_name()
    {
        var scene = new PrScene();
        scene.Route($"{R}/commits/{HeadA}/check-runs?per_page=100&filter=all", () =>
        {
            var unnamed = CheckRun(11, "x", HeadA, "completed", "success");
            unnamed.Remove("name");
            return new JsonObject { ["total_count"] = 2, ["check_runs"] = new JsonArray(unnamed, CheckRun(12, "", HeadA, "completed", "success")) };
        });
        JsonObject Unnamed()
        {
            var status = Status(501, "x", "success");
            status.Remove("context");
            return status;
        }
        scene.Route($"{R}/commits/{HeadA}/statuses?per_page=100", () => new JsonArray(Unnamed()));
        scene.Route($"{R}/commits/{HeadA}/status?per_page=100", () => new JsonObject { ["state"] = "success", ["sha"] = HeadA, ["total_count"] = 1, ["statuses"] = new JsonArray(Unnamed()) });
        scene.Route($"{R}/rules/branches/main?per_page=100", () => new JsonArray(new JsonObject
        {
            ["type"] = "required_status_checks", ["parameters"] = new JsonObject { ["required_status_checks"] = new JsonArray(new JsonObject { ["integration_id"] = 5 }, new JsonObject { ["context"] = "build" }) },
        }));

        var reading = await Reads(scene).ReadAsync(Request());
        var snapshot = Read(reading);

        // Left out is not known. An empty name GitHub gave is a name, and has the digest of that.
        Assert.Equal((null, "(no name)"), (snapshot.Checks.Single(c => c.Id == "11").NameDigest, snapshot.Checks.Single(c => c.Id == "11").Name));
        Assert.Equal(PrCheck.DigestOfName(""), snapshot.Checks.Single(c => c.Id == "12").NameDigest);
        Assert.Null(snapshot.Checks.Single(c => c.Id == "501").NameDigest);
        Assert.Null(reading.Observation!.CheckRuns.Single(c => c.Id == "11").NameDigest);
        Assert.Null(reading.Observation.Statuses.Single().NameDigest);
        Assert.Equal([null, PrCheck.DigestOfName("build")], reading.Observation.HostPolicy!.RequiredChecks.Select(c => c.NameDigest));
        Assert.DoesNotContain(PrCheck.DigestOfName(""), reading.Observation.HostPolicy.RequiredChecks.Select(c => c.NameDigest));
    }

    [Theory]
    [InlineData("rel=next", 2, null)]
    [InlineData("rel=\"next\"; title=\"more\"", 2, null)]
    [InlineData("rel=\"prev next\"", 2, null)]
    [InlineData("rel=\"next last\"", 2, null)]
    [InlineData("REL=\"NEXT\"", 2, null)]
    [InlineData("rel=\"last\"", 1, null)]
    [InlineData("rel=\"following\"", 1, "nextRefused")]
    [InlineData("rel=\"next", 1, "nextRefused")]
    [InlineData("title=\"next\"", 1, "nextRefused")]
    public async Task Where_a_list_goes_on_is_told_by_the_relation_GitHub_gives_and_one_that_is_not_understood_is_not_the_end(string relation, int reviews, string? cut)
    {
        var scene = new PrScene();
        scene.GitHub.On($"{R}/pulls/7/reviews?per_page=100", _ => FakeGitHub.Answer(new JsonArray(Review(801, 2001, "APPROVED", HeadA)).ToJsonString(), HttpStatusCode.OK,
            ("Link", $"<https://api.github.com{R}/pulls/7/reviews?per_page=100&page=1>; rel=\"first\", <https://api.github.com{R}/pulls/7/reviews?per_page=100&page=2>; {relation}")));
        scene.GitHub.On($"{R}/pulls/7/reviews?per_page=100&page=2", _ => FakeGitHub.Answer(new JsonArray(Review(999, 2002, "CHANGES_REQUESTED", HeadA)).ToJsonString()));

        var snapshot = Read(await Reads(scene).ReadAsync(Request()));

        Assert.Equal(reviews, snapshot.Approvals.Count);
        var source = Source(snapshot, PrSource.Reviews);
        Assert.Equal(cut == null ? (PrSourceState.Complete, null) : (PrSourceState.Truncated, cut), (source.State, source.Reason));
    }

    // ---- 14: the very page that was kept, in files ----

    [Theory]
    [InlineData("url", false)]
    [InlineData("page", false)]
    [InlineData("resource", false)]
    [InlineData("host", false)]
    [InlineData("repository", false)]
    [InlineData("principal", false)]
    [InlineData("etag", false)]
    [InlineData("next", false)]
    [InlineData("body", false)]
    [InlineData("bodyAndDigest", false)]
    [InlineData("page", true)]
    [InlineData("resource", true)]
    [InlineData("host", true)]
    [InlineData("repository", true)]
    [InlineData("principal", true)]
    [InlineData("body", true)]
    public async Task A_page_kept_in_the_journal_and_the_temporary_store_stands_only_for_the_very_page_it_was_kept_for(string changed, bool sealedAgain)
    {
        using var temp = new TempFolder();
        var scene = new PrScene();
        var clock = new JournalClock(T0);
        var owner = Watched(temp, clock);
        var secret = GitHubHostSecret.Kept(temp.Path);
        JournalPageStore Store() => new(owner, new EngineeringTempStore(temp.Path, clock));
        var first = Read(await Reads(scene, Store(), time: clock, secret: secret).ReadAsync(Request(1)));
        var kept = Store().Load(Link.Fingerprint);
        var reviews = kept.Pages.Single(p => p.Resource == "reviews");
        var comments = kept.Pages.Single(p => p.Resource == "reviewComments");

        // What the files hold as the reviews' page differs from what was kept in one respect, with or without this installation's seal on what it says now.
        var other = changed switch
        {
            "url" => comments with { Url = reviews.Url },
            "page" => reviews with { Page = 2 },
            "resource" => reviews with { Resource = "conversation" },
            "host" => reviews with { Host = "ghe.example.com" },
            "repository" => reviews with { Repository = "R_another" },
            "principal" => reviews with { Principal = "credential-0000000000000000" },
            "etag" => reviews with { ETag = "\"another\"" },
            "next" => reviews with { Next = reviews.Url + "&page=2" },
            "body" => reviews with { Body = "[]" },
            _ => reviews with { Body = "[]", Digest = GitHubReads.DigestOf("[]") },
        };
        if (sealedAgain) other = secret.Seal(other);
        Assert.Null(Store().Save(Link.Fingerprint, 2, [.. kept.Pages.Where(p => p.Url != reviews.Url && (changed != "url" || p.Url != comments.Url)), other]));
        Assert.Contains(Store().Load(Link.Fingerprint).Pages, p => p == other);
        scene.AlwaysUnchanged = true;   // GitHub would say "not changed" to any validator, whatever the page holds
        scene.Conditional.Clear();

        var second = Read(await Reads(scene, Store(), time: clock, secret: secret).ReadAsync(Request(3)));

        // It was not gone by: the reviews were asked for in full, with no validator, and are what GitHub has. The pages nothing was done to were asked for unless changed.
        Assert.DoesNotContain($"{R}/pulls/7/reviews?per_page=100", scene.Conditional);
        Assert.Contains($"{R}/issues/7/comments?per_page=100", scene.Conditional);
        Assert.Equal((first.Fingerprint, 1), (second.Fingerprint, second.Approvals.Count));
    }
}
