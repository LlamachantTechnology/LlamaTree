using System.Text.Json.Nodes;

namespace LlamaTree.Teams.Engineering.Facts;

/// <summary>
/// How far any one fact is known. Four things, and the first three are never one: a feature nobody set up asks
/// nothing; something not known withholds until it is looked at again; a no is a no, and is said with what was seen.
/// </summary>
internal static class FactClass
{
    /// <summary>The feature isn't set up for this run: nothing is asked of it and nothing is shown for it.</summary>
    public const string NotConfigured = "notConfigured";
    /// <summary>It is asked for and isn't known: not looked at yet, cut short, of something else, or not to be relied on.</summary>
    public const string Unknown = "unknown";
    /// <summary>It is known, and it is a no.</summary>
    public const string Negative = "negative";
    /// <summary>It is known, and it is a yes.</summary>
    public const string Positive = "positive";
}

/// <summary>What the running application showed, for one scenario or for all that are required.</summary>
internal static class AppFact
{
    /// <summary>No application test is set up for the run.</summary>
    public const string NotConfigured = "notConfigured";
    /// <summary>Not run on this result yet, or under way.</summary>
    public const string Pending = "pending";
    /// <summary>Everything expected was seen, on the build that is asked about.</summary>
    public const string Passed = "passed";
    /// <summary>Something else than expected was seen, on the build that is asked about.</summary>
    public const string Failed = "failed";
    /// <summary>Nothing can be said: what it needs wasn't there, it was cut short, another build answered, or what it reported can't be relied on.</summary>
    public const string Inconclusive = "inconclusive";
    /// <summary>It was stopped.</summary>
    public const string Cancelled = "cancelled";
    /// <summary>It was of something that has moved since (<see cref="ApplicationTests.AppFreshness"/>).</summary>
    public const string Stale = "stale";
    /// <summary>For all of them together only: application tests are set up, and no scenario is required. Nothing is said to have passed.</summary>
    public const string NoneRequired = "noneRequired";

    /// <summary>The <see cref="FactClass"/> of <paramref name="state"/>. Anything this LlamaTree has no word for is not known, never a pass.</summary>
    public static string Class(string state) => state switch { NotConfigured or NoneRequired => FactClass.NotConfigured, Passed => FactClass.Positive, Failed => FactClass.Negative, _ => FactClass.Unknown };
}

/// <summary>What the host says of the linked pull request now.</summary>
internal static class HostedFact
{
    /// <summary>No pull request is linked.</summary>
    public const string NotLinked = "notLinked";
    /// <summary>Every check that is required passed on the pull request's head as it is, from a reading that was complete.</summary>
    public const string Passing = "passing";
    /// <summary>A required check failed on the head as it is.</summary>
    public const string Failing = "failing";
    /// <summary>Checks on the head as it is are still to end.</summary>
    public const string Pending = "pending";
    /// <summary>What was read is of an earlier head or base, or was read too long ago to go by.</summary>
    public const string Stale = "stale";
    /// <summary>It couldn't be read, or not all of it.</summary>
    public const string Unknown = "unknown";

    /// <summary>The <see cref="FactClass"/> of <paramref name="state"/>. Anything else than the words above is not known, never green.</summary>
    public static string Class(string state) => state switch { NotLinked => FactClass.NotConfigured, Passing => FactClass.Positive, Failing => FactClass.Negative, _ => FactClass.Unknown };
}

/// <summary>Whether one particular action on the host is authorized.</summary>
internal static class AuthorityFact
{
    /// <summary>Nobody asked for the action, so there is nothing to authorize.</summary>
    public const string NotAsked = "notAsked";
    /// <summary>The confirmation or grant is there, is for this very action as it is, and hasn't run out.</summary>
    public const string Held = "held";
    /// <summary>Whether it is still there isn't known (it couldn't be read, it may have run out, the action changed since).</summary>
    public const string Unknown = "unknown";
    /// <summary>It was refused, revoked, or doesn't cover this action.</summary>
    public const string Denied = "denied";

    /// <summary>The <see cref="FactClass"/> of <paramref name="state"/>. Anything else than the words above is not known, never held.</summary>
    public static string Class(string state) => state switch { NotAsked => FactClass.NotConfigured, Held => FactClass.Positive, Denied => FactClass.Negative, _ => FactClass.Unknown };
}

/// <summary>Something the person accepted as it is, as far as a decision goes by it.</summary>
/// <param name="For">What exactly it was recorded for (<see cref="DecisionBinding.Key"/>, or a <see cref="ScenarioFact.Key"/>); null in a run kept before that was noted, which covers nothing in particular.</param>
/// <param name="Reason">Why, in the person's words.</param>
internal sealed record LocalException(string? For, string Reason);

/// <summary>
/// The result as it stands here, as <see cref="ResultDecision"/> worked it out: taken as it is given, and never
/// worked out again or changed here.
/// </summary>
/// <param name="Label">A <see cref="ResultLabel"/>.</param>
/// <param name="Exceptions">What the person accepted as it is.</param>
internal sealed record LocalResult(string Label, IReadOnlyList<LocalException> Exceptions)
{
    /// <summary>What <paramref name="decision"/> says, as it says it.</summary>
    public static LocalResult Of(ResultDecision decision) => new(decision.Label, [.. decision.Exceptions.Select(x => new LocalException(x.For?.Key, x.Reason))]);
}

/// <summary>What one scenario showed of the result, as it was judged elsewhere from its evidence.</summary>
/// <param name="Id">The scenario (<see cref="ApplicationTests.AppSpec.Id"/>).</param>
/// <param name="Required">Whether the result is held to it, as approved.</param>
/// <param name="State">An <see cref="AppFact"/>.</param>
/// <param name="Why">For anything but a pass, what is missing or wrong, in words.</param>
/// <param name="Assertion">For a failure: the first thing that wasn't as expected ("unchanged/json.count"), with <paramref name="Expected"/> and <paramref name="Actual"/> as they are to be shown.</param>
/// <param name="Eligible">For a failure: whether it is new with this change and was seen again, so that a bounded repair may be given it. Trouble with what runs the test never is.</param>
/// <param name="Key">What exactly this is a judgment of (the scenario, its version, the evidence, the assertion): an exception covers it only when it was recorded for this very key.</param>
internal sealed record ScenarioFact(string Id, bool Required, string State, string? Why = null, string? Assertion = null, string? Expected = null, string? Actual = null, bool Eligible = false, string? Key = null);

/// <summary>What the configured application tests showed of the result.</summary>
/// <param name="Configured">Whether application tests are set up for the run at all.</param>
/// <param name="Scenarios">Each scenario's judgment. A set: the order says nothing.</param>
internal sealed record AppVerdict(bool Configured, IReadOnlyList<ScenarioFact> Scenarios)
{
    /// <summary>No application test is set up: the run is asked nothing, and called nothing less for it.</summary>
    public static readonly AppVerdict NotConfigured = new(false, []);
}

/// <summary>What the host says of the linked pull request now.</summary>
/// <param name="State">A <see cref="HostedFact"/>.</param>
/// <param name="Why">What is behind it, in words (which check, how old the reading is).</param>
internal sealed record HostedState(string State, string? Why = null)
{
    /// <summary>No pull request is linked.</summary>
    public static readonly HostedState NotLinked = new(HostedFact.NotLinked);
}

/// <summary>
/// Whether one particular action is authorized: that action and no other. Each operation is a permission of its own:
/// what allows a push allows no reply and no retry.
/// </summary>
/// <param name="Operation">The action that is asked for: a <see cref="PullRequests.ActionOperation"/>. Anything else is never allowed.</param>
/// <param name="Kind">A <see cref="PullRequests.AuthorizationKind"/>: the person's confirmation of this action, or a grant they stored.</param>
/// <param name="State">An <see cref="AuthorityFact"/>.</param>
/// <param name="Reference">The id of the confirmation or grant. With none, nothing holds it, whatever <paramref name="State"/> says.</param>
/// <param name="Covers">The operation the confirmation or grant was given for (a <see cref="PullRequests.ActionOperation"/>). It allows <paramref name="Operation"/> only when it is that very one; left out, it covers nothing.</param>
internal sealed record ActionAuthority(string Operation, string Kind, string State, string? Reference = null, string? Covers = null);

/// <summary>
/// The four facts a decision goes by, each as it was found, none worked out from another: the result here, the
/// application, the host, and whether one action is authorized (null when none is asked for).
/// </summary>
internal sealed record EngineeringFacts(LocalResult Local, AppVerdict App, HostedState Hosted, ActionAuthority? Authority);

/// <summary>What is to be done next.</summary>
internal static class NextAction
{
    /// <summary>Nothing: there is nothing these facts ask for.</summary>
    public const string None = "none";
    /// <summary>Wait for what is under way.</summary>
    public const string Wait = "wait";
    /// <summary>Run the application test again: what there is of it can't be gone by. Never a writer's work.</summary>
    public const string Recheck = "recheck";
    /// <summary>Give the failure to a bounded repair.</summary>
    public const string Repair = "repair";
    /// <summary>A person has to look.</summary>
    public const string Review = "review";
    /// <summary>Read the pull request again.</summary>
    public const string Refresh = "refresh";
    /// <summary>The action that was asked for may be done.</summary>
    public const string Publish = "publish";
}

/// <summary>Whether the action that was asked for may be done.</summary>
internal static class PublicationFact
{
    /// <summary>No action was asked for.</summary>
    public const string NotAsked = "notAsked";
    /// <summary>It may, on the person's confirmation of this very action.</summary>
    public const string Attended = "attended";
    /// <summary>It may, with nobody looking, within a grant.</summary>
    public const string Unattended = "unattended";
    /// <summary>It may not: <see cref="FactsDecision.Withheld"/> says why.</summary>
    public const string Withheld = "withheld";
}

/// <summary>Something these facts keep from being said or done.</summary>
internal static class Withholding
{
    /// <summary>The result being called verified.</summary>
    public const string Verified = "verified";
    /// <summary>The ordinary offer to take the result.</summary>
    public const string Offer = "offer";
    /// <summary>The result being called ready on the host.</summary>
    public const string RemoteReady = "remoteReady";
    /// <summary>The action that was asked for, however it was authorized.</summary>
    public const string Publication = "publication";
    /// <summary>The action that was asked for being done with nobody looking: it could still be done on the person's own confirmation.</summary>
    public const string Unattended = "unattendedPublication";
}

/// <summary>One thing withheld, and why in words for the person.</summary>
/// <param name="What">A <see cref="Withholding"/>.</param>
internal sealed record Withheld(string What, string Why);

/// <summary>
/// What the four facts come to together, worked out in one place and from nothing else: the same facts always come
/// to the same, in whatever order scenarios and exceptions are given. It only ever withholds. What the result is
/// called here is never raised by it (not by the application passing, not by the host being green, not by any
/// authorization), an exception the person recorded here never authorizes anything on the host, and nothing is said
/// of a feature that isn't set up.
/// </summary>
/// <param name="Label">What the result is called here (a <see cref="ResultLabel"/>): as it was given, or less.</param>
/// <param name="App">What the required scenarios showed, together (an <see cref="AppFact"/>).</param>
/// <param name="AppText">The same in words; null when no application test is set up, where nothing is shown.</param>
/// <param name="Hosted">What the host says (a <see cref="HostedFact"/>), as it was given.</param>
/// <param name="HostedText">The same in words; null when no pull request is linked, where nothing is shown.</param>
/// <param name="Authority">Whether the action is authorized (an <see cref="AuthorityFact"/>), as it was given.</param>
/// <param name="RemoteReady">Whether the result can be called ready on the host: verified here, and green there.</param>
/// <param name="Publication">A <see cref="PublicationFact"/>.</param>
/// <param name="Next">A <see cref="NextAction"/>.</param>
/// <param name="Withheld">What is withheld, each thing once, with why.</param>
/// <param name="Notes">What the person should be told, a line each.</param>
internal sealed record FactsDecision(string Label, string App, string? AppText, string Hosted, string? HostedText, string Authority, bool RemoteReady, string Publication, string Next,
    IReadOnlyList<Withheld> Withheld, IReadOnlyList<string> Notes)
{
    /// <summary>Whether <paramref name="what"/> (a <see cref="Withholding"/>) is withheld.</summary>
    public bool Withholds(string what) => Withheld.Any(w => w.What == what);

    /// <summary>What <paramref name="facts"/> come to.</summary>
    public static FactsDecision Of(EngineeringFacts facts)
    {
        var (local, hosted, authority) = (facts.Local, facts.Hosted, facts.Authority);
        var notes = new List<string>();
        // Only a label this LlamaTree has a word for counts: anything else is no result, and is said.
        var given = local.Label is ResultLabel.Verified or ResultLabel.ChecksPassed or ResultLabel.Accepted or ResultLabel.None ? local.Label : ResultLabel.None;
        if (given != local.Label) notes.Add($"The result's label (\"{(local.Label.Length > 40 ? local.Label[..40] + "…" : local.Label)}\") is not one this LlamaTree knows: it is taken as no result.");
        var withheld = new List<(string What, string Why)>();
        void Withhold(string what, string why) => withheld.Add((what, why));

        // ---- the application: each scenario for itself, in one order ----
        var scenarios = facts.App.Scenarios.OrderBy(s => s.Id, StringComparer.Ordinal).ThenBy(s => s.State, StringComparer.Ordinal).ThenBy(s => s.Key, StringComparer.Ordinal).ToList();
        // An exception covers a failure only when it was recorded for that very failure, with a reason.
        // Each scenario is judged once, and each judgment has a key of its own: otherwise which judgment is meant isn't
        // known, and an exception recorded for one failure would cover another.
        var twiceId = FactRules.Twice(scenarios, s => s.Id);
        var twiceKey = FactRules.Twice(scenarios.Where(s => s.Key != null), s => s.Key!);
        var muddled = twiceId != null || twiceKey != null;
        string? Covered(ScenarioFact s) => s.Key == null || muddled ? null
            : local.Exceptions.Where(x => x.For == s.Key && !string.IsNullOrWhiteSpace(x.Reason)).Select(x => x.Reason).Order(StringComparer.Ordinal).FirstOrDefault();
        var required = scenarios.Where(s => s.Required).ToList();
        var failed = required.Where(s => s.State == AppFact.Failed).ToList();
        var open = failed.Where(s => Covered(s) == null).ToList();
        var unknown = required.Where(s => AppFact.Class(s.State) is FactClass.Unknown or FactClass.NotConfigured).ToList();
        var optionalFailed = scenarios.Where(s => !s.Required && s.State == AppFact.Failed).ToList();
        // What isn't known is never a yes, optional or not.
        var optionalUnknown = scenarios.Where(s => !s.Required && AppFact.Class(s.State) is FactClass.Unknown or FactClass.NotConfigured).ToList();
        var configured = facts.App.Configured || scenarios.Count > 0;
        // Set up, and nothing that can be gone by: no scenario, or judgments that can't be told apart.
        var unusable = configured && scenarios.Count == 0 || muddled;

        // Which of the states that aren't known stands for them all: the one that most needs something done.
        string[] order = [AppFact.Stale, AppFact.Inconclusive, AppFact.Cancelled, AppFact.Pending];
        var app = !configured ? AppFact.NotConfigured
            : unusable ? AppFact.Inconclusive
            : failed.Count > 0 ? AppFact.Failed
            : unknown.Count > 0 ? order.FirstOrDefault(o => unknown.Any(s => s.State == o)) ?? AppFact.Inconclusive
            : required.Count == 0 ? AppFact.NoneRequired
            : AppFact.Passed;
        var appText = app switch
        {
            AppFact.NotConfigured => null,
            AppFact.Passed => $"App passed: {Count(required.Count, "required scenario")} held",
            AppFact.Failed => $"App failed: {string.Join(", ", failed.Select(s => s.Id))}",
            AppFact.NoneRequired => "No app scenario is required",
            _ when muddled => "App not shown: the scenarios' judgments can't be told apart",
            _ when scenarios.Count == 0 => "App not shown: application tests are set up, and there is no scenario",
            _ => $"App not shown: {string.Join(", ", unknown.Select(s => $"{s.Id} ({StateText(s.State)})"))}",
        };

        foreach (var s in failed)
        {
            notes.Add($"The app doesn't do what the required scenario {s.Id} expects: {Seen(s)}");
            if (Covered(s) is { } reason) notes.Add($"Accepted as it is: {s.Id}: {reason}");
        }
        foreach (var s in unknown) notes.Add($"The required scenario {s.Id} doesn't show what the app does ({StateText(s.State)}): {s.Why ?? "nothing more is known."}");
        if (configured && scenarios.Count == 0) notes.Add("Application tests are set up for this run, and there is no scenario to run: nothing shows what the app does.");
        if (twiceId != null) notes.Add($"The scenario {twiceId} is judged twice: which judgment is meant isn't known, so none of them is gone by.");
        if (twiceKey != null) notes.Add($"Two judgments are there under one key ({(twiceKey.Length > 120 ? twiceKey[..120] + "…" : twiceKey)}), which is twice: an exception recorded for one failure would cover the other, so it covers neither, and none of the judgments is gone by.");
        foreach (var s in optionalFailed) notes.Add($"Warning: the app doesn't do what the optional scenario {s.Id} expects: {Seen(s)} It is optional, so the result is called what it was; a person has to see this before anything is published unattended.");
        foreach (var s in optionalUnknown) notes.Add($"The optional scenario {s.Id} doesn't show what the app does ({StateText(s.State)}): {s.Why ?? "nothing more is known."}");

        var blocksVerified = failed.Count > 0 || unknown.Count > 0 || unusable;
        var why = muddled ? "The scenarios' judgments can't be told apart." : "Application tests are set up, and there is no scenario.";
        var missing = string.Join(", ", unknown.Select(s => s.Id));
        if (failed.Count > 0) Withhold(Withholding.Verified, $"The app failed a required scenario ({string.Join(", ", failed.Select(s => s.Id))}).");
        if (unknown.Count > 0) Withhold(Withholding.Verified, $"A required scenario doesn't show what the app does ({missing}).");
        if (unusable) Withhold(Withholding.Verified, why);
        if (open.Count > 0) Withhold(Withholding.Offer, $"The app failed a required scenario ({string.Join(", ", open.Select(s => s.Id))}).");
        if (unknown.Count > 0) Withhold(Withholding.Offer, $"A required scenario has to be run again first ({missing}).");
        if (unusable) Withhold(Withholding.Offer, why);

        // ---- what the result is called here: as it was given, or less ----
        var label = given == ResultLabel.None ? ResultLabel.None
            // A required failure the person accepted is an exception, and is called one.
            : failed.Count > 0 && open.Count == 0 && unknown.Count == 0 && !unusable ? ResultLabel.Accepted
            : given == ResultLabel.Verified && blocksVerified ? ResultLabel.ChecksPassed
            : given;

        // ---- the host: shown as it is, and never part of what the result is called here ----
        var hostedText = hosted.State switch
        {
            HostedFact.NotLinked => null,
            HostedFact.Passing => "GitHub passed" + Because(hosted.Why),
            HostedFact.Failing => "GitHub failed" + Because(hosted.Why),
            HostedFact.Pending => "GitHub is waiting" + Because(hosted.Why),
            HostedFact.Stale => "GitHub not known: what was read is of an earlier state" + Because(hosted.Why),
            _ => "GitHub not known" + Because(hosted.Why),
        };
        var linked = hosted.State != HostedFact.NotLinked;
        var remoteReady = hosted.State == HostedFact.Passing && label == ResultLabel.Verified;
        if (linked && !remoteReady)
            Withhold(Withholding.RemoteReady, hosted.State switch
            {
                HostedFact.Passing => "GitHub passed, and the result isn't verified here: nothing GitHub says makes it so.",
                HostedFact.Failing => "A required check failed on GitHub.",
                HostedFact.Pending => "Checks on GitHub are still to end.",
                HostedFact.Stale => "What was read from GitHub is of an earlier state of the pull request.",
                _ => "What GitHub says of the pull request couldn't be read, or not all of it.",
            });

        // ---- the action: only what was asked for, only by what authorizes it ----
        var asked = authority != null;
        // Said to be held by reference to nothing: not known to be held.
        var referenced = !string.IsNullOrWhiteSpace(authority?.Reference);
        var authorityState = authority == null ? AuthorityFact.NotAsked : authority.State == AuthorityFact.Held && !referenced ? AuthorityFact.Unknown : authority.State;
        var known = HostedFact.Class(hosted.State) != FactClass.Unknown || hosted.State == HostedFact.Pending;
        var publication = PublicationFact.NotAsked;
        if (asked)
        {
            var before = withheld.Count;
            // Only what LlamaTree does on a host at all, and only by what was given for that very operation.
            if (!PullRequests.ActionOperation.All.Contains(authority!.Operation)) Withhold(Withholding.Publication, $"\"{(authority.Operation.Length > 40 ? authority.Operation[..40] + "…" : authority.Operation)}\" is not something LlamaTree does on GitHub.");
            else if (authority.Covers == null) Withhold(Withholding.Publication, "Nothing says which action the confirmation or grant was given for.");
            else if (authority.Covers != authority.Operation) Withhold(Withholding.Publication, $"The confirmation or grant was given for another action ({(authority.Covers.Length > 40 ? authority.Covers[..40] + "…" : authority.Covers)}): each action is allowed for itself.");
            if (!referenced) Withhold(Withholding.Publication, "It names no confirmation or grant.");
            if (!linked && authority.Operation is PullRequests.ActionOperation.Reply or PullRequests.ActionOperation.RetryWorkflow or PullRequests.ActionOperation.ResolveThread) Withhold(Withholding.Publication, "No pull request is linked.");
            if (authorityState == AuthorityFact.Denied) Withhold(Withholding.Publication, "It isn't authorized: the confirmation or grant was refused, revoked or doesn't cover it.");
            else if (authorityState != AuthorityFact.Held) Withhold(Withholding.Publication, "Whether it is still authorized isn't known.");
            if (authority.Kind is not (PullRequests.AuthorizationKind.Confirmation or PullRequests.AuthorizationKind.Grant)) Withhold(Withholding.Publication, $"\"{authority.Kind}\" authorizes nothing on GitHub: only your confirmation of the action, or a grant you stored.");
            if (label == ResultLabel.None) Withhold(Withholding.Publication, "There is no result here to publish.");
            if (open.Count > 0) Withhold(Withholding.Publication, $"The app failed a required scenario ({string.Join(", ", open.Select(s => s.Id))}).");
            if (unknown.Count > 0 || unusable) Withhold(Withholding.Publication, unusable ? why : "A required scenario doesn't show what the app does.");
            if (!known) Withhold(Withholding.Publication, "What the pull request holds now isn't known, so nothing can be sent against it.");
            var attended = withheld.Count == before;
            if (attended && authority.Kind == PullRequests.AuthorizationKind.Grant)
            {
                // With nobody looking, more is asked: a verified result, nothing accepted as it is, nothing a person has yet to see.
                if (local.Exceptions.Count > 0 || label == ResultLabel.Accepted) Withhold(Withholding.Unattended, "An exception was recorded for this result. It was made here, for one decision, and qualifies nothing to be published unattended.");
                if (label != ResultLabel.Verified && label != ResultLabel.Accepted) Withhold(Withholding.Unattended, "The result isn't verified here.");
                if (optionalFailed.Count > 0) Withhold(Withholding.Unattended, $"An optional scenario failed ({string.Join(", ", optionalFailed.Select(s => s.Id))}), and a person has to see that first.");
                if (optionalUnknown.Count > 0) Withhold(Withholding.Unattended, $"An optional scenario doesn't show what the app does ({string.Join(", ", optionalUnknown.Select(s => s.Id))}), which is not a pass: a person has to see that first.");
            }
            publication = withheld.Count > before ? PublicationFact.Withheld : authority.Kind == PullRequests.AuthorizationKind.Grant ? PublicationFact.Unattended : PublicationFact.Attended;
        }

        // ---- what to do next: the first of these that applies ----
        var next = open.Any(s => s.Eligible) ? NextAction.Repair
            : open.Count > 0 ? NextAction.Review
            : muddled ? NextAction.Review
            : unknown.Any(s => s.State != AppFact.Pending) || unusable ? NextAction.Recheck
            : unknown.Count > 0 ? NextAction.Wait
            : linked && !known ? NextAction.Refresh
            : publication is PublicationFact.Attended or PublicationFact.Unattended ? NextAction.Publish
            : optionalFailed.Count > 0 ? NextAction.Review
            : optionalUnknown.Any(s => s.State != AppFact.Pending) ? NextAction.Recheck
            : optionalUnknown.Count > 0 ? NextAction.Wait
            : hosted.State == HostedFact.Failing ? NextAction.Review
            : hosted.State == HostedFact.Pending ? NextAction.Wait
            : NextAction.None;

        // Each thing withheld once, with every reason for it.
        var grouped = withheld.GroupBy(w => w.What).Select(g => new Withheld(g.Key, string.Join(" ", g.Select(w => w.Why).Distinct()))).ToList();
        return new FactsDecision(label, app, appText, hosted.State, hostedText, authorityState, remoteReady, publication, next, grouped, notes);
    }

    private static string Count(int n, string what) => n == 1 ? $"1 {what}" : $"{n} {what}s";

    private static string Because(string? why) => string.IsNullOrWhiteSpace(why) ? "" : ": " + why;

    private static string Seen(ScenarioFact s) =>
        (s.Assertion != null ? $"at {s.Assertion}, expected {s.Expected ?? "something that isn't recorded"} and saw {s.Actual ?? "something that isn't recorded"}." : "what was expected and seen isn't recorded.")
        + (string.IsNullOrWhiteSpace(s.Why) ? "" : " " + char.ToUpperInvariant(s.Why[0]) + s.Why[1..] + (s.Why.EndsWith('.') ? "" : "."));

    /// <summary>A scenario's state (an <see cref="AppFact"/>) in words.</summary>
    public static string StateText(string state) => state switch
    {
        AppFact.NotConfigured => "not set up",
        AppFact.Pending => "not run on this result yet",
        AppFact.Passed => "passed",
        AppFact.Failed => "failed",
        AppFact.Inconclusive => "couldn't say",
        AppFact.Cancelled => "stopped",
        AppFact.Stale => "of something that has changed since",
        AppFact.NoneRequired => "none required",
        _ => "not known",
    };

    /// <summary>As the window, the lead's tools and the record would carry it.</summary>
    public JsonObject ToJson() => new()
    {
        ["label"] = Label, ["app"] = App, ["appText"] = AppText, ["hosted"] = Hosted, ["hostedText"] = HostedText, ["authority"] = Authority, ["remoteReady"] = RemoteReady,
        ["publication"] = Publication, ["next"] = Next,
        ["withheld"] = new JsonArray([.. Withheld.Select(w => (JsonNode)new JsonObject { ["what"] = w.What, ["why"] = w.Why })]),
        ["notes"] = new JsonArray([.. Notes.Select(n => (JsonNode)n)]),
    };
}
