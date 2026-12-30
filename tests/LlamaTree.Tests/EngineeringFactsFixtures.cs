using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering.ApplicationTests;
using LlamaTree.Teams.Engineering.Facts;
using LlamaTree.Teams.Engineering.PullRequests;

namespace LlamaTree.Tests;

/// <summary>
/// The one set of files every test of pull request and running-application facts reads (tests/fixtures/engineering-facts),
/// where they lie: nothing is copied beside the tests.
/// </summary>
internal static class FactFixtures
{
    /// <summary>The set as the first version of each record writes it.</summary>
    public const string Set = "v1";

    public static string Folder([CallerFilePath] string here = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "fixtures", "engineering-facts", Set));

    public static string Text(string file) => File.ReadAllText(Path.Combine(Folder(), file.Replace('/', Path.DirectorySeparatorChar)));

    /// <summary>The file as something a test can change one thing in.</summary>
    public static JsonObject Node(string file) => JsonNode.Parse(Text(file))!.AsObject();

    public const string BookingSpec = "app-spec.booking-overlap.json", PinnedSpec = "app-spec.booking-overlap.pinned.json", FailedEvidence = "app-evidence.booking-overlap.failed.json",
        ConfirmedLink = "pr-link.confirmed.json", PendingLink = "pr-link.pending.json", RedSnapshot = "pr-snapshot.red.json", Repair = "repair-intent.reserved.json", Push = "action-intent.push.prepared.json";

    /// <summary>Every file the set lists, with the record it holds and the fingerprint it must come to.</summary>
    public static IReadOnlyList<(string File, string Record, string Fingerprint)> Listed() =>
        [.. Node("fixtures.json")["fixtures"]!.AsArray().Select(f => ((string)f!["file"]!, (string)f["record"]!, (string)f["fingerprint"]!))];

    /// <summary>Every file the set says must not be read, with the problem it must be refused for.</summary>
    public static IReadOnlyList<(string File, string Record, string Problem)> Refused() =>
        [.. Node("fixtures.json")["refused"]!.AsArray().Select(f => ((string)f!["file"]!, (string)f["record"]!, (string)f["problem"]!))];

    /// <summary>
    /// What reading <paramref name="json"/> as <paramref name="record"/> comes to: its fingerprint and what it writes
    /// again, or the problem it was refused for and why.
    /// </summary>
    public static (string? Fingerprint, string? Written, string? Problem, string? Why) Read(string record, string json)
    {
        static (string?, string?, string?, string?) Said<T>(FactRead<T> read, Func<T, string> fingerprint, Func<T, JsonObject> write) where T : class =>
            read.Value is { } v ? (fingerprint(v), write(v).ToJsonString(), null, null) : (null, null, read.Problem, read.Why);
        return record switch
        {
            PrLink.Record => Said(PrLink.Read(json), x => x.Fingerprint, x => x.ToJson()),
            PrSnapshot.Record => Said(PrSnapshot.Read(json), x => x.Fingerprint, x => x.ToJson()),
            RepairIntent.Record => Said(RepairIntent.Read(json), x => x.Fingerprint, x => x.ToJson()),
            ActionIntent.Record => Said(ActionIntent.Read(json), x => x.Fingerprint, x => x.ToJson()),
            AppSpec.Record => Said(AppSpec.Read(json), x => x.Digest, x => x.ToJson()),
            AppEvidence.Record => Said(AppEvidence.Read(json), x => x.Fingerprint, x => x.ToJson()),
            _ => throw new ArgumentException("No record is called " + record, nameof(record)),
        };
    }

    public static PrLink Link(string file = ConfirmedLink) => Whole(PrLink.Read(Text(file)));
    public static PrSnapshot Snapshot() => Whole(PrSnapshot.Read(Text(RedSnapshot)));
    public static RepairIntent Intent() => Whole(RepairIntent.Read(Text(Repair)));
    public const string Draft = "action-intent.create-draft.prepared.json";
    public static ActionIntent PushIntent() => Whole(ActionIntent.Read(Text(Push)));
    public static AppSpec Spec(string file = BookingSpec) => Whole(AppSpec.Read(Text(file)));
    public static AppEvidence Evidence() => Whole(AppEvidence.Read(Text(FailedEvidence)));

    /// <summary>What was read, or the test fails with why it wasn't.</summary>
    public static T Whole<T>(FactRead<T> read) where T : class
    {
        Assert.True(read.Value != null, read.Problem + ": " + read.Why);
        return read.Value!;
    }

    /// <summary>The problem a reading was refused for, or the test fails: with why, which must be said in words.</summary>
    public static string RefusedFor<T>(FactRead<T> read) where T : class
    {
        Assert.Null(read.Value);
        Assert.False(string.IsNullOrWhiteSpace(read.Why));
        return read.Problem!;
    }
}
