using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.ApplicationTests;
using LlamaTree.Teams.Engineering.Facts;
using static LlamaTree.Tests.AppJudging;

namespace LlamaTree.Tests;

/// <summary>
/// A go counts only as the host itself says it answered (review of A7 of LT-244-P56-01). Every go is a session of
/// the host's own with a build of its own, so the judge is given, go by go, what the host's session says was built
/// and started (<see cref="AppHostGo"/>), and holds each delivery to the entry for its very go: never to one digest
/// for the commit, which two builds of one commit don't share, and never to anything a driver delivered.
/// </summary>
public class EngineeringApplicationJudgmentHostTests
{
    private static readonly AppPinned Feature = Pinned(AppIntent.Feature);

    private static AppJudgment Direct(AppTarget target, params AppEvidence[] seen) =>
        AppJudge.Judge(new AppJudgeRequest(true, [new AppAsked(Feature)], target, [.. seen.Select(e => Delivered(e))], Approved: Approving(Feature)));

    [Fact]
    public void Two_goes_each_with_a_build_of_its_own_are_both_goes_at_the_commit_asked_about()
    {
        var target = Candidate().Hosting(Feature, "go-1", "go-2");
        Assert.NotEqual(target.Goes![0].Observed.Build, target.Goes[1].Observed.Build);
        AppEvidence[] failing = [Seen(Feature, target, "go-1", (Count, "2")), Seen(Feature, target, "go-2", (Count, "2"))];
        Assert.NotEqual(failing[0].Observed.Build, failing[1].Observed.Build);

        var failed = Only(Direct(target, failing));

        // Seen in two goes of their own, each answered by its own build of the commit: that is what a repair needs.
        Assert.Equal((AppFact.Failed, AppEvidenceQuality.Complete), (failed.State, failed.Quality));
        Assert.Equal([("go-1", AppFact.Failed, false), ("go-2", AppFact.Failed, false)], failed.Attempts.Select(a => (a.InvocationId, a.Outcome, a.WrongBuild)));
        Assert.Equal((true, AppRepairCode.Eligible, 2), (failed.Repair.Eligible, failed.Repair.Code, Assert.Single(failed.Findings).Seen));

        var passed = Only(Direct(target, Seen(Feature, target, "go-1"), Seen(Feature, target, "go-2")));
        Assert.Equal((AppFact.Passed, 2), (passed.State, passed.Attempts.Count(a => a.Outcome == AppFact.Passed)));

        // Two goes may share one build as well, where the host started both from it: each still has a process of its own.
        var shared = Candidate() with { Goes = [Hosted(Feature, Candidate(), "go-1", 1), Hosted(Feature, Candidate(), "go-2", 2, v => v with { Build = Built(Result, "go-1") })] };
        var onOne = Only(Direct(shared, failing[0], failing[1] with { Observed = shared.Goes![1].Observed }));
        Assert.Equal((AppFact.Failed, true), (onOne.State, onOne.Repair.Eligible));
    }

    [Fact]
    public void Where_the_host_says_nothing_of_the_goes_it_started_nothing_counts()
    {
        var silent = Candidate();
        Assert.Null(silent.Goes);

        var passing = Only(Direct(silent, Seen(Feature, silent, "go-1")));
        var failing = Only(Direct(silent, Seen(Feature, silent, "go-1", (Count, "2")), Seen(Feature, silent, "go-2", (Count, "2"))));

        Assert.All(new[] { passing, failing }, result =>
        {
            Assert.Equal((AppFact.Inconclusive, AppEvidenceQuality.Unreliable), (result.State, result.Quality));
            Assert.Empty(result.Attempts);
            Assert.Empty(result.Findings);
            Assert.All(result.Rejected, r => Assert.Equal(AppReason.TargetUnproven, r.Code));
            Assert.False(result.Repair.Eligible);
            Assert.Contains("The host doesn't say which goes it started", result.Explanation);
        });
        Assert.True(Decide(Direct(silent, Seen(Feature, silent, "go-1"))).Withholds(Withholding.Verified));
        // A list with nothing in it is the host saying it started none: what came is of no go of its.
        var none = Only(Direct(silent with { Goes = [] }, Seen(Feature, silent, "go-1")));
        Assert.Equal((AppFact.Pending, AppReason.Foreign), (none.State, Assert.Single(none.Rejected).Code));
    }

    [Fact]
    public void What_a_delivery_says_answered_has_to_be_what_the_host_says_answered_that_very_go()
    {
        var target = Candidate().Hosting(Feature, "go-1", "go-2");
        var (first, second) = (Seen(Feature, target, "go-1"), Seen(Feature, target, "go-2"));

        // The build the host made for the other go of the same commit is still not this go's build.
        var others = Only(Direct(target, first with { Observed = first.Observed with { Build = second.Observed.Build } }));
        Assert.Equal((AppFact.Inconclusive, AppReason.KnownWrongBuild, true), (others.State, Assert.Single(Codes(others)), Assert.Single(others.Attempts).WrongBuild));
        Assert.All(others.Attempts[0].Assertions, c => Assert.Equal(AppCompare.NotCounted, c.Result));

        // The right build, and another process than the one the host started: not the application that was started.
        var stranger = Only(Direct(target, Seen(Feature, target, "go-1", (Count, "2")) with { Observed = first.Observed with { Process = Sha("somebody else's process") } }));
        Assert.Equal((AppFact.Inconclusive, AppReason.NotTheHosts, true), (stranger.State, Assert.Single(Codes(stranger)), Assert.Single(stranger.Attempts).WrongBuild));
        Assert.Empty(stranger.Findings);
        Assert.False(stranger.Repair.Eligible);

        // What a delivery says of itself proves nothing where it is all there is: a driver that makes up a build agrees with nobody.
        var made = Only(Direct(target, first with { Observed = new AppObserved(Sha("made up"), Sha("made up too")) }, second));
        Assert.Equal([("go-1", AppFact.Inconclusive), ("go-2", AppFact.Passed)], made.Attempts.Select(a => (a.InvocationId, a.Outcome)));
    }

    [Fact]
    public void A_go_the_host_started_for_something_else_or_lists_twice_is_not_a_go_at_this()
    {
        var e = Seen(Feature, Candidate(), "go-1");
        var entry = Hosted(Feature, Candidate(), "go-1", 1);
        var other = Pinned(s => s["timeoutSeconds"] = 31);
        Assert.NotEqual(Feature.Identity, other.Identity);
        AppHostGo[] elsewhere =
        [
            entry.Changed(v => v with { Commit = Starts }),
            entry.Changed(v => v with { Tree = StartsTree }),
            entry.Changed(v => v with { Profile = "booking-page-v1" }),
            entry.Changed(v => v with { Identity = other.Identity }),
        ];
        foreach (var listed in elsewhere)
        {
            var result = Only(Direct(Candidate() with { Goes = [listed] }, e));
            Assert.Equal((AppFact.Inconclusive, AppReason.NotTheHosts), (result.State, Assert.Single(result.Rejected).Code));
            Assert.Empty(result.Attempts);
        }
        var twice = Only(Direct(Candidate() with { Goes = [entry, entry.Changed(v => v with { Sequence = 2, Process = Started("go-2"), Build = Built(Result, "go-2") })] }, e));
        Assert.Equal((AppFact.Inconclusive, AppReason.NotTheHosts), (twice.State, Assert.Single(twice.Rejected).Code));

        // What the host says of a go it stopped without putting everything away overrules a delivery that says all is well.
        var left = Only(Direct(Candidate() with { Goes = [entry.Changed(v => v with { Cleanup = AppCleanup.Failed })] }, e));
        Assert.Equal((AppFact.Inconclusive, AppReason.FailedCleanup), (left.State, Assert.Single(Codes(left))));
    }

    [Fact]
    public void The_hosts_word_for_a_go_is_made_only_of_a_go_the_host_vouches_for()
    {
        // What the host doesn't vouch for is no go at all: nothing to make an entry of.
        Assert.Null(AppHostGo.Of(null));
        // And an entry is made of nothing else: not of a session's report, which anyone can hold, pass along or collect before the session was stopped.
        Assert.DoesNotContain(typeof(AppHostGo).GetMethods(), m => m.GetParameters().Any(p => p.ParameterType == typeof(AppSessionReport) || p.ParameterType == typeof(AppSessionRequest)));
        // Nor by anyone writing one out: it has no constructor to call, no member to set, and nothing to copy it with a change.
        Assert.Empty(typeof(AppHostGo).GetConstructors());
        Assert.DoesNotContain(typeof(AppHostGo).GetProperties(), p => p.SetMethod is { IsPublic: true });
        Assert.Null(typeof(AppHostGo).GetMethod("<Clone>$"));
        Assert.Equal([typeof(IAppVouched)], Assert.Single(typeof(AppHostGo).GetMethods(), m => m.IsStatic && m.ReturnType == typeof(AppHostGo)).GetParameters().Select(p => p.ParameterType));

        var vouched = Vouching(Feature, Candidate(), "go-1", 3);
        var go = AppHostGo.Of(vouched);

        Assert.Equal(("go-1", Run, TaskId, AttemptId, CheckPurpose.Candidate, Result, ResultTree, Profile, Feature.Identity), (go!.InvocationId, go.RunId, go.TaskId, go.AttemptId, go.Purpose, go.Commit, go.Tree, go.Profile, go.Identity));
        Assert.Equal((new AppObserved(Started("go-1"), Built(Result, "go-1")), 3, AppCleanup.Complete, null), (go.Observed, go.Sequence, go.Cleanup, go.Trouble));
        Assert.Equal(AppFact.Passed, Only(AppJudge.Judge(new AppJudgeRequest(true, [new AppAsked(Feature)], Candidate() with { Goes = [go!] }, [Delivered(Seen(Feature, Candidate(), "go-1"))], Approved: Approving(Feature)))).State);
        // What the host saw go wrong, and what it couldn't put away, come with it.
        var ended = AppHostGo.Of(vouched with { Process = null, Trouble = AppHostTrouble.Ended, Cleanup = AppCleanup.Uncertain })!;
        Assert.Equal((null, AppHostTrouble.Ended, AppCleanup.Uncertain), (ended.Observed.Process, ended.Trouble, ended.Cleanup));
    }
}
