using LlamaTree.Git.GitHub;
using LlamaTree.Teams.Engineering.Journal;
using LlamaTree.Teams.Engineering.PullRequests;
using static LlamaTree.Tests.Journals;

namespace LlamaTree.Tests;

public sealed class EngineeringGitHubReplyJournalTests
{
    [Fact]
    public void A_conversation_comment_number_never_authorizes_a_thread_reply()
    {
        using var temp = new TempFolder();
        var journal = Open(temp);
        var link = FactFixtures.Link();
        var sender = Send(journal);
        var reader = Reader(journal).Under!;
        var reply = FactFixtures.PushIntent() with
        {
            Operation = ActionOperation.Reply, OperationId = "reply1", Commit = null,
            Destination = new(link.Host, link.BaseRepositoryId, null, "101"),
            BodyDigest = "sha256:" + new string('c', 64),
            Expected = [new(RemoteWhat.Thread, "101", "version1")]
        };
        Ok(journal.Prepare(reply, sender, link.Fingerprint));
        JournalWrite Confirm() => sender with { By = Acting(JournalActs.Dispatching, JournalActs.Sending(reply.OperationId, reply.Payload), TimeProvider.System) };
        Ok(journal.SetSubjects(reader, link.Fingerprint, WatchSubjectKind.ConversationComment, ["101"]));
        Refused(JournalCode.Unfenced, journal.Dispatching(reply.OperationId, Confirm()));
        Ok(journal.SetSubjects(reader, link.Fingerprint, WatchSubjectKind.Thread, ["101"]));
        Assert.NotNull(Ok(journal.Dispatching(reply.OperationId, Confirm())).Token);
    }

    [Fact]
    public void Confirmation_in_an_intent_never_stands_in_for_the_person()
    {
        using var temp = new TempFolder();
        var journal = Open(temp);
        var sender = Send(journal);
        var push = FactFixtures.PushIntent();
        Assert.Equal(AuthorizationKind.Confirmation, push.Authorization.Kind);
        Ok(journal.Prepare(push, sender));
        Refused(JournalCode.PersonOnly, journal.Dispatching(push.OperationId, sender));
        Assert.Equal(DispatchStatus.Prepared, journal.Read().State.Action(push.OperationId)!.Status);
        var by = Acting(JournalActs.Dispatching, JournalActs.Sending(push.OperationId, push.Payload), TimeProvider.System);
        Assert.NotNull(Ok(journal.Dispatching(push.OperationId, sender with { By = by })).Token);
    }

    [Theory]
    [InlineData(GitHubMark.Yes, GitHubMark.NotGiven)]
    [InlineData(GitHubMark.NotGiven, GitHubMark.Yes)]
    [InlineData(GitHubMark.Unknown, GitHubMark.NotGiven)]
    [InlineData(GitHubMark.NotGiven, GitHubMark.Unknown)]
    public void Marks_from_the_reader_alone_block_a_repair(string edited, string minimized)
    {
        var scene = FeedbackCase.Requested();
        Assert.Single(scene.Sort().Proposals);
        scene.Comments[0] = scene.Comments[0] with { EditedByAnother = edited, Minimized = minimized };
        Assert.Empty(scene.Sort().Proposals);
    }
}
