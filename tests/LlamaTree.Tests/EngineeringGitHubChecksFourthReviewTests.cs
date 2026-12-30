using System.Text;
using LlamaTree.Git.GitHub;
using LlamaTree.Teams.Engineering.Facts;
using LlamaTree.Teams.Engineering.PullRequests;
using Xunit;
using static LlamaTree.Tests.GitHubSamples;

namespace LlamaTree.Tests;

/// <summary>What a sentence of LlamaTree's with names of GitHub's in it has to be, to whatever shows it as Markdown.</summary>
internal static class ShownAsserts
{
    /// <summary>What is left of <paramref name="text"/> once every code span is taken out, as CommonMark finds them: a run of backticks closed by the next run of the very same length.</summary>
    public static string OutsideSpans(string text)
    {
        var outside = new StringBuilder();
        for (var i = 0; i < text.Length;)
        {
            if (text[i] != '`')
            {
                outside.Append(text[i++]);
                continue;
            }
            var n = 0;
            while (i + n < text.Length && text[i + n] == '`') n++;
            var (j, close) = (i + n, -1);
            while (j < text.Length && close < 0)
            {
                if (text[j] != '`')
                {
                    j++;
                    continue;
                }
                var m = 0;
                while (j + m < text.Length && text[j + m] == '`') m++;
                if (m == n) close = j;
                else j += m;
            }
            // A run nothing closes is those backticks themselves, and what follows is live.
            if (close < 0)
            {
                outside.Append(text, i, n);
                i += n;
            }
            else i = close + n;
        }
        return outside.ToString();
    }

    /// <summary>Nothing of GitHub's is live in <paramref name="sentence"/>: outside its code spans there is no backtick left over, and nothing that begins a link, an image, a tag, a mention or an address.</summary>
    public static void Inert(string sentence)
    {
        var outside = OutsideSpans(sentence);
        foreach (var live in new[] { "`", "<", "[", "](", "@", "://", "evil" }) Assert.False(outside.Contains(live, StringComparison.Ordinal), $"\"{live}\" is live in: {sentence}");
    }

    /// <summary>A name made to do something where it is shown: a link, an image, runs of backticks of several lengths and a mention.</summary>
    public static string Hostile(int i) => $"[job {i}](//evil.example/{new string('a', 24)}) `` <img src=x> ``` @admin";

    public static string FakeToken => "ghp_" + "FAKEllamatreeNOTaTOKEN0123456789abcdXY";
}

/// <summary>What the review of the sixth and seventh rounds found in the decision about the checks.</summary>
public class EngineeringGitHubChecksFourthReviewTests
{
    private const string Done = PrCheckStatus.Completed, Ok = PrConclusion.Success, Bad = PrConclusion.Failure;

    private static void Is(PrChecksDecision d, string state, string reason) => Assert.Equal((state, reason), (d.State, d.Reason));

    // ---------------------------------------------------------------- a cut never falls inside a name

    [Fact]
    public void No_sentence_is_cut_inside_a_name_and_names_that_do_not_fit_are_left_out_whole_and_counted()
    {
        var c = new ChecksCase().Run("9001", 1, Done, Bad);
        // Required and failed, not required and failed, expected by the project and not there, and what may block a merge: every list of names a sentence can have.
        for (var i = 0; i < 9; i++) c.Job((20 + i).ToString(), ShownAsserts.Hostile(i), "9001", 1, Done, Bad).HostRequires(ShownAsserts.Hostile(i));
        for (var i = 10; i < 19; i++) c.Job((20 + i).ToString(), ShownAsserts.Hostile(i), "9001", 1, Done, Bad);
        c.ProjectExpects([.. Enumerable.Range(30, 9).Select(ShownAsserts.Hostile)]);
        c.Policy = c.Policy! with { MayBlockMerge = [.. Enumerable.Range(40, 9).Select(ShownAsserts.Hostile)] };

        var d = c.Decide();

        Assert.True(d.Why.Length <= PullRequestChecks.MaxWhy);
        ShownAsserts.Inert(d.Why);
        Assert.Contains(" more", d.Why);
        Assert.True(d.Notes.Count > 3);
        foreach (var note in d.Notes)
        {
            Assert.True(note.Length <= PullRequestChecks.MaxNote, note);
            ShownAsserts.Inert(note);
        }
        // Where not every name fits, how many were left out is said: no name is half there.
        Assert.Contains(d.Notes, n => n.StartsWith("Not required, and not passed", StringComparison.Ordinal) && n.Contains(" more", StringComparison.Ordinal) && n.EndsWith('.'));
        Assert.Contains(d.Notes, n => n.Contains("don't name the same checks", StringComparison.Ordinal) && n.Contains(" more", StringComparison.Ordinal) && n.EndsWith('.'));
    }

    [Theory]
    [InlineData(12)]
    [InlineData(18)]
    [InlineData(25)]
    [InlineData(40)]
    public void The_one_cut_of_a_sentence_ends_before_a_name_it_would_fall_inside(int max)
    {
        var sentence = "It failed: " + PrShown.Name("a [x](//evil.example) `` b") + ", " + PrShown.Name("c <img src=x>") + ".";

        var cut = PrShown.Cut(sentence, max);

        Assert.True(cut.Length <= max);
        Assert.EndsWith("…", cut);
        ShownAsserts.Inert(cut);
        // A sentence that fits is as it was.
        Assert.Equal(sentence, PrShown.Cut(sentence, sentence.Length));
    }

    // ---------------------------------------------------------------- a skip is never worded as a pass

    [Fact]
    public void A_required_check_met_by_a_skip_counts_as_GitHub_counts_it_and_is_never_said_to_have_passed()
    {
        var some = new ChecksCase().Run("9001", 1, Done, Ok).Job("11", "test", "9001", 1, Done, PrConclusion.Skipped).Job("12", "build", "9001", 1, Done, Ok).HostRequires("test").HostRequires("build").Decide();

        Is(some, HostedFact.Passing, PrChecksReason.RequiredMetBySkip);
        Assert.Equal(NextAction.None, some.Next);
        Assert.DoesNotContain("Every required check passed", some.Why);
        Assert.Contains("1 passed, 1 skipped and counted as met by GitHub's rule", some.Why);
        Assert.DoesNotContain(PrChecksReason.AllRequiredPassed, some.Reasons);

        // Every one of them skipped: nothing passed at all, and that is what is said.
        var all = new ChecksCase().Run("9001", 1, Done, Ok).Job("11", "test", "9001", 1, Done, PrConclusion.Skipped).HostRequires("test").Decide();
        Is(all, HostedFact.Passing, PrChecksReason.RequiredMetBySkip);
        Assert.Contains("0 passed, 1 skipped and counted as met by GitHub's rule", all.Why);

        // A neutral one, where that is turned on, is worded as what it is too.
        var neutral = new ChecksCase().Run("9001", 1, Done, Ok).Job("11", "test", "9001", 1, Done, PrConclusion.Neutral).Job("12", "build", "9001", 1, Done, Ok).HostRequires("test").HostRequires("build")
            .Decide(new(NeutralSatisfiesHost: true));
        Is(neutral, HostedFact.Passing, PrChecksReason.RequiredMetBySkip);
        Assert.Contains("1 passed, 1 ended neutral and counted as met", neutral.Why);

        // With nothing skipped it is as it was.
        Is(new ChecksCase().Run("9001", 1, Done, Ok).Job("12", "build", "9001", 1, Done, Ok).HostRequires("build").Decide(), HostedFact.Passing, PrChecksReason.AllRequiredPassed);
    }

    // ---------------------------------------------------------------- a draft is said

    [Fact]
    public void That_the_pull_request_is_a_Draft_is_said_beside_the_checks_and_changes_nothing_of_what_they_come_to()
    {
        static ChecksCase Passed() => new ChecksCase().Run("9001", 1, Done, Ok).Job("12", "build", "9001", 1, Done, Ok).HostRequires("build");
        var draft = Passed();
        draft.Draft = true;

        var d = draft.Decide();

        Is(d, HostedFact.Passing, PrChecksReason.AllRequiredPassed);
        Assert.True(d.Draft);
        Assert.Contains(d.Notes, n => n.Contains("draft", StringComparison.Ordinal));
        Assert.False(Passed().Decide().Draft);
        Assert.DoesNotContain(Passed().Decide().Notes, n => n.Contains("draft", StringComparison.Ordinal));
    }

    // ---------------------------------------------------------------- what the pull request changes, in another form than git's

    [Theory]
    [InlineData("./src/Bookings.cs")]
    [InlineData("src\\Bookings.cs")]
    [InlineData("src/Bookings.cs ")]
    [InlineData(" src/Bookings.cs")]
    [InlineData("")]
    [InlineData("/src/Bookings.cs")]
    [InlineData("src/../.github/workflows/wf-Mine.yml")]
    [InlineData("C:/repo/src/Bookings.cs")]
    public void Changed_paths_that_are_not_in_gits_form_are_not_worked_out_and_never_unchanged(string entry)
    {
        var c = new ChecksCase().Run("9001", 1, Done, Ok, workflow: "Mine").Job("11", "test", "9001", 1, Done, Ok).ProjectExpects("test");
        c.Changed = ["src/Other.cs", entry];

        var d = c.Decide();

        // A list in another form may name the workflow's own file in a way that is not found by comparing: the job is not shown to be of a workflow the base has unchanged.
        Is(d, HostedFact.Unknown, PrChecksReason.Required(PrCheckState.NameOnly));
        Assert.Equal(PrCheckState.NameOnly, d.Requirement("test").State);
    }

    // ---------------------------------------------------------------- what is next follows whether reading again can clear it

    [Theory]
    [InlineData("rateLimit", PrChecksReason.SourceIncomplete, NextAction.Refresh)]
    [InlineData("noAnswer", PrChecksReason.SourceIncomplete, NextAction.Refresh)]
    [InlineData("pageLimit", PrChecksReason.SourceLimit, NextAction.Review)]
    [InlineData("http403", PrChecksReason.SourceLimit, NextAction.Review)]
    public void A_pass_that_rests_on_something_not_read_whole_does_not_hold_and_reading_again_is_next_only_where_it_can_clear(string reason, string code, string next)
    {
        var c = new ChecksCase().Check("31", "ci/ext", Done, Ok).HostRequires("ci/ext").CutDetail(PrDetail.CheckSuites);
        c.DetailReason[PrDetail.CheckSuites] = reason;

        var d = c.Decide();

        Is(d, HostedFact.Unknown, code);
        Assert.Equal(next, d.Next);
        // The check itself passed, and the requirement is not met for it.
        Assert.Equal((PrCheckState.Passed, false), (d.Requirement("ci/ext").State, d.Requirement("ci/ext").Holds));
        if (next == NextAction.Review) Assert.Contains("person", d.Why);
    }

    [Theory]
    [InlineData(PrSourceState.RateLimited, "rateLimit", NextAction.Refresh)]
    [InlineData(PrSourceState.Offline, "noAnswer", NextAction.Refresh)]
    [InlineData(PrSourceState.Denied, "http403", NextAction.Review)]
    [InlineData(PrSourceState.Truncated, "pageLimit", NextAction.Review)]
    public void What_GitHub_requires_not_being_read_is_read_again_only_where_reading_again_can_clear_it(string state, string reason, string next)
    {
        var c = new ChecksCase().Run("9001", 1, Done, Ok).Job("12", "build", "9001", 1, Done, Ok);
        c.PolicyRead = false;
        c.PolicyStatus = new(PrSource.Policy, state, reason, "What GitHub requires of the branch was not read.");

        var d = c.Decide();

        Is(d, HostedFact.Unknown, PrChecksReason.HostPolicyUnknown);
        Assert.Equal(next, d.Next);
        Assert.Contains(next == NextAction.Refresh ? "Reading again" : "person", d.Why);
    }

    // ---------------------------------------------------------------- run numbers against the times the goes began

    [Fact]
    public void Where_run_numbers_and_the_times_the_goes_began_say_two_orders_both_runs_stand_and_that_is_said()
    {
        // By its number 9001 is the earlier run. By when each go began it is the later.
        ChecksCase Two(int first, int second) => new ChecksCase()
            .Run("9001", 1, Done, Bad, began: first).Job("11", "test", "9001", 1, Done, Bad)
            .Run("9002", 1, Done, Ok, began: second).Job("21", "test", "9002", 1, Done, Ok)
            .Ordered("9001", 5).Ordered("9002", 6).HostRequires("test");

        var contradicting = Two(20, 10).Decide();

        Assert.NotEqual(HostedFact.Passing, contradicting.State);
        Assert.Equal(PrCheckState.Mixed, contradicting.Named("test").State);
        Assert.Contains(contradicting.Notes.Append(contradicting.Why), n => n.Contains("number", StringComparison.Ordinal) && n.Contains("began", StringComparison.Ordinal));

        // Where the two agree, the later run stands as before.
        Is(Two(10, 20).Decide(), HostedFact.Passing, PrChecksReason.AllRequiredPassed);
    }

    // ---------------------------------------------------------------- every word of GitHub's has a form to show

    [Fact]
    public void Every_name_of_GitHubs_in_the_decision_has_a_form_to_show_beside_the_one_to_compare()
    {
        var hostile = ShownAsserts.Hostile(1);
        // Who made a check is known by a word without blanks.
        const string maker = "[x](//evil.example)<img/src=x>`@admin`";
        var c = new ChecksCase().Run("9001", 1, Done, Bad, workflow: hostile, workflowId: "wf-x").Job("11", "test", "9001", 1, Done, Bad)
            .Run("9002", 1, Done, PrConclusion.StartupFailure, workflow: hostile, workflowId: "wf-y")
            .Check("31", "ext", Done, Bad, producer: maker).HostRequires("test").ProjectExpects(hostile);

        var d = c.Decide();

        var job = d.Named("test");
        Assert.Equal(hostile, job.Workflow);
        Assert.Equal(PrShown.Name(hostile), job.WorkflowShown);
        ShownAsserts.Inert(job.WorkflowShown);
        var ext = d.Named("ext");
        Assert.Equal(maker, ext.Producer);
        Assert.Equal(PrShown.Name(maker), ext.ProducerShown);
        ShownAsserts.Inert(ext.ProducerShown);
        var unstarted = Assert.Single(d.Unstarted);
        Assert.Equal(hostile, unstarted.Workflow);
        Assert.Equal(PrShown.Name(hostile), unstarted.WorkflowShown);
        Assert.Contains(hostile, d.Disagreements);
        Assert.Equal([.. d.Disagreements.Select(PrShown.Name)], d.DisagreementsShown);
        foreach (var shown in d.DisagreementsShown) ShownAsserts.Inert(shown);
        ShownAsserts.Inert(d.Why);
        foreach (var note in d.Notes) ShownAsserts.Inert(note);

        var t = PullRequestTriage.Sort(new(d, c.Observation()));
        foreach (var f in t.Failures)
        {
            Assert.Equal(PrShown.Name(f.Producer), f.ProducerShown);
            ShownAsserts.Inert(f.ProducerShown);
            ShownAsserts.Inert(f.Shown);
        }
    }

    [Fact]
    public void A_name_with_the_shape_of_a_credential_is_left_out_of_what_is_shown()
    {
        var token = ShownAsserts.FakeToken;
        var c = new ChecksCase().Run("9001", 1, Done, Bad, workflow: "deploy " + token, workflowId: "wf-x").Job("11", "build " + token, "9001", 1, Done, Bad).HostRequires("build " + token);

        var d = c.Decide();

        Assert.DoesNotContain(token, d.Why);
        Assert.DoesNotContain(token, string.Join("\n", d.Notes));
        Assert.DoesNotContain(token, d.Named("build " + token).Shown);
        Assert.DoesNotContain(token, d.Named("build " + token).WorkflowShown);
        Assert.DoesNotContain(token, d.Requirement("build " + token).Shown);
        Assert.DoesNotContain(token, PrShown.Name("src/" + token + ".cs"));
        // The name to compare is as GitHub gave it.
        Assert.Equal("build " + token, d.Named("build " + token).Name);
        // A name that only has ordinary words in it is shown.
        Assert.Equal("`build (ubuntu-latest, 3.12)`", PrShown.Name("build (ubuntu-latest, 3.12)"));
    }

    // ---------------------------------------------------------------- one rule for what is not seen

    [Theory]
    [InlineData(0x09)]
    [InlineData(0x0B)]
    [InlineData(0x0C)]
    [InlineData(0x0D)]
    [InlineData(0x85)]
    [InlineData(0xA0)]
    [InlineData(0x2028)]
    [InlineData(0x2029)]
    [InlineData(0x3000)]
    public void A_blank_of_any_kind_is_one_space_where_the_reader_makes_it_one(int blank)
    {
        var text = "a" + char.ConvertFromUtf32(blank) + "b";

        Assert.Equal(GitHubJson.Shown(text, 100), PrShown.Fold(text));
        Assert.Equal("a b", PrShown.Fold(text));
        Assert.Equal("`a b`", PrShown.Name(text));
    }

    [Fact]
    public void What_is_not_seen_is_folded_away_as_the_reader_folds_it_for_every_character_there_is_but_the_end_of_a_line_and_the_joiners()
    {
        // One rule: the reader's. The two differ only where they are meant to: the end of a line is kept here (a quotation has lines), and the reader keeps the joiners in a text.
        for (var c = 0; c <= 0x10FFFF; c++)
        {
            // (And two this folds away that the reader shows: the character that stands for what could not be read, and the selectors of an emoji's form.)
            if (c is '\n' or 0x200C or 0x200D or 0xFFFD or 0xFE0E or 0xFE0F || c is >= 0xD800 and <= 0xDFFF) continue;
            var text = "a" + char.ConvertFromUtf32(c) + "b";
            Assert.True(GitHubJson.Shown(text, 100) == PrShown.Fold(text), $"U+{c:X4}");
        }
    }

    [Fact]
    public void A_name_that_is_cut_is_never_longer_than_the_most_that_is_shown()
    {
        foreach (var name in new[] { new string('n', 500), new string('n', 79) + "\U0001F600" + new string('n', 100), string.Concat(Enumerable.Repeat("\U0001F600", 100)) })
        {
            var shown = PrShown.Name(name);
            Assert.True(shown.Trim('`').Length <= PrShown.MaxName, shown);
            Assert.EndsWith("…`", shown);
            Assert.DoesNotContain('\uFFFD', shown);
        }
    }
}
