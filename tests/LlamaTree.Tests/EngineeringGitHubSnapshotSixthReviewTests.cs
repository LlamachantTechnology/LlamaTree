using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using LlamaTree.Git;
using LlamaTree.Git.GitHub;
using LlamaTree.Teams.Engineering.PullRequests;
using static LlamaTree.Tests.GitHubSamples;
using static LlamaTree.Tests.PrScene;

namespace LlamaTree.Tests;

/// <summary>
/// What the sixth review found in the reader: what anyone who may comment can write does not make a reading less than
/// whole where it can be read (long comments, long threads), and where it can't the cut is said for its source alone,
/// with its cap and whether reading again can clear it; the count of requests is never passed; two answers that are no
/// answer end the asking; a time to ask again is never in the past and is written the one way in every language; a body
/// GitHub did not give is not an empty one; an account that is gone is no one; a go at a run has its own times; and the
/// ids of what was read are there to hand over.
/// </summary>
public partial class EngineeringGitHubSnapshotTests
{
    private static GitHubCut CutOf(PrReading reading, string source) => Assert.Single(reading.Observation!.Cuts, c => c.Source == source);

    private static void OthersWhole(PrReading reading, params string[] cut)
    {
        foreach (var source in new[] { PrSource.Pull, PrSource.Checks, PrSource.Statuses, PrSource.Actions, PrSource.Reviews, PrSource.ReviewComments, PrSource.Conversation, PrSource.Threads, PrSource.Policy }.Except(cut))
            Assert.Equal((source, PrSourceState.Complete), (source, Source(reading.Snapshot!, source).State));
        Assert.Equal(cut.Order(), reading.Observation!.Cuts.Select(c => c.Source).Order());
    }

    // ---- R-a: what a stranger can write ----

    [Fact]
    public async Task A_page_of_long_comments_that_is_too_large_an_answer_is_asked_for_again_in_smaller_pages_and_read_whole()
    {
        var scene = new PrScene();
        var client = new GitHubClient(scene.GitHub, new FakeCredentials(), new JournalClock(T0), new GitHubClientOptions { MaxResponseBytes = 150_000 });
        JsonNode Some(int from, int count) => new JsonArray([.. Enumerable.Range(from, count).Select(i => (JsonNode)Comment(4000 + i, 2099, new string('x', 6000)))]);
        scene.Route($"{R}/issues/7/comments?per_page=100", () => Some(1, 40));
        scene.Route($"{R}/issues/7/comments?per_page=20", () => Some(1, 20), ("Link", $"<https://api.github.com{R}/issues/7/comments?per_page=20&page=2>; rel=\"next\""));
        scene.Route($"{R}/issues/7/comments?per_page=20&page=2", () => Some(21, 20));

        var reading = await new GitHubReads(client).ReadAsync(Request());

        Assert.Equal(PrCompleteness.Complete, Read(reading).Completeness);
        Assert.Equal(40, reading.Observation!.Conversation.Count);
        Assert.Empty(reading.Observation.Cuts);
        Assert.Contains($"{R}/issues/7/comments?per_page=20&page=2", scene.GitHub.Paths);
    }

    [Fact]
    public async Task Pages_past_the_cap_cut_one_source_and_the_cut_says_its_cap_how_much_was_read_by_whom_and_that_reading_again_clears_nothing()
    {
        var scene = new PrScene();
        scene.Route($"{R}/pulls/7", () => { var pull = scene.PullNow(); pull["comments"] = 250; pull["review_comments"] = 2; return pull; });
        string Next(int page) => $"<https://api.github.com{R}/issues/7/comments?per_page=100&page={page}>; rel=\"next\"";
        scene.Route($"{R}/issues/7/comments?per_page=100", () => new JsonArray(Comment(4001, 2099, "a"), Comment(4002, 2099, "b"), Comment(4003, 2001, "c")), ("Link", Next(2)));
        scene.Route($"{R}/issues/7/comments?per_page=100&page=2", () => new JsonArray(Comment(4004, 2099, "d"), Comment(4005, 2099, "e"), Comment(4006, 2099, "f")), ("Link", Next(3)));

        var reading = await Reads(scene, options: new GitHubReadOptions { MaxPages = 2 }).ReadAsync(Request());

        Short(Read(reading), PrSource.Conversation, PrSourceState.Truncated, "pageLimit");
        // Said of the conversation alone: the checks, the statuses, the runs and the policy were read whole, and say so.
        OthersWhole(reading, PrSource.Conversation);
        var cut = CutOf(reading, PrSource.Conversation);
        Assert.Equal((GitHubClears.Never, 2L, "pages", 6, 250), (cut.Clears, cut.Cap, cut.Unit, cut.Read, cut.Total));
        Assert.Equal([new GitHubAuthorCount("2099", 5), new GitHubAuthorCount("2001", 1)], cut.ReadByAuthor);
        Assert.Equal([PrSource.Conversation], reading.Observation!.Subjects!.NotWhole);
        Assert.False(reading.Observation.Subjects.Whole);
    }

    [Fact]
    public async Task An_answer_too_large_in_the_smallest_pages_too_cuts_that_source_alone()
    {
        var scene = new PrScene();
        var client = new GitHubClient(scene.GitHub, new FakeCredentials(), new JournalClock(T0), new GitHubClientOptions { MaxResponseBytes = 3000 });
        foreach (var size in new[] { 100, 20, 5 })
            scene.Route($"{R}/issues/7/comments?per_page={size}", () => new JsonArray(Comment(401, 2003, new string('x', 5000))));

        var reading = await new GitHubReads(client).ReadAsync(Request());

        Short(Read(reading), PrSource.Conversation, PrSourceState.Truncated, "answerLimit");
        OthersWhole(reading, PrSource.Conversation);
        var cut = CutOf(reading, PrSource.Conversation);
        Assert.Equal((GitHubClears.Never, 3000L, "bytes"), (cut.Clears, cut.Cap, cut.Unit));
        Assert.Contains($"{R}/issues/7/comments?per_page=5", scene.GitHub.Paths);
    }

    /// <summary>GitHub's GraphQL API for one thread of six comments, given two at a time.</summary>
    private static List<JsonNode> LongThread(PrScene scene)
    {
        var asked = new List<JsonNode>();
        JsonObject Page(string? next, params long[] ids) => new()
        {
            ["totalCount"] = 6, ["pageInfo"] = new JsonObject { ["hasNextPage"] = next != null, ["endCursor"] = next },
            ["nodes"] = new JsonArray([.. ids.Select(id => (JsonNode)new JsonObject { ["databaseId"] = id })]),
        };
        scene.GitHub.On("/graphql", request =>
        {
            var body = JsonNode.Parse(request.Content!.ReadAsStringAsync().Result)!;
            Assert.True(GitHubClient.TheQuestion(body.ToJsonString()));
            // What is asked of the reviews and of the conversation beside the threads is answered, and not what these tests are about.
            if ((string)body["query"]! is GitHubClient.ReviewFactsQuery or GitHubClient.ConversationFactsQuery) return FakeGitHub.Answer(FactsOf((string)body["query"]! == GitHubClient.ReviewFactsQuery).ToJsonString());
            lock (asked) asked.Add(body);
            if ((string)body["query"]! == GitHubClient.ReviewThreadsQuery)
            {
                var thread = Thread("PRRT_1", false, false);
                thread["comments"] = Page("c1", 301, 302);
                return FakeGitHub.Answer(Threads(thread).ToJsonString());
            }
            Assert.Equal((GitHubClient.ThreadCommentsQuery, "PRRT_1"), ((string)body["query"]!, (string)body["variables"]!["id"]!));
            var rest = (string?)body["variables"]!["after"] == "c1" ? Page("c2", 303, 304) : Page(null, 305, 306);
            return FakeGitHub.Answer(new JsonObject { ["data"] = new JsonObject { ["node"] = new JsonObject { ["id"] = "PRRT_1", ["comments"] = rest } } }.ToJsonString());
        });
        return asked;
    }

    [Fact]
    public async Task A_thread_of_more_comments_than_come_with_it_is_read_on_where_GitHub_says_it_goes_on()
    {
        var scene = new PrScene();
        var asked = LongThread(scene);

        var reading = await Reads(scene).ReadAsync(Request());

        Assert.Equal(PrSourceState.Complete, Source(Read(reading), PrSource.Threads).State);
        Assert.Equal(["301", "302", "303", "304", "305", "306"], reading.Observation!.Threads.Single().CommentIds);
        Assert.Equal([null, "c1", "c2"], asked.Select(a => (string?)a["variables"]!["after"]));
        Assert.Empty(reading.Observation.Cuts);
    }

    [Fact]
    public async Task A_thread_is_read_to_a_stated_number_of_comments_and_past_it_the_threads_alone_are_cut()
    {
        var scene = new PrScene();
        var asked = LongThread(scene);

        var reading = await Reads(scene, options: new GitHubReadOptions { MaxThreadComments = 4 }).ReadAsync(Request());

        Short(Read(reading), PrSource.Threads, PrSourceState.Truncated, "commentLimit");
        OthersWhole(reading, PrSource.Threads);
        Assert.Equal(["301", "302", "303", "304"], reading.Observation!.Threads.Single().CommentIds);
        Assert.Equal(2, asked.Count);
        var cut = CutOf(reading, PrSource.Threads);
        Assert.Equal((GitHubClears.Never, 4L, "comments"), (cut.Clears, cut.Cap, cut.Unit));
        Assert.Equal(500, new GitHubReadOptions().MaxThreadComments);
    }

    [Fact]
    public void The_second_question_is_constant_words_a_checked_id_and_a_cursor_and_nothing_else_is_sent()
    {
        Assert.StartsWith("query(", GitHubClient.ThreadCommentsQuery);
        Assert.DoesNotContain("mutation", GitHubClient.ThreadCommentsQuery, StringComparison.OrdinalIgnoreCase);
        string Body(string query, JsonObject variables) => new JsonObject { ["query"] = query, ["variables"] = variables }.ToJsonString();
        Assert.True(GitHubClient.TheQuestion(Body(GitHubClient.ThreadCommentsQuery, new JsonObject { ["id"] = "PRRT_kwDO-1_a", ["after"] = "Y3Vyc29yOjEwMA==" })));
        Assert.True(GitHubClient.TheQuestion(Body(GitHubClient.ThreadCommentsQuery, new JsonObject { ["id"] = "PRRT_1", ["after"] = null })));
        Assert.False(GitHubClient.TheQuestion(Body(GitHubClient.ThreadCommentsQuery, new JsonObject { ["id"] = "PRRT_1\"){x}", ["after"] = null })));
        Assert.False(GitHubClient.TheQuestion(Body(GitHubClient.ThreadCommentsQuery, new JsonObject { ["id"] = null, ["after"] = null })));
        Assert.False(GitHubClient.TheQuestion(Body(GitHubClient.ThreadCommentsQuery, new JsonObject { ["id"] = "PRRT_1", ["after"] = null, ["more"] = 1 })));
        Assert.False(GitHubClient.TheQuestion(Body(GitHubClient.ThreadCommentsQuery + " ", new JsonObject { ["id"] = "PRRT_1", ["after"] = null })));
        Assert.False(GitHubClient.TheQuestion(Body(GitHubClient.ThreadCommentsQuery, new JsonObject { ["owner"] = "up", ["name"] = "repo", ["number"] = 7, ["after"] = null })));
        Assert.False(GitHubClient.TheQuestion(Body("mutation($id:ID!){x}", new JsonObject { ["id"] = "PRRT_1", ["after"] = null })));
    }

    [Fact]
    public void Whether_reading_again_can_clear_a_cut_is_said_for_each_reason()
    {
        foreach (var never in new string?[] { "pageLimit", "commentLimit", "runLimit", "attemptLimit", "checkLimit", "answerLimit", "requestLimit", "serviceLimit", "nextRefused", "http403", "http404", "unknownRule", "noCredential", "something new", null })
            Assert.Equal((never, GitHubClears.Never), (never, GitHubClears.Of(never)));
        foreach (var later in new[] { "rateLimit", "noAnswer", "timedOut", "http5xx", "timeLimit", "byteLimit", "moved", "refusedTwice" })
            Assert.Equal((later, GitHubClears.Later), (later, GitHubClears.Of(later)));
    }

    // ---- R-b: the count of requests ----

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(6)]
    [InlineData(12)]
    public async Task No_reading_sends_more_requests_than_it_may(int most)
    {
        var scene = new PrScene();

        var reading = await Reads(scene, options: new GitHubReadOptions { MaxRequests = most }).ReadAsync(Request());

        Assert.True(scene.GitHub.Seen.Count <= most, $"{scene.GitHub.Seen.Count} of {most}");
        Assert.Equal(scene.GitHub.Seen.Count, reading.Requests);
        // With one request there is none for the look at the end, so none is spent on the look at the beginning.
        if (most == 1) Assert.Equal((PrReadOutcome.Failed, "requestLimit", 0), (reading.Outcome, reading.Reason, scene.GitHub.Seen.Count));
        else Assert.Equal((PrReadOutcome.Read, $"{R}/pulls/7"), (reading.Outcome, scene.GitHub.Paths[^1]));
    }

    // ---- R-c: two answers that are no answer ----

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, GitHubStatus.Forbidden, PrSourceState.Denied, "http403")]
    [InlineData(HttpStatusCode.InternalServerError, GitHubStatus.ServerError, PrSourceState.Offline, "http5xx")]
    [InlineData(HttpStatusCode.MovedPermanently, GitHubStatus.Redirected, PrSourceState.Unsupported, "redirected")]
    public async Task After_two_answers_of_one_kind_that_are_no_answer_nothing_more_is_asked_and_that_is_said(HttpStatusCode code, string status, string state, string reason)
    {
        var scene = new PrScene();
        scene.GitHub.Always = (request, _) =>
        {
            var path = request.RequestUri!.PathAndQuery;
            return Task.FromResult(path == $"{R}/pulls/7" ? FakeGitHub.Answer(scene.PullNow().ToJsonString())
                : path == $"{R}/commits/{MergeSha}" ? FakeGitHub.Answer(new JsonObject { ["sha"] = MergeSha, ["parents"] = new JsonArray(new JsonObject { ["sha"] = BaseSha }, new JsonObject { ["sha"] = HeadA }) }.ToJsonString())
                : FakeGitHub.Answer("{\"message\":\"You have exceeded a secondary rate limit.\"}", code));
        };

        var reading = await Reads(scene).ReadAsync(Request());

        // The pull request, the test merge, the two that were refused, and the last look at the pull request.
        Assert.Equal(5, scene.GitHub.Seen.Count);
        Assert.Equal((PrReadOutcome.Read, status, $"{R}/pulls/7"), (reading.Outcome, reading.StoppedAfter, scene.GitHub.Paths[^1]));
        var snapshot = Read(reading);
        Short(snapshot, PrSource.Checks, state, reason);
        foreach (var source in new[] { PrSource.Statuses, PrSource.Actions, PrSource.Reviews, PrSource.ReviewComments, PrSource.Conversation, PrSource.Threads, PrSource.Policy })
        {
            Short(snapshot, source, PrSourceState.NotRead, "refusedTwice");
            // Whether reading again clears it goes by the refusal that came twice (since the eighth review): sent elsewhere reads the same again; refused with
            // no reason in the headers passes here, because the refusal's own message names a rate limit (see the test of the two kinds of 403).
            Assert.Equal(code == HttpStatusCode.MovedPermanently ? GitHubClears.Never : GitHubClears.Later, CutOf(reading, source).Clears);
            Assert.Contains("twice", Source(snapshot, source).Why);
        }
        Assert.DoesNotContain("secondary", Everything(reading));
    }

    [Fact]
    public async Task One_refusal_and_things_that_are_not_there_stop_nothing()
    {
        var scene = new PrScene();
        scene.Fail($"{R}/commits/{HeadA}/check-suites?per_page=100", HttpStatusCode.Forbidden);
        scene.Fail($"{R}/check-runs/12/annotations?per_page=50", HttpStatusCode.NotFound);
        scene.Fail($"{R}/rules/branches/main?per_page=100", HttpStatusCode.NotFound);
        scene.Fail($"{R}/branches/main", HttpStatusCode.NotFound);

        var reading = await Reads(scene).ReadAsync(Request());

        Assert.Null(reading.StoppedAfter);
        Assert.Equal(PrSourceState.Complete, Source(Read(reading), PrSource.Conversation).State);
        Assert.DoesNotContain(reading.Observation!.Cuts, c => c.Reason == "refusedTwice");
    }

    // ---- R-d: when to ask again ----

    [Theory]
    [InlineData("en-US")]
    [InlineData("th-TH")]
    [InlineData("fi-FI")]
    [InlineData("ar-SA")]
    public async Task When_to_ask_again_is_written_the_one_way_in_every_language_and_calendar(string culture)
    {
        var was = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo(culture);
            var scene = new PrScene();
            scene.Fail($"{R}/commits/{HeadA}/check-runs?per_page=100&filter=all", (HttpStatusCode)429, ("retry-after", "60"));

            var reading = await Reads(scene, time: new JournalClock(T0)).ReadAsync(Request());

            Assert.Equal(new DateTimeOffset(T0).AddSeconds(60), reading.ResetAt);
            Assert.Contains("2030-01-15 08:01:00 UTC", Source(Read(reading), PrSource.Checks).Why);
        }
        finally { CultureInfo.CurrentCulture = was; }
    }

    [Fact]
    public async Task A_time_to_ask_again_that_is_past_is_now()
    {
        var scene = new PrScene();
        scene.Fail($"{R}/commits/{HeadA}/check-runs?per_page=100&filter=all", HttpStatusCode.Forbidden, ("x-ratelimit-remaining", "0"), ("x-ratelimit-reset", "1"));

        var reading = await Reads(scene, time: new JournalClock(T0)).ReadAsync(Request());

        Assert.Equal(new DateTimeOffset(T0), reading.ResetAt);
        Assert.Contains("2030-01-15 08:00:00 UTC", Source(Read(reading), PrSource.Checks).Why);
        Assert.Equal(GitHubClears.Later, CutOf(reading, PrSource.Checks).Clears);
    }

    // ---- R-e: what GitHub leaves out ----

    [Fact]
    public async Task A_body_GitHub_did_not_give_is_not_said_and_an_account_that_is_gone_is_no_one()
    {
        var scene = new PrScene();
        scene.Route($"{R}/pulls/7/reviews?per_page=100", () =>
        {
            var a = Review(801, 2001, "CHANGES_REQUESTED", HeadA); a["body"] = null;
            var b = Review(802, 2002, "APPROVED", HeadA, body: ""); b["user"] = null;
            var c = Review(803, 2003, "APPROVED", HeadA); c["user"] = User(10137, "ghost");
            var d = Review(804, 10137, "APPROVED", HeadA);   // someone else who has that number is not the account shown for those who are gone
            return new JsonArray(a, b, c, d);
        });
        scene.Route($"{R}/issues/7/comments?per_page=100", () => { var c = Comment(401, 2003, "x"); c["body"] = null; return new JsonArray(c); });

        var observation = (await Reads(scene).ReadAsync(Request())).Observation!;

        var empty = GitHubBody.Of("", 10);
        Assert.Equal((true, ""), (empty.Said, empty.Text));
        Assert.NotEqual(empty.Digest, GitHubBody.NotSaid);
        Assert.StartsWith("sha256:", GitHubBody.NotSaid);
        Assert.Equal([(false, GitHubBody.NotSaid), (true, empty.Digest), (true, GitHubBody.Of("Looks right.", 10).Digest), (true, GitHubBody.Of("Looks right.", 10).Digest)], observation.Reviews.Select(r => (r.Body.Said, r.Body.Digest)));
        Assert.Equal((false, GitHubBody.NotSaid, ""), (observation.Conversation.Single().Body.Said, observation.Conversation.Single().Body.Digest, observation.Conversation.Single().Body.Text));
        // Two who are gone are each no one: nothing tells them apart, and neither has a number anyone could name.
        Assert.Equal([(true, "2001"), (false, GitHubAuthor.Unknown), (false, GitHubAuthor.Unknown), (true, "10137")], observation.Reviews.Select(r => (r.Author.Known, r.Author.Id)));
    }

    // ---- R-f: a go's own times, and a policy that is whole ----

    [Fact]
    public async Task A_go_at_a_run_and_a_job_have_the_times_GitHub_gives_them()
    {
        var scene = new PrScene();
        scene.Route($"{R}/actions/runs/9001", () =>
        {
            var run = Run(9001, 1, HeadA, "completed", "failure");
            (run["created_at"], run["run_started_at"], run["updated_at"]) = ("2030-01-15T07:00:00Z", "2030-01-15T07:10:00Z", "2030-01-15T07:20:00Z");
            return run;
        });
        scene.Route($"{R}/actions/runs/9001/attempts/1/jobs?per_page=100", () =>
        {
            var job = Job(11, 9001, 1, "build", HeadA, "completed", "success");
            (job["started_at"], job["completed_at"]) = ("2030-01-15T07:11:00Z", "not a time");
            return new JsonObject { ["total_count"] = 1, ["jobs"] = new JsonArray(job) };
        });

        var observation = (await Reads(scene).ReadAsync(Request())).Observation!;

        var go = observation.Runs.Single();
        Assert.Equal((T0.AddHours(-1), T0.AddMinutes(-50), T0.AddMinutes(-40)), (go.CreatedAt, go.StartedAt, go.UpdatedAt));
        Assert.Equal((T0.AddMinutes(-49), null), (observation.Jobs.Single().StartedAt, observation.Jobs.Single().CompletedAt));
    }

    [Fact]
    public async Task A_rule_of_a_kind_that_is_not_known_leaves_the_policy_not_whole_by_its_name_and_reading_again_clears_nothing()
    {
        var scene = new PrScene();
        scene.Route($"{R}/rules/branches/main?per_page=100", () => new JsonArray(new JsonObject { ["type"] = "required_status_checks", ["parameters"] = new JsonObject { ["required_status_checks"] = new JsonArray() } }, new JsonObject { ["type"] = "brand_new_rule" }));

        var reading = await Reads(scene).ReadAsync(Request());

        Short(Read(reading), PrSource.Policy, PrSourceState.Unsupported, "unknownRule");
        Assert.Contains("brand_new_rule", Source(reading.Snapshot!, PrSource.Policy).Why);
        OthersWhole(reading, PrSource.Policy);
        Assert.Equal(GitHubClears.Never, CutOf(reading, PrSource.Policy).Clears);
    }

    // ---- the ids of what was read ----

    [Fact]
    public async Task The_ids_of_what_was_read_are_there_to_hand_over_bounded_and_said_whole_only_when_they_are()
    {
        var reading = await Reads(new PrScene()).ReadAsync(Request());

        var subjects = reading.Observation!.Subjects!;
        Assert.Equal("PRRT_1 | 301,302 | 401 | 801 | 9001", string.Join(" | ", new[] { subjects.Threads, subjects.ReviewComments, subjects.Conversation, subjects.Reviews, subjects.Runs }.Select(ids => string.Join(",", ids))));
        Assert.True(subjects.Whole);

        // Without GitHub's word on the threads there is no id of GitHub's for one: none is made up.
        var unasked = await Reads(new PrScene(), options: new GitHubReadOptions { ReviewThreads = false }).ReadAsync(Request());
        Assert.Empty(unasked.Observation!.Subjects!.Threads);
        Assert.Equal([PrSource.Threads], unasked.Observation.Subjects.NotWhole);
        Assert.False(unasked.Observation.Subjects.Whole);

        var many = GitHubSubjects.Of([], [], [], [], Enumerable.Range(1, GitHubSubjects.Max + 1).Select(i => i.ToString(CultureInfo.InvariantCulture)).Append("1"), []);
        Assert.Equal((GitHubSubjects.Max, false), (many.Runs.Count, many.Whole));
        Assert.Equal(["runs"], many.Capped);
    }
}
