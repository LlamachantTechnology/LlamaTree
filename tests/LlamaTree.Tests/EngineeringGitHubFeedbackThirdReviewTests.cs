using System.Reflection;
using LlamaTree.Git.GitHub;
using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.Journal;
using LlamaTree.Teams.Engineering.PullRequests;
using static LlamaTree.Tests.FeedbackCase;
using static LlamaTree.Tests.GitHubSamples;

namespace LlamaTree.Tests;

/// <summary>
/// What the third review of sorting feedback and of quoting found: the conversation not being read whole takes no
/// draft away, and a reading that leaves a request unsure says so for a person; whether a text has a credential's
/// shape is asked of all of it; two reviewers on the two sides of one place are one question; the project's own
/// protected files are asked with the one list; a file protected under its old or its new name goes to a person;
/// and what is quoted goes by the journal's detector with nothing hidden from it.
/// </summary>
public class EngineeringGitHubFeedbackThirdReviewTests
{
    private const string CR = PrReviewState.ChangesRequested;

    private static (string, string) Of(PrFeedbackItem i) => (i.Disposition, i.Reason);

    // ---- 2: what a draft rests on ----

    [Theory]
    [InlineData(PrSourceState.Truncated, "byteLimit")]
    [InlineData(PrSourceState.Truncated, "pageLimit")]
    [InlineData(PrSourceState.Denied, "http403")]
    public void However_much_is_written_in_the_conversation_and_left_unread_a_named_reviewers_request_is_still_proposed(string state, string reason)
    {
        var s = Requested().Cut(PrSource.Conversation, state, reason).Sort();

        Assert.Equal((PrFeedbackDisposition.Propose, PrFeedbackReason.InScope), Of(s.Thread()));
        Assert.Single(s.Proposals);
        Assert.True(s.RequestsRead);
        // Not everything was read all the same, and that is said: nothing is said to be gone for good.
        Assert.False(s.Complete);
        Assert.StartsWith(PrSource.Conversation + " (" + reason + ")", Assert.Single(s.NotRead));
    }

    [Theory]
    [InlineData(PrSource.Threads, PrSourceState.Truncated, "commentLimit", false)]
    [InlineData(PrSource.Threads, PrSourceState.Unsupported, "noCredential", false)]
    [InlineData(PrSource.ReviewComments, PrSourceState.Truncated, "pageLimit", false)]
    [InlineData(PrSource.Reviews, PrSourceState.Truncated, "byteLimit", false)]
    [InlineData(PrSource.Threads, PrSourceState.Offline, "offline", true)]
    [InlineData(PrSource.ReviewComments, PrSourceState.RateLimited, "rateLimit", true)]
    public void A_reading_that_leaves_a_request_unsure_proposes_nothing_and_says_why_for_a_person(string source, string state, string reason, bool again)
    {
        var s = Requested().Cut(source, state, reason).Sort();

        Assert.Empty(s.Proposals);
        Assert.False(s.Complete);
        Assert.False(s.RequestsRead);
        Assert.Equal(again, s.ReadingAgainHelps);
        // Why there is nothing: which source, the reader's own word for it, and whether reading again helps.
        var line = Assert.Single(s.NotRead);
        Assert.StartsWith(source + " (" + reason + ")", line);
        Assert.Equal(!again, line.Contains("a person has to read it on GitHub"));
        Assert.Contains(line, s.Why);
        Assert.Equal((PrFeedbackDisposition.AskPerson, PrFeedbackReason.Incomplete), Of(s.Thread()));
        Assert.Contains(s.Requests, r => r is { To: PrDecisionRequest.Person, Reason: PrFeedbackReason.Incomplete });
        // A reading of everything says nothing of the kind.
        var whole = Requested().Sort();
        Assert.True(whole.RequestsRead && whole.ReadingAgainHelps);
        Assert.Empty(whole.NotRead);
    }

    // ---- 4: the whole text ----

    private static string Lines(int count, string last) => string.Join("\n", Enumerable.Range(1, count - 1).Select(i => "Line " + i + " of what is asked.").Append(last));

    [Fact]
    public void Whether_a_comment_has_the_shape_of_a_credential_is_asked_of_all_that_was_read_of_it_and_is_not_known_where_it_was_cut()
    {
        // On a line beyond the ones that are quoted.
        foreach (var at in new[] { 3, 13, 40 })
        {
            var s = Requested(Lines(at, "password = hunter2hunter2")).Sort();
            Assert.True((PrFeedbackDisposition.AskPerson, PrFeedbackReason.CredentialShape) == Of(s.Thread()), $"line {at}: {s.Thread().Disposition}/{s.Thread().Reason}");
            Assert.Contains(PrMention.Secrets, s.Thread().Mentions);
            Assert.Empty(s.Proposals);
        }
        // On such a line of a later comment of the reviewer's.
        var later = Requested().Reply("T1", "302", Reviewer, Lines(13, "Use ghp_0123456789abcdefghijABCDEFGHIJ012345 to push.")).Sort();
        Assert.Equal((PrFeedbackDisposition.AskPerson, PrFeedbackReason.CredentialShape), Of(later.Thread()));
        // A key in its armour that begins beyond them.
        var key = Requested(Lines(14, "-----BEGIN OPENSSH PRIVATE KEY-----\nb3BlbnNzaC1rZXktdjEAAAAA\n-----END OPENSSH PRIVATE KEY-----")).Sort();
        Assert.Equal(PrFeedbackReason.CredentialShape, key.Thread().Reason);
        // Many lines with nothing of the kind are a request like any other.
        Assert.Equal((PrFeedbackDisposition.Propose, PrFeedbackReason.InScope), Of(Requested(Lines(40, "Check the end too.")).Sort().Thread()));

        // Longer than was read: what is beyond is not known, and that is no "no".
        var longer = string.Join(" ", Enumerable.Repeat("please check the end of the interval", 200));
        var cut = Requested(longer).Sort();
        Assert.True(cut.Thread().Quoted.All(q => q.Cut));
        Assert.Equal((PrFeedbackDisposition.AskPerson, PrFeedbackReason.CredentialUnknown), Of(cut.Thread()));
        Assert.Empty(cut.Proposals);
        Assert.Equal(PrFeedbackReason.CredentialUnknown, Requested().Reply("T1", "302", Reviewer, longer).Sort().Thread().Reason);
        // What someone else wrote at length on the thread is not the request, and takes nothing away.
        Assert.Equal((PrFeedbackDisposition.Propose, PrFeedbackReason.InScope), Of(Requested().Reply("T1", "302", Stranger, longer).Sort().Thread()));

        // The question itself: of every line, with what isn't seen folded away, and null where the text was cut and nothing shows.
        Assert.True(PrShown.Credential(Lines(30, "token=ghp_0123456789abcdefghijABCDEFGHIJ012345"), cut: true));
        Assert.True(PrShown.Credential("ghp_0123456789abcdefghij\u200bABCDEFGHIJ012345", cut: false));
        Assert.False(PrShown.Credential(Lines(30, "Check the end too."), cut: false));
        Assert.Null(PrShown.Credential(Lines(30, "Check the end too."), cut: true));
    }

    // ---- 5: one place, whichever side ----

    private static FeedbackCase TwoSides(string firstSide, string secondSide, int secondLine = 40, params PrHunk[] hunks)
    {
        var c = new FeedbackCase().Review("801", Reviewer, CR).Review("802", Second, CR)
            .Thread("T1", "301", Reviewer, "Keep the old check.", side: firstSide)
            .Thread("T2", "311", Second, "Remove this check.", review: "802", side: secondSide, line: secondLine);
        c.Changes = new(HeadA, BaseSha, [new(Bookings, null, hunks)]);
        return c;
    }

    [Fact]
    public void Two_named_reviewers_on_the_two_sides_of_one_place_are_one_question_for_the_lead()
    {
        static void Opposed(PrFeedbackSorted s)
        {
            Assert.Equal((PrFeedbackDisposition.AskLead, PrFeedbackReason.Contradiction), Of(s.Thread("T1")));
            Assert.Equal((PrFeedbackDisposition.AskLead, PrFeedbackReason.Contradiction), Of(s.Thread("T2")));
            Assert.Empty(s.Proposals);
            Assert.Equal(2, Assert.Single(s.Requests, r => r.To == PrDecisionRequest.Lead).Feedback.Count);
        }
        // The control: both on the new side.
        Opposed(TwoSides("RIGHT", "RIGHT", 40, new PrHunk("LEFT", 30, 50), new PrHunk("RIGHT", 30, 50)).Sort());
        // One on the old lines, one on the new, of a file whose hunks are not numbered.
        Opposed(TwoSides("RIGHT", "LEFT", 40, new PrHunk("LEFT", 30, 50), new PrHunk("RIGHT", 30, 50)).Sort());
        Opposed(TwoSides("LEFT", "RIGHT", 40, new PrHunk("LEFT", 30, 50), new PrHunk("RIGHT", 30, 50)).Sort());
        // The old lines and the new lines of one numbered hunk are one place, whatever their line numbers.
        Opposed(TwoSides("RIGHT", "LEFT", 12, new PrHunk("LEFT", 10, 14) { Of = 1 }, new PrHunk("RIGHT", 30, 50) { Of = 1 }).Sort());

        // Of two numbered hunks they are two places, and two drafts.
        var apart = TwoSides("RIGHT", "LEFT", 12, new PrHunk("LEFT", 10, 14) { Of = 1 }, new PrHunk("RIGHT", 30, 50) { Of = 2 }).Sort();
        Assert.Equal(2, apart.Proposals.Count);
        Assert.DoesNotContain(apart.Requests, r => r.To == PrDecisionRequest.Lead);
        // On one side, in two runs of lines, they are two places as before.
        Assert.Equal(2, TwoSides("RIGHT", "RIGHT", 85, new PrHunk("RIGHT", 30, 50), new PrHunk("RIGHT", 80, 90)).Sort().Proposals.Count);
        // One reviewer on both sides contradicts nobody.
        var one = new FeedbackCase().Review("801", Reviewer, CR).Thread("T1", "301", Reviewer, "Keep the old check.").Thread("T2", "311", Reviewer, "And this one.", side: "LEFT");
        one.Changes = new(HeadA, BaseSha, [new(Bookings, null, [new PrHunk("LEFT", 30, 50), new PrHunk("RIGHT", 30, 50)])]);
        Assert.DoesNotContain(one.Sort().Requests, r => r.To == PrDecisionRequest.Lead);
        Assert.NotEmpty(one.Sort().Proposals);
    }

    // ---- 6: the project's own protected files ----

    [Fact]
    public void What_the_person_named_as_protected_for_the_project_is_asked_with_the_one_list()
    {
        var project = ProjectProtected.Of(["ops/", "src/Billing.cs"], ["src/Pricing.cs", "config/"]).Lists!;
        static FeedbackCase On(string path, ProjectProtected? project, params string[] scope)
        {
            var c = new FeedbackCase().Review("801", Reviewer, CR).Thread("T1", "301", Reviewer, path: path);
            c.Changes = new(HeadA, BaseSha, [new(path, null, [new("RIGHT", 30, 50)])]);
            c.Settings = new PrFeedbackSettings([Bot], [Reviewer, Second], ["src/", "ops/", "config/", .. scope]) { Project = project };
            return c;
        }

        // Never, whatever the scope names.
        foreach (var path in new[] { "ops/release.cfg", "src/Billing.cs", "OPS/deep/x.txt" })
        {
            Assert.Equal((PrFeedbackDisposition.Propose, PrFeedbackReason.InScope), Of(On(path, null, path).Sort().Thread()));
            Assert.Equal((PrFeedbackDisposition.AskPerson, PrFeedbackReason.Excluded), Of(On(path, project, path).Sort().Thread()));
        }
        // Only where the very file is named.
        foreach (var path in new[] { "src/Pricing.cs", "config/app.json" })
        {
            Assert.Equal((PrFeedbackDisposition.Propose, PrFeedbackReason.InScope), Of(On(path, null).Sort().Thread()));
            Assert.Equal((PrFeedbackDisposition.AskPerson, PrFeedbackReason.Guarded), Of(On(path, project).Sort().Thread()));
            Assert.Equal((PrFeedbackDisposition.Propose, PrFeedbackReason.InScope), Of(On(path, project, path).Sort().Thread()));
        }
        // Anything else is as it was.
        Assert.Equal((PrFeedbackDisposition.Propose, PrFeedbackReason.InScope), Of(On(Bookings, project).Sort().Thread()));

        // And of every path the guard says what the list says, with the project's entries as without.
        foreach (var path in new[] { "ops/release.cfg", "src/Billing.cs", "src/Pricing.cs", "config/app.json", "src/Bookings.cs", ".github/workflows/ci.yml", "Dockerfile", "README.md", "config", "opsx/a" })
            foreach (var lists in new[] { project, null, ProjectProtected.None })
            {
                Assert.Equal(PullRequestProtected.Ci(path, lists), PrFeedbackProtected.Never(path, lists));
                Assert.Equal(PullRequestProtected.Build(path, lists), PrFeedbackProtected.NamedOnly(path, lists));
                Assert.Equal(PullRequestProtected.Ci(path, lists) ? PrFeedbackProtected.Ci : PullRequestProtected.Build(path, lists) ? PrFeedbackProtected.Build : null, PrFeedbackProtected.ClassOf(path, lists));
                Assert.Equal(PrFeedbackProtected.ClassOf(path, lists), PullRequestFeedback.Guard(path, lists));
            }
    }

    // ---- 7: a file protected under either of its names ----

    [Theory]
    [InlineData(".github/workflows/ci.yml", "src/ci.yml")]
    [InlineData("Dockerfile", "src/notes.txt")]
    [InlineData("tests/BookingsTests.cs", "src/Bookings2.cs")]
    [InlineData("ops/release.cfg", "src/release.cfg")]
    public void A_thread_on_a_file_that_is_protected_under_its_old_name_or_its_new_goes_to_a_person(string old, string now)
    {
        FeedbackCase Renamed(string commentOn)
        {
            var c = new FeedbackCase().Review("801", Reviewer, CR).Thread("T1", "301", Reviewer, path: commentOn);
            c.Changes = new(HeadA, BaseSha, [new(now, old, [new("RIGHT", 30, 50)])]);
            c.Settings = c.Settings with { Project = ProjectProtected.Of(["ops/"], []).Lists! };
            return c;
        }
        // The comment was made on the old name, or on the new: either way the file had a protected name.
        foreach (var on in new[] { old, now })
        {
            var s = Renamed(on).Sort();
            Assert.True((PrFeedbackDisposition.AskPerson, PrFeedbackReason.ProtectedRename) == Of(s.Thread()), $"on {on}: {s.Thread().Disposition}/{s.Thread().Reason}");
            Assert.Empty(s.Proposals);
            Assert.Contains(s.Requests, r => r is { To: PrDecisionRequest.Person, Reason: PrFeedbackReason.ProtectedRename });
        }
        // An ordinary file renamed to an ordinary name is proposed as before.
        var plain = new FeedbackCase().Review("801", Reviewer, CR).Thread("T1", "301", Reviewer, path: "src/Old.cs");
        plain.Changes = new(HeadA, BaseSha, [new("src/Renamed.cs", "src/Old.cs", [new("RIGHT", 30, 50)])]);
        Assert.Equal((PrFeedbackDisposition.Propose, PrFeedbackReason.InScope), Of(plain.Sort().Thread()));
    }

    // ---- 8: quoting ----

    private static PrQuoted Quote(string text) => PrQuoted.Of(PrQuotedFrom.ReviewComment, text);

    [Theory]
    [InlineData("DB passphrase: 9f86d081884c7d659a2feaa0c55ad015", "9f86d081884c7d659a2feaa0c55ad015")]
    [InlineData("pw: deadbeefcafe1234", "deadbeefcafe1234")]
    [InlineData("pass: cafebabe99aa", "cafebabe99aa")]
    [InlineData("signature: 9f86d081884c7d659a2feaa0c55ad0159f86d081", "9f86d081884c7d659a2feaa0c55ad0159f86d081")]
    [InlineData("token for the staging 0123456789abcdef0123456789abcdef", "0123456789abcdef0123456789abcdef")]
    [InlineData("authentication 0123456789abcdef0123456789abcdef", "0123456789abcdef0123456789abcdef")]
    [InlineData("ghp_FAKEllamatree\u200bNOTaTOKEN0123456789abcdXY", "NOTaTOKEN")]
    [InlineData("ghp_FAKEllamatree\u200dNOTaTOKEN0123456789abcdXY", "NOTaTOKEN")]
    [InlineData("ghp_FAKE\u2060llama\ufefftree\u200cNOTaTOKEN0123456789abcdXY", "NOTaTOKEN")]
    public void What_the_journals_detector_takes_for_a_credential_is_taken_out_with_nothing_hidden_from_it(string text, string secret)
    {
        // The premise, so that a change of the detector's shows here as that and not as a fault of the quoting.
        Assert.True(JournalSecrets.InWords(PrShown.Fold(text)), "The journal's detector no longer takes this for a credential.");

        var q = Quote(text);

        Assert.True(q.Redacted > 0, q.Text);
        Assert.DoesNotContain(secret, q.Text);
        Assert.DoesNotContain(secret, q.Block);
        Assert.DoesNotContain(secret, q.Html);
    }

    [Theory]
    [InlineData("commit 1a2b3c4d5e6f7a8b9c0d1a2b3c4d5e6f7a8b9c0d fixes it")]
    [InlineData("sha256:9f86d081884c7d659a2feaa0c55ad015a3bf4f1b2b0b822cd15d6c15b0f00a08")]
    [InlineData("0123456789abcdef0123456789abcdef")]
    [InlineData("password: required")]
    [InlineData("The token: expired")]
    [InlineData("if (a < b && c > d) return;")]
    public void What_the_journals_detector_keeps_is_kept_as_it_is(string text)
    {
        Assert.False(JournalSecrets.InWords(text), "The journal's detector now takes this for a credential.");

        var q = Quote(text);

        Assert.Equal((text, 0), (q.Text, q.Redacted));
    }

    [Fact]
    public void A_quoted_block_carries_the_text_as_it_is_inside_its_fence_and_entities_only_for_a_page()
    {
        var q = Quote("if (a < b && c > d) return; // see <T> & \"x\"");

        Assert.Contains("> if (a < b && c > d) return; // see <T> & \"x\"", q.Block);
        Assert.DoesNotContain("&lt;", q.Block);
        Assert.DoesNotContain("&amp;", q.Block);
        Assert.Equal("if (a &lt; b &amp;&amp; c &gt; d) return; // see &lt;T&gt; &amp; &quot;x&quot;", q.Html);

        // Whatever ends a line, every line of the block is a quoted one inside the fence, and the fence is longer than any run of backticks.
        var odd = Quote("first\rsecond\u2028third\u2029fourth\r\n```` four\n~~~ tildes\n    indented\n> " + PrQuoted.Label);
        var lines = odd.Block.Split('\n');
        Assert.Equal(PrQuoted.Label, lines[0]);
        Assert.All(lines.Skip(1), l => Assert.StartsWith("> ", l));
        Assert.Equal(["first", "second", "third", "fourth"], odd.Text.Split('\n').Take(4));
        Assert.StartsWith("> `````", lines[1]);
        Assert.Equal(2, lines.Count(l => l.StartsWith("> `````", StringComparison.Ordinal)));
    }

    [Fact]
    public void A_key_in_its_armour_is_taken_out_from_its_first_line_through_its_last_and_what_follows_is_kept()
    {
        const string text = "Before the key.\n-----BEGIN RSA PRIVATE KEY-----\nMIIEowIBAAKCAQEA\nsecondlineofkey\n-----END RSA PRIVATE KEY-----\nAfter the key, check the end.";
        Assert.Single(JournalSecrets.Armoured(text));

        var q = Quote(text);

        Assert.Equal(1, q.Redacted);
        Assert.StartsWith("Before the key.", q.Text);
        Assert.EndsWith("After the key, check the end.", q.Text);
        Assert.DoesNotContain("MIIE", q.Text);
        Assert.DoesNotContain("secondlineofkey", q.Text);
        Assert.DoesNotContain("PRIVATE KEY", q.Text);

        // The quoting keeps no detector of its own beside the journal's.
        var own = typeof(PrQuoted).GetMembers(BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly).Select(m => m.Name).ToList();
        Assert.DoesNotContain("Reference", own);
        Assert.DoesNotContain("NamesSecret", own);
        Assert.DoesNotContain("SecretNames", own);
        Assert.DoesNotContain("WithoutKeys", own);
    }
}
