using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using LlamaTree.Git.GitHub;
using LlamaTree.Teams.Engineering.PullRequests;
using static LlamaTree.Tests.GitHubSamples;

namespace LlamaTree.Tests;

/// <summary>
/// Pull request #7 of up/repo (from alice's fork) as GitHub answers everything a snapshot is read from, for whichever
/// commit its branch is at: three check runs over two pages, two commit statuses, one workflow run with two jobs, a
/// review, a thread of two comments, one comment in the conversation, and a branch that nothing protects. Every
/// answer carries a validator, and is answered "not changed" to whoever sends it back; who asked what, and how, is noted.
/// </summary>
internal sealed class PrScene
{
    public const string R = "/repos/up/repo", MergeSha = "4444444444444444444444444444444444444444", HeadC = "5555555555555555555555555555555555555555";

    public FakeGitHub GitHub { get; } = Network();
    /// <summary>The commit the pull request's branch is at now. Changed, it has been pushed to.</summary>
    public string Head { get; set; } = HeadA;
    public string State { get; set; } = "open";
    public bool Merged { get; set; }
    /// <summary>The paths answered in full, and the ones answered "not changed", in order.</summary>
    public List<string> Full { get; } = [];
    public List<string> Unchanged { get; } = [];
    /// <summary>The paths that were asked for with a validator.</summary>
    public List<string> Conditional { get; } = [];
    /// <summary>Called with the path before each answer: a test moves the scene, or the clock, in the middle of a reading.</summary>
    public Action<string>? Before { get; set; }
    /// <summary>Whether a validator sent back is answered "not changed" whatever the page is now.</summary>
    public bool AlwaysUnchanged { get; set; }

    public static PrLink Link => new("github.com", Up.Node, Alice.Node, "refs/heads/main", "refs/heads/fix", "repo-identity-1", "run1", 7, "PR_kwDO7", null);
    public static PrAddress Address => new("github.com", "up", "repo", 7);
    public static PrReadRequest Request(long sequence = 1, PrProjectList? project = null) => new(Link, Address, sequence, Project: project);

    public PrScene()
    {
        Route($"{R}/pulls/7", () => PullNow());
        Route($"{R}/pulls/7/reviews?per_page=100", () => new JsonArray(Review(801, 2001, "APPROVED", Head)));
        Route($"{R}/pulls/7/comments?per_page=100", () => new JsonArray(ReviewComment(301, 2001, "Check the end of the interval too.", Head), ReviewComment(302, 2002, "Done.", Head, inReplyTo: 301)));
        Route($"{R}/issues/7/comments?per_page=100", () => new JsonArray(Comment(401, 2003, "Thanks for picking this up.")));
        Route($"{R}/rules/branches/main?per_page=100", () => new JsonArray());
        Route($"{R}/branches/main", () => new JsonObject { ["name"] = "main", ["protected"] = false });
        Graph(() => Threads(Thread("PRRT_1", false, false, 301, 302)));
        Commit(HeadA);
        Commit(HeadB);
    }

    public JsonObject PullNow()
    {
        var pull = Pull(7, Alice, headSha: Head, state: State, merged: Merged);
        pull["merge_commit_sha"] = MergeSha;
        pull["mergeable"] = true;
        return pull;
    }

    /// <summary>Everything GitHub says of one commit of the branch.</summary>
    public PrScene Commit(string head)
    {
        Route($"{R}/commits/{MergeSha}", () => new JsonObject { ["sha"] = MergeSha, ["parents"] = new JsonArray(new JsonObject { ["sha"] = BaseSha }, new JsonObject { ["sha"] = Head }) });
        var next = ("Link", $"<https://api.github.com/repositories/101/commits/{head}/check-runs?per_page=100&filter=all&page=2>; rel=\"next\", <https://api.github.com/repositories/101/commits/{head}/check-runs?per_page=100&filter=all&page=2>; rel=\"last\"");
        Route($"{R}/commits/{head}/check-runs?per_page=100&filter=all", () => new JsonObject { ["total_count"] = 3, ["check_runs"] = new JsonArray(CheckRun(11, "build", head, "completed", "success"), CheckRun(12, "test", head, "completed", "failure", annotations: 1)) }, next);
        Route($"/repositories/101/commits/{head}/check-runs?per_page=100&filter=all&page=2", () => new JsonObject { ["total_count"] = 3, ["check_runs"] = new JsonArray(CheckRun(13, "test", head, "completed", "success", app: "other-ci", appId: 77)) });
        Route($"{R}/commits/{head}/check-suites?per_page=100", () => new JsonObject { ["total_count"] = 1, ["check_suites"] = new JsonArray(new JsonObject
        {
            ["id"] = 600, ["head_sha"] = head, ["status"] = "completed", ["conclusion"] = "failure", ["app"] = new JsonObject { ["id"] = 15368, ["slug"] = "github-actions" }, ["latest_check_runs_count"] = 2,
        }) });
        Route($"{R}/check-runs/12/annotations?per_page=50", () => new JsonArray(new JsonObject
        {
            ["path"] = "src/Bookings.cs", ["start_line"] = 40, ["end_line"] = 41, ["annotation_level"] = "failure", ["title"] = "Overlap accepted", ["message"] = "Expected 409, was 201.",
        }));
        Route($"{R}/commits/{head}/statuses?per_page=100", () => new JsonArray(Status(501, "ci/legacy", "success"), Status(500, "ci/legacy", "pending")));
        Route($"{R}/commits/{head}/status?per_page=100", () => new JsonObject { ["state"] = "success", ["sha"] = head, ["total_count"] = 1, ["statuses"] = new JsonArray(Status(501, "ci/legacy", "success")) });
        Route($"{R}/actions/runs?head_sha={head}&per_page=100", () => new JsonObject { ["total_count"] = 1, ["workflow_runs"] = new JsonArray(Run(9001, 1, head, "completed", "failure")) });
        Route($"{R}/actions/runs/9001", () => Run(9001, 1, Head, "completed", "failure"));
        Route($"{R}/actions/runs/9001/attempts/1/jobs?per_page=100", () => new JsonObject { ["total_count"] = 2, ["jobs"] = new JsonArray(Job(11, 9001, 1, "build", Head, "completed", "success"), Job(12, 9001, 1, "test", Head, "completed", "failure")) });
        return this;
    }

    private static string ETag(string body) => "\"" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(body)))[..32] + "\"";

    /// <summary>Answers <paramref name="path"/> with what <paramref name="json"/> gives at that moment, under a validator of that answer.</summary>
    public PrScene Route(string path, Func<JsonNode> json, params (string Name, string Value)[] headers)
    {
        GitHub.On(path, request =>
        {
            Before?.Invoke(path);
            var body = json().ToJsonString();
            var etag = ETag(body);
            var sent = request.Headers.TryGetValues("If-None-Match", out var values) ? values.First() : null;
            if (sent != null) lock (Conditional) Conditional.Add(path);
            if (sent != null && (sent == etag || AlwaysUnchanged))
            {
                lock (Unchanged) Unchanged.Add(path);
                var same = new HttpResponseMessage(HttpStatusCode.NotModified);
                same.Headers.TryAddWithoutValidation("ETag", sent);
                return same;
            }
            lock (Full) Full.Add(path);
            return FakeGitHub.Answer(body, HttpStatusCode.OK, [.. headers, ("ETag", etag)]);
        });
        return this;
    }

    /// <summary>Answers a path one way, whatever is sent.</summary>
    public PrScene Fail(string path, HttpStatusCode status, params (string Name, string Value)[] headers)
    {
        GitHub.On(path, _ =>
        {
            Before?.Invoke(path);
            return FakeGitHub.Answer("{\"message\":\"EVILMARKER " + FakeCredentials.Token + "\"}", status, headers);
        });
        return this;
    }

    /// <summary>The bodies sent to the GraphQL API about the threads.</summary>
    public List<string> Asked { get; } = [];

    /// <summary>The bodies sent to the GraphQL API about what it says of the conversation's comments and of the reviews beside their words.</summary>
    public List<string> AskedFacts { get; } = [];

    /// <summary>
    /// What the GraphQL API answers about the reviews (true) or the conversation's comments (false). Without one: the scene's own
    /// review and comment, never edited and not minimised.
    /// </summary>
    public Func<bool, JsonNode>? Facts { get; set; }

    /// <summary>The same, as a whole answer (a failure, say); null from it to answer as <see cref="Facts"/> says.</summary>
    public Func<bool, HttpResponseMessage?>? FactsAnswered { get; set; }

    /// <summary>An answer to that question: these, and no more of them.</summary>
    public static JsonObject FactsOf(bool reviews, params JsonObject[] nodes) => new()
    {
        ["data"] = new JsonObject
        {
            ["repository"] = new JsonObject
            {
                ["pullRequest"] = new JsonObject
                {
                    ["id"] = "PR_kwDO7",
                    [reviews ? "reviews" : "comments"] = new JsonObject { ["pageInfo"] = new JsonObject { ["hasNextPage"] = false, ["endCursor"] = null }, ["nodes"] = new JsonArray([.. nodes]) },
                },
            },
        },
    };

    public PrScene Graph(Func<JsonNode> json)
    {
        GitHub.On("/graphql", request =>
        {
            Before?.Invoke("/graphql");
            var body = request.Content!.ReadAsStringAsync().Result;
            var query = (string?)JsonNode.Parse(body)!["query"];
            if (query is GitHubClient.ConversationFactsQuery or GitHubClient.ReviewFactsQuery)
            {
                lock (AskedFacts) AskedFacts.Add(body);
                var reviews = query == GitHubClient.ReviewFactsQuery;
                if (FactsAnswered?.Invoke(reviews) is { } whole) return whole;
                return FakeGitHub.Answer((Facts?.Invoke(reviews) ?? FactsOf(reviews, ThreadComment(reviews ? 801 : 401))).ToJsonString());
            }
            lock (Asked) Asked.Add(body);
            return FakeGitHub.Answer(json().ToJsonString());
        });
        return this;
    }

    // ---- GitHub's answers, as far as they are read ----

    public static JsonObject User(long id, string? login = null, string type = "User") => new() { ["id"] = id, ["login"] = login ?? "user" + id, ["type"] = type };

    public static JsonObject CheckRun(long id, string name, string head, string status, string? conclusion, string app = "github-actions", long appId = 15368, int annotations = 0) => new()
    {
        ["id"] = id, ["name"] = name, ["head_sha"] = head, ["status"] = status, ["conclusion"] = conclusion, ["details_url"] = $"https://github.com/up/repo/actions/runs/9001/job/{id}",
        ["app"] = new JsonObject { ["id"] = appId, ["slug"] = app }, ["check_suite"] = new JsonObject { ["id"] = 600 }, ["output"] = new JsonObject { ["title"] = name, ["annotations_count"] = annotations },
    };

    public static JsonObject Status(long id, string context, string state, long creator = 3001) => new()
    {
        ["id"] = id, ["context"] = context, ["state"] = state, ["description"] = "A status", ["target_url"] = "https://ci.example/1", ["creator"] = User(creator), ["created_at"] = "2030-01-15T07:00:00Z", ["updated_at"] = "2030-01-15T07:00:00Z",
    };

    public static JsonObject Run(long id, int attempt, string head, string status, string? conclusion, string name = "CI", string @event = "pull_request") => new()
    {
        ["id"] = id, ["run_attempt"] = attempt, ["name"] = name, ["event"] = @event, ["head_sha"] = head, ["status"] = status, ["conclusion"] = conclusion, ["workflow_id"] = 70, ["path"] = ".github/workflows/ci.yml",
    };

    public static JsonObject Job(long id, long run, int attempt, string name, string head, string status, string? conclusion) => new()
    {
        ["id"] = id, ["run_id"] = run, ["run_attempt"] = attempt, ["name"] = name, ["head_sha"] = head, ["status"] = status, ["conclusion"] = conclusion,
    };

    public static JsonObject Review(long id, long author, string state, string? commit, string body = "Looks right.") => new()
    {
        ["id"] = id, ["node_id"] = "PRR_" + id, ["user"] = User(author), ["state"] = state, ["commit_id"] = commit, ["submitted_at"] = "2030-01-15T07:30:00Z", ["body"] = body,
    };

    public static JsonObject ReviewComment(long id, long author, string body, string commit, long? inReplyTo = null, string updated = "2030-01-15T07:31:00Z")
    {
        var comment = new JsonObject
        {
            ["id"] = id, ["node_id"] = "PRRC_" + id, ["pull_request_review_id"] = 801, ["user"] = User(author), ["path"] = "src/Bookings.cs", ["side"] = "RIGHT", ["line"] = 40, ["original_line"] = 38,
            ["commit_id"] = commit, ["original_commit_id"] = commit, ["position"] = 7, ["original_position"] = 5, ["body"] = body, ["created_at"] = "2030-01-15T07:31:00Z", ["updated_at"] = updated,
        };
        if (inReplyTo != null) comment["in_reply_to_id"] = inReplyTo;
        return comment;
    }

    public static JsonObject Comment(long id, long author, string body) => new() { ["id"] = id, ["node_id"] = "IC_" + id, ["user"] = User(author), ["body"] = body, ["created_at"] = "2030-01-15T07:40:00Z", ["updated_at"] = "2030-01-15T07:40:00Z" };

    /// <summary>A thread as GitHub's GraphQL API gives one that came whole: how many comments it has, that there are no more, and each comment never edited and not minimised.</summary>
    public static JsonObject Thread(string id, bool resolved, bool outdated, params long[] comments) => new()
    {
        ["id"] = id, ["isResolved"] = resolved, ["isOutdated"] = outdated,
        ["comments"] = new JsonObject
        {
            ["totalCount"] = comments.Length, ["pageInfo"] = new JsonObject { ["hasNextPage"] = false, ["endCursor"] = null },
            ["nodes"] = new JsonArray([.. comments.Select(c => (JsonNode)ThreadComment(c))]),
        },
    };

    /// <summary>One comment of a thread, as the GraphQL API gives it.</summary>
    /// <param name="editor">The account that last edited it; null when nobody did.</param>
    /// <param name="minimized">Why it is minimised; null when it is not.</param>
    public static JsonObject ThreadComment(long id, long? editor = null, string? minimized = null, string editorKind = "User") => new()
    {
        ["databaseId"] = id, ["isMinimized"] = minimized != null, ["minimizedReason"] = minimized, ["lastEditedAt"] = editor == null ? null : "2030-01-15T08:00:00Z",
        ["editor"] = editor == null ? null : new JsonObject { ["__typename"] = editorKind, ["databaseId"] = editor },
    };

    public static JsonObject Threads(params JsonObject[] threads) => Threads(null, threads.Length, threads);

    public static JsonObject Threads(string? next, int total, params JsonObject[] threads) => new()
    {
        ["data"] = new JsonObject
        {
            ["repository"] = new JsonObject
            {
                ["pullRequest"] = new JsonObject
                {
                    ["id"] = "PR_kwDO7",
                    ["reviewThreads"] = new JsonObject { ["totalCount"] = total, ["pageInfo"] = new JsonObject { ["hasNextPage"] = next != null, ["endCursor"] = next }, ["nodes"] = new JsonArray([.. threads]) },
                },
            },
        },
    };

    // ---- what a reading of the scene has to come to ----

    public static PrSourceStatus Whole(string source) => new(source, PrSourceState.Complete, null, null);

    /// <summary>The snapshot the scene comes to while nothing is wrong with any answer, written out by hand: what a reading has to equal by its fingerprint.</summary>
    public static PrSnapshot Expected(string head, string thread, long sequence, DateTime at) => PrSnapshot.Of(Link.Fingerprint, head, BaseSha, new PrTestMerge(MergeSha, [BaseSha, head]), PrLifecycle.Open, false,
        [.. PrSource.Observed.Select(Whole), Whole(PrSource.Policy), new PrSourceStatus(PrSource.ProjectList, PrSourceState.NotRead, "noList", null)],
        [new PrApproval("801", "2001", PrReviewState.Approved, head)],
        [
            // Each with the digest of its name as GitHub gave it, which here is the name as it is shown.
            new PrCheck(PrCheckSource.CheckRun, "11", "github-actions", "build", head, PrCheckStatus.Completed, PrConclusion.Success, "9001", 1) { NameDigest = PrCheck.DigestOfName("build") },
            new PrCheck(PrCheckSource.CheckRun, "12", "github-actions", "test", head, PrCheckStatus.Completed, PrConclusion.Failure, "9001", 1) { NameDigest = PrCheck.DigestOfName("test") },
            new PrCheck(PrCheckSource.CheckRun, "13", "other-ci", "test", head, PrCheckStatus.Completed, PrConclusion.Success, null, null) { NameDigest = PrCheck.DigestOfName("test") },
            new PrCheck(PrCheckSource.CommitStatus, "500", "user:3001", "ci/legacy", head, PrCheckStatus.Waiting, null, null, null) { NameDigest = PrCheck.DigestOfName("ci/legacy") },
            new PrCheck(PrCheckSource.CommitStatus, "501", "user:3001", "ci/legacy", head, PrCheckStatus.Completed, PrConclusion.Success, null, null) { NameDigest = PrCheck.DigestOfName("ci/legacy") },
        ],
        [new PrRunAttempt("9001", 1, "CI", "pull_request", head, PrCheckStatus.Completed, PrConclusion.Failure) { WorkflowId = "70" }],
        [new PrThread("PRRT_1", thread, false, false)], sequence, at);

    /// <summary>Nothing was asked but to read: GETs of GitHub's API, and the one question its GraphQL API is asked, which is no mutation.</summary>
    public void AssertOnlyReads()
    {
        Assert.All(GitHub.Seen, s =>
        {
            Assert.Equal(("https", "api.github.com", 443, ""), (s.Uri.Scheme, s.Uri.Host, s.Uri.Port, s.Uri.UserInfo));
            Assert.DoesNotContain(FakeCredentials.Token, s.Uri.OriginalString);
            if (s.Method == "POST") Assert.Equal("/graphql", s.Uri.PathAndQuery);
            else Assert.Equal("GET", s.Method);
        });
        Assert.All(Asked, body =>
        {
            // The words are the constant ones; what stands beside them is values, which may hold any word and are no part of the question.
            Assert.Contains((string)JsonNode.Parse(body)!["query"]!, GitHubClient.Questions);
            Assert.DoesNotContain("mutation", (string)JsonNode.Parse(body)!["query"]!, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(["query", "variables"], JsonNode.Parse(body)!.AsObject().Select(p => p.Key));
        });
    }
}

/// <summary>A page store a test fills by hand, and that notes what it was asked to keep.</summary>
internal sealed class HandPageStore : IGitHubPageStore
{
    public GitHubKept Kept { get; set; } = GitHubKept.None;
    public List<(long Sequence, int Pages)> Saved { get; } = [];

    public GitHubKept Load(string scope) => Kept;

    public string? Save(string scope, long sequence, IReadOnlyList<GitHubKeptPage> pages)
    {
        if (sequence <= Kept.Sequence) return IGitHubPageStore.Late;
        Saved.Add((sequence, pages.Count));
        Kept = new(sequence, pages);
        return null;
    }

    public void Drop(string scope) => Kept = GitHubKept.None;

    public void Forget(string scope, bool cursor = true) => Kept = GitHubKept.None;
}
