using LlamaTree.Git.GitHub;
using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.Facts;
using LlamaTree.Teams.Engineering.PullRequests;
using Xunit;
using static LlamaTree.Tests.FeedbackCase;
using static LlamaTree.Tests.GitHubSamples;

namespace LlamaTree.Tests;

/// <summary>What the review of the sixth and seventh rounds found in the sorting of feedback and in what is quoted.</summary>
public class EngineeringGitHubFeedbackFourthReviewTests
{
    /// <summary>The word that kept the detector busy for longer than anyone waits, before it was made to end.</summary>
    internal static readonly string Word = new string('a', 44) + "_A1_" + new string('b', 40);

    /// <summary>What <paramref name="work"/> comes to, where it answers in time; a failure where it does not (the work is left behind on its own thread).</summary>
    internal static T Within<T>(Func<T> work, int seconds = 5)
    {
        var task = Task.Run(work);
        Assert.True(task.Wait(TimeSpan.FromSeconds(seconds)), $"It did not answer within {seconds} s.");
        return task.Result;
    }

    private static string Big(string fill) => string.Concat(Enumerable.Repeat(fill, 1_000_000 / fill.Length));

    // ---------------------------------------------------------------- nothing anyone writes holds the sorting up

    [Theory]
    [InlineData("comment")]
    [InlineData("twelveLines")]
    [InlineData("description")]
    [InlineData("reply")]
    [InlineData("review")]
    public void A_word_that_once_kept_the_detector_busy_holds_no_sorting_up_wherever_anyone_writes_it(string where)
    {
        var c = Requested();
        switch (where)
        {
            case "comment": c.Say("501", Stranger, Word); break;
            case "twelveLines": c.Say("501", Stranger, string.Join("\n", Enumerable.Repeat(Word, 12))); break;
            case "description": c.Description = "Fixes the interval. " + Word; break;
            case "reply": c.Reply("T1", "302", Stranger, Word); break;
            default: c.Review("802", Stranger, PrReviewState.Commented, Word); break;
        }

        var sorted = Within(() => c.Sort());

        Assert.Equal(PrFeedbackState.Current, sorted.State);
        // What a stranger, or whoever opened the pull request, wrote takes nothing of the named reviewer's request away.
        Assert.Single(sorted.Proposals);
        Assert.Equal(0, sorted.Malformed);
    }

    [Theory]
    [InlineData("a")]
    [InlineData("0123456789abcdef")]
    [InlineData("key-")]
    [InlineData("-eyJ")]
    [InlineData("-----BEGIN RSA PRIVATE KEY----- ")]
    [InlineData("word and ")]
    [InlineData("a\n")]
    [InlineData("https://a.example/")]
    public void A_megabyte_of_anything_is_looked_through_only_as_far_as_is_said_and_holds_nothing_up(string fill)
    {
        var big = Big(fill);
        foreach (var where in new[] { "comment", "description", "reply", "named", "review" })
        {
            var c = Requested();
            c.Max = 2_000_000;
            switch (where)
            {
                case "comment": c.Say("501", Stranger, big); break;
                case "description": c.Description = big; break;
                case "reply": c.Reply("T1", "302", Stranger, big); break;
                case "named": c.Reply("T1", "302", Reviewer, big); break;
                default: c.Review("802", Stranger, PrReviewState.Commented, big); break;
            }

            var sorted = Within(() => c.Sort());

            Assert.Equal(PrFeedbackState.Current, sorted.State);
            if (where != "named") Assert.Single(sorted.Proposals);
            else
            {
                // More of a named reviewer's comment than is looked through: whether it has a credential's shape is not known, and it is not proposed.
                Assert.Empty(sorted.Proposals);
                Assert.Contains(sorted.Thread().Reason, new[] { PrFeedbackReason.CredentialUnknown, PrFeedbackReason.CredentialShape });
                Assert.Equal(PrFeedbackDisposition.AskPerson, sorted.Thread().Disposition);
            }
        }
        // What is quoted of it is bounded, and says that it is less than the whole.
        var quoted = Within(() => PrQuoted.Of(PrQuotedFrom.Comment, big));
        Assert.True(quoted.Cut);
        Assert.True(quoted.Text.Length <= PrQuoted.Max);
        // Past what is looked through nothing is known: never "no credential".
        Assert.NotEqual(false, Within(() => PrShown.Credential(big, cut: false)));
        Assert.Null(PrShown.Credential(new string('a', PrShown.MaxLooked + 1), cut: false));
        Assert.Equal(false, PrShown.Credential(string.Join(" ", Enumerable.Repeat("word", PrShown.MaxLooked / 5)), cut: false));
    }

    [Theory]
    [InlineData("comment")]
    [InlineData("description")]
    [InlineData("reply")]
    [InlineData("review")]
    [InlineData("named")]
    [InlineData("namedReview")]
    public void Where_the_detector_itself_fails_that_one_text_is_left_out_and_counted_and_the_rest_is_sorted(string where)
    {
        var c = Requested();
        switch (where)
        {
            case "comment": c.Say("501", Stranger, "It goes boom here."); break;
            case "description": c.Description = "It goes boom here."; break;
            case "reply": c.Reply("T1", "302", Stranger, "It goes boom here."); break;
            case "review": c.Review("802", Stranger, PrReviewState.Commented, "It goes boom here."); break;
            case "named": c.Reply("T1", "302", Reviewer, "It goes boom here."); break;
            default: c.Review("802", Second, PrReviewState.ChangesRequested, "It goes boom here.", minute: 5); break;
        }
        PrFeedbackSorted sorted;
        PrShown.DetectorInTests.Value = text => text.Contains("boom", StringComparison.Ordinal) ? throw new InvalidOperationException("The detector failed.") : false;
        try { sorted = c.Sort(); }
        finally { PrShown.DetectorInTests.Value = null; }

        Assert.Equal(PrFeedbackState.Current, sorted.State);
        Assert.Null(sorted.Reason);
        Assert.Equal(0, sorted.Malformed);
        PrQuoted Left(PrQuoted? q)
        {
            Assert.NotNull(q);
            Assert.Equal((RecordRedaction.Mark, 1), (q.Text, q.Redacted));
            return q;
        }
        switch (where)
        {
            case "comment":
                Assert.Single(sorted.Proposals);
                Left(Assert.Single(sorted.Item(FeedbackKind.Comment, "501").Quoted));
                break;
            case "description":
                Assert.Single(sorted.Proposals);
                Left(sorted.Description);
                Assert.Contains(PrMention.Secrets, sorted.DescriptionMentions);
                break;
            case "reply":
                Left(Assert.Single(Assert.Single(sorted.Proposals).AlsoSaid));
                break;
            case "review":
                Assert.Single(sorted.Proposals);
                Left(Assert.Single(sorted.Item(FeedbackKind.Review, "802").Quoted));
                break;
            case "named":
                // A named reviewer's own words: whether they have a credential's shape is not known, and a person reads them where they are.
                Assert.Empty(sorted.Proposals);
                Assert.Equal((PrFeedbackDisposition.AskPerson, PrFeedbackReason.CredentialUnknown), (sorted.Thread().Disposition, sorted.Thread().Reason));
                break;
            default:
                Assert.Equal((PrFeedbackDisposition.AskPerson, PrFeedbackReason.CredentialShape), (sorted.Item(FeedbackKind.Review, "802").Disposition, sorted.Item(FeedbackKind.Review, "802").Reason));
                Left(Assert.Single(sorted.Item(FeedbackKind.Review, "802").Quoted));
                break;
        }
    }

    // ---------------------------------------------------------------- the named reviewers' latest words

    [Fact]
    public void A_thread_with_more_of_a_named_reviewers_comments_than_are_carried_goes_to_the_lead_with_all_counted()
    {
        var c = Requested();
        for (var i = 2; i <= 13; i++) c.Reply("T1", (300 + i).ToString(), Reviewer, i == 13 ? "Actually never mind, leave it as it is." : $"And another thing, number {i}.", minute: i);

        var sorted = c.Sort();

        Assert.Empty(sorted.Proposals);
        var thread = sorted.Thread();
        Assert.Equal((PrFeedbackDisposition.AskLead, PrFeedbackReason.LongThread), (thread.Disposition, thread.Reason));
        Assert.Equal(13, thread.NamedComments);
        // What is shown of it has where it began and how it ended.
        Assert.Equal(Asked, thread.Quoted[0].Text);
        Assert.Contains("never mind", thread.Quoted[^1].Text);
        Assert.Equal(13 - thread.Quoted.Count, thread.QuotedMore);
        var request = Assert.Single(sorted.Requests);
        Assert.Equal((PrDecisionRequest.Lead, PrFeedbackReason.LongThread, 13), (request.To, request.Reason, request.Comments));
        Assert.Equal([Reviewer], request.Authors);
        Assert.Contains("13", request.Why);
    }

    [Fact]
    public void A_proposal_carries_the_named_reviewers_latest_words_and_says_how_many_comments_it_does_not_carry()
    {
        // As many as one piece carries: all of them are there, the last one too.
        var three = Requested().Reply("T1", "302", Reviewer, "And the start.", minute: 1).Reply("T1", "303", Reviewer, "Only the end after all.", minute: 2).Sort();
        var proposal = Assert.Single(three.Proposals);
        Assert.Equal([Asked, "And the start.", "Only the end after all."], [.. proposal.Quoted.Select(q => q.Text)]);
        Assert.Equal(0, proposal.NotCarried);
        Assert.Equal((3, 0), (three.Thread().NamedComments, three.Thread().QuotedMore));

        // Six threads of one reviewer in one run of changed lines, two comments each: more than one proposal carries. Each thread's latest word is there, and what is not is counted and said.
        var c = new FeedbackCase().Review("801", Reviewer, PrReviewState.ChangesRequested);
        for (var i = 1; i <= 6; i++) c.Thread("T" + i, (300 + i * 10).ToString(), Reviewer, $"First of thread {i}.", line: 39 + i).Reply("T" + i, (301 + i * 10).ToString(), Reviewer, $"Latest of thread {i}.", minute: i);
        var many = Assert.Single(c.Sort().Proposals);
        Assert.Equal(6, many.Feedback.Count);
        Assert.Equal(PullRequestFeedback.MaxQuoted, many.Quoted.Count);
        for (var i = 1; i <= 6; i++) Assert.Contains(many.Quoted, q => q.Text == $"Latest of thread {i}.");
        Assert.Equal(2, many.NotCarried);
        Assert.Contains(many.Notes, n => n.Contains("2 ", StringComparison.Ordinal) && n.Contains("not carried", StringComparison.Ordinal));

        // More threads than a proposal carries the latest words of: the lead's, with all counted.
        var d = new FeedbackCase().Review("801", Reviewer, PrReviewState.ChangesRequested);
        for (var i = 1; i <= 12; i++) d.Thread("T" + i, (300 + i).ToString(), Reviewer, $"Request {i}.", line: 30 + i);
        var lead = d.Sort();
        Assert.Empty(lead.Proposals);
        var request = Assert.Single(lead.Requests);
        Assert.Equal((PrDecisionRequest.Lead, PrFeedbackReason.LongThread, 12), (request.To, request.Reason, request.Comments));
    }

    // ---------------------------------------------------------------- a listed thread whose place or author is not known

    [Fact]
    public void While_a_listed_threads_comments_were_not_read_nothing_is_proposed()
    {
        // The list of comments on lines was cut; the threads were read whole, and one of them lists a comment that is not among what was read: where it is and who wrote it is not known.
        var c = Requested().Cut(PrSource.ReviewComments);
        c.Threads.Add(("T2", ["399"], false, false));

        var sorted = c.Sort();

        // It may be the other named reviewer asking the opposite on the same lines.
        Assert.Empty(sorted.Proposals);
        Assert.False(sorted.RequestsRead);
        Assert.Equal((PrFeedbackDisposition.AskPerson, PrFeedbackReason.Incomplete), (sorted.Thread().Disposition, sorted.Thread().Reason));
        Assert.Equal((PrFeedbackDisposition.AskPerson, PrFeedbackReason.Incomplete), (sorted.Thread("T2").Disposition, sorted.Thread("T2").Reason));
        Assert.Contains("Nothing is proposed", sorted.Why);

        // With every listed thread's comments read, the cut list by itself takes nothing away.
        Assert.Single(Requested().Cut(PrSource.ReviewComments).Sort().Proposals);
    }

    [Fact]
    public void With_the_comments_cut_and_what_was_left_unread_not_known_nothing_is_proposed()
    {
        // The threads are said to be whole, and one of them was read cut short: which comments the cut list left unread is then not known (ReviewCommentsNotRead is null).
        var c = Requested().Cut(PrSource.ReviewComments).Thread("T2", "311", Stranger, "A remark.", line: 45);
        c.CutThreads["T2"] = 2;
        Assert.Null(c.Observation().ReviewCommentsNotRead);

        var sorted = c.Sort();

        Assert.Empty(sorted.Proposals);
        Assert.False(sorted.RequestsRead);
        Assert.Equal(PrFeedbackReason.Incomplete, sorted.Thread().Reason);
    }

    [Fact]
    public void What_is_said_of_a_source_not_read_whole_never_says_nothing_is_proposed_beside_a_proposal()
    {
        // A thread read cut short whose unlisted comment is a stranger's: accounted for, and proposed.
        var sorted = Requested().Beyond("T1", "302", Stranger).Sort();

        Assert.Single(sorted.Proposals);
        Assert.NotEmpty(sorted.NotRead);
        Assert.DoesNotContain(sorted.NotRead, line => line.Contains("is not proposed", StringComparison.Ordinal));
        Assert.DoesNotContain("Nothing is proposed", sorted.Why);

        // Where nothing is proposed for it, that is what is said.
        var none = Requested().Cut(PrSource.Reviews).Sort();
        Assert.Empty(none.Proposals);
        Assert.Contains("Nothing is proposed", none.Why);
    }

    // ---------------------------------------------------------------- two named reviewers in one thread

    [Fact]
    public void A_thread_with_words_of_more_than_one_named_reviewer_is_the_leads_question_and_names_them_all()
    {
        var sorted = Requested().Reply("T1", "302", Second, "No, keep it as it is.", minute: 3).Sort();

        Assert.Empty(sorted.Proposals);
        Assert.Equal((PrFeedbackDisposition.AskLead, PrFeedbackReason.Contradiction), (sorted.Thread().Disposition, sorted.Thread().Reason));
        var request = Assert.Single(sorted.Requests);
        Assert.Equal((PrDecisionRequest.Lead, PrFeedbackReason.Contradiction), (request.To, request.Reason));
        Assert.Equal([Reviewer, Second], request.Authors);
        Assert.Equal(2, request.Comments);

        // One reviewer alone is one proposal, and it names that reviewer.
        Assert.Equal([Reviewer], Assert.Single(Requested().Reply("T1", "302", Reviewer, "And the start.").Sort().Proposals).Authors);
    }

    // ---------------------------------------------------------------- every word of GitHub's has a form to show

    [Fact]
    public void A_path_and_a_login_have_a_form_to_show_beside_the_one_to_compare()
    {
        const string path = "src/[Approve](//evil.co) <img src=x> `@admin` #1.cs";
        var c = new FeedbackCase { Changes = new(HeadA, BaseSha, [new(path, null, [new("RIGHT", 30, 50)])]) };
        c.Logins[Reviewer] = "[admin](//evil.co)<img src=x>`@root`";
        c.Review("801", Reviewer, PrReviewState.ChangesRequested).Thread("T1", "301", Reviewer, path: path);

        var sorted = c.Sort();

        var item = sorted.Thread();
        var proposal = Assert.Single(sorted.Proposals);
        // As GitHub gave it, for comparing and for git.
        Assert.Equal((path, path), (item.Path, item.File));
        Assert.Equal([path], proposal.PermittedFiles);
        Assert.Equal(path, proposal.Quoted[0].Path);
        // As it may be shown.
        Assert.Equal((PrShown.Name(path), PrShown.Name(path)), (item.PathShown, item.FileShown));
        Assert.Equal([PrShown.Name(path)], proposal.PermittedFilesShown);
        Assert.Equal(PrShown.Name(path), proposal.Quoted[0].PathShown);
        foreach (var shown in new[] { item.PathShown, item.FileShown, proposal.PermittedFilesShown[0], proposal.Quoted[0].PathShown, item.Author, proposal.Quoted[0].Author!, item.Quoted[0].Author! })
        {
            Assert.NotEqual("", shown);
            ShownAsserts.Inert(shown);
        }
        // A name that is cut is never longer than the most that is shown.
        var longName = new FeedbackCase();
        longName.Logins[Stranger] = new string('n', 300);
        var said = longName.Say("501", Stranger, "Hello.").Sort().Item(FeedbackKind.Comment, "501");
        Assert.True(said.Author.Trim('`').Length <= PrShown.MaxName, said.Author);
        Assert.True(said.Quoted[0].Author!.Trim('`').Length <= PrShown.MaxName);
        // Nothing where there is no path.
        Assert.Equal(("", ""), (said.PathShown, said.FileShown));
        Assert.Equal("", said.Quoted[0].PathShown);
        // A path with the shape of a credential in it is not shown.
        var token = ShownAsserts.FakeToken;
        Assert.DoesNotContain(token, PrQuoted.Of(PrQuotedFrom.Annotation, "It failed.", path: "src/" + token + ".cs").PathShown);
    }

    // ---------------------------------------------------------------- what is taken out and what is said to have a credential's shape are one question

    private static string[] DisguisedTexts()
    {
        var token = ShownAsserts.FakeToken;
        return
        [
            "password%3Ahunter2abc9",
            "use " + token[..20] + "`" + token[20..] + " for it",
            "use " + token[..20] + "\u0301" + token[20..] + " for it",
            "use ghp&#95;" + token[4..] + " for it",
            "use ghp&#x5F;" + token[4..] + " for it",
            "use " + token.Replace("ghp_", "ｇｈｐ＿") + " for it",
            "use %67hp_" + token[4..] + " for it",
            "use " + token[..20] + "\u200b" + token[20..] + " for it",
        ];
    }

    public static TheoryData<string> Disguised()
    {
        var data = new TheoryData<string>();
        foreach (var text in DisguisedTexts()) data.Add(text);
        return data;
    }

    [Theory]
    [MemberData(nameof(Disguised))]
    public void A_credentials_shape_written_another_way_that_shows_or_decodes_the_same_is_taken_out_too(string text)
    {
        var quoted = PrQuoted.Of(PrQuotedFrom.ReviewComment, text);

        Assert.True(quoted.Redacted > 0, quoted.Text);
        Assert.Contains(RecordRedaction.Mark, quoted.Text);
        Assert.DoesNotContain("hunter2", quoted.Text);
        Assert.DoesNotContain("NOTaTOKEN", quoted.Text.Replace("`", "").Replace("\u0301", ""));
        Assert.Equal(true, PrShown.Credential(text, cut: false));
        // And a named reviewer's comment with it is for a person.
        Assert.Equal(PrFeedbackReason.CredentialShape, Requested().Reply("T1", "302", Reviewer, text).Sort().Thread().Reason);
    }

    public static TheoryData<string> Texts()
    {
        var token = ShownAsserts.FakeToken;
        var data = new TheoryData<string>
        {
            "Check the end of the interval too.", "if (pem.Contains(\"-----BEGIN RSA PRIVATE KEY-----\")) return;", "the file must start with -----BEGIN CERTIFICATE----- and then the body",
            string.Concat(Enumerable.Repeat("-----BEGIN RSA PRIVATE KEY----- ", 60)), "See the cookie: it is set twice", "password: correcthorsebatterystaple", "password:hunter2abc9", "use " + token + " here",
            "auth: oauth2 is fine here", "set token = request.token before the call", "{\"password\":\"Sup3rS3cret!\",\"token\":\"abc123def456\"}", "line one\nuse " + token + "\nline three",
            "-----BEGIN RSA PRIVATE KEY-----\nMIIEowIBAAKCAQEAu1SU1LfVLPHCozMxH2Mo4lgOEePzNm0tRgeLezV6ffAt0gun\nVTLvQpVZp4Q2LzZ4nq3b6Yy0Xc1mYk8Rj5oH7e9uS2wD4fG6hJ8kL0pQ3rT5vX7z\n-----END RSA PRIVATE KEY-----",
            "https://github.com/up/repo/blob/0123456789abcdef0123456789abcdef01234567/src/LlamaTree/Teams/Engineering/PullRequests/PullRequestFeedbackFacts.cs#L10-L20",
        };
        foreach (var text in DisguisedTexts()) data.Add(text);
        return data;
    }

    [Theory]
    [MemberData(nameof(Texts))]
    public void Something_is_taken_out_of_what_is_quoted_exactly_where_the_whole_is_said_to_have_a_credentials_shape(string text)
    {
        var quoted = PrQuoted.Of(PrQuotedFrom.ReviewComment, text);

        Assert.Equal(PrShown.Credential(text, cut: false) == true, quoted.Redacted > 0);
    }

    [Fact]
    public void A_line_of_code_that_names_the_first_line_of_a_key_is_not_left_out_whole()
    {
        var quoted = PrQuoted.Of(PrQuotedFrom.ReviewComment, "if (pem.Contains(\"-----BEGIN RSA PRIVATE KEY-----\")) return;\nThat check is too loose.");

        Assert.Contains("pem.Contains", quoted.Text);
        Assert.Contains("That check is too loose.", quoted.Text);
        Assert.Equal(0, quoted.Redacted);
    }

    [Fact]
    public void A_named_reviewers_review_whose_own_words_have_a_credentials_shape_is_for_a_person_as_that()
    {
        var sorted = new FeedbackCase().Review("801", Reviewer, PrReviewState.ChangesRequested, "Use " + ShownAsserts.FakeToken + " to reproduce it.").Sort();

        var review = sorted.Item(FeedbackKind.Review, "801");
        Assert.Equal((PrFeedbackDisposition.AskPerson, PrFeedbackReason.CredentialShape), (review.Disposition, review.Reason));
        Assert.Contains(PrMention.Secrets, review.Mentions);
        // Without it, the same review asks where it is about.
        Assert.Equal(PrFeedbackReason.NoLocation, new FeedbackCase().Review("801", Reviewer, PrReviewState.ChangesRequested, "Please reproduce it.").Sort().Item(FeedbackKind.Review, "801").Reason);
    }

    // ---------------------------------------------------------------- a draft is said

    [Fact]
    public void A_proposal_on_a_Draft_says_that_it_is_one()
    {
        var c = Requested();
        c.Draft = true;

        var sorted = c.Sort();

        Assert.True(sorted.Draft);
        var proposal = Assert.Single(sorted.Proposals);
        Assert.True(proposal.Draft);
        Assert.Contains(proposal.Notes, n => n.Contains("the pull request is a draft", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("draft", sorted.Why);

        var ready = Requested().Sort();
        Assert.False(ready.Draft);
        Assert.False(Assert.Single(ready.Proposals).Draft);
        Assert.Empty(Assert.Single(ready.Proposals).Notes);
    }

    // ---------------------------------------------------------------- a comment changed by another account, or hidden

    [Theory]
    [InlineData(true, false, PrFeedbackReason.EditedByAnother)]
    [InlineData(false, true, PrFeedbackReason.Minimized)]
    public void A_comment_changed_by_another_account_or_hidden_on_GitHub_is_no_named_reviewers_request(bool edited, bool minimized, string reason)
    {
        // The comment the thread begins with: nothing is proposed of it, and a person is asked.
        var root = Requested();
        root.Marked.Add(new("301", edited, minimized));
        var first = root.Sort();
        Assert.Empty(first.Proposals);
        Assert.Equal((PrFeedbackDisposition.AskPerson, reason), (first.Thread().Disposition, first.Thread().Reason));
        Assert.Equal(0, first.Thread().NamedComments);

        // A later comment of the named reviewer's: it is shown beside with why, and is no part of the request, which stands as it was without it.
        var reply = Requested().Reply("T1", "302", Reviewer, "Never mind, delete the whole file.", minute: 2);
        reply.Marked.Add(new("302", edited, minimized));
        var second = reply.Sort();
        var proposal = Assert.Single(second.Proposals);
        Assert.Equal([Asked], [.. proposal.Quoted.Select(q => q.Text)]);
        var beside = Assert.Single(proposal.AlsoSaid);
        Assert.Equal("Never mind, delete the whole file.", beside.Text);
        Assert.NotNull(beside.Note);
        Assert.Contains(edited ? "another account" : "hidden", beside.Note);
        Assert.Equal(Requested().Sort().Thread().Ref.Version, second.Thread().Ref.Version);
        // Without the fact, the same comment is the reviewer's own word and part of the request.
        Assert.NotEqual(Requested().Sort().Thread().Ref.Version, Requested().Reply("T1", "302", Reviewer, "Never mind, delete the whole file.", minute: 2).Sort().Thread().Ref.Version);
    }

    [Theory]
    [InlineData(FeedbackKind.Review, true, false, PrFeedbackReason.EditedByAnother)]
    [InlineData(FeedbackKind.Review, false, true, PrFeedbackReason.Minimized)]
    [InlineData(FeedbackKind.Comment, true, false, PrFeedbackReason.EditedByAnother)]
    [InlineData(FeedbackKind.Comment, false, true, PrFeedbackReason.Minimized)]
    public void A_reviews_own_words_or_a_comment_of_the_conversation_changed_by_another_account_or_hidden_is_no_named_reviewers_request(string kind, bool edited, bool minimized, string reason)
    {
        FeedbackCase Case() => kind == FeedbackKind.Review ? new FeedbackCase().Review("801", Reviewer, PrReviewState.ChangesRequested, "Rewrite all of it.") : new FeedbackCase().Say("801", Reviewer, "Rewrite all of it.");
        var c = Case();
        c.Marked.Add(new("801", edited, minimized, kind));

        var item = c.Sort().Item(kind, "801");

        // Shown, with why it is not taken to be theirs, and nobody is asked to do anything about it.
        Assert.Equal((PrFeedbackDisposition.Informational, reason), (item.Disposition, item.Reason));
        var quoted = Assert.Single(item.Quoted);
        Assert.Equal("Rewrite all of it.", quoted.Text);
        Assert.Contains(edited ? "another account" : "hidden", quoted.Note);
        Assert.Empty(c.Sort().Requests);

        // Without the fact it is as it was, and so it is where the fact is of the same id in another kind.
        var plain = Case().Sort().Item(kind, "801");
        Assert.Null(Assert.Single(plain.Quoted).Note);
        Assert.Equal(kind == FeedbackKind.Review ? PrFeedbackReason.NoLocation : PrFeedbackReason.General, plain.Reason);
        var other = Case();
        other.Marked.Add(new("801", edited, minimized, FeedbackKind.ReviewComment));
        Assert.Equal(plain.Reason, other.Sort().Item(kind, "801").Reason);
        // And a fact of a review says nothing of the comment on a line that has the same id.
        var line = Requested();
        line.Marked.Add(new("301", edited, minimized, FeedbackKind.Review));
        Assert.Single(line.Sort().Proposals);
    }

    // ---------------------------------------------------------------- a thread that is held back, in the same run of changed lines

    [Theory]
    [InlineData("unreadReply", true)]
    [InlineData("question", true)]
    [InlineData("credential", true)]
    [InlineData("sameReviewersQuestion", false)]
    [InlineData("otherHunk", false)]
    [InlineData("strangers", false)]
    [InlineData("resolved", false)]
    public void A_named_reviewers_thread_that_is_held_back_stops_another_reviewers_proposal_in_the_same_run_of_changed_lines(string what, bool stops)
    {
        var c = Requested().Hunks((30, 50), (80, 90)).Review("802", Second, PrReviewState.ChangesRequested, minute: 1).Review("803", Stranger, PrReviewState.ChangesRequested, minute: 2);
        switch (what)
        {
            case "unreadReply":
                // The thread lists a reply that is not among what was read: it may be the opposite request.
                c.Thread("T2", "311", Second, "Keep the end as it is.", review: "802", line: 45);
                c.Threads[^1].Comments.Add("399");
                break;
            case "question": c.Thread("T2", "311", Second, "Should the end not stay as it is?", review: "802", line: 45); break;
            case "credential": c.Thread("T2", "311", Second, "Keep it, and use " + ShownAsserts.FakeToken + " to see why.", review: "802", line: 45); break;
            case "sameReviewersQuestion": c.Thread("T2", "311", Reviewer, "Or is the start the problem?", line: 45); break;
            case "otherHunk": c.Thread("T2", "311", Second, "Should this not stay as it is?", review: "802", line: 85); break;
            case "strangers": c.Thread("T2", "311", Stranger, "Should the end not stay as it is?", review: "803", line: 45); break;
            default: c.Thread("T2", "311", Second, "Should the end not stay as it is?", review: "802", line: 45, resolved: true); break;
        }

        var sorted = c.Sort();

        Assert.NotEqual(PrFeedbackDisposition.Propose, sorted.Thread("T2").Disposition);
        if (!stops) Assert.Equal([new FeedbackRef(FeedbackKind.Thread, "T1", sorted.Thread().Ref.Version)], Assert.Single(sorted.Proposals).Feedback);
        else
        {
            // They go to a person together: what the other reviewer wrote there is not weighed here, and may be the opposite.
            Assert.Empty(sorted.Proposals);
            Assert.Equal((PrFeedbackDisposition.AskPerson, PrFeedbackReason.Incomplete), (sorted.Thread().Disposition, sorted.Thread().Reason));
            Assert.Contains("held back", sorted.Why);
        }
    }

    // ---------------------------------------------------------------- what is cut is cut whole

    [Fact]
    public void A_cut_never_leaves_half_of_the_mark_of_something_taken_out()
    {
        var token = ShownAsserts.FakeToken;
        for (var before = PrQuoted.Max - RecordRedaction.Mark.Length - 2; before <= PrQuoted.Max + 1; before++)
        {
            var quoted = PrQuoted.Of(PrQuotedFrom.Comment, new string('x', before - 1) + " " + token + " and more");

            Assert.True(quoted.Text.Length <= PrQuoted.Max);
            Assert.True(quoted.Cut);
            var open = quoted.Text.LastIndexOf('<');
            Assert.True(open < 0 || quoted.Text[open..].StartsWith(RecordRedaction.Mark, StringComparison.Ordinal), $"Half a mark at {before}: …{quoted.Text[^12..]}");
            // What was taken out is counted whether or not its mark is among what is kept.
            Assert.Equal(1, quoted.Redacted);
        }
    }

    [Fact]
    public void A_tab_in_what_is_quoted_is_a_space_and_takes_no_letters_together()
    {
        Assert.Equal("a b\nc d", PrQuoted.Of(PrQuotedFrom.Comment, "a\tb\r\nc\u000bd").Text);
        Assert.Equal("a b", PrShown.Fold("a\tb"));
    }
}
