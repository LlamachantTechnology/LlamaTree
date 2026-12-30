using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.ApplicationTests;

namespace LlamaTree.Tests;

/// <summary>
/// What the tests of approved scenarios share: the plan's booking scenario as a person writes it, one for a page
/// and one for a window beside it, the trusted profiles of an installation that has the booking sample, and the
/// people a run has.
/// </summary>
internal static class AppSpecs
{
    public static readonly AppActor Owner = new(AppActorRole.Owner, ReferenceActor.Person), Designer = new(AppActorRole.TestDesigner, "worker:designer"),
        SecondDesigner = new(AppActorRole.TestDesigner, "worker:designer-2"), Writer = new(AppActorRole.Writer, "worker:w1"), Host = new(AppActorRole.Host, ReferenceActor.Host);

    private static string Digest(char digit) => "sha256:" + new string(digit, 64);

    /// <summary>The trusted profiles as the host keeps them, for a test to change one thing in.</summary>
    public static JsonObject Catalog() => JsonNode.Parse($$"""
        {
          "schema": 1,
          "profiles": [
            {
              "id": "booking-api-v1", "version": 1, "kind": "api", "drivers": ["http"],
              "build": { "executable": "dotnet", "arguments": ["build", "{copy}/Booking.slnx"] },
              "launch": { "executable": "dotnet", "arguments": ["{copy}/src/Booking.Service/bin/Debug/net10.0/Booking.Service.dll", "--store", "{store}", "--seed", "{fixture}", "--port", "{port}"] },
              "fixtures": ["one-booking-0900-1200-utc", "empty"], "resources": ["booking-store", "loopback-port"], "cleanup": ["stopProcess", "removeStore", "releasePort"], "files": []
            },
            {
              "id": "booking-page-v1", "version": 1, "kind": "browser", "drivers": ["browser"],
              "build": null,
              "launch": { "executable": "dotnet", "arguments": ["{copy}/src/Booking.Service/bin/Debug/net10.0/Booking.Service.dll", "--store", "{store}", "--seed", "{fixture}"] },
              "fixtures": ["one-booking-0900-1200-utc"], "resources": ["booking-store", "loopback-port"], "cleanup": ["stopProcess", "removeStore"], "files": []
            },
            {
              "id": "booking-window-v1", "version": 1, "kind": "desktop", "drivers": ["desktop"],
              "build": null,
              "launch": { "executable": "{copy}/src/Booking.Desktop/bin/Debug/net10.0-windows/Booking.Desktop.exe", "arguments": ["--store", "{store}"] },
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
