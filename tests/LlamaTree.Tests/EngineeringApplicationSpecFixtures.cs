using System.Text.Json;
using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.ApplicationTests;
using LlamaTree.Teams.Engineering.Journal;

namespace LlamaTree.Tests;

/// <summary>
/// What the tests of approved scenarios share: the plan's booking scenario as a person writes it, one for a page
/// and one for a window beside it, the trusted profiles of an installation that has the booking sample, and the
/// people a run has.
/// </summary>
internal static class AppSpecs
{
    // Keep the real no-delete share on Windows. Unix allows renaming a directory with open
    // files, so inject the same I/O failure only on a move of the held file's own directory.
    internal sealed class ApprovalFiles : JournalFiles
    {
        private FileStream? held;
        public IDisposable Hold(string path) => held = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);

        public override void MoveDirectory(string from, string to)
        {
            if (!OperatingSystem.IsWindows() && held is { CanRead: true } && Path.GetDirectoryName(held.Name) == from)
                throw new IOException("The approval folder cannot be moved.");
            base.MoveDirectory(from, to);
        }
    }

    /// <summary>The id of the run every test's scenarios are of.</summary>
    public const string RunId = "run1";

    /// <summary>
    /// The run as far as who is who in it goes: two who design tests and write nothing, two who write. With
    /// <paramref name="writing"/>, a go at writing has begun.
    /// </summary>
    public static EngineeringRun Team(bool writing = false) => new()
    {
        RunId = RunId,
        Roles = [new EngineeringRole { Id = "writer", Title = "Writer", Writes = true, Max = 2 }, new EngineeringRole { Id = "designer", Title = "Test designer", Writes = false, Max = 2 }],
        Workers = [new EngineeringWorker { Id = "designer", RoleId = "designer" }, new EngineeringWorker { Id = "designer-2", RoleId = "designer" }, new EngineeringWorker { Id = "w1", RoleId = "writer" }, new EngineeringWorker { Id = "w2", RoleId = "writer" }],
        Attempts = writing ? [new EngineeringAttempt { AttemptId = "go-1", WorkerId = "w1", RoleId = "writer" }] : [],
    };

    /// <summary>Someone as that run says who they are: the only way there is to come by anyone but the owner.</summary>
    public static AppActor Actor(string id) => AppActor.Of(Team(), id);

    /// <summary>The owner, as the person's own controls make one; and the others, each read from the run.</summary>
    public static readonly AppActor Owner = AppActor.ByPerson("a test"), Designer = Actor("worker:designer"), SecondDesigner = Actor("worker:designer-2"), Writer = Actor("worker:w1");

    /// <summary>LlamaTree itself, as its own scheduler makes one for that run.</summary>
    public static readonly AppActor Host = AppActor.ByHost(Team(), "a test");

    private static string Digest(char digit) => "sha256:" + new string(digit, 64);

    /// <summary>
    /// A program that is on this machine, outside everything a test makes, for a profile to name by its full path:
    /// the one running the tests. With the digest of its contents, and another path that could be a program's.
    /// </summary>
    public static readonly string Tool = Environment.ProcessPath!, ToolDigest = AppExecutables.DigestOf(Environment.ProcessPath!)!, OtherTool = Environment.ProcessPath! + "-preview";

    private static string Named(string program) => JsonSerializer.Serialize(program);

    /// <summary>The first bytes of a program the system runs itself, for a file a test's build "produced".</summary>
    public static readonly byte[] NativeHead = [(byte)'M', (byte)'Z', 0x90, 0, 3, 0, 0, 0];

    /// <summary>What a run recorded of the scenarios approved for it: the last approval of each name, as <see cref="EngineeringReferences.Approved"/> gives it.</summary>
    internal sealed class RunRecord
    {
        /// <summary>Every approval the run took, oldest first.</summary>
        public List<ScenarioRef> History { get; } = [];
        /// <summary>What the run's side keeps of what each was approved to run with.</summary>
        public Dictionary<string, string> Identities { get; } = [];
        /// <summary>The revision of the run's references: one more with every approval taken.</summary>
        public int Revision { get; set; }

        public IReadOnlyList<ScenarioRef> Approved => [.. History.GroupBy(s => s.Id, StringComparer.Ordinal).Select(g => g.Last())];

        /// <summary>Where the run stands (an <see cref="AppStage"/>): planned until a test says writing has begun.</summary>
        public string Stage { get; set; } = AppStage.Planning;

        /// <summary>The run itself as it is now, or as it would be at <paramref name="stage"/>.</summary>
        public EngineeringRun Run(string? stage = null)
        {
            var run = Team((stage ?? Stage) == AppStage.Implementation);
            run.References = new RunReferences { Revision = Revision, Scenarios = [.. History] };
            return run;
        }

        /// <summary>The run as a window reads it now. A window that keeps this and uses it later has an older reading.</summary>
        public AppRunRecord Now => At(Stage);

        /// <summary>The run read as it would be at <paramref name="stage"/>: where a run stands is said by a reading of it and by nothing else.</summary>
        public AppRunRecord At(string stage) => AppRunRecord.Of(Run(stage), new Dictionary<string, string>(Identities));

        /// <summary>The run read now, with <paramref name="identities"/> as what its side keeps of what each approval runs with.</summary>
        public AppRunRecord With(IReadOnlyDictionary<string, string> identities) => AppRunRecord.Of(Run(), identities);

        /// <summary>The run as a window read it when its references were at <paramref name="revision"/>, holding what it holds now: an older reading.</summary>
        public AppRunRecord Earlier(int revision)
        {
            var run = Run();
            run.References!.Revision = revision;
            return AppRunRecord.Of(run, new Dictionary<string, string>(Identities));
        }

        /// <summary>A run of this id that recorded exactly <paramref name="approved"/>, read now.</summary>
        public AppRunRecord Holding(params ScenarioRef[] approved)
        {
            var run = Run();
            run.References = new RunReferences { Revision = Revision, Scenarios = [.. approved] };
            return AppRunRecord.Of(run, new Dictionary<string, string>(Identities));
        }

        /// <summary>The run takes the approval <paramref name="given"/>, from <paramref name="by"/>, with what it was approved to run with.</summary>
        public void Take(AppApproved given, AppActor by)
        {
            Take(given.Reference, by);
            Identities[given.Identity.Key] = given.Identity.Value;
        }

        /// <summary>The run takes the approval <paramref name="reference"/> alone, as a reference carries it today: nothing of what it runs with.</summary>
        public void Take(ScenarioRef reference, AppActor by)
        {
            History.Add(new ScenarioRef { Id = reference.Id, Version = reference.Version, Digest = reference.Digest, Required = reference.Required, Role = reference.Role, Approval = reference.Approval, By = by.Id });
            Revision++;
        }
    }

    /// <summary>
    /// An approval made in the order it is made in: the approver is shown the change, approves what was shown, the
    /// run records it, and the store keeps the version. Refused where any of those is.
    /// </summary>
    public static AppOutcome<AppApproved> Approving(AppScenarioStore store, RunRecord run, AppActor by, string proposal, string approval, AppTrusted trusted, string stage, bool weakens = false)
    {
        var shown = store.Diff(by, proposal, trusted, run.Now);
        if (shown.Value is not { } preview) return AppOutcome<AppApproved>.No(shown.Code!, shown.Why!);
        var approved = store.Approve(by, proposal, preview.Identity, approval, trusted, run.At(stage), weakens);
        if (approved.Value is not { } given) return approved;
        return Recording(store, run, given, by);
    }

    /// <summary>The run records <paramref name="given"/> and the store keeps it.</summary>
    public static AppOutcome<AppApproved> Recording(AppScenarioStore store, RunRecord run, AppApproved given, AppActor by)
    {
        run.Take(given, by);
        var kept = store.Complete(Host, given.Kept.Proposal, run.Now);
        return kept.Value != null ? new AppOutcome<AppApproved>(given) : AppOutcome<AppApproved>.No(kept.Code!, kept.Why!);
    }

    /// <summary>The booking scenario (or <paramref name="json"/>) defined while the run is planned, recorded by the run and kept.</summary>
    public static AppApproved Defined(AppScenarioStore store, RunRecord run, string? json = null, AppActor? by = null, string approval = "approval-1", string? example = null, IReadOnlyCollection<string>? examples = null)
    {
        var given = Ok(store.Define(by ?? Owner, json ?? Booking(), approval, Trusted(), run.At(AppStage.Planning), example: example, examples: examples));
        return Ok(Recording(store, run, given, by ?? Owner));
    }

    /// <summary>The trusted profiles as the host keeps them, for a test to change one thing in.</summary>
    public static JsonObject Catalog() => JsonNode.Parse($$"""
        {
          "schema": 1,
          "profiles": [
            {
              "id": "booking-api-v1", "version": 1, "kind": "api", "drivers": ["http"],
              "build": { "executable": {{Named(Tool)}}, "digest": "{{ToolDigest}}", "arguments": ["build", "{copy}/Booking.slnx"] },
              "launch": { "executable": {{Named(Tool)}}, "digest": "{{ToolDigest}}", "arguments": ["{copy}/src/Booking.Service/bin/Debug/net10.0/Booking.Service.dll", "--store", "{store}", "--seed", "{fixture}", "--port", "{port}"] },
              "fixtures": ["one-booking-0900-1200-utc", "empty"], "resources": ["booking-store", "loopback-port"], "cleanup": ["stopProcess", "removeStore", "releasePort"], "files": []
            },
            {
              "id": "booking-page-v1", "version": 1, "kind": "browser", "drivers": ["browser"],
              "build": null,
              "launch": { "executable": {{Named(Tool)}}, "digest": "{{ToolDigest}}", "arguments": ["{copy}/src/Booking.Service/bin/Debug/net10.0/Booking.Service.dll", "--store", "{store}", "--seed", "{fixture}"] },
              "fixtures": ["one-booking-0900-1200-utc"], "resources": ["booking-store", "loopback-port"], "cleanup": ["stopProcess", "removeStore"], "files": []
            },
            {
              "id": "booking-window-v1", "version": 1, "kind": "desktop", "drivers": ["desktop"],
              "build": null,
              "launch": { "executable": "{copy}/src/Booking.Desktop/bin/Debug/net10.0-windows/Booking.Desktop.exe", "digest": null, "arguments": ["--store", "{store}"] },
              "fixtures": ["one-booking-0900-1200-utc"], "resources": ["booking-store"], "cleanup": ["stopProcess", "closeWindow"], "files": []
            }
          ],
          "drivers": [
            { "id": "http", "version": 1, "kind": "api", "build": "{{Digest('1')}}", "resources": [], "cleanup": [] },
            { "id": "browser", "version": 1, "kind": "browser", "build": "{{Digest('2')}}", "resources": [], "cleanup": ["closeBrowserContext"] },
            { "id": "desktop", "version": 1, "kind": "desktop", "build": "{{Digest('3')}}", "resources": ["desktop-session"], "cleanup": ["closeWindow"] }
          ],
          "fixtures": [
            { "id": "one-booking-0900-1200-utc", "version": 1, "files": [] },
            { "id": "empty", "version": 1, "files": [] }
          ]
        }
        """)!.AsObject();

    /// <summary>The trusted profiles, with <paramref name="change"/> made to them first.</summary>
    public static AppTrusted Trusted(Action<JsonObject>? change = null)
    {
        var catalog = Catalog();
        change?.Invoke(catalog);
        return Ok(AppTrusted.Read(catalog.ToJsonString()));
    }

    /// <summary>The plan's booking scenario as a file, with <paramref name="change"/> made to it first.</summary>
    public static string Booking(Action<JsonObject>? change = null)
    {
        var node = FactFixtures.Node(FactFixtures.BookingSpec);
        change?.Invoke(node);
        return node.ToJsonString();
    }

    /// <summary>The booking through its page, in a real browser.</summary>
    public static JsonObject Page() => JsonNode.Parse("""
        {
          "schema": 1, "id": "booking.page", "version": 1, "intent": "bugFix", "required": true, "profile": "booking-page-v1", "driver": "browser",
          "fixture": "one-booking-0900-1200-utc", "timeoutSeconds": 60,
          "steps": [
            { "id": "open", "action": "navigate", "path": "/" },
            { "id": "start", "action": "fill", "label": "Start (UTC)", "value": "2030-01-15T10:00" },
            { "id": "end", "action": "fill", "testId": "booking-end", "value": "2030-01-15T11:00", "timeoutSeconds": 5 },
            { "id": "send", "action": "press", "key": "Enter" },
            { "id": "book", "action": "click", "role": "button", "name": "Book", "expect": { "visible": [{ "role": "status", "contains": "overlap" }] } },
            { "id": "again", "action": "reload", "expect": { "visible": [{ "testId": "booking-count", "text": "1" }, { "role": "listitem", "count": 1 }], "absent": [{ "role": "alert" }] } },
            { "id": "look", "action": "observe", "expect": { "visible": [{ "role": "heading", "name": "Bookings" }] } }
          ]
        }
        """)!.AsObject();

    /// <summary>The booking through its window, by its controls.</summary>
    public static JsonObject Window() => JsonNode.Parse("""
        {
          "schema": 1, "id": "booking.window", "version": 1, "intent": "bugFix", "required": true, "profile": "booking-window-v1", "driver": "desktop",
          "fixture": "one-booking-0900-1200-utc", "timeoutSeconds": 60,
          "steps": [
            { "id": "start", "action": "setValue", "automationId": "BookingStart", "value": "2030-01-15T10:00" },
            { "id": "submit", "action": "invoke", "automationId": "BookingSubmit", "expect": { "values": { "BookingResult": "overlap" }, "visible": ["BookingResult"] } },
            { "id": "pick", "action": "select", "automationId": "BookingList", "item": "09:00 to 12:00" },
            { "id": "again", "action": "reopen", "expect": { "values": { "BookingCount": "1" }, "hidden": ["BookingError"] } },
            { "id": "look", "action": "observe", "expect": { "visible": ["BookingList"] } }
          ]
        }
        """)!.AsObject();

    /// <summary>What was asked for, or the test fails with the code it was refused under and why.</summary>
    public static T Ok<T>(AppOutcome<T> outcome) where T : class
    {
        Assert.True(outcome.Value != null, outcome.Code + ": " + outcome.Why);
        return outcome.Value!;
    }

    /// <summary>The code something was refused under, or the test fails: with why, which must be said in words.</summary>
    public static string Refused<T>(AppOutcome<T> outcome) where T : class
    {
        Assert.Null(outcome.Value);
        Assert.False(string.IsNullOrWhiteSpace(outcome.Why), "Refused under " + outcome.Code + " with no reason said.");
        return outcome.Code!;
    }

    /// <summary>The code a scenario is refused under by its driver's actions, or null when it is whole.</summary>
    public static string? Code(JsonObject scenario) => AppActions.Read(scenario.ToJsonString()) is { Value: null } refused ? Refused(refused) : null;
}
