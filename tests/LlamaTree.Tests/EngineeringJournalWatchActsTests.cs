using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.Journal;
using LlamaTree.Teams.Engineering.PullRequests;
using static LlamaTree.Tests.Journals;

namespace LlamaTree.Tests;

/// <summary>What the watch asked of the journal after the fourth review: a pause or resume that names no policy, why a held watch is held, and what ending a watch that was never kept does.</summary>
public class EngineeringJournalWatchActsTests
{
    private static readonly PrLink Link = FactFixtures.Link();
    private static readonly string Key = Link.Fingerprint;

    private static JournalPerson To(string state) => Acting(JournalActs.SetState, JournalActs.StateOf(Key, state));

    [Fact]
    public void The_person_pauses_and_resumes_a_watch_without_naming_what_it_may_do_and_that_stays_as_kept()
    {
        using var temp = new TempFolder();
        var journal = Open(temp);
        Ok(Set(journal, Link, WatchState.Watching, PrPolicy.PublishRepairs));

        // The click is made; before it arrives another window allows the watch less. The act is not wasted, and the policy is the kept one.
        var pause = To(WatchState.Paused);
        Ok(journal.SetWatchPolicy(Key, PrPolicy.Observe, null));
        Ok(journal.SetWatchState(Key, WatchState.Paused, "Paused by the person.", pause));
        var kept = journal.Read().State.Watch(Key)!;
        Assert.Equal((WatchState.Paused, PrPolicy.Observe, "Paused by the person.", ReferenceActor.Person, false), (kept.State, kept.Policy, kept.Why, kept.By, kept.PersonOnly));
        Refused(JournalCode.PausedByPerson, journal.Watch(Link, WatchState.Watching, PrPolicy.Observe));
        Refused(JournalCode.PersonActSpent, journal.SetWatchState(Key, WatchState.Paused, "Paused by the person.", pause));

        Ok(journal.SetWatchState(Key, WatchState.Watching, null, To(WatchState.Watching)));
        kept = journal.Read().State.Watch(Key)!;
        Assert.Equal((WatchState.Watching, PrPolicy.Observe, (string?)null, ReferenceActor.Person), (kept.State, kept.Policy, kept.Why, kept.By));
        Assert.Equal(JournalActs.SetState, journal.Read().State.PersonActs[^1].Act);

        // It is the person's alone, made for that state of that watch; stopping is ending the watch, which has its own act.
        Refused(JournalCode.PersonOnly, journal.SetWatchState(Key, WatchState.Paused, "Paused.", null!));
        Refused(JournalCode.Invalid, journal.SetWatchState(Key, WatchState.Paused, "Paused.", To(WatchState.Watching)));
        Refused(JournalCode.Invalid, journal.SetWatchState(Key, WatchState.Paused, "Paused.", Acting(JournalActs.Watch, JournalActs.WatchTo(Key, WatchState.Paused, PrPolicy.Observe))));
        Refused(JournalCode.Invalid, journal.SetWatchState(Key, WatchState.Stopped, "Stopped.", To(WatchState.Stopped)));
        Refused(JournalCode.Invalid, journal.SetWatchState(Key, WatchState.Held, "Held.", To(WatchState.Held)));
        Refused(JournalCode.Invalid, journal.SetWatchState(Key, WatchState.Paused, null, To(WatchState.Paused)));       // a pause says why
        Refused(JournalCode.Invalid, journal.SetWatchState(Key, WatchState.Watching, "Why.", To(WatchState.Watching)));   // and watching does not
        // On a revision that is no longer the journal's, setting a watch going is refused. (A pause is not, since the eighth review: see
        // EngineeringJournalEighthReviewTests, where a renewal that came between does not lose it.)
        Ok(journal.SetWatchState(Key, WatchState.Paused, "Paused.", To(WatchState.Paused)));
        Refused(JournalCode.StaleRevision, journal.SetWatchState(Key, WatchState.Watching, null, To(WatchState.Watching), expected: 1));
        Assert.Equal(WatchState.Paused, journal.Read().State.Watch(Key)!.State);
        Ok(journal.SetWatchState(Key, WatchState.Watching, null, To(WatchState.Watching)));
        Assert.Equal(WatchState.Watching, journal.Read().State.Watch(Key)!.State);

        // A watch that is not kept is not kept by this: unknown, or forgotten where the person forgot it.
        var other = (Link with { HeadRef = "refs/heads/other" }).Fingerprint;
        Refused(JournalCode.Unknown, journal.SetWatchState(other, WatchState.Paused, "Paused.", Acting(JournalActs.SetState, JournalActs.StateOf(other, WatchState.Paused))));
        Ok(journal.EndWatch(Key, "Unlinked.", Acting(JournalActs.EndWatch, JournalActs.Ending(Key, forget: true)), forget: true));
        Refused(JournalCode.ForgottenByPerson, journal.SetWatchState(Key, WatchState.Watching, null, To(WatchState.Watching)));
    }

    [Fact]
    public void A_held_watch_says_whether_the_journal_was_lost_or_brought_back_from_a_copy_until_the_person_acts_on_it()
    {
        using var temp = new TempFolder();
        var journal = Open(temp);

        // Brought back from the copy before it: what was kept is held, and says so.
        Ok(Set(journal, Link, WatchState.Watching, PrPolicy.Observe));
        Ok(journal.Cursor("page", 1, "first", Any(journal)));
        Ok(journal.Cursor("page", 2, "second", Any(journal)));
        File.WriteAllText(journal.Path, "{");
        var back = journal.Read().State.Watch(Key)!;
        Assert.Equal((WatchState.Held, WatchHeld.Recovered), (back.State, back.Held));
        // Stopped by LlamaTree meanwhile, it is still one that was held, and still says why.
        Ok(journal.Watch(Link, WatchState.Stopped, PrPolicy.Observe, "The pull request was closed."));
        Assert.Equal((WatchState.Stopped, true, WatchHeld.Recovered), (journal.Read().State.Watch(Key)!.State, journal.Read().State.Watch(Key)!.PersonOnly, journal.Read().State.Watch(Key)!.Held));
        Assert.Equal(WatchHeld.Recovered, Open(temp).Read().State.Watch(Key)!.Held);   // as read back from the file
        // The person sets it going: nothing of the hold is left.
        Ok(journal.SetWatchState(Key, WatchState.Watching, null, To(WatchState.Watching)));
        Assert.Equal((WatchState.Watching, false, (string?)null), (journal.Read().State.Watch(Key)!.State, journal.Read().State.Watch(Key)!.PersonOnly, journal.Read().State.Watch(Key)!.Held));

        // The journal lost: a watch first kept by a window is held for another reason, and says that one.
        File.Delete(journal.Path);
        File.Delete(journal.Path + ".bak");
        Refused(JournalCode.PersonOnly, journal.Watch(Link, WatchState.Watching, PrPolicy.Observe));
        var lost = journal.Read().State.Watch(Key)!;
        Assert.Equal((WatchState.Held, WatchHeld.LostJournal), (lost.State, lost.Held));
        Assert.Equal(WatchHeld.LostJournal, Open(temp).Read().State.Watch(Key)!.Held);
        Ok(Set(journal, Link, WatchState.Watching, PrPolicy.Observe));
        Assert.Null(journal.Read().State.Watch(Key)!.Held);
        // A watch that is not held says nothing of the kind, and only the two reasons there are are read.
        Assert.Equal([WatchHeld.LostJournal, WatchHeld.Recovered, WatchHeld.FirstKeep], WatchHeld.All);   // the third since the sixth review: a first keep in a journal that begins from nothing
        var state = journal.Read().State;
        string With(string held) => (state with { Watches = [state.Watch(Key)! with { Held = held }] }).ToText();
        Assert.Null(JournalState.Read(With(WatchHeld.Recovered)).Problem);
        Assert.NotNull(JournalState.Read(With("some other way")).Problem);
    }

    [Fact]
    public void Ending_a_watch_that_was_never_kept_stops_nothing_and_a_forget_of_it_is_remembered_all_the_same()
    {
        using var temp = new TempFolder();
        var journal = Open(temp);
        Ok(journal.Cursor("project.list", 1, "first", Any(journal)));

        Refused(JournalCode.Unknown, journal.EndWatch(Key, "Unlinked.", Acting(JournalActs.EndWatch, JournalActs.Ending(Key, forget: false))));
        Assert.Empty(journal.Read().State.GoneWatches);
        // The person forgot the link in a window that never read it: no window keeps it after that.
        Ok(journal.EndWatch(Key, "Unlinked.", Acting(JournalActs.EndWatch, JournalActs.Ending(Key, forget: true)), forget: true));
        Assert.Equal([Key], journal.Read().State.GoneWatches);
        Assert.Null(journal.Read().State.Watch(Key));
        Refused(JournalCode.ForgottenByPerson, journal.Watch(Link, WatchState.Watching, PrPolicy.Observe));
        Refused(JournalCode.ForgottenByPerson, journal.EndWatch(Key, "Unlinked.", Acting(JournalActs.EndWatch, JournalActs.Ending(Key, forget: false))));
        Ok(journal.EndWatch(Key, "Unlinked.", Acting(JournalActs.EndWatch, JournalActs.Ending(Key, forget: true)), forget: true));
        Assert.Equal([Key], journal.Read().State.GoneWatches);
        Assert.Equal(["project.list"], journal.Read().State.Cursors.Select(c => c.Name));
        // Only the person keeps it anew.
        Ok(Set(journal, Link, WatchState.Watching, PrPolicy.Observe));
        Assert.Empty(journal.Read().State.GoneWatches);
    }
}
