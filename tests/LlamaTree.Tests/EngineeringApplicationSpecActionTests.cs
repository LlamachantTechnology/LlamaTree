using System.Text.Json;
using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering.ApplicationTests;
using LlamaTree.Teams.Engineering.Facts;
using static LlamaTree.Tests.AppSpecs;

namespace LlamaTree.Tests;

/// <summary>
/// What a scenario for the running application may be made of: the typed actions and assertions of its driver
/// (HTTP, a browser, a desktop window) and nothing else. Each step is held to what its action takes, by type; a
/// path stays within the origin the application was started on; and a command line, a script, a query, an address
/// of somewhere else, an expression for an inspector and anything written to be filled in later are each refused,
/// with a code and a reason. How what was seen is compared with what was expected is said once, here.
/// </summary>
public class EngineeringApplicationSpecActionTests
{
    /// <summary>The scenario of the plan (LT-244-P56-01, A1), as it is written there.</summary>
    private const string PlansScenario = """
        {
          "schema": 1,
          "id": "booking.overlap",
          "version": 1,
          "intent": "bugFix",
          "required": true,
          "profile": "booking-api-v1",
          "driver": "http",
          "fixture": "one-booking-0900-1200-utc",
          "timeoutSeconds": 30,
          "steps": [
            {
              "id": "contained",
              "action": "postJson",
              "path": "/bookings",
              "body": { "start": "2030-01-15T10:00:00Z", "end": "2030-01-15T11:00:00Z" },
              "expect": { "status": 409, "json": { "code": "overlap" } }
            },
            {
              "id": "unchanged",
              "action": "getJson",
              "path": "/bookings",
              "expect": { "status": 200, "json": { "count": 1 } }
            }
          ]
        }
        """;

    private static JsonObject Http(Action<JsonObject>? change = null)
    {
        var node = JsonNode.Parse(PlansScenario)!.AsObject();
        change?.Invoke(node);
        return node;
    }

    private static JsonObject Step(JsonObject scenario, int at) => scenario["steps"]![at]!.AsObject();

    private static void Table(Func<JsonObject> scenario, params (Action<JsonObject> Change, string Code)[] changes)
    {
        Assert.Null(Code(scenario()));   // the control: unchanged, it is whole
        foreach (var ((change, code), i) in changes.Select((c, i) => (c, i)))
        {
            var node = scenario();
            change(node);
            Assert.Equal((i, code), (i, Code(node)));
        }
    }

    [Fact]
    public void The_plans_booking_scenario_is_whole_for_the_http_driver_exactly_as_it_is_written()
    {
        var spec = Ok(AppActions.Read(PlansScenario));

        // The fixture every ticket reads is that same text, and comes to the same scenario.
        Assert.Equal(FactFixtures.Spec().Digest, spec.Digest);
        Assert.Equal(spec.Digest, Ok(AppActions.Read(FactFixtures.Text(FactFixtures.BookingSpec))).Digest);
        Assert.Null(AppActions.Problem(spec));
        // What it expects, under the names evidence reports each by: the ones the kept evidence of it has.
        Assert.Equal([("contained", "status", "409"), ("contained", "json.code", "\"overlap\""), ("unchanged", "status", "200"), ("unchanged", "json.count", "1")],
            AppActions.Expected(spec).Select(e => (e.Step, e.Id, e.Expected)));
        Assert.Equal(AppActions.Expected(spec).Select(e => e.Step + "/" + e.Id).Order(), FactFixtures.Evidence().Assertions.Select(a => a.Step + "/" + a.Id).Order());
        // Pinned and approved, it is whole too.
        Assert.Null(AppActions.Problem(FactFixtures.Spec(FactFixtures.PinnedSpec)));
    }

    [Fact]
    public void Each_driver_says_which_actions_it_has_and_what_each_is_given()
    {
        static string Said(AppDriverActions d) => string.Join("; ", d.Actions.Select(a => a.Name + (a.Changes ? "!" : "") + "(" + string.Join(", ", a.Arguments.Select(g => g.Name + (g.Required ? "" : "?") + ":" + g.Type)) + ")"));

        Assert.Equal(["http", "browser", "desktop"], AppActions.Drivers.Select(d => d.Driver));
        Assert.Equal([AppKind.Api, AppKind.Browser, AppKind.Desktop], AppActions.Drivers.Select(d => d.Kind));
        Assert.Equal("getJson(path:path, capture?:captures, timeoutSeconds?:seconds); postJson!(path:path, body:json, capture?:captures, timeoutSeconds?:seconds)", Said(AppActions.Of("http")!));
        Assert.Equal("navigate(path:path, timeoutSeconds?:seconds); fill!(label?:text, testId?:name, value:text, timeoutSeconds?:seconds); click!(role?:role, name?:text, testId?:name, timeoutSeconds?:seconds); "
            + "press!(key:key, timeoutSeconds?:seconds); reload(timeoutSeconds?:seconds); observe(timeoutSeconds?:seconds)", Said(AppActions.Of("browser")!));
        Assert.Equal("setValue!(automationId:name, value:text, timeoutSeconds?:seconds); invoke!(automationId:name, timeoutSeconds?:seconds); select!(automationId:name, item:text, timeoutSeconds?:seconds); "
            + "reopen(timeoutSeconds?:seconds); observe(timeoutSeconds?:seconds)", Said(AppActions.Of("desktop")!));
        Assert.Equal(["status:status", "json:jsonFields", "headers:headers"], AppActions.Of("http")!.Expectations.Select(e => e.Name + ":" + e.Type));
        Assert.Equal(["visible:targets", "absent:targets"], AppActions.Of("browser")!.Expectations.Select(e => e.Name + ":" + e.Type));
        Assert.Equal(["values:values", "visible:names", "hidden:names"], AppActions.Of("desktop")!.Expectations.Select(e => e.Name + ":" + e.Type));
        // What a fill or a click acts on is said in one of two ways, whole.
        Assert.Equal([["label"], ["testId"]], AppActions.Of("browser")!.Actions.Single(a => a.Name == "fill").Either!);
        Assert.Equal([["role", "name"], ["testId"]], AppActions.Of("browser")!.Actions.Single(a => a.Name == "click").Either!);
        Assert.Null(AppActions.Of("shell"));
        // Nothing any driver does is given a program, a script, a query or an address to follow.
        Assert.DoesNotContain(AppActions.Drivers.SelectMany(d => d.Actions).SelectMany(a => a.Arguments), g => g.Name is "command" or "script" or "sql" or "url" or "selector" or "xpath");
    }

    [Fact]
    public void A_page_and_a_window_are_each_driven_by_their_own_drivers_actions_and_by_no_others()
    {
        var page = Ok(AppActions.Read(Page().ToJsonString()));
        var window = Ok(AppActions.Read(Window().ToJsonString()));

        Assert.Equal(["book/visible.1", "again/visible.1", "again/visible.2", "again/absent.1", "look/visible.1"], AppActions.Expected(page).Select(e => e.Step + "/" + e.Id));
        Assert.Equal(["submit/value.BookingResult", "submit/visible.BookingResult", "again/value.BookingCount", "again/hidden.BookingError", "look/visible.BookingList"], AppActions.Expected(window).Select(e => e.Step + "/" + e.Id));
        Assert.Equal("""{"contains":"overlap","role":"status"}""", AppActions.Expected(page)[0].Expected);

        // An action is of one driver: the same step under another driver is refused, and the reason says whose it is.
        var mixed = Page();
        mixed["driver"] = "http";
        var refused = AppActions.Read(mixed.ToJsonString());
        Assert.Equal(AppRefused.UnknownAction, Refused(refused));
        Assert.Contains("browser", refused.Why);
        Table(Window,
            (n => n["driver"] = "browser", AppRefused.UnknownAction),
            (n => n["driver"] = "playwright", AppRefused.UnknownDriver),
            (n => n["driver"] = "shell", AppRefused.UnknownDriver),
            (n => n["kind"] = AppKind.Browser, AppRefused.KindMismatch),             // a browser test never stands in for a desktop one
            (n => Step(n, 1)["action"] = "click", AppRefused.UnknownAction),
            (n => Step(n, 1)["action"] = "sendKeys", AppRefused.UnknownAction));
        Table(Page, (n => n["kind"] = AppKind.Desktop, AppRefused.KindMismatch), (n => n["kind"] = AppKind.Api, AppRefused.KindMismatch));
        Table(() => Http(), (n => n["kind"] = AppKind.Browser, AppRefused.KindMismatch), (n => Step(n, 1)["action"] = "deleteJson", AppRefused.UnknownAction), (n => Step(n, 1)["action"] = "navigate", AppRefused.UnknownAction));
    }

    [Fact]
    public void A_step_is_held_to_what_its_action_takes_by_type()
    {
        Table(() => Http(),
            (n => Step(n, 0).Remove("body"), AppRefused.MissingArgument),
            (n => Step(n, 1).Remove("path"), AppRefused.MissingArgument),
            (n => Step(n, 1)["body"] = new JsonObject(), AppRefused.UnknownArgument),          // a read sends nothing
            (n => Step(n, 0)["body"] = "start=10", AppRefused.InvalidArgument),
            (n => Step(n, 0)["body"] = 7, AppRefused.InvalidArgument),
            (n => Step(n, 1)["path"] = 7, AppRefused.InvalidArgument),
            (n => Step(n, 1)["headers"] = new JsonObject { ["Authorization"] = "Bearer x" }, AppRefused.UnknownArgument),   // nothing is sent that signs in
            (n => Step(n, 1)["retries"] = 3, AppRefused.UnknownArgument),
            (n => Step(n, 1)["timeoutSeconds"] = 0, AppRefused.InvalidDuration),
            (n => Step(n, 1)["timeoutSeconds"] = 31, AppRefused.InvalidDuration),               // more than the scenario's own
            (n => Step(n, 1)["timeoutSeconds"] = 1.5, AppRefused.InvalidDuration),
            (n => Step(n, 1)["timeoutSeconds"] = "5", AppRefused.InvalidDuration));
        Assert.Null(Code(Http(n => Step(n, 1)["timeoutSeconds"] = 30)));

        Table(Page,
            (n => Step(n, 1).Remove("value"), AppRefused.MissingArgument),
            (n => Step(n, 1).Remove("label"), AppRefused.MissingArgument),                      // nothing says what is filled
            (n => Step(n, 1)["testId"] = "booking-start", AppRefused.InvalidArgument),          // two ways of saying it at once
            (n => Step(n, 4).Remove("name"), AppRefused.MissingArgument),                       // a role alone is not one thing
            (n => Step(n, 4)["role"] = "div", AppRefused.InvalidArgument),
            (n => Step(n, 4)["name"] = "", AppRefused.InvalidArgument),
            (n => Step(n, 4)["name"] = new string('a', 201), AppRefused.InvalidArgument),       // bounded
            (n => Step(n, 1)["value"] = new string('a', 1001), AppRefused.InvalidArgument),
            (n => Step(n, 1)["value"] = "ten\u0000", AppRefused.InvalidArgument),
            (n => Step(n, 1)["label"] = "Start\n(UTC)", AppRefused.InvalidArgument),
            (n => Step(n, 2)["testId"] = "booking end", AppRefused.InvalidArgument),
            (n => Step(n, 3)["key"] = "Control+A", AppRefused.InvalidArgument),                 // a closed list of keys
            (n => Step(n, 3)["key"] = "F12", AppRefused.InvalidArgument),
            (n => Step(n, 3)["text"] = "typed", AppRefused.UnknownArgument),
            (n => Step(n, 5)["path"] = "/", AppRefused.UnknownArgument),                        // a reload is of where it is
            (n => Step(n, 4)["x"] = 10, AppRefused.UnknownArgument));                           // no place on the screen
        Table(Window,
            (n => Step(n, 0).Remove("automationId"), AppRefused.MissingArgument),
            (n => Step(n, 0)["automationId"] = "Booking Start", AppRefused.InvalidArgument),
            (n => Step(n, 0)["automationId"] = 4, AppRefused.InvalidArgument),
            (n => Step(n, 2).Remove("item"), AppRefused.MissingArgument),
            (n => Step(n, 1)["window"] = "Bookings", AppRefused.UnknownArgument),               // only the window LlamaTree owns: none can be named
            (n => Step(n, 1)["title"] = "Bookings", AppRefused.UnknownArgument),
            (n => Step(n, 1)["processId"] = 4242, AppRefused.UnknownArgument),
            (n => Step(n, 1)["keys"] = "^a", AppRefused.UnknownArgument),
            (n => Step(n, 3)["automationId"] = "BookingWindow", AppRefused.UnknownArgument));
    }

    [Fact]
    public void A_path_stays_within_the_origin_the_application_was_started_on()
    {
        foreach (var path in new[] { "/", "/bookings", "/bookings/42", "/bookings?from=2030-01-15&to=2030-01-16", "/a%20b", "/caf%C3%A9", "/bookings/a.b", "/x/...", "/100%25" })
            Assert.True(AppPaths.Problem(path) == null, path + ": " + AppPaths.Problem(path)?.Why);

        var refused = new (string Path, string Code)[]
        {
            ("http://127.0.0.1:5000/bookings", AppRefused.ExternalUrl),        // even the application's own address: where it is, is the host's to say
            ("https://example.invalid/bookings", AppRefused.ExternalUrl),
            ("HTTP://EXAMPLE.INVALID/", AppRefused.ExternalUrl),
            ("ftp://example.invalid/x", AppRefused.ExternalUrl),
            ("mailto:someone@example.invalid", AppRefused.ExternalUrl),
            ("//example.invalid/bookings", AppRefused.ExternalUrl),            // "//host"
            (@"\\example.invalid\share", AppRefused.ExternalUrl),
            (@"/\example.invalid/bookings", AppRefused.ExternalUrl),
            ("/%2f%2fexample.invalid", AppRefused.PathEscapes),                // an encoded "/"
            ("/redirect?to=https://example.invalid", AppRefused.ExternalUrl),
            ("/redirect?to=https%3A%2F%2Fexample.invalid", AppRefused.PathEscapes),
            ("/redirect?to=https%3A//example.invalid", AppRefused.ExternalUrl),
            ("javascript:alert(1)", AppRefused.Script),
            ("JavaScript:alert(1)", AppRefused.Script),
            ("vbscript:msgbox(1)", AppRefused.Script),
            ("data:text/html,hello", AppRefused.Script),
            ("/go?next=javascript:alert(1)", AppRefused.Script),               // "script:" anywhere in a path
            ("/go?next=java%73cript:alert(1)", AppRefused.Script),             // and percent-encoded
            ("/go?next=javascript%3Aalert(1)", AppRefused.Script),
            ("/go?next=javascript%253Aalert(1)", AppRefused.Script),           // encoded twice
            (@"/bookings\..\admin", AppRefused.PathEscapes),
            (@"/bookings\admin", AppRefused.PathEscapes),
            ("/bookings/../admin", AppRefused.PathEscapes),
            ("/bookings/..", AppRefused.PathEscapes),
            ("/./bookings", AppRefused.PathEscapes),
            ("/bookings/%2e%2e/admin", AppRefused.PathEscapes),                // ".." percent-encoded
            ("/bookings/%2E%2E/admin", AppRefused.PathEscapes),
            ("/bookings/.%2e/admin", AppRefused.PathEscapes),
            ("/bookings/%252e%252e/admin", AppRefused.PathEscapes),            // and encoded twice
            ("/bookings%5c..%5cadmin", AppRefused.PathEscapes),                // an encoded backslash
            ("/bookings/%c0%ae%c0%ae/admin", AppRefused.InvalidPath),          // not UTF-8 at all: an overlong point
            ("/bookings/%EF%BC%8E%EF%BC%8E/admin", AppRefused.PathEscapes),    // a full-width point, which some readers take for one
            ("/bookings\n/admin", AppRefused.PathEscapes),                     // control characters
            ("/bookings\0", AppRefused.PathEscapes),
            ("/bookings%00", AppRefused.PathEscapes),
            ("/bookings%0d%0aSet-Cookie:x", AppRefused.PathEscapes),
            ("/bookings\u007f", AppRefused.PathEscapes),
            ("bookings", AppRefused.InvalidPath),                              // not from the top
            ("", AppRefused.InvalidPath),
            ("/bookings#top", AppRefused.InvalidPath),
            ("/book ings", AppRefused.InvalidPath),
            ("/café", AppRefused.InvalidPath),
            ("/bookings%zz", AppRefused.InvalidPath),
            ("/bookings%2", AppRefused.InvalidPath),
            ("/" + new string('a', AppPaths.Max), AppRefused.InvalidPath),
            ("/bookings/{{id}}", AppRefused.UndeclaredSubstitution),
            ("/bookings/${id}", AppRefused.UndeclaredSubstitution),
            ("/bookings/$(id)", AppRefused.UndeclaredSubstitution),
            ("/bookings/%ID%", AppRefused.UndeclaredSubstitution),
            ("/bookings/%BOOKING_ID%/notes", AppRefused.UndeclaredSubstitution),
            ("/bookings/{id}", AppRefused.UndeclaredSubstitution),             // nothing captured it
            ("/bookings/x{id}", AppRefused.UndeclaredSubstitution),            // not one whole part
            ("/bookings?id={id}", AppRefused.UndeclaredSubstitution),
            ("/bookings/%7Bid%7D", AppRefused.UndeclaredSubstitution),
        };
        foreach (var (path, code) in refused)
        {
            var problem = AppPaths.Problem(path);
            Assert.True(problem != null, path + " is taken.");
            Assert.Equal((path, code), (path, problem!.Code));
            Assert.False(string.IsNullOrWhiteSpace(problem.Why));
            // The same path in a scenario is refused for the same reason, for the HTTP driver and for a browser alike.
            Assert.Equal((path, code), (path, Code(Http(n => Step(n, 1)["path"] = path))));
            var page = Page();
            Step(page, 0)["path"] = path;
            Assert.Equal((path, code), (path, Code(page)));
        }
        // A name an earlier step captured stands for its value, as one whole part of a path.
        Assert.Null(AppPaths.Problem("/bookings/{id}", new HashSet<string> { "id" }));
        Assert.Equal(AppRefused.UndeclaredSubstitution, AppPaths.Problem("/bookings/{other}", new HashSet<string> { "id" })!.Code);
    }

    [Fact]
    public void A_scenario_cant_say_a_command_a_script_a_query_an_address_or_an_expression_for_an_inspector()
    {
        Table(() => Http(),
            // a shell
            (n => Step(n, 1)["command"] = "curl http://127.0.0.1/bookings | sh", AppRefused.Shell),
            (n => Step(n, 1)["shell"] = "rm -rf /", AppRefused.Shell),
            (n => Step(n, 1)["exec"] = new JsonArray("cmd", "/c", "del"), AppRefused.Shell),
            (n => Step(n, 1)["program"] = "notepad.exe", AppRefused.Shell),
            (n => Step(n, 1)["action"] = "shell", AppRefused.UnknownAction),
            (n => Step(n, 1)["action"] = "exec", AppRefused.UnknownAction),
            // a script
            (n => Step(n, 1)["script"] = "document.cookie", AppRefused.Script),
            (n => Step(n, 1)["javascript"] = "fetch('/admin')", AppRefused.Script),
            (n => Step(n, 1)["js"] = "1", AppRefused.Script),
            (n => Step(n, 1)["path"] = "javascript:fetch('/admin')", AppRefused.Script),
            (n => Step(n, 1)["action"] = "evaluate", AppRefused.UnknownAction),
            // a query for a database
            (n => Step(n, 1)["sql"] = "delete from bookings", AppRefused.Sql),
            (n => Step(n, 1)["query"] = "select count(*) from bookings", AppRefused.Sql),
            (n => Step(n, 1)["action"] = "sql", AppRefused.UnknownAction),
            // an address of somewhere else
            (n => Step(n, 1)["url"] = "https://example.invalid/bookings", AppRefused.ExternalUrl),
            (n => Step(n, 1)["host"] = "example.invalid", AppRefused.ExternalUrl),
            (n => Step(n, 1)["origin"] = "http://127.0.0.1:1", AppRefused.ExternalUrl),
            (n => Step(n, 1)["path"] = "https://example.invalid/bookings", AppRefused.ExternalUrl),
            // an expression for an inspector
            (n => Step(n, 1)["selector"] = "#count", AppRefused.InspectorExpression),
            (n => Step(n, 1)["xpath"] = "//span[@id='count']", AppRefused.InspectorExpression),
            (n => Step(n, 1)["eval"] = "$.count", AppRefused.InspectorExpression),
            (n => Step(n, 1)["expect"]!["selector"] = "#count", AppRefused.InspectorExpression),
            (n => Step(n, 1)["expect"]!["eval"] = "body.count === 1", AppRefused.InspectorExpression),
            (n => Step(n, 1)["expect"]!["script"] = "return true", AppRefused.Script),
            (n => Step(n, 1)["expect"]!["json"]!["count"] = new JsonObject { ["xpath"] = "count(//booking)" }, AppRefused.InspectorExpression),
            (n => Step(n, 1)["expect"]!["json"]!["count"] = new JsonObject { ["eval"] = "x > 0" }, AppRefused.InspectorExpression),
            // something to be filled in later that nothing declared, where something is filled in: a path
            (n => Step(n, 1)["path"] = "/bookings/${id}", AppRefused.UndeclaredSubstitution),
            (n => Step(n, 1)["path"] = "/bookings/{id}", AppRefused.UndeclaredSubstitution));

        Table(Page,
            (n => Step(n, 4)["selector"] = "button.book", AppRefused.InspectorExpression),
            (n => Step(n, 4)["xpath"] = "//button", AppRefused.InspectorExpression),
            (n => Step(n, 4)["css"] = "button", AppRefused.InspectorExpression),
            (n => Step(n, 4)["eval"] = "document.querySelector('button').click()", AppRefused.InspectorExpression),
            (n => Step(n, 4)["script"] = "document.forms[0].submit()", AppRefused.Script),
            (n => Step(n, 0)["url"] = "https://example.invalid/", AppRefused.ExternalUrl),
            (n => Step(n, 0)["path"] = "javascript:alert(1)", AppRefused.Script),
            (n => Step(n, 0)["path"] = "//example.invalid/", AppRefused.ExternalUrl),
            (n => Step(n, 0)["path"] = "file:///etc/passwd", AppRefused.ExternalUrl),
            (n => Step(n, 4)["expect"]!["visible"]![0]!["selector"] = "[role=status]", AppRefused.InspectorExpression),
            (n => Step(n, 4)["expect"]!["visible"]![0]!["xpath"] = "//*[@role='status']", AppRefused.InspectorExpression),
            (n => Step(n, 4)["expect"]!["screenshot"] = "matches", AppRefused.UnknownExpectation));   // a picture decides nothing

        Table(Window,
            (n => Step(n, 1)["xpath"] = "//Button[@Name='Book']", AppRefused.InspectorExpression),
            (n => Step(n, 1)["selector"] = "Button", AppRefused.InspectorExpression),
            (n => Step(n, 1)["command"] = "taskkill /im Booking.Desktop.exe", AppRefused.Shell),
            (n => Step(n, 1)["script"] = "SendKeys '^a'", AppRefused.Script),
            (n => Step(n, 1)["expect"]!["eval"] = "Result.Text == 'overlap'", AppRefused.InspectorExpression));

        // A value is the text it is. Nothing fills anything in inside a value that is sent, typed or expected, so what only looks like something
        // to be filled in is what the application is given and what it is expected to answer: a template, a date format, JSON in a string, an encoded text.
        foreach (var text in new[] { "{{start}}", "Hello {{name}}", "${START}", "%START%", "$(date)", "%Y%m%d", "/caf%C3%A9", "%E2%9C%93", "{\"a\":{\"b\":1}}", "100% of 5% is", "a{b{c:d}}", "{id}", "cost: $(5)" })
        {
            Assert.Equal((text, null), (text, Code(Http(n => Step(n, 0)["body"]!["start"] = text))));
            Assert.Equal((text, null), (text, Code(Http(n => Step(n, 0)["body"]!["nested"] = new JsonArray(new JsonObject { ["deep"] = text })))));
            Assert.Equal((text, null), (text, Code(Http(n => Step(n, 0)["expect"]!["json"]!["code"] = text))));
            var (page, window) = (Page(), Window());
            Step(page, 1)["value"] = text;
            Step(window, 0)["value"] = text;
            Assert.Equal((text, null, null), (text, Code(page), Code(window)));
            // And it is kept as it was written.
            Assert.Equal(text, (string?)JsonNode.Parse(Ok(AppActions.Read(Http(n => Step(n, 0)["body"]!["start"] = text).ToJsonString())).Steps[0].Arguments)!["body"]!["start"]);
        }
        Assert.Null(Code(Http(n => Step(n, 0)["body"]!["${KEY}"] = 1)));
        var labelled = Page();
        Step(labelled, 1)["label"] = "${label}";
        Assert.Null(Code(labelled));
        // Where something is filled in: a whole "{name}" as one part of a path, which an earlier step kept (and, in a profile's command, the host's own names).
        Assert.Null(Code(Http(n => { Step(n, 0)["capture"] = new JsonObject { ["id"] = "id" }; Step(n, 1)["path"] = "/bookings/{id}"; Step(n, 1)["expect"]!["json"] = new JsonObject { ["id"] = new JsonObject { ["captured"] = "id" } }; })));

        // And the scenario itself has nowhere to say any of them: the strict reader knows no such property.
        foreach (var name in new[] { "command", "script", "sql", "url", "judge", "driverPath", "environment" })
            Assert.Equal((name, FactProblem.Unknown), (name, Code(Http(n => n[name] = "x"))));
    }

    [Fact]
    public void What_a_step_expects_is_written_as_its_driver_can_see_it()
    {
        static JsonObject Count(JsonObject n) => Step(n, 1)["expect"]!["json"]!.AsObject();
        static JsonNode Matcher(string json) => JsonNode.Parse(json)!;

        Table(() => Http(),
            (n => Step(n, 1)["expect"]!.AsObject().Remove("status"), AppRefused.InvalidExpectation),    // JSON that merely reads shows nothing
            (n => Step(n, 1)["expect"]!["status"] = 99, AppRefused.InvalidExpectation),
            (n => Step(n, 1)["expect"]!["status"] = 600, AppRefused.InvalidExpectation),
            (n => Step(n, 1)["expect"]!["status"] = "200", AppRefused.InvalidExpectation),
            (n => Step(n, 1)["expect"]!["status"] = 200.5, AppRefused.InvalidExpectation),
            (n => Step(n, 1)["expect"]!["body"] = "{\"count\":1}", AppRefused.UnknownExpectation),
            (n => Step(n, 1)["expect"]!["visible"] = new JsonArray(), AppRefused.UnknownExpectation),   // that is a browser's to see
            (n => Step(n, 1)["expect"]!["json"] = new JsonObject(), AppRefused.InvalidExpectation),
            (n => Step(n, 1)["expect"]!["json"] = "count=1", AppRefused.InvalidExpectation),
            (n => Count(n)["bookings"] = new JsonArray(1, 2), AppRefused.InvalidExpectation),            // a list with no order said
            (n => Count(n)["count items"] = 1, AppRefused.InvalidExpectation),
            (n => Count(n)["bookings[0].id"] = 1, AppRefused.InvalidExpectation),                        // no expression: a field by its names
            (n => Count(n)["$.count"] = 1, AppRefused.InvalidExpectation),
            (n => Count(n)["count"] = new JsonObject(), AppRefused.InvalidExpectation),                  // no way of comparing said
            (n => Count(n)["count"] = Matcher("""{ "type": "number", "equals": 1 }"""), AppRefused.InvalidExpectation),   // two ways at once
            (n => Count(n)["count"] = Matcher("""{ "type": "integer" }"""), AppRefused.InvalidExpectation),
            (n => Count(n)["count"] = Matcher("""{ "absent": false }"""), AppRefused.InvalidExpectation),
            (n => Count(n)["count"] = Matcher("""{ "equals": [1] }"""), AppRefused.InvalidExpectation),
            (n => Count(n)["count"] = Matcher("""{ "items": [1, 2] }"""), AppRefused.InvalidExpectation),               // the order is always said
            (n => Count(n)["count"] = Matcher("""{ "items": [1, 2], "order": "sorted" }"""), AppRefused.InvalidExpectation),
            (n => Count(n)["count"] = Matcher("""{ "items": [[1], 2], "order": "any" }"""), AppRefused.InvalidExpectation),
            (n => Count(n)["count"] = Matcher("""{ "type": "number", "count": 2 }"""), AppRefused.InvalidExpectation),
            (n => Count(n)["count"] = Matcher("""{ "type": "array", "count": -1 }"""), AppRefused.InvalidExpectation),
            (n => Count(n)["count"] = Matcher("""{ "type": "array", "where": { "id": 1 } }"""), AppRefused.InvalidExpectation),
            (n => Count(n)["count"] = Matcher("""{ "type": "array", "between": [1, 2] }"""), AppRefused.UnknownExpectation),
            (n => Count(n)["count"] = Matcher("""{ "matches": "^[0-9]+$" }"""), AppRefused.UnknownExpectation),          // no pattern language either
            (n => Count(n)["count"] = Matcher("""{ "captured": "id" }"""), AppRefused.UndeclaredSubstitution),
            (n => Step(n, 1)["expect"]!["headers"] = new JsonObject { ["Content Type"] = "application/json" }, AppRefused.InvalidExpectation),
            (n => Step(n, 1)["expect"]!["headers"] = new JsonObject { ["Content-Type"] = "a", ["content-type"] = "b" }, AppRefused.InvalidExpectation),
            (n => Step(n, 1)["expect"]!["headers"] = new JsonObject { ["Content-Type"] = 7 }, AppRefused.InvalidExpectation));

        // Each way of comparing, as it is written.
        var whole = Ok(AppActions.Read(Http(n =>
        {
            Step(n, 0)["capture"] = new JsonObject { ["first"] = "code" };
            Step(n, 1)["expect"] = Matcher("""
                { "status": 200, "headers": { "Content-Type": "application/json; charset=utf-8", "Cache-Control": "no-store" },
                  "json": { "count": 1, "note": null, "open": true, "name": "x", "ratio": 0.5, "gone": { "absent": true }, "id": { "type": "string" }, "exact": { "equals": 1.0 },
                            "code": { "captured": "first" }, "tags": { "items": ["a", "b"], "order": "any" }, "steps": { "items": [1, 2], "order": "exact" },
                            "bookings": { "type": "array", "count": 1 }, "list.inner": { "type": "array", "where": { "id": { "captured": "first" }, "kind": "x" }, "count": 1 } } }
                """);
        }).ToJsonString()));
        Assert.Equal(["capture.first", "status", "json.code", "status", "header.cache-control", "header.content-type"], AppActions.Expected(whole).Take(6).Select(e => e.Id));

        Table(Page,
            (n => Step(n, 4)["expect"]!["visible"] = new JsonArray(), AppRefused.InvalidExpectation),
            (n => Step(n, 4)["expect"]!["visible"] = "overlap", AppRefused.InvalidExpectation),
            (n => Step(n, 4)["expect"]!["visible"]![0] = new JsonObject(), AppRefused.InvalidExpectation),               // nothing to find it by
            (n => Step(n, 4)["expect"]!["visible"]![0] = new JsonObject { ["name"] = "Book" }, AppRefused.InvalidExpectation),
            (n => Step(n, 4)["expect"]!["visible"]![0] = new JsonObject { ["role"] = "banner-ish" }, AppRefused.InvalidExpectation),
            (n => Step(n, 4)["expect"]!["visible"]![0] = new JsonObject { ["text"] = "a", ["contains"] = "a" }, AppRefused.InvalidExpectation),
            (n => Step(n, 4)["expect"]!["visible"]![0] = new JsonObject { ["role"] = "status", ["count"] = -1 }, AppRefused.InvalidExpectation),
            (n => Step(n, 5)["expect"]!["absent"]![0]!["count"] = 0, AppRefused.UnknownExpectation),
            (n => Step(n, 4)["expect"]!["status"] = 200, AppRefused.UnknownExpectation),                                 // the service's reply is not what a user sees
            (n => Step(n, 4)["expect"]!["json"] = new JsonObject { ["count"] = 1 }, AppRefused.UnknownExpectation));
        Table(Window,
            (n => Step(n, 1)["expect"]!["values"] = new JsonObject(), AppRefused.InvalidExpectation),
            (n => Step(n, 1)["expect"]!["values"] = new JsonObject { ["Booking Result"] = "overlap" }, AppRefused.InvalidExpectation),
            (n => Step(n, 1)["expect"]!["values"]!["BookingResult"] = 1, AppRefused.InvalidExpectation),
            (n => Step(n, 1)["expect"]!["visible"] = new JsonArray("BookingResult", "BookingResult"), AppRefused.InvalidExpectation),
            (n => Step(n, 1)["expect"]!["visible"] = new JsonArray(7), AppRefused.InvalidExpectation),
            (n => Step(n, 1)["expect"]!["title"] = "Bookings", AppRefused.UnknownExpectation),
            (n => Step(n, 1)["expect"]!["pixels"] = "match", AppRefused.UnknownExpectation));
        // A control may be expected to hold nothing.
        Assert.Null(Code(((Func<JsonObject>)(() => { var n = Window(); Step(n, 1)["expect"]!["values"]!["BookingResult"] = ""; return n; }))()));
    }

    [Fact]
    public void A_later_step_uses_only_what_an_earlier_step_captured()
    {
        JsonObject Adjacent(Action<JsonObject>? change = null) => Http(n =>
        {
            n["id"] = "booking.adjacent";
            n["steps"] = JsonNode.Parse("""
                [
                  { "id": "adjacent", "action": "postJson", "path": "/bookings", "body": { "start": "2030-01-15T12:00:00Z", "end": "2030-01-15T13:00:00Z" },
                    "capture": { "id": "id" }, "expect": { "status": 201, "json": { "id": { "type": "string" } } } },
                  { "id": "found", "action": "getJson", "path": "/bookings/{id}", "expect": { "status": 200, "json": { "id": { "captured": "id" } } } },
                  { "id": "kept", "action": "getJson", "path": "/bookings",
                    "expect": { "status": 200, "json": { "count": 2, "bookings": { "type": "array", "where": { "id": { "captured": "id" } }, "count": 1 } } } }
                ]
                """);
            change?.Invoke(n);
        });

        // The adjacent booking of the sample's truth table: found by the id the reply gave, and exactly one row has it.
        var spec = Ok(AppActions.Read(Adjacent().ToJsonString()));
        Assert.Equal(["capture.id", "status", "json.id", "status", "json.id", "status", "json.bookings", "json.count"], AppActions.Expected(spec).Select(e => e.Id));

        Table(() => Adjacent(),
            (n => Step(n, 0).Remove("capture"), AppRefused.UndeclaredSubstitution),                                   // nothing kept it
            (n => Step(n, 1)["path"] = "/bookings/{booking}", AppRefused.UndeclaredSubstitution),
            (n => Step(n, 0)["path"] = "/bookings/{id}", AppRefused.UndeclaredSubstitution),                           // not before it is kept
            (n => Step(n, 0)["expect"]!["json"]!["id"] = new JsonObject { ["captured"] = "id" }, AppRefused.UndeclaredSubstitution),
            (n => Step(n, 1)["capture"] = new JsonObject { ["id"] = "id" }, AppRefused.InvalidArgument),              // a name stands for one value
            (n => Step(n, 0)["capture"] = new JsonObject { ["the id"] = "id" }, AppRefused.InvalidArgument),
            (n => Step(n, 0)["capture"] = new JsonObject { ["id"] = "$.id" }, AppRefused.InvalidArgument),
            (n => Step(n, 0)["capture"] = new JsonObject { ["id"] = 1 }, AppRefused.InvalidArgument),
            (n => Step(n, 0)["capture"] = new JsonObject(), AppRefused.InvalidArgument),
            (n => Step(n, 0)["capture"] = "id", AppRefused.InvalidArgument));
    }

    [Fact]
    public void Missing_is_not_null_numbers_are_compared_exactly_and_a_lists_order_is_always_said()
    {
        using var reply = JsonDocument.Parse("""
            { "count": 1, "one": 1.0, "big": 12345678901234567890.5, "fine": 0.10000000000000001, "beyond": 1e400, "note": null, "name": "Ada", "text1": "1", "open": true,
              "tags": ["a", "b", "a"], "steps": [1, 2.0, 3], "booking": { "id": "b-2" }, "bookings": [{ "id": "b-1", "n": 1 }, { "id": "b-2", "n": 2 }, { "id": "b-2", "n": 3 }] }
            """);
        var captured = new Dictionary<string, string> { ["id"] = "\"b-2\"", ["n"] = "2.00" };
        bool Holds(string field, string expected)
        {
            using var e = JsonDocument.Parse(expected);
            return AppExpect.Holds(e.RootElement, AppExpect.Field(reply.RootElement, field), captured);
        }

        // Missing is not null, and null is not missing.
        Assert.True(Holds("gone", """{ "absent": true }"""));
        Assert.False(Holds("note", """{ "absent": true }"""));
        Assert.True(Holds("note", "null"));
        Assert.True(Holds("note", """{ "type": "null" }"""));
        Assert.False(Holds("gone", "null"));
        Assert.False(Holds("gone", """{ "type": "null" }"""));
        Assert.False(Holds("count", "null"));
        Assert.False(Holds("booking.gone", "null"));
        Assert.False(Holds("count.inner", "null"));          // nothing is inside a number
        Assert.True(Holds("booking.id", "\"b-2\""));

        // Numbers by their digits, however they are spelled, and never through a rounded form.
        Assert.True(Holds("count", "1"));
        Assert.True(Holds("count", "1.0"));
        Assert.True(Holds("count", "1e0"));
        Assert.True(Holds("one", "1"));
        Assert.False(Holds("count", "2"));
        Assert.False(Holds("count", "\"1\""));               // a text is not a number
        Assert.False(Holds("text1", "1"));
        Assert.False(Holds("open", "\"true\""));
        Assert.False(Holds("open", "1"));
        Assert.True(Holds("big", "12345678901234567890.5"));
        Assert.False(Holds("big", "12345678901234567890.6"));
        Assert.False(Holds("big", "12345678901234567891"));
        Assert.False(Holds("fine", "0.1"));                  // equal as doubles, and not the same number
        Assert.True(Holds("fine", "0.10000000000000001"));
        Assert.False(Holds("beyond", """{ "equals": 1e400 }"""));   // a number that can't be kept exactly equals nothing
        Assert.True(Holds("beyond", """{ "type": "number" }"""));

        // Texts character for character.
        Assert.True(Holds("name", "\"Ada\""));
        Assert.False(Holds("name", "\"ada\""));
        Assert.False(Holds("name", "\"Ada \""));

        // Lists: the order is said, and so is how often each is there.
        Assert.True(Holds("tags", """{ "items": ["a", "b", "a"], "order": "exact" }"""));
        Assert.False(Holds("tags", """{ "items": ["a", "a", "b"], "order": "exact" }"""));
        Assert.True(Holds("tags", """{ "items": ["a", "a", "b"], "order": "any" }"""));
        Assert.False(Holds("tags", """{ "items": ["a", "b", "b"], "order": "any" }"""));
        Assert.False(Holds("tags", """{ "items": ["a", "b"], "order": "any" }"""));
        Assert.False(Holds("tags", """{ "items": ["a", "b", "a"] }"""));           // no order said: nothing holds
        Assert.False(Holds("tags", """["a", "b", "a"]"""));
        Assert.True(Holds("steps", """{ "items": [1.0, 2, 3e0], "order": "exact" }"""));
        Assert.False(Holds("name", """{ "items": ["A", "d", "a"], "order": "any" }"""));
        Assert.True(Holds("tags", """{ "type": "array", "count": 3 }"""));
        Assert.False(Holds("tags", """{ "type": "array", "count": 2 }"""));
        Assert.True(Holds("tags", """{ "type": "array" }"""));
        Assert.False(Holds("tags", """{ "type": "object" }"""));
        Assert.True(Holds("booking", """{ "type": "object" }"""));
        Assert.True(Holds("open", """{ "type": "boolean" }"""));
        Assert.True(Holds("name", """{ "type": "string" }"""));

        // How many items have given fields: the booking found by the id the reply gave, exactly once or not.
        Assert.True(Holds("bookings", """{ "type": "array", "where": { "id": "b-1" }, "count": 1 }"""));
        Assert.False(Holds("bookings", """{ "type": "array", "where": { "id": { "captured": "id" } }, "count": 1 }"""));   // kept twice
        Assert.True(Holds("bookings", """{ "type": "array", "where": { "id": { "captured": "id" } }, "count": 2 }"""));
        Assert.True(Holds("bookings", """{ "type": "array", "where": { "id": "b-2", "n": { "captured": "n" } }, "count": 1 }"""));
        Assert.True(Holds("bookings", """{ "type": "array", "where": { "id": "b-9" }, "count": 0 }"""));
        Assert.True(Holds("booking.id", """{ "captured": "id" }"""));
        Assert.False(Holds("booking.id", """{ "captured": "other" }"""));
        Assert.Equal(["string", "number", "boolean", "null", "object", "array"], AppExpect.Types);
    }

    [Fact]
    public void A_scenario_of_a_newer_version_with_a_property_twice_or_with_a_value_left_out_is_refused_before_anything_else()
    {
        foreach (var (file, _, problem) in FactFixtures.Refused().Where(r => r.Record == AppSpec.Record))
            Assert.Equal((file, problem), (file, Refused(AppActions.Read(FactFixtures.Text(file)))));
        Assert.Equal(FactProblem.Newer, Code(Http(n => { n["schema"] = 2; Step(n, 1)["selector"] = "#count"; })));   // newer, whatever else it holds
        Assert.Equal(FactProblem.Version, Code(Http(n => n["schema"] = 0)));
        Assert.Equal(FactProblem.Missing, Code(Http(n => n.Remove("schema"))));
        Assert.Equal(FactProblem.Missing, Code(Http(n => n.Remove("fixture"))));
        Assert.Equal(FactProblem.Duplicate, Refused(AppActions.Read(PlansScenario.Replace("\"driver\": \"http\",", "\"driver\": \"http\", \"driver\": \"shell\","))));
        Assert.Equal(FactProblem.NotJson, Refused(AppActions.Read("[]")));
        Assert.Equal(FactProblem.NotJson, Refused(AppActions.Read(null)));
        Assert.Equal(FactProblem.Invalid, Code(Http(n => Step(n, 1)["id"] = "contained")));      // two steps under one name
        Assert.Equal(FactProblem.Invalid, Code(Http(n => n["id"] = "booking overlap")));         // not a name
        Assert.Equal(FactProblem.Invalid, Code(Http(n => n["timeoutSeconds"] = 3601)));
        Assert.Equal(FactProblem.Invalid, Code(Http(n => Step(n, 0)["body"]!["note"] = new string('a', 5000))));   // more than a step holds
    }
}
