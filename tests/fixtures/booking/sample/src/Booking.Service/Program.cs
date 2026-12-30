using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using BookingSample;

// The booking service: on this computer only (127.0.0.1), on the port asked for or one the system picks.
//
//   --store FOLDER            where bookings.json is kept (needed)
//   --seed NAME               puts the seed's booking in a store that has none yet (one-booking-0900-1200-utc)
//   --now TIME                the time it is, which never moves (2030-01-01T00:00:00Z when not given)
//   --port NUMBER             the port to listen on (0, the system's choice, when not given)
//   --port-file FILE          where to write, once listening, the address, the port, this process's id and --instance:
//                             a new file in the store's folder, never one that is there already
//   --instance TEXT           said back by GET /health, so whoever started this can tell it from another that answers
//   --stop-on-stdin-close     stop when standard input ends (how the program that started this one stops it)
//
// Once listening it writes one line to standard output: "booking-service listening http://127.0.0.1:PORT".
//
// It answers only what is asked of 127.0.0.1:PORT by that name, takes a booking only as application/json, and
// refuses a request that says it comes from a page that isn't its own (an Origin other than http://127.0.0.1:PORT).
// A page open in a browser on this computer, from anywhere else, can neither read the bookings nor make one.

string? Value(string name)
{
    var at = Array.IndexOf(args, name);
    return at >= 0 && at + 1 < args.Length ? args[at + 1] : null;
}

int Refuse(string why)
{
    Console.Error.WriteLine("booking-service: " + why);
    return 2;
}

if (Value("--store") is not { } folder) return Refuse("--store FOLDER is needed");
var now = SampleClock.Default;
if (Value("--now") is { } given && !Times.TryRead(given, out now)) return Refuse("--now isn't a UTC time like 2030-01-01T00:00:00Z");
if (!int.TryParse(Value("--port") ?? "0", out var port) || port is < 0 or > 65535) return Refuse("--port isn't a port number");
var instance = Value("--instance") ?? "";
var portFile = Value("--port-file");
if (portFile != null && OwnFiles.Refusal(folder, portFile) is { } why) return Refuse("--port-file: " + why);

var store = new BookingStore(Path.GetFullPath(folder), now);
try
{
    if (Value("--seed") is { } seed) store.Seed(seed);
}
catch (ArgumentException ex)
{
    return Refuse(ex.Message);
}

var builder = WebApplication.CreateSlimBuilder();
builder.Logging.ClearProviders();   // standard output carries the one line below and nothing else
builder.WebHost.ConfigureKestrel(kestrel =>
{
    kestrel.Listen(IPAddress.Loopback, port);
    kestrel.Limits.MaxRequestBodySize = 16 * 1024;
});
var app = builder.Build();

static object Shown(Booking b) => new { id = b.Id, start = Times.Text(b.Start), end = Times.Text(b.End) };

// Nothing here is to be kept by a browser: a page that is opened again asks again. And nothing is answered that
// wasn't asked of this address by its own name, or that a page from somewhere else asked.
app.Use(async (context, next) =>
{
    context.Response.Headers.CacheControl = "no-store";
    var own = "127.0.0.1:" + context.Connection.LocalPort;
    var origin = context.Request.Headers.Origin;
    if (context.Request.Host.Value != own)
    {
        context.Response.StatusCode = 400;
        await context.Response.WriteAsJsonAsync(new { code = "wrongHost", message = "This service answers only as " + own + "." });
    }
    else if (origin.Count > 0 && (origin.Count > 1 || origin[0] != "http://" + own))
    {
        context.Response.StatusCode = 403;
        await context.Response.WriteAsJsonAsync(new { code = "wrongOrigin", message = "This service answers only its own page." });
    }
    else await next(context);
});

app.MapGet("/", () =>
{
    using var page = new StreamReader(typeof(Program).Assembly.GetManifestResourceStream("index.html")!);
    return Results.Content(page.ReadToEnd(), "text/html; charset=utf-8");
});

app.MapGet("/health", () => Results.Json(new { status = "ok", instance, pid = Environment.ProcessId, now = Times.Text(now) }));

app.MapGet("/bookings", () =>
{
    var all = store.All();
    return Results.Json(new { count = all.Count, bookings = all.Select(Shown) });
});

app.MapGet("/bookings/{id}", (string id) =>
    store.All().FirstOrDefault(b => b.Id == id) is { } found
        ? Results.Json(Shown(found))
        : Results.Json(new { code = "notFound", message = "There is no booking with that id." }, statusCode: 404));

app.MapPost("/bookings", async (HttpRequest request) =>
{
    static IResult Invalid(string message) => Results.Json(new { code = "invalid", message }, statusCode: 400);

    if (!MediaTypeHeaderValue.TryParse(request.ContentType, out var type) || !string.Equals(type.MediaType, "application/json", StringComparison.OrdinalIgnoreCase))
        return Results.Json(new { code = "notJson", message = "A booking is asked for as application/json." }, statusCode: 415);

    DateTimeOffset start, end;
    try
    {
        using var body = await JsonDocument.ParseAsync(request.Body);
        static string? Text(JsonElement of, string name) =>
            of.ValueKind == JsonValueKind.Object && of.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        if (!Times.TryRead(Text(body.RootElement, "start"), out start) || !Times.TryRead(Text(body.RootElement, "end"), out end)) return Invalid(Times.Needed);
    }
    catch (JsonException)
    {
        return Invalid(Times.Needed);
    }

    var answer = store.Add(start, end);
    return answer.Outcome switch
    {
        Outcome.Booked => Results.Json(Shown(answer.Booking!), statusCode: 201),
        Outcome.Overlap => Results.Json(new { code = "overlap", message = answer.Message }, statusCode: 409),
        _ => Invalid(answer.Message),
    };
});

try
{
    await app.StartAsync();
}
catch (IOException ex)
{
    Console.Error.WriteLine("booking-service: couldn't listen on port " + port + ": " + ex.Message);
    return 3;
}

var address = app.Urls.Single();
if (portFile != null)
    try
    {
        // Whole or not there, and never over a file that is: written beside it and moved into place.
        OwnFiles.WriteNew(portFile, JsonSerializer.Serialize(new { url = address, port = new Uri(address).Port, pid = Environment.ProcessId, instance }));
    }
    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
    {
        await app.StopAsync();
        return Refuse("--port-file: " + ex.Message);
    }
Console.Out.WriteLine("booking-service listening " + address);
Console.Out.Flush();

if (args.Contains("--stop-on-stdin-close"))
    _ = Task.Run(() =>
    {
        while (Console.In.ReadLine() != null) { }
        app.Lifetime.StopApplication();
    });

await app.WaitForShutdownAsync();
return 0;
