using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering.Facts;
using LlamaTree.Teams.Engineering.PullRequests;

namespace LlamaTree.Tests;

/// <summary>
/// What is kept of a pull request: which one it is (<see cref="PrLink"/>), what GitHub said of it at one reading
/// (<see cref="PrSnapshot"/>), a repair that was agreed for it (<see cref="RepairIntent"/>) and one thing to be done
/// on GitHub (<see cref="ActionIntent"/>). Each is known by full object ids and the provider's own ids, compared by
/// one fingerprint that doesn't change with the order things were read in or with when, and refused when it isn't whole.
/// </summary>
public class EngineeringGitHubFactsTests
{
    private const string Head = "7c1e9a4b5d2f8061a3c4e5f60718293a4b5c6d7e", Other = "5e4d3c2b1a0f9e8d7c6b5a493827160f5e4d3c2b";

    private static JsonArray Reversed(JsonNode list) => new([.. list.AsArray().Reverse().Select(n => n!.DeepClone())]);

    private static JsonObject Refingerprinted(JsonObject snapshot)
    {
        // What the watcher would do: work the fingerprint out from what it read, and keep it with it.
        snapshot["fingerprint"] = "sha256:" + new string('0', 64);
        var read = PrSnapshot.Read(snapshot.ToJsonString());
        Assert.Equal(FactProblem.Fingerprint, read.Problem);
        snapshot["fingerprint"] = PrSnapshot.FingerprintOf(snapshot);
        return snapshot;
    }

    // ---- which pull request ----

    [Fact]
    public void A_link_is_known_by_the_repositories_ids_full_refs_and_the_pull_requests_own_id()
    {
        var link = FactFixtures.Link();

        Assert.Equal(("github.com", "R_kgDOExample1", "R_kgDOExample2", "refs/heads/main", "refs/heads/fix"), (link.Host, link.BaseRepositoryId, link.HeadRepositoryId, link.BaseRef, link.HeadRef));
        Assert.Equal((12, "PR_kwDOExample12", "run1", "repo-identity-1", PrLinkState.Confirmed), (link.Number, link.NodeId, link.RunId, link.LocalRepository, link.State));
        Assert.Null(link.Problem);

        // Two forks with a branch of the same name are two links; so are two pull requests from one branch.
        Assert.NotEqual(link.Fingerprint, (link with { HeadRepositoryId = "R_kgDOExample3" }).Fingerprint);
        Assert.NotEqual(link.Fingerprint, (link with { Number = 13, NodeId = "PR_kwDOExample13" }).Fingerprint);
        Assert.NotEqual(link.Fingerprint, (link with { LocalRepository = "repo-identity-2" }).Fingerprint);
        Assert.NotEqual(link.Fingerprint, (link with { RunId = null }).Fingerprint);
    }

    [Theory]
    [InlineData("headRef", "fix")]                        // a branch's name alone is not a ref
    [InlineData("baseRef", "main")]
    [InlineData("headRef", "refs/heads/a..b")]
    [InlineData("headRef", "refs/heads/with space")]
    [InlineData("host", "https://github.com")]            // a host, not an address
    [InlineData("host", "GitHub.com")]
    [InlineData("host", "github.com/owner")]
    [InlineData("number", 0)]
    [InlineData("nodeId", "")]
    public void A_link_that_names_something_loosely_is_refused(string property, object value)
    {
        var node = FactFixtures.Node(FactFixtures.ConfirmedLink);
        node[property] = value is int n ? n : (string)value;

        Assert.Equal(FactProblem.Invalid, FactFixtures.RefusedFor(PrLink.Read(node.ToJsonString())));
    }

    [Fact]
    public void A_draft_that_hasnt_been_made_yet_is_a_pending_link_until_its_number_is_confirmed()
    {
        var pending = FactFixtures.Link(FactFixtures.PendingLink);

        Assert.Equal((PrLinkState.Pending, null, null, "operation-2"), (pending.State, pending.Number, pending.NodeId, pending.PendingOperation));

        var confirmed = pending.Confirm(31, "PR_kwDOExample31");
        Assert.Equal((PrLinkState.Confirmed, 31, "PR_kwDOExample31", "operation-2"), (confirmed.State, confirmed.Number, confirmed.NodeId, confirmed.PendingOperation));
        Assert.Null(confirmed.Problem);
        Assert.NotEqual(pending.Fingerprint, confirmed.Fingerprint);

        // Half of the two, or neither with nothing that is making it, is no link.
        foreach (var (property, value) in new (string, JsonNode?)[] { ("nodeId", "PR_kwDOExample31"), ("number", 31), ("pendingOperation", null) })
        {
            var node = FactFixtures.Node(FactFixtures.PendingLink);
            node[property] = value;
            Assert.Equal((property, FactProblem.Invalid), (property, FactFixtures.RefusedFor(PrLink.Read(node.ToJsonString()))));
        }
    }

    [Fact]
    public void Something_absent_has_to_be_written_as_absent()
    {
        // A value that may be absent is written as null. Left out, nothing says whether it was absent or lost.
        foreach (var (file, record, property) in new[] { (FactFixtures.ConfirmedLink, PrLink.Record, "pendingOperation"), (FactFixtures.PendingLink, PrLink.Record, "number"), (FactFixtures.RedSnapshot, PrSnapshot.Record, "merge"),
                     (FactFixtures.Repair, RepairIntent.Record, "superseded"), (FactFixtures.Push, ActionIntent.Record, "receipt"), (FactFixtures.Push, ActionIntent.Record, "bodyDigest") })
        {
            var node = FactFixtures.Node(file);
            node.Remove(property);
            Assert.Equal((file, property, FactProblem.Missing), (file, property, FactFixtures.Read(record, node.ToJsonString()).Problem));
        }
    }

    // ---- what GitHub said at one reading ----

    [Fact]
    public void A_snapshot_keeps_the_head_the_base_and_githubs_own_test_merge_apart()
    {
        var s = FactFixtures.Snapshot();

        Assert.Equal((Head, "0a1b2c3d4e5f60718293a4b5c6d7e8f901234567", "9f8e7d6c5b4a39281706f5e4d3c2b1a098765432"), (s.Head, s.Base, s.Merge!.Commit));
        Assert.Equal([s.Base, s.Head], s.Merge.Parents);
        Assert.Equal((PrLifecycle.Open, false, PrCompleteness.Incomplete, 7L), (s.Lifecycle, s.Draft, s.Completeness, s.Sequence));
        Assert.Equal(new DateTime(2030, 1, 15, 8, 5, 0, DateTimeKind.Utc), s.FetchedAt);
        Assert.Equal(DateTimeKind.Utc, s.FetchedAt.Kind);
        // Two jobs of the same name are two checks, and a second go at one is kept beside the first.
        Assert.Equal(6, s.Checks.Count);
        Assert.Equal(2, s.Checks.Count(c => c.Name == "test (macos-arm)"));
        Assert.Equal(2, s.Attempts.Count);
        // Whether a thread is resolved can be unknown, which is neither yes nor no.
        Assert.Equal([false, null], s.Threads.OrderBy(t => t.Id, StringComparer.Ordinal).Select(t => t.Resolved));
        Assert.Contains(s.Sources, x => x is { Source: PrSource.Policy, State: PrSourceState.Denied });
        Assert.Null(s.Problem);
    }

    [Fact]
    public void A_snapshots_fingerprint_is_the_same_whatever_order_things_were_read_in_and_whenever()
    {
        var first = FactFixtures.Snapshot();
        var node = FactFixtures.Node(FactFixtures.RedSnapshot);
        foreach (var set in new[] { "sources", "approvals", "checks", "attempts", "threads" }) node[set] = Reversed(node[set]!);
        node["fetchedAt"] = "2030-01-15T09:30:00.0000000Z";
        node["sequence"] = 8;

        var again = FactFixtures.Whole(PrSnapshot.Read(node.ToJsonString()));

        // The same facts read later, in another order: a duplicate, by its fingerprint.
        Assert.Equal(first.Fingerprint, again.Fingerprint);
        Assert.NotEqual((first.FetchedAt, first.Sequence), (again.FetchedAt, again.Sequence));
        // And what is written of it lists every set in one order.
        Assert.Equal(first.ToJson()["checks"]!.ToJsonString(), again.ToJson()["checks"]!.ToJsonString());
    }

    [Fact]
    public void A_snapshots_fingerprint_changes_with_anything_it_says()
    {
        var first = FactFixtures.Snapshot();
        var changes = new Action<JsonObject>[]
        {
            n => n["head"] = Other,
            n => n["base"] = Other,
            n => n["merge"] = null,
            n => n["merge"]!["parents"] = Reversed(n["merge"]!["parents"]!),   // which parent is first is part of what a merge is
            n => n["lifecycle"] = PrLifecycle.Merged,
            n => n["draft"] = true,
            n => n["checks"]![2]!["conclusion"] = "success",
            n => n["checks"]![4]!["attempt"] = 3,
            n => n["checks"]!.AsArray().RemoveAt(5),
            n => n["approvals"]![0]!["state"] = PrReviewState.Approved,
            n => n["threads"]![1]!["resolved"] = false,                        // from unknown to no
            n => n["threads"]![0]!["version"] = "sha256:" + new string('a', 64),
            n => n["sources"]![7]!["state"] = PrSourceState.Offline,
            n => n["link"] = "sha256:" + new string('b', 64),
        };

        var seen = new HashSet<string> { first.Fingerprint };
        foreach (var change in changes)
        {
            var node = FactFixtures.Node(FactFixtures.RedSnapshot);
            change(node);
            var read = FactFixtures.Whole(PrSnapshot.Read(Refingerprinted(node).ToJsonString()));
            Assert.True(seen.Add(read.Fingerprint), "Two different snapshots have one fingerprint.");
        }
    }

    [Fact]
    public void A_snapshot_whose_fingerprint_isnt_of_what_it_holds_is_refused()
    {
        var node = FactFixtures.Node(FactFixtures.RedSnapshot);
        node["checks"]![2]!["conclusion"] = "success";   // a failure made a pass, under the fingerprint of the failure

        Assert.Equal(FactProblem.Fingerprint, FactFixtures.RefusedFor(PrSnapshot.Read(node.ToJsonString())));
    }

    [Theory]
    [InlineData("head", "7c1e9a4b5d2f")]         // a short name
    [InlineData("head", "refs/heads/fix")]       // a branch
    [InlineData("base", "main")]
    [InlineData("lifecycle", "reopened")]
    [InlineData("completeness", "mostly")]
    [InlineData("fetchedAt", "yesterday")]
    [InlineData("fetchedAt", "2030-01-15T08:05:00")]   // a time with no zone is not a time anyone can compare
    public void A_snapshot_that_names_something_loosely_is_refused(string property, string value)
    {
        var node = FactFixtures.Node(FactFixtures.RedSnapshot);
        node[property] = value;

        Assert.Equal(FactProblem.Invalid, FactFixtures.RefusedFor(PrSnapshot.Read(node.ToJsonString())));
    }

    [Fact]
    public void A_snapshot_is_complete_only_when_every_source_was_read_whole()
    {
        // The fixture's threads were cut short and its protection couldn't be read: called complete, it is refused.
        var node = FactFixtures.Node(FactFixtures.RedSnapshot);
        node["completeness"] = PrCompleteness.Complete;
        Assert.Equal(FactProblem.Invalid, FactFixtures.RefusedFor(PrSnapshot.Read(node.ToJsonString())));

        // With every source whole, it is complete, and can't be called incomplete either: the word is what the sources say.
        foreach (var source in node["sources"]!.AsArray()) { source!["state"] = PrSourceState.Complete; source["why"] = null; }
        Assert.Equal(PrCompleteness.Complete, FactFixtures.Whole(PrSnapshot.Read(Refingerprinted(node).ToJsonString())).Completeness);
        node["completeness"] = PrCompleteness.Incomplete;
        Assert.Equal(FactProblem.Invalid, FactFixtures.RefusedFor(PrSnapshot.Read(node.ToJsonString())));

        // A source nothing is said of was not read.
        node["completeness"] = PrCompleteness.Complete;
        node["sources"]!.AsArray().RemoveAt(8);
        Assert.Equal(FactProblem.Invalid, FactFixtures.RefusedFor(PrSnapshot.Read(node.ToJsonString())));
        // And one said twice says nothing that can be gone by.
        node["sources"]!.AsArray().Add(node["sources"]![0]!.DeepClone());
        Assert.Equal(FactProblem.Invalid, FactFixtures.RefusedFor(PrSnapshot.Read(node.ToJsonString())));
    }

    [Fact]
    public void A_check_that_isnt_over_has_no_conclusion_and_one_that_is_over_has_one()
    {
        var node = FactFixtures.Node(FactFixtures.RedSnapshot);
        node["checks"]![4]!["conclusion"] = "success";   // still running, and called a success
        Assert.Equal(FactProblem.Invalid, FactFixtures.RefusedFor(PrSnapshot.Read(node.ToJsonString())));

        node = FactFixtures.Node(FactFixtures.RedSnapshot);
        node["checks"]![0]!["conclusion"] = null;
        Assert.Equal(FactProblem.Invalid, FactFixtures.RefusedFor(PrSnapshot.Read(node.ToJsonString())));

        // A conclusion this LlamaTree has no word for is kept as unknown by whoever reads GitHub, and is never a success here.
        node = FactFixtures.Node(FactFixtures.RedSnapshot);
        node["checks"]![0]!["conclusion"] = "splendid";
        Assert.Equal(FactProblem.Invalid, FactFixtures.RefusedFor(PrSnapshot.Read(node.ToJsonString())));
        Assert.NotEqual(PrConclusion.Success, PrConclusion.Unknown);
    }

    // ---- a repair that was agreed ----

    [Fact]
    public void A_repair_is_for_one_head_and_base_and_the_very_versions_of_the_feedback_chosen()
    {
        var intent = FactFixtures.Intent();

        Assert.Equal((Head, "0a1b2c3d4e5f60718293a4b5c6d7e8f901234567", "run1", "run2", 1, RepairOutcome.Reserved, null), (intent.Head, intent.Base, intent.ParentRunId, intent.ChildRunId, intent.Attempt, intent.Outcome, intent.Superseded));
        Assert.Equal((PrPolicy.RepairLocally, 1), (intent.Policy, intent.PolicyVersion));
        Assert.Equal(3, intent.Feedback.Count);
        Assert.Null(intent.Problem);

        // The same failure delivered again, in another order, with another id for the delivery, asks for the same thing.
        var again = intent with { IntentId = "intent-9", Feedback = [.. intent.Feedback.Reverse()], Scope = [.. intent.Scope.Reverse()], ChildRunId = "run7", Reservations = ["reservation-4"], Outcome = RepairOutcome.Started };
        Assert.Equal(intent.Request, again.Request);
        Assert.NotEqual(intent.Fingerprint, again.Fingerprint);

        // A comment that was edited, a new head, another base, a wider scope, another policy or another go is another request.
        Assert.NotEqual(intent.Request, (intent with { Feedback = [.. intent.Feedback.Take(2), intent.Feedback[2] with { Version = "sha256:" + new string('a', 64) }] }).Request);
        Assert.NotEqual(intent.Request, (intent with { Head = Other }).Request);
        Assert.NotEqual(intent.Request, (intent with { Base = Other }).Request);
        Assert.NotEqual(intent.Request, (intent with { Scope = [.. intent.Scope, ".github/"] }).Request);
        Assert.NotEqual(intent.Request, (intent with { Policy = PrPolicy.PublishRepairs }).Request);
        Assert.NotEqual(intent.Request, (intent with { PolicyVersion = 2 }).Request);
        Assert.NotEqual(intent.Request, (intent with { Attempt = 2 }).Request);
        Assert.NotEqual(intent.Request, (intent with { Link = "sha256:" + new string('b', 64) }).Request);
    }

    [Fact]
    public void A_repair_that_isnt_whole_is_refused()
    {
        var changes = new Action<JsonObject>[]
        {
            n => n["head"] = "7c1e9a4b5d2f",
            n => n["policy"] = PrPolicy.Observe,                          // watching permits no repair
            n => n["policy"] = PrPolicy.Off,
            n => n["feedback"] = new JsonArray(),                         // a repair of nothing
            n => n["feedback"]!.AsArray().Add(n["feedback"]![0]!.DeepClone()),
            n => n["scope"] = new JsonArray(),
            n => n["attempt"] = 0,
            n => n["childRun"] = "run1",                                  // the child is another run than its parent
            n => n["outcome"] = RepairOutcome.Superseded,                 // superseded, and nothing says by what
            n => n["superseded"] = "The head moved.",                     // a reason for what didn't happen
            n => n["outcome"] = "fine",
        };
        foreach (var (change, i) in changes.Select((c, i) => (c, i)))
        {
            var node = FactFixtures.Node(FactFixtures.Repair);
            change(node);
            Assert.Equal((i, FactProblem.Invalid), (i, FactFixtures.RefusedFor(RepairIntent.Read(node.ToJsonString()))));
        }

        var superseded = FactFixtures.Node(FactFixtures.Repair);
        superseded["outcome"] = RepairOutcome.Superseded;
        superseded["superseded"] = "The head moved to another commit.";
        Assert.Equal("The head moved to another commit.", FactFixtures.Whole(RepairIntent.Read(superseded.ToJsonString())).Superseded);
    }

    // ---- one thing to be done on GitHub ----

    [Fact]
    public void An_action_is_bound_to_where_it_goes_what_must_be_there_what_it_sends_and_who_allowed_it()
    {
        var push = FactFixtures.PushIntent();

        Assert.Equal((ActionOperation.Push, "refs/heads/fix", Other, DispatchStatus.Prepared), (push.Operation, push.Destination.Ref, push.Commit, push.Status));
        Assert.Equal((AuthorizationKind.Confirmation, "confirmation-1"), (push.Authorization.Kind, push.Authorization.Reference));
        Assert.Contains(push.Expected, e => e is { What: RemoteWhat.Ref, Name: "refs/heads/fix", Value: Head });
        Assert.Null(push.Problem);

        // What was approved is the payload: it stays the same while the action is sent and confirmed.
        var receipt = new RemoteReceipt(RemoteWhat.Ref, "refs/heads/fix", Other, new DateTime(2030, 1, 15, 8, 10, 0, DateTimeKind.Utc));
        var confirmed = push with { Status = DispatchStatus.Confirmed, Receipt = receipt };
        Assert.Null(confirmed.Problem);
        Assert.Equal(push.Payload, (push with { Status = DispatchStatus.Dispatched }).Payload);
        Assert.Equal(push.Payload, confirmed.Payload);
        Assert.NotEqual(push.Fingerprint, confirmed.Fingerprint);
        // When the receipt was seen is not part of what it is.
        Assert.Equal(confirmed.Fingerprint, (confirmed with { Receipt = receipt with { ObservedAt = receipt.ObservedAt.AddHours(1) } }).Fingerprint);
        // In whatever order what must be there and the decisions were listed.
        Assert.Equal(push.Payload, (push with { Expected = [.. push.Expected.Reverse()], Decisions = [.. push.Decisions.Reverse()] }).Payload);

        // Anything else is another payload, which the old approval says nothing of.
        var payloads = new[]
        {
            push with { Commit = Head },
            push with { Destination = push.Destination with { Ref = "refs/heads/main" }, Expected = [new(RemoteWhat.Ref, "refs/heads/main", Head)] },
            push with { Destination = push.Destination with { RepositoryId = "R_kgDOExample1" } },
            push with { Expected = [new(RemoteWhat.Ref, "refs/heads/fix", Other)] },
            push with { Expected = [new(RemoteWhat.Ref, "refs/heads/fix", null)] },   // the branch must not be there: not the same as must be at a commit
            push with { Authorization = new(AuthorizationKind.Grant, "grant-1") },
            push with { Authorization = push.Authorization with { Reference = "confirmation-2" } },
            push with { Decisions = ["decision-2"] },
            push with { OperationId = "operation-7" },
        };
        Assert.Equal(payloads.Length + 1, payloads.Select(p => p.Payload).Append(push.Payload).Distinct().Count());
        Assert.All(payloads, p => Assert.Null(p.Problem));
    }

    [Fact]
    public void An_action_that_isnt_whole_is_refused()
    {
        var changes = new Action<JsonObject>[]
        {
            n => n["commit"] = "5e4d3c2b1a0f",                                      // a short name
            n => n["commit"] = null,                                                // a push of nothing
            n => n["expected"] = new JsonArray(),                                   // nothing said of what must be there
            n => n["expected"]!.AsArray().RemoveAt(0),                              // nothing said of the very branch it goes to
            n => n["expected"]![0]!["value"] = "fix",
            n => n["expected"]!.AsArray().Add(n["expected"]![0]!.DeepClone()),
            n => n["destination"]!["ref"] = "fix",
            n => n["destination"]!["ref"] = null,
            n => n["destination"]!["host"] = "https://github.com/",
            n => n["authorization"]!["kind"] = "exception",                         // an exception made here authorizes nothing there
            n => n["authorization"]!["reference"] = "",
            n => n["authorization"] = null,
            n => n["status"] = DispatchStatus.Confirmed,                            // confirmed, and nothing was seen
            n => n["receipt"] = new JsonObject { ["what"] = RemoteWhat.Ref, ["name"] = "refs/heads/fix", ["value"] = Other, ["observedAt"] = "2030-01-15T08:10:00.0000000Z" },   // seen, and not called confirmed
            n => n["status"] = "sent",
            n => n["operation"] = "merge",                                          // not something LlamaTree does
            n => n["operation"] = "deleteBranch",
            n => n["operationId"] = "",
            n => n["bodyDigest"] = "abc",
        };
        foreach (var (change, i) in changes.Select((c, i) => (c, i)))
        {
            var node = FactFixtures.Node(FactFixtures.Push);
            change(node);
            var problem = FactFixtures.RefusedFor(ActionIntent.Read(node.ToJsonString()));
            Assert.True(problem is FactProblem.Invalid or FactProblem.Missing, $"{i}: {problem}");
        }
    }

    [Fact]
    public void A_reply_and_a_draft_are_bound_to_the_digest_of_the_very_words_approved()
    {
        var push = FactFixtures.PushIntent();
        var body = Canonical.Digest("body", JsonValue.Create("Fixed in 5e4d3c2b: overlapping bookings are refused."));
        var reply = push with
        {
            Operation = ActionOperation.Reply, Destination = new("github.com", "R_kgDOExample1", null, "PRRT_1"), Commit = null, BodyDigest = body,
            Expected = [new(RemoteWhat.Thread, "PRRT_1", "sha256:" + new string('f', 64))],
        };

        Assert.Null(reply.Problem);
        Assert.NotEqual(reply.Payload, (reply with { BodyDigest = Canonical.Digest("body", JsonValue.Create("Fixed.")) }).Payload);
        // Words nobody approved, or a reply to nothing in particular, is no reply.
        Assert.NotNull((reply with { BodyDigest = null }).Problem);
        Assert.NotNull((reply with { Destination = reply.Destination with { Subject = null } }).Problem);
        Assert.NotNull((reply with { Expected = [] }).Problem);

        var draft = push with { Operation = ActionOperation.CreateDraft, BodyDigest = body, Expected = [new(RemoteWhat.Ref, "refs/heads/fix", Other), new(RemoteWhat.PullRequest, "refs/heads/fix", null)] };
        Assert.Null(draft.Problem);
        Assert.NotNull((draft with { BodyDigest = null }).Problem);
        // Nothing said of whether a pull request for the branch is already there: a second one could be made.
        Assert.NotNull((draft with { Expected = [new(RemoteWhat.Ref, "refs/heads/fix", Other)] }).Problem);

        var retry = push with { Operation = ActionOperation.RetryWorkflow, Destination = new("github.com", "R_kgDOExample1", null, "9001"), Commit = null, Expected = [new(RemoteWhat.WorkflowAttempt, "9001", "1")] };
        Assert.Null(retry.Problem);
        Assert.NotNull((retry with { Expected = [new(RemoteWhat.WorkflowAttempt, "9001", null)] }).Problem);
    }

    // ---- what the review of these records found ----

    [Fact]
    public void A_confirmed_push_carries_what_was_read_back_of_that_very_branch_at_that_very_commit()
    {
        var push = FactFixtures.PushIntent();
        var at = new DateTime(2030, 1, 15, 8, 10, 0, DateTimeKind.Utc);
        RemoteReceipt Seen(string what, string name, string value) => new(what, name, value, at);

        Assert.Null((push with { Status = DispatchStatus.Confirmed, Receipt = Seen(RemoteWhat.Ref, "refs/heads/fix", Other) }).Problem);
        // The branch as it was before, another branch, another commit, or something that isn't a branch: none confirms this push.
        foreach (var receipt in new[] { Seen(RemoteWhat.Ref, "refs/heads/fix", Head), Seen(RemoteWhat.Ref, "refs/heads/main", Other), Seen(RemoteWhat.Ref, "refs/heads/fix", "0a1b2c3d4e5f60718293a4b5c6d7e8f901234567"),
                     Seen(RemoteWhat.Thread, "refs/heads/fix", Other), Seen(RemoteWhat.Comment, "PRRT_1", "IC_1"), Seen(RemoteWhat.Ref, "refs/heads/fix", "5e4d3c2b1a0f") })
            Assert.NotNull((push with { Status = DispatchStatus.Confirmed, Receipt = receipt }).Problem);
    }

    [Theory]
    [InlineData("refs/tags/v1")]
    [InlineData("refs/pull/12/head")]
    [InlineData("refs/remotes/origin/fix")]
    [InlineData("refs/heads")]
    public void A_push_goes_to_a_branch_and_to_nothing_else(string reference)
    {
        var push = FactFixtures.PushIntent();
        var elsewhere = push with { Destination = push.Destination with { Ref = reference }, Expected = [new(RemoteWhat.Ref, reference, Head)] };

        Assert.NotNull(elsewhere.Problem);
        Assert.Equal(FactProblem.Invalid, FactFixtures.RefusedFor(ActionIntent.Read(elsewhere.ToJson().ToJsonString())));
    }
}
