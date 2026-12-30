using System.Text.Json.Nodes;
using LlamaTree.Git.GitHub;
using LlamaTree.Teams.Engineering.Facts;
using LlamaTree.Teams.Engineering.PullRequests;
using static LlamaTree.Tests.GitHubSamples;

namespace LlamaTree.Tests;

/// <summary>
/// The reviews, threads and comments of pull request #7 built by hand, as one reading would hand them over: complete
/// and current, with one bot that is LlamaTree's own, two reviewers the person named, "src/" as what a task may
/// touch, and a change of one hunk in src/Bookings.cs, until a test says otherwise.
/// </summary>
internal sealed class FeedbackCase
{
    public const string Bot = "9000", Reviewer = "2001", Second = "2002", Stranger = "2099", Bookings = "src/Bookings.cs";
    public const string Asked = "Check the end of the interval too.";

    public string Head { get; set; } = HeadA;
    public string Base { get; set; } = BaseSha;
    public string Lifecycle { get; set; } = PrLifecycle.Open;
    public bool Draft { get; set; }
    /// <summary>The most of one text that the reading keeps.</summary>
    public int Max { get; set; } = 4000;
    /// <summary>The name an account has on GitHub, where it is not "user" and its number.</summary>
    public Dictionary<string, string> Logins { get; } = [];
    /// <summary>What GitHub says of single comments beside their words.</summary>
    public List<PrCommentFact> Marked { get; } = [];
    public List<GitHubReview> Reviews { get; } = [];
    public List<GitHubReviewComment> Comments { get; } = [];
    public List<GitHubComment> Talk { get; } = [];
    public List<(string Id, List<string> Comments, bool? Resolved, bool? Outdated)> Threads { get; } = [];
    /// <summary>The threads read cut short, with how many comments GitHub counts in each (null where it did not say).</summary>
    public Dictionary<string, int?> CutThreads { get; } = [];
    /// <summary>Whether the reading says of each source not read whole whether reading again can clear it.</summary>
    public bool CutsSaid { get; set; } = true;
    public Dictionary<string, PrSourceStatus> Short { get; } = [];
    public PrFeedbackSettings Settings { get; set; } = new([Bot], [Reviewer, Second], ["src/"]);
    public PrChanges? Changes { get; set; } = new(HeadA, BaseSha, [new(Bookings, null, [new("RIGHT", 30, 50)])]);

    private GitHubAuthor Author(string id) => new(id, Logins.GetValueOrDefault(id) ?? "user" + id, id == Bot ? "Bot" : "User");

    public FeedbackCase Review(string id, string author, string state, string body = "", int minute = 0, string? commit = null)
    {
        Reviews.Add(new(id, Author(author), state, commit ?? Head, ChecksCase.At.AddMinutes(minute), GitHubBody.Of(body, Max)));
        return this;
    }

    /// <summary>A thread begun by one comment on a line.</summary>
    public FeedbackCase Thread(string id, string comment, string author, string body = Asked, string? review = "801", string? path = Bookings, int? line = 40, bool? resolved = false, bool? outdated = false,
        string? side = "RIGHT", string? commit = null, int? position = 7, int? from = null, string? fromSide = null)
    {
        Comments.Add(new(comment, review, null, Author(author), path, side, line, line, commit ?? Head, commit ?? Head, position, position, ChecksCase.At, GitHubBody.Of(body, Max))
        {
            StartLine = from, StartSide = from == null ? null : fromSide ?? side, CreatedAt = ChecksCase.At,
        });
        Threads.Add((id, [comment], resolved, outdated));
        return this;
    }

    /// <param name="minute">When it was written.</param>
    /// <param name="edited">When it was last changed, where that is later.</param>
    public FeedbackCase Reply(string thread, string comment, string author, string body, int minute = 0, int? edited = null)
    {
        var at = Threads.FindIndex(t => t.Id == thread);
        var root = Comments.Single(c => c.Id == Threads[at].Comments[0]);
        Comments.Add(root with { Id = comment, InReplyTo = root.Id, Author = Author(author), Body = GitHubBody.Of(body, Max), UpdatedAt = ChecksCase.At.AddMinutes(edited ?? minute), CreatedAt = ChecksCase.At.AddMinutes(minute), StartLine = null, StartSide = null });
        Threads[at].Comments.Add(comment);
        return this;
    }

    /// <summary>
    /// A comment of the thread that the thread, read cut short, does not list; the list of review comments has it. With
    /// <paramref name="counted"/> GitHub's count of the thread is the listed and these together; without, it says one more, which is in neither.
    /// </summary>
    public FeedbackCase Beyond(string thread, string comment, string author, string body = "More.", bool counted = true)
    {
        var at = Threads.FindIndex(t => t.Id == thread);
        var root = Comments.Single(c => c.Id == Threads[at].Comments[0]);
        Comments.Add(root with { Id = comment, InReplyTo = root.Id, Author = Author(author), Body = GitHubBody.Of(body, Max), StartLine = null, StartSide = null });
        var listed = Threads[at].Comments.Count;
        var beyond = Comments.Count(c => c.InReplyTo == root.Id && !Threads[at].Comments.Contains(c.Id));
        CutThreads[thread] = listed + beyond + (counted ? 0 : 1);
        if (!Short.ContainsKey(PrSource.Threads)) Cut(PrSource.Threads, PrSourceState.Truncated, "commentLimit");
        return this;
    }

    /// <summary>The change as hunks of the one file, on the right side.</summary>
    public FeedbackCase Hunks(params (int Start, int End)[] hunks)
    {
        Changes = new(Head, Base, [new(Bookings, null, [.. hunks.Select(h => new PrHunk("RIGHT", h.Start, h.End))])]);
        return this;
    }

    public FeedbackCase Say(string id, string author, string body)
    {
        Talk.Add(new(id, Author(author), ChecksCase.At, GitHubBody.Of(body, Max)));
        return this;
    }

    public FeedbackCase Edit(string comment, string body)
    {
        var at = Comments.FindIndex(c => c.Id == comment);
        Comments[at] = Comments[at] with { Body = GitHubBody.Of(body, Max), UpdatedAt = ChecksCase.At.AddMinutes(30) };
        return this;
    }

    public FeedbackCase Set(string thread, bool? resolved, bool? outdated = false)
    {
        var at = Threads.FindIndex(t => t.Id == thread);
        Threads[at] = (thread, Threads[at].Comments, resolved, outdated);
        return this;
    }

    public FeedbackCase Remove(string thread)
    {
        var at = Threads.FindIndex(t => t.Id == thread);
        Comments.RemoveAll(c => Threads[at].Comments.Contains(c.Id));
        Threads.RemoveAt(at);
        return this;
    }

    public FeedbackCase Cut(string source, string state = PrSourceState.Truncated, string? reason = null)
    {
        Short[source] = new(source, state, reason ?? state switch { PrSourceState.Truncated => "pageLimit", PrSourceState.Offline => "noAnswer", PrSourceState.RateLimited => "rateLimit", _ => state }, "It was not read to the end.");
        return this;
    }

    private string Version(List<string> ids) => Canonical.Digest("prThread", new JsonObject
    {
        ["comments"] = new JsonArray([.. ids.Select(id => (JsonNode)new JsonObject
        {
            ["id"] = id, ["body"] = Comments.FirstOrDefault(c => c.Id == id)?.Body.Digest, ["updatedAt"] = Comments.FirstOrDefault(c => c.Id == id)?.UpdatedAt?.ToString("o"),
        })]),
    });

    public PrSnapshot Snapshot(long sequence = 1) => PrSnapshot.Of(PrScene.Link.Fingerprint, Head, Base, null, Lifecycle, Draft,
        [.. PrSource.Observed.Select(s => Short.GetValueOrDefault(s) ?? PrScene.Whole(s)), PrScene.Whole(PrSource.Policy), new PrSourceStatus(PrSource.ProjectList, PrSourceState.NotRead, "noList", null)],
        [.. Reviews.Select(r => new PrApproval(r.Id, r.Author.Id, r.State, r.Commit))], [], [], [.. Threads.Select(t => new PrThread(t.Id, Version(t.Comments), t.Resolved, t.Outdated))], sequence, ChecksCase.At);

    /// <summary>The pull request's description; null for a reading that did not read it.</summary>
    public string? Description { get; set; } = "";
    /// <summary>The link the reading says it is of.</summary>
    public string? ObservedLink { get; set; } = PrScene.Link.Fingerprint;
    public PrLink? Link { get; set; } = PrScene.Link;

    public PrObservation Observation()
    {
        var pull = new GitHubPull(7, "PR_kwDO7", Lifecycle == PrLifecycle.Open ? "open" : "closed", Lifecycle == PrLifecycle.Merged, Draft, "A fix", "https://github.com/up/repo/pull/7",
            new GitHubPullSide("fix", Head, "alice", new GitHubRepoRef(Alice.Id, Alice.Node, Alice.Owner, Alice.Name)), new GitHubPullSide("main", Base, "up", new GitHubRepoRef(Up.Id, Up.Node, Up.Owner, Up.Name)));
        return new(new GitHubPullState(pull, null, true) { Body = Description == null ? null : GitHubBody.Of(Description, Max) }, [], [], [], [], [], [], [.. Reviews], [.. Comments], [.. Talk],
            [.. Threads.Select(t => new GitHubThread(t.Id, t.Comments.FirstOrDefault(), [.. t.Comments], t.Resolved, t.Outdated, Version(t.Comments)) { Cut = CutThreads.ContainsKey(t.Id), Total = CutThreads.TryGetValue(t.Id, out var total) ? total : t.Comments.Count })], new(false, [], null, null, []), null, [])
        {
            Link = ObservedLink, Cuts = CutsSaid ? [.. Short.Values.Select(c => new GitHubCut(c.Source, c.State, c.Reason ?? c.State, GitHubClears.Of(c.Reason)))] : [],
        };
    }

    public PrFeedbackAsk Ask(string freshness = PrFreshness.Current, IReadOnlyList<PrFeedbackSeen>? previous = null, IReadOnlyList<string>? known = null, string? head = null, string? @base = null) =>
        new(Snapshot(), Observation(), freshness, Settings, Changes, previous, known, PrScene.Address, head, @base, Link) { Marked = Marked.Count == 0 ? null : [.. Marked] };

    public PrFeedbackSorted Sort(PrFeedbackSorted? before = null) => PullRequestFeedback.Sort(Ask(previous: before?.Seen, known: before?.Keys));

    /// <summary>One request for a change, on a line of the change, by a reviewer the person named, in a review that requests changes.</summary>
    public static FeedbackCase Requested(string body = Asked) => new FeedbackCase().Review("801", Reviewer, PrReviewState.ChangesRequested).Thread("T1", "301", Reviewer, body);
}

internal static class FeedbackAsserts
{
    public static PrFeedbackItem Item(this PrFeedbackSorted sorted, string kind, string id) => sorted.Items.Single(i => i.Ref.Kind == kind && i.Ref.Id == id);

    public static PrFeedbackItem Thread(this PrFeedbackSorted sorted, string id = "T1") => sorted.Item(FeedbackKind.Thread, id);

    /// <summary>A sorting as text. Without <paramref name="quoted"/>, everything but the quoted text itself: what LlamaTree says and goes by.</summary>
    public static string Said(PrFeedbackSorted s, bool quoted = true)
    {
        string Q(IEnumerable<PrQuoted> q) => string.Join(";", q.Select(x => $"{x.From}|{(quoted ? x.Text : "")}|{x.Digest}|{x.Cut}|{x.Path}|{x.Line}|{x.Redacted}|{x.AuthorId}|{(quoted ? x.Author : "")}|{x.Trusted}"));
        return string.Join("\n",
        [
            s.State, s.Reason ?? "-", s.Why, s.Complete.ToString(), $"{s.DescriptionRead}|{string.Join(",", s.DescriptionMentions)}|{(s.Description == null ? "" : Q([s.Description]))}", $"{s.MoreItems}|{s.MoreProposals}|{s.MoreRequests}|{s.Malformed}", s.Link ?? "-", s.Head ?? "-", s.Base ?? "-", s.Snapshot ?? "-",
            .. s.Items.Select(i => $"I {i.Ref}|{i.AuthorId}|{i.Author}|{i.Trusted}|{i.ReviewState}|{i.Commit}|{i.OfHead}|{i.Path}|{i.Side}|{i.Line}|{i.Located}|{i.File}|{i.Resolved}|{i.Outdated}|{i.Class}|{i.Disposition}|{i.Reason}|{i.Why}|{i.Change}|{i.Seen}|{i.Source}|{Q(i.Quoted)}|{string.Join(",", i.Mentions)}|{i.Identity}"),
            .. s.Proposals.Select(p => $"P {p.Key}|{p.Link}|{p.Head}|{p.Base}|{p.Snapshot}|{string.Join(",", p.Feedback)}|{string.Join(",", p.Authors)}|{string.Join(",", p.PermittedFiles)}|{string.Join(",", p.Exclusions)}|{string.Join(",", p.Sources)}|{Q(p.Quoted)}|{string.Join(",", p.Needs)}|{p.New}|{p.Identity}|{string.Join(",", p.Members)}|{p.Carried}|{Q(p.AlsoSaid)}"),
            .. s.Requests.Select(r => $"R {r.Key}|{r.To}|{r.Reason}|{string.Join(",", r.Feedback)}|{r.Why}|{r.New}|{r.More}"),
            .. s.Gone.Select(g => "G " + g),
        ]);
    }
}
