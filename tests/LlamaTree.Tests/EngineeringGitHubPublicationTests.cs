using System.Diagnostics;
using LlamaTree.Git;
using LlamaTree.Git.GitHub;
using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.Journal;
using LlamaTree.Teams.Engineering.PullRequests;
using static LlamaTree.Tests.Journals;

namespace LlamaTree.Tests;

[Collection(nameof(GitUndoTests))]
public sealed class EngineeringGitHubPublicationTests : IDisposable, IPublicationHost
{
    private readonly PrCheckout f = new();
    private readonly RepoTrustStore previous = RepoTrust.Store;
    private readonly PullRequestHeads heads;
    private EngineeringRun run = null!;
    private PublicationTarget target = null!;
    private EngineeringJournal journal = null!;
    private string candidate = "";
    private string? generation = "first";
    private int pushes, posts, reads;
    private Action? competing, afterSend, beforeRead;
    private bool offline, loseAnswer, protectedBranch, canWrite = true;
    private PublishedPull? draft;
    private PrChecksDecision? checks;
    private PrLink Link => target.Binding.Link;

    public EngineeringGitHubPublicationTests()
    {
        RepoTrust.Store = new RepoTrustStore(null);
        RepoTrust.ClearCache();
        heads = new(f.State, f.Options);
    }

    public void Dispose()
    {
        heads.Dispose();
        f.Dispose();
        RepoTrust.Store = previous;
        RepoTrust.ClearCache();
    }

    private async Task Arrange(bool create = false)
    {
        await f.TrustAsync();
        var binding = f.Binding() with { Link = PrScene.Link with { HeadRepositoryId = PrScene.Link.BaseRepositoryId } };
        var pins = (await heads.FetchAsync(f.Owner, PrCheckout.Run, "p1", f.Source())).Pins!;
        if (create) binding = binding with
        {
            Link = binding.Link with { Number = null, NodeId = null, PendingOperation = "draft1", HeadRef = "refs/heads/new" },
            Address = binding.Address with { Number = 0 }, Head = ""
        };
        candidate = f.CommitOn(f.Owner, create ? f.B0 : f.H1, ("b.txt", "fixed\n"));
        var tree = (await CandidateBuilder.TreeOfAsync(f.Owner, candidate))!;
        run = EngineeringDecisionTests.Finished(1);
        run.RepoIdentity = f.Owner;
        run.BaseCommit = create ? f.B0 : f.H1;
        run.References = new() { Link = binding.Link.Fingerprint };
        run.CandidateTask()!.OutputCommit = candidate;
        foreach (var a in run.Attempts)
        {
            if (a.OutputCommit == "candidate1") (a.OutputCommit, a.OutputTree) = (candidate, tree);
            if (a.InputCommits.SequenceEqual(["candidate1"])) a.InputCommits = [candidate];
        }
        var e = run.Evidence.Single();
        (e.CandidateCommit, e.TreeId) = (candidate, tree);
        Assert.True(EngineeringApplications.CanPublish(run, null), ResultDecision.Of(run).Label);
        target = new(binding, "origin", ["b.txt"], create ? null : pins, create ? null :
            await PullRequestCombinations.PrepareAsync(heads, f.Owner, PrCheckout.Run, "c1", pins, candidate));
        File.WriteAllText(Path.Combine(f.State, EngineeringFeature.FileName), """{"preview":true}""");
        journal = LinkedRepairs.JournalFor(new(f.State), f.Owner);
        Ok(journal.WatchesKnown(Acting(JournalActs.WatchesKnown, clock: TimeProvider.System)));
        Ok(Set(journal, Link, WatchState.Watching, PrPolicy.PublishRepairs, clock: TimeProvider.System));
    }

    private string? At(string branch)
    {
        var r = f.TryGit(f.Remote, null, "rev-parse", "--verify", "-q", branch);
        return r.Code == 0 ? r.Output : null;
    }

    // The only substitution is the test host. Keep the real lease, refspec, isolated
    // object store and git executable. No process in this fixture can use the network.
    private async Task<HostDelivery> Start(ProcessStartInfo info, CancellationToken ct)
    {
        Assert.Equal(DispatchStatus.Dispatched, journal.Read().State.Actions.Single(a => a.Operation == ActionOperation.Push && a.Status == DispatchStatus.Dispatched).Status);
        Assert.Contains("--force-with-lease=" + Link.HeadRef + ":" + target.Binding.Head, info.ArgumentList);
        Assert.Equal(candidate + ":" + Link.HeadRef, info.ArgumentList.Last());
        info.Environment["GIT_ALLOW_PROTOCOL"] = "file";
        info.ArgumentList[^2] = f.Remote;
        competing?.Invoke();
        pushes++;
        var result = await PublicationGit.RunAsync(info, ct);
        afterSend?.Invoke();
        if (loseAnswer) throw new TimeoutException();
        return result;
    }

    private PublicationService Window() => new(new EngineeringStore(f.State), f.Options, () => run, target, this, Start);
    private static JournalPerson Click(PublicationPreview p) => Acting(JournalActs.Dispatching,
        JournalActs.Sending(p.Intent.OperationId, p.Intent.Payload), TimeProvider.System);

    Task<PublicationReading> IPublicationHost.ReadAsync(PrLink link, CancellationToken ct)
    {
        reads++;
        beforeRead?.Invoke();
        if (offline) throw new TimeoutException();
        var head = At(link.HeadRef);
        var tip = At(link.BaseRef)!;
        PublishedPull? pull = link.Number == null ? draft :
            new(link, head ?? "", tip, false, "reader", null);
        return Task.FromResult(new PublicationReading(link, "up/repo", "me", generation, head, tip, canWrite,
            protectedBranch, true, pull == null ? [] : [pull], ["review-1"], checks, f.Clock.GetUtcNow(), null));
    }

    Task<HostDelivery> IPublicationHost.CreateDraftAsync(PrLink link, DraftText text, CancellationToken ct)
    {
        posts++;
        Assert.Equal(DispatchStatus.Dispatched, journal.Read().State.Action("draft1")!.Status);
        draft = new(link.Confirm(19, "PR_19"), At(link.HeadRef)!, At(link.BaseRef)!, true, "me", text.Digest);
        afterSend?.Invoke();
        if (loseAnswer) throw new TimeoutException();
        return Task.FromResult(HostDelivery.Sent);
    }

    private async Task<PublicationPreview> Preview(string id = "send1") => await Window().PreviewAsync(ActionOperation.Push, id);
    private async Task<PublicationResult> Send(PublicationPreview p) => await Window().SendAsync(p, Click(p));

    [Theory]
    [InlineData("moved")]
    [InlineData("deleted")]
    [InlineData("recreated")]
    [InlineData("base")]
    [InlineData("denied")]
    [InlineData("protected")]
    [InlineData("decision")]
    [InlineData("watch")]
    [InlineData("pushurl")]
    public async Task A_stale_preview_cannot_send_even_if_the_branch_was_recreated_at_the_same_commit(string change)
    {
        await Arrange();
        var shown = await Preview();
        switch (change)
        {
            case "moved": f.Advance("fix", ("a.txt", "more\n")); break;
            case "deleted": f.Git(f.Remote, "update-ref", "-d", Link.HeadRef); break;
            case "recreated": generation = "second"; break;
            case "base": f.Advance("main", ("notes.txt", "more\n")); break;
            case "denied": canWrite = false; break;
            case "protected": protectedBranch = true; break;
            case "decision": run.Evidence.Clear(); break;
            case "watch": Ok(Set(journal, Link, WatchState.Paused, PrPolicy.PublishRepairs, "Review again", clock: TimeProvider.System)); break;
            case "pushurl": f.Git(f.Owner, "config", "remote.origin.pushurl", "https://github.com/other/repo.git"); await f.TrustAsync(); break;
        }
        Assert.False((await Send(shown)).Confirmed);
        Assert.Equal(0, pushes);
        Assert.Equal(DispatchStatus.Superseded, journal.Read().State.Action("send1")?.Status);
        if (change == "recreated")
        {
            var fresh = await Preview("send2");
            Assert.False((await Window().SendAsync(fresh, Click(shown))).Confirmed);
            var sent = await Send(fresh);
            Assert.True(sent.Confirmed, sent.Message);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_competing_bare_remote_writer_wins_after_the_final_read(bool create)
    {
        await Arrange(create);
        var shown = await Preview();
        competing = () => f.Git(f.Remote, "update-ref", Link.HeadRef, create ? f.H1 : f.B0);
        var result = await Send(shown);
        Assert.False(result.Confirmed);
        Assert.Equal(1, pushes);
        Assert.Equal(create ? f.H1 : f.B0, At(Link.HeadRef));
        Assert.Equal(0, posts);
    }

    [Fact]
    public async Task A_timeout_after_acceptance_is_read_back_once_and_never_resent()
    {
        await Arrange();
        var before = f.Snapshot();
        var shown = await Preview();
        Assert.Contains("+fixed", shown.Diff);
        Assert.Contains("review-1", shown.Feedback);
        Assert.Equal([f.H1], shown.Parents);
        Assert.Equal(f.B0, shown.Base);
        Assert.Equal(candidate, shown.Intent.Commit);
        Assert.NotEmpty(shown.Tests);
        Assert.True(shown.MayStartWorkflow);
        loseAnswer = true;
        var pushed = await Send(shown);
        Assert.True(pushed.Confirmed, pushed.Message);
        Assert.True(pushed.Current);
        Assert.False(pushed.RemotePassed);
        Assert.Equal(candidate, At(Link.HeadRef));
        Assert.True((await Send(shown)).Confirmed);
        Assert.Equal(1, pushes);
        Assert.Equal(candidate, Assert.Single(journal.Read().State.Actions).Receipt!.Value);
        f.Untouched(before);
    }

    [Fact]
    public async Task A_moving_base_keeps_the_push_receipt_but_withdraws_readiness()
    {
        await Arrange();
        afterSend = () => f.Advance("main", ("notes.txt", "moved\n"));
        var result = await Send(await Preview());
        Assert.True(result.Confirmed, result.Message);
        Assert.False(result.Current);
        Assert.False(result.RemotePassed);
        Assert.Equal(candidate, At(Link.HeadRef));
        Assert.Equal(1, pushes);
    }

    [Fact]
    public async Task Draft_retry_after_restart_reads_the_pair_and_cannot_make_a_second_PR()
    {
        await Arrange(create: true);
        await Assert.ThrowsAsync<ArgumentException>(() => Window().PreviewAsync(ActionOperation.CreateDraft, "draft1"));
        var branch = await Send(await Preview());
        Assert.True(branch.Confirmed, branch.Message);
        Assert.Equal(0, posts);
        var preview = await Window().PreviewAsync(ActionOperation.CreateDraft, "draft1");
        Assert.Contains(candidate, preview.Draft!.Body);
        Assert.DoesNotContain(f.Owner, preview.Draft.Body);
        loseAnswer = true;
        afterSend = () => offline = true;
        var lost = await Send(preview);
        Assert.Equal(DispatchStatus.Unknown, lost.Status);
        Assert.Contains("Branch published, PR not confirmed.", lost.Message);
        offline = false;
        var restart = await Window().RecoverAsync("draft1");
        Assert.True(restart.Confirmed, restart.Message);
        Assert.Equal("PR_19", journal.Read().State.Action("draft1")!.Receipt!.Value);
        Assert.True((await Send(preview)).Confirmed);
        await Assert.ThrowsAsync<ArgumentException>(() => Window().PreviewAsync(ActionOperation.CreateDraft, "draft1"));
        Assert.Equal((1, 1), (pushes, posts));
    }

    [Fact]
    public async Task Manual_push_and_draft_keep_their_separate_confirmations_without_branch_incarnation()
    {
        await Arrange(create: true);
        generation = null;
        var push = await Preview();
        Assert.False((await Window().SendAsync(push, null)).Confirmed);
        Assert.True((await Send(push)).Confirmed);
        var shown = await Window().PreviewAsync(ActionOperation.CreateDraft, "draft1");
        Assert.False((await Window().SendAsync(shown, null)).Confirmed);
        var sent = await Send(shown);
        Assert.True(sent.Confirmed, sent.Message);
        Assert.Equal(Link.Confirm(19, "PR_19"), sent.MatchedDraft);
        Assert.Equal((1, 1), (pushes, posts));
    }

    [Fact]
    public async Task A_draft_found_between_confirmation_and_delivery_is_never_duplicated()
    {
        await Arrange(create: true);
        Assert.True((await Send(await Preview())).Confirmed);
        var preview = await Window().PreviewAsync(ActionOperation.CreateDraft, "draft1");
        draft = new(Link.Confirm(22, "PR_22"), candidate, f.B0, true, "someone", null);
        Assert.False((await Send(preview)).Confirmed);
        Assert.Equal(0, posts);
    }

    [Fact]
    public async Task Off_and_an_absent_or_unrelated_click_allow_no_delivery()
    {
        await Arrange();
        var preview = await Preview();
        Assert.False((await Window().SendAsync(preview, null)).Confirmed);
        Assert.False((await Window().SendAsync(preview, Acting(JournalActs.Dispatching, "other", TimeProvider.System))).Confirmed);
        File.WriteAllText(Path.Combine(f.State, EngineeringFeature.FileName), "{}");
        var prior = reads;
        Assert.False((await Send(preview)).Confirmed);
        Assert.Equal(prior, reads);
        Assert.Equal(0, pushes);
    }

    [Fact]
    public async Task A_crash_after_the_write_and_an_edited_or_foreign_draft_never_allow_a_second_post()
    {
        await Arrange(create: true);
        Assert.True((await Send(await Preview())).Confirmed);
        var preview = await Window().PreviewAsync(ActionOperation.CreateDraft, "draft1");
        afterSend = () => throw new Crash("after acceptance");
        await Assert.ThrowsAsync<Crash>(() => Send(preview));
        Assert.Equal(DispatchStatus.Dispatched, journal.Read().State.Action("draft1")!.Status);
        var original = draft!;
        draft = original with { Actor = "someone" };
        Assert.Equal(DispatchStatus.Unknown, (await Send(preview)).Status);
        draft = original with { BodyDigest = new DraftText("edited", "other").Digest };
        Assert.False((await Window().RecoverAsync("draft1")).Confirmed);
        draft = original;
        Assert.True((await Window().RecoverAsync("draft1")).Confirmed);
        Assert.Equal(1, posts);
    }

    [Fact]
    public async Task A_change_at_the_final_read_and_an_edited_preview_cannot_pass()
    {
        await Arrange();
        var shown = await Preview();
        var edited = shown with { Diff = "only this line" };
        Assert.False((await Send(edited)).Confirmed);
        Assert.Equal(0, pushes);
        var fresh = await Preview("again");
        var finalRead = reads + 2;
        beforeRead = () => { if (reads == finalRead) canWrite = false; };
        Assert.False((await Send(fresh)).Confirmed);
        Assert.Equal(finalRead, reads);
        Assert.Equal(0, pushes);
    }

    private PrChecksDecision Checks(string head, string? conclusion)
    {
        var scene = new ChecksCase { Head = head, Base = f.B0 }.ProjectExpects("test");
        if (conclusion != null) scene.Run("9001", 1, PrCheckStatus.Completed, conclusion)
            .Job("12", "test", "9001", 1, PrCheckStatus.Completed, conclusion);
        var observed = scene.Observation();
        var pull = observed.Pull.Pull;
        return PullRequestChecks.Decide(scene.Ask() with
        {
            Snapshot = scene.Snapshot() with { Link = Link.Fingerprint }, Link = Link,
            Observation = observed with { Link = Link.Fingerprint, Pull = observed.Pull with
            {
                Pull = pull with { Head = pull.Head with { Repo = pull.Base.Repo } }
            } }
        });
    }

    [Fact]
    public async Task Red_old_CI_can_be_repaired_but_only_new_checks_on_C_can_pass()
    {
        await Arrange();
        checks = Checks(f.H1, PrConclusion.Failure);
        Assert.Equal("failing", checks.State);
        var shown = await Preview();
        var result = await Send(shown);
        Assert.True(result.Confirmed, result.Message);
        Assert.False(result.RemotePassed);
        Assert.Equal("failing", shown.OldChecks!.State);
        Assert.Contains(checks.Binding, journal.Read().State.Action("send1")!.Decisions);
        checks = Checks(candidate, null);
        var waiting = await Window().RecoverAsync("send1");
        Assert.False(waiting.RemotePassed);
        Assert.Contains("test", waiting.Message);
        f.Clock.Pass(TimeSpan.FromHours(2));
        var expired = await Window().RecoverAsync("send1");
        Assert.True(expired.Stop);
        Assert.False(expired.RemotePassed);
        checks = Checks(candidate, PrConclusion.Success);
        var green = await Window().RecoverAsync("send1");
        Assert.True(green.RemotePassed, green.Message);
        Assert.Equal("failing", shown.OldChecks.State);
        Assert.Equal(1, pushes);
    }
}
