using System.Net;
using System.Text.Json.Nodes;
using LlamaTree.Git.GitHub;
using LlamaTree.Teams.Engineering.Journal;
using LlamaTree.Teams.Engineering.PullRequests;
using static LlamaTree.Tests.GitHubSamples;
using static LlamaTree.Tests.PrScene;

namespace LlamaTree.Tests;

/// <summary>
/// What the eighth review of the reader found: what anyone may write in the conversation costs no other source its reading;
/// whether reading again clears a stop goes by the refusal behind it; what GitHub says of a comment's editor and of its being
/// minimised is read and handed on; a page with more than was asked for, an account's id as a text, a thread that does not say how
/// long it is and a cursor that comes round again; and how long a kept page is gone by.
/// </summary>
public partial class EngineeringGitHubSnapshotTests
{
    /// <summary>A list in pages of a hundred, each naming the next as GitHub does.</summary>
    private static void Paged(PrScene scene, string first, int pages, Func<int, JsonNode> page)
    {
        for (var n = 1; n <= pages; n++)
        {
            var number = n;
            (string, string)[] next = n < pages ? [("Link", $"<https://api.github.com{first}&page={n + 1}>; rel=\"next\"")] : [];
            scene.Route(n == 1 ? first : $"{first}&page={n}", () => page(number), next);
        }
    }

    /// <summary>Small numbers of the same shape as a host's: 1.6 MB for all but the conversation, 100 KB of it sure for each source, 400 KB for the conversation.</summary>
    private static readonly GitHubReadOptions Small = new() { MaxBytes = 1_600_000, MaxPages = 30 };

    // ---- R1 ----

    [Fact]
    public async Task What_is_written_in_the_conversation_costs_no_other_source_its_reading_and_later_readings_read_on_from_the_pages_kept()
    {
        var scene = new PrScene();
        // 1200 comments of 600 characters by a stranger: twelve pages of some 90 KB each.
        Paged(scene, $"{R}/issues/7/comments?per_page=100", 12, n => new JsonArray([.. Enumerable.Range(4001 + (n - 1) * 100, 100).Select(i => (JsonNode)Comment(i, 2099, new string('x', 600)))]));
        var reads = Reads(scene, options: Small);

        var first = await reads.ReadAsync(Request(1));

        Short(Read(first), PrSource.Conversation, PrSourceState.Truncated, "byteLimit");
        OthersWhole(first, PrSource.Conversation);
        var cut = CutOf(first, PrSource.Conversation);
        Assert.Equal((GitHubClears.Later, 400_000L, "bytes"), (cut.Clears, cut.Cap, cut.Unit));
        Assert.InRange(first.Observation!.Conversation.Count, 300, 700);
        // The order says the same: the conversation is asked for after everything else but the last look at the pull request.
        var paths = scene.GitHub.Paths.ToList();
        Assert.True(paths.IndexOf($"{R}/issues/7/comments?per_page=100") > paths.IndexOf("/graphql"));
        Assert.True(paths.IndexOf($"{R}/issues/7/comments?per_page=100") > paths.IndexOf($"{R}/branches/main"));
        Assert.True(paths.IndexOf($"{R}/pulls/7/reviews?per_page=100") > paths.IndexOf($"{R}/branches/main"));

        // Read again, the pages kept cost no bytes, and the conversation is read further each time until it is whole.
        var read = first;
        for (var n = 2; n <= 4 && read.Observation!.Cuts.Count > 0; n++)
        {
            var before = read.Observation.Conversation.Count;
            read = await reads.ReadAsync(Request(n));
            Assert.True(Read(read).Sources.Single(s => s.Source == PrSource.Conversation).State == PrSourceState.Complete || read.Observation!.Conversation.Count > before);
        }
        Assert.Equal(PrCompleteness.Complete, Read(read).Completeness);
        Assert.Equal(1200, read.Observation!.Conversation.Count);
    }

    [Fact]
    public async Task What_is_written_on_lines_leaves_the_threads_their_share_and_everything_before_it_whole()
    {
        var scene = new PrScene();
        // 2400 comments on lines of 600 characters: more than all the sources together read.
        Paged(scene, $"{R}/pulls/7/comments?per_page=100", 24, n => new JsonArray([.. Enumerable.Range(30_001 + (n - 1) * 100, 100).Select(i => (JsonNode)ReviewComment(i, 2099, new string('x', 600), HeadA))]));

        var reading = await Reads(scene, options: Small).ReadAsync(Request());

        Short(Read(reading), PrSource.ReviewComments, PrSourceState.Truncated, "byteLimit");
        Assert.Equal(1_600_000L, CutOf(reading, PrSource.ReviewComments).Cap);
        // The threads were asked for all the same, out of what is theirs for sure, and so was the conversation, out of its own.
        OthersWhole(reading, PrSource.ReviewComments);
        Assert.Contains("/graphql", scene.GitHub.Paths);
    }

    // ---- R2 ----

    [Theory]
    [InlineData("FORBIDDEN", GitHubClears.Never)]
    [InlineData("INTERNAL", GitHubClears.Later)]
    [InlineData(null, GitHubClears.Later)]
    public async Task Errors_of_the_GraphQL_API_clear_as_their_kind_does(string? type, string clears)
    {
        var scene = new PrScene();
        scene.Graph(() => new JsonObject { ["errors"] = new JsonArray(new JsonObject { ["type"] = type, ["message"] = "Resource not accessible" }) });

        var reading = await Reads(scene).ReadAsync(Request());

        Short(Read(reading), PrSource.Threads, PrSourceState.Unsupported, "graphqlErrors");
        Assert.Equal(clears, CutOf(reading, PrSource.Threads).Clears);
        Assert.Equal((GitHubClears.Never, GitHubClears.Never, GitHubClears.Later, GitHubClears.Later, GitHubClears.Later),
            (GitHubClears.OfRefusals(GitHubStatus.Forbidden), GitHubClears.OfRefusals(GitHubStatus.Redirected), GitHubClears.OfRefusals(GitHubStatus.ServerError), GitHubClears.OfRefusals(GitHubStatus.Offline), GitHubClears.OfRefusals(GitHubStatus.TimedOut)));
    }

    // ---- R3 ----

    [Fact]
    public async Task Who_last_edited_a_comment_and_whether_it_is_minimised_are_read_where_the_interface_says_and_said_not_given_where_it_does_not()
    {
        var scene = new PrScene();
        scene.Route($"{R}/issues/7/comments?per_page=100", () => new JsonArray(Comment(401, 2003, "Thanks for picking this up."), Comment(402, 2003, "b"), Comment(403, 2003, "c")));
        scene.Route($"{R}/pulls/7/reviews?per_page=100", () => new JsonArray(Review(801, 2001, "APPROVED", HeadA), Review(802, 2001, "COMMENTED", HeadA)));
        // Of the conversation: one edited by another account, one minimised, one the answer leaves out. Of the reviews: one edited by its author, one minimised.
        scene.Facts = reviews => reviews ? FactsOf(true, ThreadComment(801, editor: 2001), ThreadComment(802, minimized: "outdated")) : FactsOf(false, ThreadComment(401, editor: 2099), ThreadComment(402, minimized: "off-topic"));
        scene.Route($"{R}/pulls/7/comments?per_page=100", () => new JsonArray(
            ReviewComment(301, 2001, "Check the end of the interval too.", HeadA), ReviewComment(302, 2002, "Done.", HeadA, inReplyTo: 301), ReviewComment(303, 2001, "a", HeadA, inReplyTo: 301),
            ReviewComment(304, 2001, "b", HeadA, inReplyTo: 301), ReviewComment(305, 2001, "c", HeadA, inReplyTo: 301), ReviewComment(306, 2001, "in no thread that came", HeadA)));
        JsonObject Bare(long id) => new() { ["databaseId"] = id };
        scene.Graph(() =>
        {
            var thread = Thread("PRRT_1", false, false, 301, 302, 303, 304, 305);
            thread["comments"]!["nodes"] = new JsonArray(
                ThreadComment(301, editor: 2099),                               // edited by another account
                ThreadComment(302, editor: 2002, minimized: "spam"),            // edited by its author; minimised
                ThreadComment(303),                                             // never edited
                ThreadComment(304, editor: 7, editorKind: "Mannequin").Without("editor", new JsonObject { ["__typename"] = "Mannequin" }),   // an editor with no number
                Bare(305));                                                     // the answer says neither
            return Threads(thread);
        });

        var reading = await Reads(scene).ReadAsync(Request());

        Read(reading);
        string Of(string id) { var c = reading.Observation!.ReviewComments.Single(x => x.Id == id); return $"{c.EditedByAnother} {c.Minimized} {c.MinimizedReason}"; }
        Assert.Equal("yes no ", Of("301"));
        Assert.Equal("no yes spam", Of("302"));
        Assert.Equal("no no ", Of("303"));
        Assert.Equal("unknown no ", Of("304"));
        Assert.Equal("unknown unknown ", Of("305"));
        // Asked for, and not among what came: the interface could have said.
        Assert.Equal("unknown unknown ", Of("306"));
        // As a yes or a no: held against the comment when it is so or could have been said and was not; never for what no interface that was read says.
        Assert.Equal((true, true, false, false, false), (GitHubMark.Holds(GitHubMark.Yes), GitHubMark.Holds(GitHubMark.Unknown), GitHubMark.Holds(GitHubMark.No), GitHubMark.Holds(GitHubMark.NotGiven), GitHubMark.Holds(null)));
        // The same of the conversation's comments and of the reviews, each from a question of its own, asked once the REST API was read for them.
        Assert.Equal(["401 yes no ", "402 no yes off-topic", "403 unknown unknown "], reading.Observation!.Conversation.Select(c => $"{c.Id} {c.EditedByAnother} {c.Minimized} {c.MinimizedReason}"));
        Assert.Equal(["801 no no ", "802 no yes outdated"], reading.Observation.Reviews.Select(r => $"{r.Id} {r.EditedByAnother} {r.Minimized} {r.MinimizedReason}"));
        Assert.Equal(2, scene.AskedFacts.Count);
        var paths = scene.GitHub.Paths.ToList();
        Assert.Equal("/graphql", paths[paths.IndexOf($"{R}/pulls/7/reviews?per_page=100") + 1]);
        Assert.Equal("/graphql", paths[paths.IndexOf($"{R}/issues/7/comments?per_page=100") + 1]);
        // Every question asked is one of the six, each a question and nothing else, and those that ask the facts ask for all of them.
        Assert.Equal(6, GitHubClient.Questions.Distinct().Count());
        foreach (var query in GitHubClient.Questions)
        {
            Assert.StartsWith("query(", query);
            Assert.DoesNotContain("mutation", query, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(query is not (GitHubClient.ReviewThreadsPlainQuery or GitHubClient.ThreadCommentsPlainQuery), query.Contains("isMinimized minimizedReason lastEditedAt editor{"));
            Assert.True(GitHubClient.TheQuestion(new JsonObject { ["query"] = query, ["variables"] = query.StartsWith("query($id") ? new JsonObject { ["id"] = "PRRT_1", ["after"] = null } : new JsonObject { ["owner"] = "up", ["name"] = "repo", ["number"] = 7, ["after"] = null } }.ToJsonString()));
        }
        Assert.False(GitHubClient.TheQuestion(new JsonObject { ["query"] = GitHubClient.ReviewFactsQuery + " ", ["variables"] = new JsonObject { ["owner"] = "up", ["name"] = "repo", ["number"] = 7, ["after"] = null } }.ToJsonString()));

        // Where the GraphQL API is not asked at all, nothing is held against anything.
        var unasked = await Reads(scene, options: new GitHubReadOptions { ReviewThreads = false }).ReadAsync(Request());
        Assert.All(unasked.Observation!.ReviewComments, c => Assert.Equal((GitHubMark.NotGiven, GitHubMark.NotGiven), (c.EditedByAnother, c.Minimized)));
        Assert.All(unasked.Observation.Conversation, c => Assert.Equal((GitHubMark.NotGiven, GitHubMark.NotGiven), (c.EditedByAnother, c.Minimized)));
        Assert.All(unasked.Observation.Reviews, r => Assert.Equal((GitHubMark.NotGiven, GitHubMark.NotGiven), (r.EditedByAnother, r.Minimized)));
        Assert.Equal(2, scene.AskedFacts.Count);
    }

    [Theory]
    [InlineData("errors")]
    [InlineData("http500")]
    [InlineData("http403")]
    [InlineData("otherPullRequest")]
    [InlineData("notJsonObject")]
    public async Task A_question_about_the_facts_that_fails_costs_the_facts_and_nothing_that_was_read(string how)
    {
        var scene = new PrScene();
        var graph = 0;
        scene.FactsAnswered = reviews =>
        {
            graph++;
            var other = FactsOf(reviews, ThreadComment(801), ThreadComment(401));
            other["data"]!["repository"]!["pullRequest"]!["id"] = "PR_another";
            return (how switch
            {
                "errors" => FakeGitHub.Answer(new JsonObject { ["errors"] = new JsonArray(new JsonObject { ["type"] = "INTERNAL", ["message"] = "Something went wrong" }) }.ToJsonString()),
                "http500" => FakeGitHub.Answer("{}", HttpStatusCode.InternalServerError),
                "http403" => FakeGitHub.Answer("{\"message\":\"Resource not accessible by personal access token\"}", HttpStatusCode.Forbidden),
                "otherPullRequest" => FakeGitHub.Answer(other.ToJsonString()),
                _ => FakeGitHub.Answer("[]"),
            });
        };

        var reading = await Reads(scene).ReadAsync(Request());

        // Both were asked, each once; everything is read whole all the same, the threads and the conversation after them too: two answers that are no
        // answer to this question do not end the asking.
        Assert.Equal(2, graph);
        Assert.Equal(PrCompleteness.Complete, Read(reading).Completeness);
        Assert.Empty(reading.Observation!.Cuts);
        Assert.Null(reading.StoppedAfter);
        Assert.All(reading.Observation.Conversation, c => Assert.Equal((GitHubMark.Unknown, GitHubMark.Unknown), (c.EditedByAnother, c.Minimized)));
        Assert.All(reading.Observation.Reviews, r => Assert.Equal((GitHubMark.Unknown, GitHubMark.Unknown), (r.EditedByAnother, r.Minimized)));
        // The threads' own comments are known as before.
        Assert.All(reading.Observation.ReviewComments, c => Assert.Equal((GitHubMark.No, GitHubMark.No), (c.EditedByAnother, c.Minimized)));
    }

    [Theory]
    [InlineData("extensions", "isMinimized", "PullRequestReviewComment")]
    [InlineData("extensions", "databaseId", "Bot")]
    [InlineData("message", "editor", "PullRequestReview")]
    public async Task A_question_refused_for_a_field_GitHub_does_not_know_is_asked_once_more_without_those_fields_and_the_threads_are_read(string said, string field, string type)
    {
        var scene = new PrScene();
        var asked = new List<string>();
        scene.GitHub.On("/graphql", request =>
        {
            var query = (string)JsonNode.Parse(request.Content!.ReadAsStringAsync().Result)!["query"]!;
            lock (asked) asked.Add(query);
            if (query is GitHubClient.ReviewThreadsPlainQuery)
            {
                // As GitHub answers the question without them: a comment's number, and nothing else of it.
                var thread = Thread("PRRT_1", false, false);
                thread["comments"] = new JsonObject { ["totalCount"] = 2, ["pageInfo"] = new JsonObject { ["hasNextPage"] = false, ["endCursor"] = null }, ["nodes"] = new JsonArray(new JsonObject { ["databaseId"] = 301 }, new JsonObject { ["databaseId"] = 302 }) };
                return FakeGitHub.Answer(Threads(thread).ToJsonString());
            }
            var error = said == "extensions"
                ? new JsonObject { ["message"] = "x", ["extensions"] = new JsonObject { ["code"] = "undefinedField", ["typeName"] = type, ["fieldName"] = field } }
                : new JsonObject { ["message"] = $"Field '{field}' doesn't exist on type '{type}'" };
            return FakeGitHub.Answer(new JsonObject { ["errors"] = new JsonArray(error) }.ToJsonString());
        });

        var reading = await Reads(scene).ReadAsync(Request());

        // The reviews' question met the refusal first; the threads were then asked for without the fields at once, and the conversation's question not at all.
        Assert.Equal([GitHubClient.ReviewFactsQuery, GitHubClient.ReviewThreadsPlainQuery], asked);
        Assert.Equal(PrCompleteness.Complete, Read(reading).Completeness);
        Assert.Equal((false, false), (reading.Observation!.Threads.Single().Resolved, reading.Observation.Threads.Single().Cut));
        // The facts are not known, of anything: the interface could have said.
        Assert.All(reading.Observation.ReviewComments, c => Assert.Equal((GitHubMark.Unknown, GitHubMark.Unknown), (c.EditedByAnother, c.Minimized)));
        Assert.All(reading.Observation.Conversation, c => Assert.Equal((GitHubMark.Unknown, GitHubMark.Unknown), (c.EditedByAnother, c.Minimized)));
        Assert.All(reading.Observation.Reviews, r => Assert.Equal((GitHubMark.Unknown, GitHubMark.Unknown), (r.EditedByAnother, r.Minimized)));
    }

    [Fact]
    public async Task The_threads_question_refused_for_such_a_field_is_asked_once_more_without_it_and_no_third_time()
    {
        var scene = new PrScene();
        // No review and no comment in the conversation: the threads' question is the first to meet the refusal.
        scene.Route($"{R}/pulls/7/reviews?per_page=100", () => new JsonArray());
        scene.Route($"{R}/issues/7/comments?per_page=100", () => new JsonArray());
        scene.Graph(() => new JsonObject { ["errors"] = new JsonArray(new JsonObject { ["message"] = "Field 'minimizedReason' doesn't exist on type 'PullRequestReviewComment'" }) });

        var reading = await Reads(scene).ReadAsync(Request());

        // Refused without them too (here: by a fake that answers everything the same), the threads are not read, as for any error.
        Assert.Equal([GitHubClient.ReviewThreadsQuery, GitHubClient.ReviewThreadsPlainQuery], scene.Asked.Select(b => (string)JsonNode.Parse(b)!["query"]!));
        Assert.Empty(scene.AskedFacts);
        Short(Read(reading), PrSource.Threads, PrSourceState.Unsupported, "graphqlErrors");
    }

    [Theory]
    [InlineData("You have exceeded a secondary rate limit. Please wait a few minutes before you try again.", null, PrSourceState.Denied, GitHubClears.Later)]
    [InlineData("You have triggered an abuse detection mechanism.", null, PrSourceState.Denied, GitHubClears.Later)]
    [InlineData("Resource not accessible by integration", null, PrSourceState.Denied, GitHubClears.Never)]
    [InlineData("not json", null, PrSourceState.Denied, GitHubClears.Never)]
    [InlineData("Resource not accessible by integration", "retry-after", PrSourceState.RateLimited, GitHubClears.Later)]
    public async Task A_403_that_names_a_limit_clears_later_and_any_other_never(string message, string? header, string state, string clears)
    {
        var scene = new PrScene();
        scene.GitHub.Always = (request, _) =>
        {
            var path = request.RequestUri!.PathAndQuery;
            (string, string)[] headers = header == null ? [] : [(header, "30")];
            return Task.FromResult(path == $"{R}/pulls/7" ? FakeGitHub.Answer(scene.PullNow().ToJsonString())
                : path == $"{R}/commits/{MergeSha}" ? FakeGitHub.Answer(new JsonObject { ["sha"] = MergeSha, ["parents"] = new JsonArray(new JsonObject { ["sha"] = BaseSha }, new JsonObject { ["sha"] = HeadA }) }.ToJsonString())
                : FakeGitHub.Answer(message == "not json" ? message : new JsonObject { ["message"] = message }.ToJsonString(), HttpStatusCode.Forbidden, headers));
        };

        var reading = await Reads(scene).ReadAsync(Request());

        var snapshot = Read(reading);
        var checks = Source(snapshot, PrSource.Checks);
        Assert.Equal(state, checks.State);
        Assert.Equal(clears, CutOf(reading, PrSource.Checks).Clears);
        if (header == null)
        {
            // The source that was refused, and every source the stop after the second refusal left unread, clear the one way.
            Assert.Equal((GitHubStatus.Forbidden, "http403"), (reading.StoppedAfter, checks.Reason));
            Assert.All(reading.Observation!.Cuts.Where(c => c.Reason == "refusedTwice"), c => Assert.Equal(clears, c.Clears));
            Assert.Contains(reading.Observation.Cuts, c => c.Reason == "refusedTwice");
        }
        // Nothing of the refusal's words is kept anywhere.
        Assert.DoesNotContain("secondary", Everything(reading));
        Assert.DoesNotContain("abuse", Everything(reading));
        Assert.Equal((GitHubClears.Later, GitHubClears.Never, GitHubClears.Never, GitHubClears.Later), (GitHubClears.OfRefusals(GitHubStatus.Forbidden, true), GitHubClears.OfRefusals(GitHubStatus.Forbidden, false), GitHubClears.OfRefusals(GitHubStatus.Redirected, true), GitHubClears.OfRefusals(GitHubStatus.ServerError, false)));
    }

    // ---- R4 ----

    [Fact]
    public async Task Of_a_page_that_holds_more_than_was_asked_for_as_many_are_taken_as_were_asked_for_and_the_source_is_cut()
    {
        var scene = new PrScene();
        scene.Route($"{R}/commits/{HeadA}/check-runs?per_page=100&filter=all", () => new JsonObject
        {
            ["total_count"] = 2500, ["check_runs"] = new JsonArray([.. Enumerable.Range(1000, 2500).Select(i => (JsonNode)CheckRun(i, "check " + i, HeadA, "completed", "success"))]),
        });

        var reading = await Reads(scene).ReadAsync(Request());

        Short(Read(reading), PrSource.Checks, PrSourceState.Truncated, "pageOverfull");
        Assert.Equal(100, reading.Observation!.CheckRuns.Count);
        Assert.Equal(GitHubClears.Never, CutOf(reading, PrSource.Checks).Clears);
        OthersWhole(reading, PrSource.Checks);
    }

    [Fact]
    public async Task An_accounts_id_given_as_a_text_is_no_id()
    {
        var scene = new PrScene();
        scene.Route($"{R}/issues/7/comments?per_page=100", () =>
        {
            var comment = Comment(401, 2001, "Please also rename it.");
            comment["user"]!["id"] = "2001";
            return new JsonArray(comment);
        });

        var reading = await Reads(scene).ReadAsync(Request());

        Short(Read(reading), PrSource.Conversation, PrSourceState.Unsupported, "unread");
        Assert.Empty(reading.Observation!.Conversation);
    }

    [Theory]
    [InlineData("neither")]
    [InlineData("noCount")]
    [InlineData("noPageInfo")]
    [InlineData("moreAndNotWhere")]
    public async Task A_thread_that_does_not_say_how_many_comments_it_has_or_whether_there_are_more_is_not_taken_for_whole(string what)
    {
        var scene = new PrScene();
        scene.Graph(() =>
        {
            var thread = Thread("PRRT_1", false, false, 301, 302);
            var comments = (JsonObject)thread["comments"]!;
            if (what is "neither" or "noCount") comments.Remove("totalCount");
            if (what is "neither" or "noPageInfo") comments.Remove("pageInfo");
            if (what == "moreAndNotWhere") comments["pageInfo"] = new JsonObject { ["hasNextPage"] = true, ["endCursor"] = null };
            return Threads(thread);
        });

        var reading = await Reads(scene).ReadAsync(Request());

        Short(Read(reading), PrSource.Threads, PrSourceState.Truncated, "commentLimit");
        Assert.True(reading.Observation!.Threads.Single().Cut);
        OthersWhole(reading, PrSource.Threads);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_cursor_that_comes_round_again_ends_the_threads_as_cut_and_not_the_reading(bool ofOneThread)
    {
        var scene = new PrScene();
        scene.Graph(() =>
        {
            // Asked from wherever, GitHub answers the same page and says to go on from the same place.
            if (!ofOneThread) return Threads("CURSOR", 2, Thread("PRRT_1", false, false, 301, 302));
            var thread = Thread("PRRT_1", false, false, 301, 302);
            thread["comments"]!["totalCount"] = 900;
            thread["comments"]!["pageInfo"] = new JsonObject { ["hasNextPage"] = true, ["endCursor"] = "INNER" };
            JsonObject rest = new() { ["data"] = new JsonObject { ["node"] = new JsonObject { ["id"] = "PRRT_1", ["comments"] = new JsonObject { ["totalCount"] = 900, ["pageInfo"] = new JsonObject { ["hasNextPage"] = true, ["endCursor"] = "INNER" }, ["nodes"] = new JsonArray(ThreadComment(303)) } } } };
            return scene.Asked.Count > 0 && scene.Asked[^1].Contains("node(id:") ? rest : Threads(thread);
        });

        var reading = await Reads(scene).ReadAsync(Request());

        Short(Read(reading), PrSource.Threads, PrSourceState.Truncated, "nextRefused");
        Assert.Equal("PRRT_1", reading.Observation!.Threads.Single().Id);
        // Asked once, and once more from where it said: not a third time.
        Assert.Equal(2, scene.Asked.Count);
        OthersWhole(reading, PrSource.Threads);
    }

    // ---- R5 ----

    [Fact]
    public async Task A_kept_page_is_gone_by_on_GitHubs_word_for_an_hour_and_then_read_in_full_once()
    {
        var scene = new PrScene();
        var clock = new JournalClock(T0);
        var reads = Reads(scene, time: clock);
        Read(await reads.ReadAsync(Request(1)));
        // (Within one reading the pull request is asked at the end whether it changed since the beginning: one such question a reading, whatever its age.)
        Assert.Equal([$"{R}/pulls/7"], scene.Conditional);

        // Within the hour: asked whether it changed, and gone by on "not changed".
        clock.Pass(TimeSpan.FromMinutes(59));
        var second = await reads.ReadAsync(Request(2));
        Read(second);
        var (asked, unchanged, full) = (scene.Conditional.Count, scene.Unchanged.Count, scene.Full.Count);
        Assert.True(second.Unchanged > 10 && second.Unchanged == unchanged - 1, $"{unchanged} {second.Unchanged}");

        // "Not changed" made nothing newer. Past the hour every kept page is asked for with no validator: read in full, in as many requests.
        clock.Pass(TimeSpan.FromMinutes(2));
        var third = await reads.ReadAsync(Request(3));
        Read(third);
        Assert.Equal((asked + 1, unchanged + 1, 1), (scene.Conditional.Count, scene.Unchanged.Count, third.Unchanged));
        Assert.Equal(second.Requests, third.Requests);
        Assert.Equal(third.Requests - 4, scene.Full.Count - full);   // all but the last look and the three questions of the GraphQL API, which are kept as no page

        // And new again from then.
        clock.Pass(TimeSpan.FromMinutes(30));
        var fourth = await reads.ReadAsync(Request(4));
        Assert.Equal(second.Unchanged, fourth.Unchanged);
        Assert.Equal(TimeSpan.FromMinutes(60), new GitHubReadOptions().MaxKeptAge);
    }

    [Fact]
    public void When_a_page_was_read_is_kept_with_it_under_its_seal()
    {
        var secret = GitHubHostSecret.OfThisProcess();
        var at = new DateTime(2030, 1, 15, 8, 0, 7, DateTimeKind.Utc);
        var page = secret.Seal(new GitHubKeptPage("github.com", "R_1", "pull", "anonymous", 1, "https://api.github.com/x", "\"e\"", GitHubReads.DigestOf("{}"), "{}") { ReadAt = at });

        Assert.True(secret.Sealed(page));
        Assert.False(secret.Sealed(page with { ReadAt = at.AddHours(5) }));
        Assert.False(secret.Sealed(page with { ReadAt = null }));
        // One kept before the time was kept has the seal it had, and no time: as old as can be.
        var old = secret.Seal(page with { ReadAt = null, Seal = null });
        Assert.True(secret.Sealed(old));

        using var temp = new TempFolder();
        var clock = new JournalClock(T0);
        var journal = Journals.Open(temp, clock);
        Journals.Ok(Journals.Set(journal, Link, WatchState.Watching, PrPolicy.Observe, clock: clock));
        var owner = new PullRequestWatchOwner(journal, "window-1");
        Assert.Null(owner.Take());
        var store = new JournalPageStore(journal, new EngineeringTempStore(temp.Path, clock), owner);
        Assert.Null(store.Save(Link.Fingerprint, 1, [page, old with { Url = "https://api.github.com/y" }]));
        var loaded = new JournalPageStore(journal, new EngineeringTempStore(temp.Path, clock), owner).Load(Link.Fingerprint).Pages;
        Assert.Equal([at, null], loaded.Select(p => p.ReadAt));
        Assert.True(secret.Sealed(loaded[0]));
    }
}

internal static class JsonObjectTestExtensions
{
    /// <summary>The object with one of its members put otherwise.</summary>
    public static JsonObject Without(this JsonObject o, string name, JsonNode? instead)
    {
        o[name] = instead;
        return o;
    }
}
