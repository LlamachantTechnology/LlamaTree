using System.Text;
using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.ApplicationTests;
using LlamaTree.Teams.Engineering.Facts;
using LlamaTree.Teams.Engineering.Journal;
using static LlamaTree.Tests.AppJudging;
using static LlamaTree.Tests.AppKeeping;

namespace LlamaTree.Tests;

/// <summary>
/// What is kept of a run's goes at its scenarios: under ids of the host's making, of five kinds and no other, each
/// held to what it is by its contents, staged and then kept so that a stop leaves nothing named that is not there,
/// counted against what a go and a run may have, read only for its own run and only as it was kept, with what is
/// secret taken out of everything but the evidence record, which is never given out.
/// </summary>
public class EngineeringApplicationArtifactsTests
{
    private static readonly AppActor Person = AppSpecs.Owner;

    private static AppArtifact Keep(AppArtifacts store, AppArtifactOffer offer) => Kept(store.Keep(offer));

    private static IReadOnlyList<AppArtifactState> All(AppArtifacts store) => Kept(store.List(Run));

    // ---------------------------------------------------------------- kinds, ids and what is kept

    [Fact]
    public void The_kinds_are_a_fixed_list_each_with_one_media_type_and_nothing_else_is_kept()
    {
        Assert.Equal(["evidence", "trace", "console", "screenshot", "crash"], AppArtifactKind.All);
        Assert.Equal(["application/json", "application/json", "text/plain; charset=utf-8", "image/png", "text/plain; charset=utf-8"], AppArtifactKind.All.Select(AppArtifactKind.MediaType));
        Assert.Equal([true, true, false, false, false], AppArtifactKind.All.Select(AppArtifactKind.Required));
        using var place = new Place();
        foreach (var kind in new[] { "video", "archive", "html", "Evidence", "", "screenshot.png", "../console" })
            Assert.Equal(AppArtifactRefused.UnknownKind, No(place.Store().Stage(new AppArtifactOffer(kind, Go, Scenario, Utf8("x")))));
        Assert.False(Directory.Exists(place.Root()), "A refusal wrote something.");
    }

    [Fact]
    public void An_evidence_record_is_kept_raw_under_an_id_the_host_made_and_reads_back_as_it_was()
    {
        using var place = new Place();
        var store = place.Store();
        var bytes = EvidenceBytes(Go, null, (Code, $"\"{Issued}\""));
        var kept = Keep(store, new AppArtifactOffer(AppArtifactKind.Evidence, Go, Scenario, bytes) { Labels = new AppArtifactLabels(FileName: "../../evidence.json") });

        Assert.True(AppArtifacts.IsId(kept.Id));
        Assert.DoesNotContain("evidence", kept.Id);
        Assert.Equal((AppArtifactKind.Evidence, AppArtifactKind.Json, AppRedaction.Raw, true, true, (DateTime?)null), (kept.Kind, kept.MediaType, kept.Redaction, kept.Required, kept.Complete, kept.Expires));
        Assert.Equal((bytes.LongLength, Start, Go, Scenario), (kept.Bytes, kept.Created, kept.Invocation, kept.Scenario));
        Assert.Equal("sha256:" + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes)), kept.Digest);
        // The judge needs the value itself: it is there, in the one file, and nowhere else.
        Assert.Equal(bytes, Kept(store.Read(Ref(kept))).Bytes);
        Assert.Contains(Issued, Text(File.ReadAllBytes(place.KeptFile(kept.Id))));
        Assert.DoesNotContain(Marker, File.ReadAllText(place.Index()));
        // And it is given to nobody: not by the person's own export either.
        Assert.Equal(AppArtifactRefused.RawNotExported, No(store.Export(Person, Ref(kept))));
        var read = Kept(store.Observation(Run, Go, Scenario));
        Assert.Equal(AppDeliveredState.Evidence, read.State);
        Assert.Equal($"\"{Issued}\"", read.Observation!.Evidence!.Assertions.Single(a => a.Step + "/" + a.Id == Code).Actual);
    }

    [Fact]
    public void Two_ids_are_never_alike_and_none_is_made_from_anything_that_was_given()
    {
        using var place = new Place();
        var store = place.Store();
        var ids = Enumerable.Range(0, 20).Select(i => Kept(store.Stage(Console("line " + i, "go-" + i) with { Labels = new AppArtifactLabels(FileName: "console.txt") })).Id).ToList();
        Assert.Equal(20, ids.Distinct().Count());
        Assert.All(ids, id => Assert.True(AppArtifacts.IsId(id)));
    }

    [Fact]
    public void Evidence_of_another_run_of_another_go_or_of_another_scenario_is_not_kept()
    {
        using var place = new Place();
        var store = place.Store();
        var other = Utf8((Seen(Feature, Candidate(), Go) with { RunId = "run2" }).ToJson().ToJsonString());
        Assert.Equal(AppArtifactRefused.NotThisRuns, No(store.Keep(new AppArtifactOffer(AppArtifactKind.Evidence, Go, Scenario, other))));
        Assert.Equal(AppArtifactRefused.NotAsDeclared, No(store.Keep(new AppArtifactOffer(AppArtifactKind.Evidence, "go-2", Scenario, EvidenceBytes()))));
        Assert.Equal(AppArtifactRefused.NotAsDeclared, No(store.Keep(new AppArtifactOffer(AppArtifactKind.Evidence, Go, "another.scenario", EvidenceBytes()))));
        // What is no evidence, and evidence said to be cut: a cut record is no record.
        Assert.Equal(AppArtifactRefused.NotAsDeclared, No(store.Keep(new AppArtifactOffer(AppArtifactKind.Evidence, Go, Scenario, Utf8("{\"schema\":1,\"verdict\":\"passed\"}")))));
        Assert.Equal(AppArtifactRefused.NotAsDeclared, No(store.Keep(Evidence() with { CutFrom = 1 << 22 })));
        Assert.Equal(AppArtifactRefused.Invalid, No(store.Keep(new AppArtifactOffer(AppArtifactKind.Console, "go 1", Scenario, Utf8("x")))));
        Assert.Equal(AppArtifactRefused.Invalid, No(store.Keep(new AppArtifactOffer(AppArtifactKind.Console, Go, "../scenario", Utf8("x")))));
        Assert.Equal(AppArtifactRefused.Empty, No(store.Keep(Console(""))));
        Assert.Empty(All(store));
    }

    // ---------------------------------------------------------------- what is taken out

    /// <summary>What an application prints: every seeded secret in it, in the forms they come in.</summary>
    private static readonly string Printed = string.Join("\n",
        "info: Booking.Api[0] starting on SEEDED-HOST",
        "> POST /bookings HTTP/1.1",
        $"> Authorization: Bearer {Signed}",
        $"> Cookie: sessionid={CookieValue}; theme=dark",
        $"< Set-Cookie: sessionid={CookieValue}; Path=/; HttpOnly",
        $"fail: GET https://app.example/reset?token={QueryToken}&lang=en answered 500",
        $"{{\"error\":\"invalid_grant\",\"password\":\"{Password}\",\"detail\":\"key {Issued} was refused\"}}",
        $"warn: connecting as postgres://booking:{Password}@db.internal:5432/bookings",
        $"dbug: api_key={Issued}",
        $"dbug: reading settings from {HomePath}\\settings.json and {UnixHome}/settings.json",
        "info: 3 bookings read");

    [Fact]
    public void What_was_printed_is_kept_with_every_seeded_secret_taken_out_and_says_so()
    {
        using var place = new Place();
        var store = place.Store();
        // Every seeded secret: what an application prints, and after it every shape of the table of what the pass finds, one after another in the one text. (The key whose last line never comes is last: it takes what follows it with it.)
        var table = EngineeringApplicationArtifactsPassTests.Found().Select(row => (What: (string)row[0], Text: (string)row[1], Gone: (string[])row[2])).OrderBy(row => row.What.Contains("never comes") ? 1 : 0).ToList();
        Assert.InRange(table.Count, 25, 1000);
        var kept = Keep(store, Console(Printed + "\n" + string.Join("\n", table.Select(row => row.Text))));
        var all = Text(Kept(store.Read(Ref(kept))).Bytes);
        foreach (var (what, _, gone) in table)
            foreach (var needle in gone) Assert.False(all.Contains(needle, StringComparison.Ordinal), $"{what}: \"{needle}\" stands in what was printed.");
        Assert.Equal((AppRedaction.Redacted, AppArtifactKind.Text, false, true), (kept.Redaction, kept.MediaType, kept.Required, kept.Complete));
        Assert.Equal(Start + TimeSpan.FromDays(AppArtifactLimits.ConsoleDays), kept.Expires);
        var text = Text(Kept(store.Read(Ref(kept))).Bytes);
        Assert.DoesNotContain(Marker, text);
        Assert.DoesNotContain(Account, text);
        Assert.Contains(AppArtifactText.Mark, text);
        // What is no secret is still there to read.
        Assert.Contains("> POST /bookings HTTP/1.1", text);
        Assert.Contains("info: 3 bookings read", text);
        Assert.Contains("invalid_grant", text);
        Assert.Contains("lang=en", text);
        // Nothing of it is anywhere on the disk: it was taken out before it was written, and the export is the same bytes.
        Assert.All(Files(place.Root()), f => Assert.DoesNotContain(Marker, f.Text));
        Assert.Equal(text, Text(Kept(store.Export(Person, Ref(kept))).Bytes));
    }

    [Fact]
    public void What_was_said_of_a_crash_is_kept_without_whose_folder_it_was_in()
    {
        using var place = new Place();
        var store = place.Store();
        var kept = Keep(store, Crash($"Unhandled exception. System.IO.FileNotFoundException: Could not find file '{HomePath}\\bookings.db'.\n   at Booking.Store.Open(String path) in {UnixHome}/src/Store.cs:line 41\n   password={Password}\n"));
        var text = Text(Kept(store.Read(Ref(kept))).Bytes);
        Assert.DoesNotContain(Marker, text);
        Assert.DoesNotContain(Account, text);
        Assert.Contains("System.IO.FileNotFoundException", text);
        Assert.Contains(@"C:\Users\<user>\AppData", text);
        Assert.Contains("/home/<user>/", text);
        Assert.Contains("Store.cs:line 41", text);
    }

    [Fact]
    public void A_title_an_address_a_file_name_and_a_sample_name_are_kept_as_display_text_with_nothing_secret_and_nothing_that_acts()
    {
        using var place = new Place();
        var store = place.Store();
        Kept(store.AllowCapture(Person));
        var labels = new AppArtifactLabels($"Reset password \u202E{Issued}\nsecond line", $"https://admin:{Password}@app.example/reset?token={QueryToken}&step=2", HomePath + @"\shot-" + Issued + ".png", "sample of " + MachineUser + " " + Signed);
        var kept = Keep(store, Shot() with { Labels = labels });
        foreach (var label in new[] { kept.Labels.Title, kept.Labels.Url, kept.Labels.FileName, kept.Labels.Sample })
        {
            Assert.NotNull(label);
            Assert.DoesNotContain(Marker, label);
            Assert.DoesNotContain(Account, label);
            Assert.DoesNotContain(MachineUser, label);
            Assert.DoesNotContain('\n', label);
            Assert.DoesNotContain('\u202E', label);
            Assert.True(label!.Length <= AppArtifactText.MaxLabel);
        }
        Assert.Contains("\\u202E", kept.Labels.Title);
        Assert.Contains("step=2", kept.Labels.Url);
        Assert.Contains("app.example/reset", kept.Labels.Url);
        Assert.DoesNotContain(Marker, File.ReadAllText(place.Index()));
        Assert.DoesNotContain(Account, File.ReadAllText(place.Index()));
        // A name is never where anything is kept: the one file is under the id.
        Assert.Equal([kept.Id + AppArtifacts.KeptEnding], Directory.GetFiles(Path.Combine(place.Root(), AppArtifacts.KeptFolder)).Select(Path.GetFileName));
    }

    [Fact]
    public void A_trace_is_kept_with_what_the_application_said_in_it_through_the_pass()
    {
        using var place = new Place();
        var store = place.Store();
        Keep(store, Evidence());
        var kept = Keep(store, Trace(TraceOf($"the application answered: token {Issued} expired for {HomePath}")));
        Assert.Equal((AppRedaction.Redacted, AppArtifactKind.Json, true, (DateTime?)null), (kept.Redaction, kept.MediaType, kept.Required, kept.Expires));
        var text = Text(Kept(store.Read(Ref(kept))).Bytes);
        Assert.DoesNotContain(Marker, text);
        Assert.DoesNotContain(Account, text);
        var read = JsonNode.Parse(text)!;
        Assert.Equal("POST", (string)read["exchanges"]![0]!["method"]!);
        Assert.Equal(201, (int)read["exchanges"]![0]!["status"]!);
    }

    [Fact]
    public void The_values_the_scenario_itself_sends_as_secrets_are_taken_out_wherever_they_stand_again()
    {
        using var place = new Place();
        var spec = Pinned(s => s["steps"]![0]!["body"]!["password"] = "plain words here").Spec;
        Assert.Contains("plain words here", AppArtifactText.Secrets(spec));
        var kept = Keep(place.Store(), Console("the form was sent with plain words here in it\nand nothing else") with { Spec = spec });
        Assert.Equal($"the form was sent with {AppArtifactText.Mark} in it\nand nothing else", Text(Kept(place.Store().Read(Ref(kept))).Bytes));
    }

    [Fact]
    public void A_detector_that_fails_or_still_sees_a_credential_leaves_the_line_out_and_never_calls_it_clean()
    {
        var before = AppArtifactText.DetectorInTests.Value;
        try
        {
            AppArtifactText.DetectorInTests.Value = text => text.Contains("boom") ? throw new InvalidOperationException("the detector failed") : text.Contains("flagged");
            var passed = AppArtifactText.Redact("an ordinary line\nthis one goes boom\nthis one is flagged\nthe last line", machine: Machine);
            Assert.Equal($"an ordinary line\n{AppArtifactText.LeftOut}\n{AppArtifactText.LeftOut}\nthe last line", passed.Text);
            Assert.Equal(2, passed.LinesLeftOut);
            Assert.Equal(AppArtifactText.LeftOut, AppArtifactText.Label("it goes boom", machine: Machine));
        }
        finally { AppArtifactText.DetectorInTests.Value = before; }
    }

    [Fact]
    public void A_text_that_went_through_the_pass_comes_out_the_same_when_it_goes_through_again()
    {
        var once = AppArtifactText.Redact(Printed, machine: Machine).Text;
        Assert.Equal(once, AppArtifactText.Redact(once, machine: Machine).Text);
        var random = new Random(20310304);
        var pieces = new[] { "password", "=", ": ", "\"", "token", Issued, "C:\\Users\\ada\\x", "/home/ada/x", "(not shown #1, 7 characters)", AppArtifactText.Mark, "{", "}", "[", "]", "?", "&", " ", "\\", "\u202E", "\u200B", "é", "😀", "\uD83D", "Bearer ", "https://a:b@c/d", "`", "<", ">", "cookie", ",", "Z9" };
        for (var i = 0; i < 400; i++)
        {
            var text = string.Concat(Enumerable.Range(0, random.Next(1, 14)).Select(_ => pieces[random.Next(pieces.Length)]));
            var label = AppArtifactText.Label(text, 120, machine: Machine)!;
            Assert.True(label.Length <= 120, text);
            Assert.True(label == AppArtifactText.Label(label, 120, machine: Machine), $"Shown twice, it is not the same: {System.Text.Json.JsonSerializer.Serialize(text)} gave {System.Text.Json.JsonSerializer.Serialize(label)} and then {System.Text.Json.JsonSerializer.Serialize(AppArtifactText.Label(label, 120, machine: Machine))}");
            Assert.DoesNotContain(Issued, label);
        }
    }

    // ---------------------------------------------------------------- pictures

    [Fact]
    public void A_picture_is_kept_only_where_masking_was_on_and_the_person_allowed_pictures_for_the_run()
    {
        using var place = new Place();
        var store = place.Store();
        Assert.Equal(AppArtifactRefused.CaptureDisabled, No(store.Keep(Shot())));
        // Only the person allows it: not a worker, not LlamaTree itself, and nobody at no control.
        foreach (var other in new[] { AppSpecs.Writer, AppSpecs.Designer, AppSpecs.Host, AppActor.ByPerson(" ") })
            Assert.Equal(AppRefused.NotAllowed, No(store.AllowCapture(other)));
        Assert.Null(store.Capture);
        Kept(store.AllowCapture(Person));
        Assert.Equal(("a test", Start), (store.Capture!.Surface, store.Capture.At));
        Assert.Equal(AppArtifactRefused.CaptureDisabled, No(store.Keep(Shot(masked: false))));
        var kept = Keep(store, Shot());
        Assert.Equal((AppRedaction.MaskedByCapture, AppArtifactKind.Png, false), (kept.Redaction, kept.MediaType, kept.Required));
        Assert.Equal(Start + TimeSpan.FromDays(AppArtifactLimits.ScreenshotDays), kept.Expires);
        Assert.Equal(Png(), Kept(store.Export(Person, Ref(kept))).Bytes);
        // Taken back: nothing more is kept, also what was staged while it was allowed; what is kept stays.
        var staged = Kept(store.Stage(Shot(Png(5, 5), "go-2")));
        Kept(store.AllowCapture(Person, allowed: false));
        Assert.Equal(AppArtifactRefused.CaptureDisabled, No(store.Finalize(staged)));
        Assert.Equal(AppArtifactRefused.CaptureDisabled, No(store.Keep(Shot(Png(6, 6), "go-3"))));
        Assert.Equal(AppPresence.Present, Assert.Single(All(store)).Presence);
    }

    public static TheoryData<string, byte[]> Lying() => new()
    {
        { "a zip", [(byte)'P', (byte)'K', 3, 4, 20, 0, 0, 0, 8, 0] },
        { "an empty zip", [(byte)'P', (byte)'K', 5, 6, 0, 0, 0, 0] },
        { "a Windows program", [(byte)'M', (byte)'Z', 0x90, 0, 3, 0, 0, 0, 4, 0, 0, 0, 0xFF, 0xFF, 0, 0] },
        { "an ELF program", [0x7F, (byte)'E', (byte)'L', (byte)'F', 2, 1, 1, 0] },
        { "a Mach-O program", [0xCF, 0xFA, 0xED, 0xFE, 7, 0, 0, 1] },
        { "a Java class", [0xCA, 0xFE, 0xBA, 0xBE, 0, 0, 0, 52] },
        { "gzip", [0x1F, 0x8B, 8, 0, 0, 0, 0, 0] },
        { "a PDF", Utf8("%PDF-1.7\n1 0 obj\n") },
        { "a page", Utf8("<!DOCTYPE html><html><body onload=\"fetch('http://evil.example')\">hello</body></html>") },
        { "a page after blanks and a mark", [0xEF, 0xBB, 0xBF, .. Utf8("\r\n  <HTML><script>alert(1)</script></HTML>")] },
        { "a script tag", Utf8("<script src=\"http://evil.example/x.js\"></script>") },
        { "an SVG", Utf8("<svg xmlns=\"http://www.w3.org/2000/svg\" onload=\"alert(1)\"><text>hi</text></svg>") },
        { "XML", Utf8("<?xml version=\"1.0\"?><!DOCTYPE svg [<!ENTITY x SYSTEM \"file:///etc/passwd\">]><svg>&x;</svg>") },
        { "a shell script", Utf8("#!/bin/sh\nrm -rf ~\n") },
        { "PHP", Utf8("<?php system($_GET['c']); ?>") },
    };

    [Theory]
    [MemberData(nameof(Lying))]
    public void What_is_an_archive_a_program_a_script_or_markup_is_refused_whatever_it_is_called(string what, byte[] bytes)
    {
        using var place = new Place();
        var store = place.Store();
        Kept(store.AllowCapture(Person));
        foreach (var kind in AppArtifactKind.All)
            Assert.True(AppArtifactRefused.ActiveContent == No(store.Keep(new AppArtifactOffer(kind, Go, Scenario, bytes) { MaskedAtCapture = true, Labels = new AppArtifactLabels(FileName: "screenshot.png") })), $"{what} was kept as {kind}.");
        Assert.Empty(All(store));
        Assert.False(Directory.Exists(Path.Combine(place.Root(), AppArtifacts.StagingFolder)) && Directory.EnumerateFileSystemEntries(Path.Combine(place.Root(), AppArtifacts.StagingFolder)).Any(), "Something refused was written.");
    }

    public static TheoryData<string, byte[]> NoPictures() => new()
    {
        { "something after its end", Png(tail: Utf8("<script>alert(1)</script>")) },
        { "a zip after its end", Png(tail: [(byte)'P', (byte)'K', 3, 4]) },
        { "a width no window has", Png(width: 1_000_000) },
        { "a height no window has", Png(height: 0x7FFFFFFF) },
        { "more points than are kept", Png(width: 16384, height: 16384) },
        { "no width", Png(width: 0) },
        { "a title in it", Png(more: Chunk("tEXt", Utf8("Title\0" + Issued))) },
        { "a text in it", Png(more: Chunk("iTXt", Utf8("Comment\0\0\0\0\0secret"))) },
        { "the camera's own notes", Png(more: Chunk("eXIf", [0x4D, 0x4D, 0, 42])) },
        { "a chunk nobody knows", Png(more: Chunk("zzZz", [1, 2, 3])) },
        { "a check value that is wrong", [.. PngHead, .. Header(4, 3), .. Chunk("IDAT", [1, 2, 3], check: 7), .. Chunk("IEND", [])] },
        { "no data", [.. PngHead, .. Header(4, 3), .. Chunk("IEND", [])] },
        { "no end", [.. PngHead, .. Header(4, 3), .. Chunk("IDAT", [1, 2, 3])] },
        { "a header that is not first", [.. PngHead, .. Chunk("IDAT", [1, 2, 3]), .. Header(4, 3), .. Chunk("IEND", [])] },
        { "a chunk longer than the file", [.. PngHead, .. Header(4, 3), 0x7F, 0xFF, 0xFF, 0xFF, (byte)'I', (byte)'D', (byte)'A', (byte)'T', 1, 2, 3, 4] },
        { "half of one", Png()[..40] },
        { "a JPEG", [0xFF, 0xD8, 0xFF, 0xE0, 0, 16, (byte)'J', (byte)'F', (byte)'I', (byte)'F', 0] },
        { "a GIF", Utf8("GIF89a\u0001\u0001") },
        { "words", Utf8("this is a picture, honestly") },
    };

    [Theory]
    [MemberData(nameof(NoPictures))]
    public void A_picture_is_a_PNG_from_its_first_byte_to_its_last_or_is_not_kept(string what, byte[] bytes)
    {
        using var place = new Place();
        var store = place.Store();
        Kept(store.AllowCapture(Person));
        Assert.True(AppArtifactRefused.NotAsDeclared == No(store.Keep(Shot(bytes))), $"A picture with {what} was kept.");
        Assert.Null(AppArtifactSniff.NotPng(Png()));
        Assert.Null(AppArtifactSniff.NotPng(Png(width: 16384, height: 4096, more: Chunk("pHYs", [0, 0, 0x0E, 0xC4, 0, 0, 0x0E, 0xC4, 1]))));
    }

    [Fact]
    public void A_text_is_UTF8_with_no_NUL_and_a_trace_is_one_JSON_object()
    {
        using var place = new Place();
        var store = place.Store();
        foreach (var bytes in new byte[][] { [(byte)'a', 0, (byte)'b'], [0xC3, 0x28], [0xFF, 0xFE, (byte)'a', 0], [(byte)'a', 0xE2, 0x82] })
        {
            Assert.Equal(AppArtifactRefused.NotAsDeclared, No(store.Keep(new AppArtifactOffer(AppArtifactKind.Console, Go, Scenario, bytes))));
            Assert.Equal(AppArtifactRefused.NotAsDeclared, No(store.Keep(new AppArtifactOffer(AppArtifactKind.Crash, Go, Scenario, bytes))));
            Assert.Equal(AppArtifactRefused.NotAsDeclared, No(store.Keep(new AppArtifactOffer(AppArtifactKind.Trace, Go, Scenario, bytes))));
        }
        foreach (var text in new[] { "[1,2]", "\"words\"", "{\"a\":1}{\"b\":2}", "{\"a\":", "not json", "{" + string.Concat(Enumerable.Repeat("\"a\":{", 80)) + string.Concat(Enumerable.Repeat("}", 81)) })
            Assert.Equal(AppArtifactRefused.NotAsDeclared, No(store.Keep(new AppArtifactOffer(AppArtifactKind.Trace, Go, Scenario, Utf8(text)))));
        // A line that mentions a tag, or begins with two letters a program begins with, is a text.
        Keep(store, Console("MZ is how the zone file begins\nand <html> is mentioned here"));
        Assert.Single(All(store));
    }

    // ---------------------------------------------------------------- how much is kept

    private static readonly AppArtifactLimits Small = new() { ConsoleBytes = 64, GoOptionalCount = 4, GoOptionalBytes = 4000, OptionalCount = 6, OptionalBytes = 6000, RequiredCount = 4, RequiredBytes = 64 * 1024 };

    [Fact]
    public void A_go_has_no_more_of_one_kind_than_a_go_may_and_no_more_beside_its_records_in_all()
    {
        using var place = new Place();
        var store = place.Store(limits: Small);
        Kept(store.AllowCapture(Person));
        Keep(store, Console("first"));
        Keep(store, Console("second"));
        Assert.Equal(AppArtifactRefused.QuotaKind, No(store.Keep(Console("third"))));
        Keep(store, Crash("it fell over"));
        Assert.Equal(AppArtifactRefused.QuotaKind, No(store.Keep(Crash("it fell over again"))));
        Keep(store, Shot(Png(1, 1)));
        // Four things beside its records, whatever kind the fifth is.
        Assert.Equal(AppArtifactRefused.QuotaInvocation, No(store.Keep(Shot(Png(2, 2)))));
        // And in bytes: another go, with room for things and not for this much.
        Keep(store, Shot(Png(3, 3, fill: 3000), "go-2"));
        Assert.Equal(AppArtifactRefused.QuotaInvocation, No(store.Keep(Shot(Png(4, 4, fill: 3000), "go-2"))));
        Assert.Equal(5, All(store).Count);
        Assert.Empty(Directory.GetFiles(Path.Combine(place.Root(), AppArtifacts.StagingFolder)));
    }

    [Fact]
    public void A_run_has_no_more_beside_its_records_than_a_run_may_and_its_records_have_room_of_their_own()
    {
        using var place = new Place();
        var store = place.Store(limits: Small);
        Kept(store.AllowCapture(Person));
        // A flood of pictures, each from a go of its own: the run takes six things and no more.
        var kept = 0;
        string? refusal = null;
        for (var i = 0; i < 40 && refusal == null; i++)
        {
            var outcome = store.Keep(Shot(Png((uint)(i + 1), 1), "flood-" + i));
            if (outcome.Value != null) kept++; else refusal = No(outcome);
        }
        Assert.Equal((6, AppArtifactRefused.QuotaRun), (kept, refusal));
        Assert.Equal(AppArtifactRefused.QuotaRun, No(store.Keep(Console("one more line", "flood-99"))));
        // The evidence record of a go, and its trace, are kept all the same: nothing optional is counted against them.
        var evidence = Keep(store, Evidence());
        var trace = Keep(store, Trace(TraceOf()));
        Assert.True(Kept(store.Proof(Run, Go)).Stands);
        Assert.Equal(8, All(store).Count);
        // The records' own room has an end too, and that is said as what it is.
        Keep(store, Evidence("go-2"));
        Keep(store, Evidence("go-3"));
        Assert.Equal(AppArtifactRefused.QuotaRun, No(store.Keep(Evidence("go-4"))));
        Assert.Equal([evidence.Id, trace.Id], Kept(store.Proof(Run, Go)).Records.Select(r => r.Artifact.Id));

        // And the other way round: the records first, as many as a run may have and more bytes than everything optional may be together or one go's may be, and what is optional still has all of its own room, for the run and for each go.
        using var second = new Place();
        var limits = Small with { OptionalBytes = 3000, GoOptionalBytes = 1000 };
        var records = second.Store(limits: limits);
        Kept(records.AllowCapture(Person));
        var held = new[] { "r-1", "r-2", "r-3", "r-4" }.Select(go => Keep(records, Evidence(go))).ToList();
        Assert.True(held.Sum(r => r.Bytes) > limits.OptionalBytes && held[0].Bytes > limits.GoOptionalBytes, "The records are too small to show anything.");
        Assert.Equal(AppArtifactRefused.QuotaRun, No(records.Keep(Evidence("r-5"))));
        // A go with a record has its four things beside it, and the fifth is refused as the go's.
        Keep(records, Console("first", "r-1"));
        Keep(records, Console("second", "r-1"));
        Keep(records, Crash("it fell over", "r-1"));
        Keep(records, Shot(Png(1, 1), "r-1"));
        Assert.Equal(AppArtifactRefused.QuotaInvocation, No(records.Keep(Shot(Png(2, 2), "r-1"))));
        // The run has its six, and the seventh is refused as the run's.
        Keep(records, Console("first", "r-2"));
        Keep(records, Console("second", "r-2"));
        Assert.Equal(AppArtifactRefused.QuotaRun, No(records.Keep(Console("first", "r-3"))));
        Assert.Equal(10, Kept(records.List(Run)).Count);
    }

    [Fact]
    public void A_run_s_optional_bytes_are_counted_and_what_was_removed_no_longer_counts_as_bytes()
    {
        using var place = new Place();
        var store = place.Store(limits: Small with { OptionalCount = 100, GoOptionalBytes = 100_000 });
        Kept(store.AllowCapture(Person));
        var first = Keep(store, Shot(Png(1, 1, fill: 2500), "a"));
        Keep(store, Shot(Png(2, 1, fill: 2500), "b"));
        Assert.Equal(AppArtifactRefused.QuotaRun, No(store.Keep(Shot(Png(3, 1, fill: 2500), "c"))));
        Kept(store.Delete(Person, Ref(first)));
        Keep(store, Shot(Png(3, 1, fill: 2500), "c"));
    }

    [Fact]
    public void A_text_longer_than_its_kind_keeps_is_kept_cut_and_never_said_to_be_complete()
    {
        using var place = new Place();
        var store = place.Store(limits: Small);
        // Sixty-four bytes are kept; the text is of characters of two bytes each, and the cut falls between two of them.
        var text = "é" + string.Concat(Enumerable.Repeat("éa", 60));
        var kept = Keep(store, Console(text));
        Assert.False(kept.Complete);
        Assert.Equal(((long?)Utf8(text).Length, (long?)Utf8(text).Length), (kept.WholeBytes, kept.OfferedBytes));
        Assert.Equal("sha256:" + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Utf8(text))), kept.WholeDigest);
        var bytes = Kept(store.Read(Ref(kept))).Bytes;
        Assert.InRange(bytes.Length, 62, 64);
        Assert.Equal(kept.Bytes, bytes.Length);
        Assert.StartsWith(Text(bytes), text);
        // One longer than is looked through at all: cut, its length said, and nothing said of what the rest came to.
        var long_ = Keep(store, Console(string.Concat(Enumerable.Repeat("a line of words\n", 200)), "go-7"));
        Assert.Equal((false, (long?)null, (long?)3200, (string?)null), (long_.Complete, long_.WholeBytes, long_.OfferedBytes, long_.WholeDigest));
        // One that came cut already says so, with how long its taker said all of it was; one that is whole says nothing of the kind.
        var cut = Keep(store, Console("the first lines only") with { CutFrom = 5000 });
        Assert.Equal((false, (long?)null, (long?)5000, (string?)null), (cut.Complete, cut.WholeBytes, cut.OfferedBytes, cut.WholeDigest));
        var whole = Keep(store, Crash("all of it", "go-6"));
        Assert.Equal((true, (long?)null, (long?)null, (string?)null), (whole.Complete, whole.WholeBytes, whole.OfferedBytes, whole.WholeDigest));
        // How long all of it was is measured as what is kept is: after the pass. What was handed over is said apart.
        var secret = $"password={Password}\n" + string.Concat(Enumerable.Repeat("a line of words\n", 8));
        var passed = Utf8(AppArtifactText.Redact(secret, machine: Machine).Text);
        var shorter = Keep(store, Console(secret, "go-8"));
        Assert.NotEqual(passed.Length, Utf8(secret).Length);
        Assert.Equal((false, (long?)passed.Length, (long?)Utf8(secret).Length, "sha256:" + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(passed))), (shorter.Complete, shorter.WholeBytes, shorter.OfferedBytes, shorter.WholeDigest));
        Assert.StartsWith(Text(Kept(store.Read(Ref(shorter))).Bytes), Text(passed));
        Assert.Equal(AppArtifactRefused.Invalid, No(store.Keep(Console("longer than it is said to have been", "go-2") with { CutFrom = 3 })));
        // A record and a picture are never kept cut: too long is refused.
        var limits = Small with { EvidenceBytes = 100, TraceBytes = 50, ScreenshotBytes = 60 };
        var strict = place.Store(limits: limits);
        Kept(strict.AllowCapture(Person));
        Assert.Equal(AppArtifactRefused.TooLarge, No(strict.Keep(Evidence("go-5"))));
        Assert.Equal(AppArtifactRefused.TooLarge, No(strict.Keep(Trace(TraceOf(), "go-5"))));
        Assert.Equal(AppArtifactRefused.TooLarge, No(strict.Keep(Shot(Png(fill: 200), "go-5"))));
        Assert.Equal(AppArtifactRefused.TooLarge, No(place.Store(limits: Small with { Offered = 10 }).Keep(Console("more than is looked at", "go-5"))));
    }

    // ---------------------------------------------------------------- nothing is replaced

    [Fact]
    public void What_is_kept_is_never_replaced_and_the_same_again_is_the_entry_there_is()
    {
        using var place = new Place();
        var store = place.Store();
        var kept = Keep(store, Evidence());
        // The same record again: the entry there is, and one file.
        Assert.Equal(kept, Keep(store, Evidence()));
        // Another record for the same go: refused, and the first is as it was.
        Assert.Equal(AppArtifactRefused.AlreadyKept, No(store.Keep(Evidence(Go, (Count, "7")))));
        Assert.Equal(EvidenceBytes(), Kept(store.Read(Ref(kept))).Bytes);
        Keep(store, Trace(TraceOf()));
        Assert.Equal(AppArtifactRefused.AlreadyKept, No(store.Keep(Trace(TraceOf("something else")))));
        // What is optional: the same contents are the same entry, other contents are another thing with another id.
        var printed = Keep(store, Console("a line"));
        Assert.Equal(printed.Id, Keep(store, Console("a line")).Id);
        Assert.NotEqual(printed.Id, Keep(store, Console("another line")).Id);
        Assert.Equal(4, All(store).Count);
        Assert.Equal(4, Directory.GetFiles(Path.Combine(place.Root(), AppArtifacts.KeptFolder)).Length);
        Assert.Empty(Directory.GetFiles(Path.Combine(place.Root(), AppArtifacts.StagingFolder)));
    }

    [Fact]
    public void What_was_staged_is_kept_once_and_a_second_time_is_refused()
    {
        using var place = new Place();
        var store = place.Store();
        var staged = Kept(store.Stage(Console("a line")));
        Assert.Empty(All(store));
        var kept = Kept(store.Finalize(staged));
        Assert.Equal((staged.Id, staged.Digest, staged.Bytes), (kept.Id, kept.Digest, kept.Bytes));
        Assert.Equal(AppArtifactRefused.AlreadyFinal, No(store.Finalize(staged)));
        Assert.Equal(AppArtifactRefused.AlreadyFinal, No(place.Store().Finalize(staged)));
        Assert.Equal("a line", Text(Kept(store.Read(Ref(kept))).Bytes));
        // What was staged and changed before it was kept is not kept, and is not left behind.
        var changed = Kept(store.Stage(Console("what was looked at")));
        var path = Path.Combine(place.Root(), AppArtifacts.StagingFolder, AppArtifacts.StagedName(changed));
        File.WriteAllText(path, "<script>alert(1)</script>");
        Assert.Equal(AppArtifactRefused.Altered, No(store.Finalize(changed)));
        Assert.False(File.Exists(path));
        Assert.Equal(AppArtifactRefused.NotStaged, No(store.Finalize(changed)));
        Assert.Single(All(store));
    }

    // ---------------------------------------------------------------- a stop, and what it leaves

    /// <summary>Files that refuse the one step that puts a list in place: where a stop falls between a file being kept and the list naming it.</summary>
    private sealed class NoList : JournalFiles
    {
        public bool Refuse = true;

        public override void Replace(string temp, string path, string? backup)
        {
            if (Refuse && Path.GetFileName(path) == AppArtifacts.IndexFile) throw new IOException("The list could not be put in place.");
            base.Replace(temp, path, backup);
        }
    }

    [Fact]
    public void A_write_that_was_interrupted_leaves_nothing_that_is_named_and_not_there()
    {
        using var place = new Place();
        var files = new NoList();
        var store = place.Store(files: files);
        Assert.Equal(AppRefused.Busy, No(store.Keep(Evidence())));
        // Nothing is named, nothing is kept under a name nobody knows, and no half of a list is left.
        Assert.Empty(All(place.Store()));
        Assert.Equal(AppProofState.NotKept, Kept(place.Store().Proof(Run, Go)).State);
        Assert.Empty(Directory.GetFiles(Path.Combine(place.Root(), AppArtifacts.KeptFolder)));
        Assert.DoesNotContain(Directory.GetFiles(place.Root()), f => f.EndsWith(".tmp", StringComparison.Ordinal));
        files.Refuse = false;
        var kept = Keep(store, Evidence());
        Assert.True(Kept(place.Store().Proof(Run, Go)).Stands);
        Assert.Equal(kept.Id, Assert.Single(All(place.Store())).Artifact.Id);
    }

    [Fact]
    public void After_a_restart_what_a_stop_left_behind_is_cleared_away_and_what_is_kept_is_not_touched()
    {
        using var place = new Place();
        var store = place.Store();
        var kept = Keep(store, Evidence());
        var printed = Keep(store, Console("a line"));
        // Staged and never kept; a file among what is kept that no list names; a list written and never put in place; a folder made and never named.
        var staged = Kept(store.Stage(Console("never kept", "go-2")));
        var stagedPath = Path.Combine(place.Root(), AppArtifacts.StagingFolder, AppArtifacts.StagedName(staged));
        var orphan = place.KeptFile(Convert.ToHexStringLower(Guid.NewGuid().ToByteArray()));
        File.WriteAllText(orphan, "kept, and the list never said so");
        var half = Path.Combine(place.Root(), "index." + Guid.NewGuid().ToString("N") + ".tmp");
        File.WriteAllText(half, "{\"schema\":1,\"run\":\"run1\",\"artifacts\":[");
        var unnamed = place.Root() + "." + Guid.NewGuid().ToString("N") + ".tmp";
        Directory.CreateDirectory(unnamed);
        File.WriteAllText(Path.Combine(unnamed, AppArtifacts.OfFile), "{\"schema\":1,\"run\":\"run1\"}");
        // And what is nobody's by its name: left exactly as it is.
        var stranger = Path.Combine(place.Root(), AppArtifacts.StagingFolder, "notes.txt");
        File.WriteAllText(stranger, "somebody's notes");
        var inner = Directory.CreateDirectory(Path.Combine(place.Root(), AppArtifacts.KeptFolder, "a-folder")).FullName;
        File.WriteAllText(Path.Combine(inner, "f.txt"), "x");

        // At once: what was staged a moment ago may still be on its way, and is left.
        var restarted = place.Store();
        var first = Kept(restarted.Recover());
        Assert.Equal((0, 1, 1), (first.Staged, first.Unreferenced, first.Temporary));
        Assert.True(File.Exists(stagedPath));
        Assert.False(File.Exists(orphan) || File.Exists(half) || Directory.Exists(unnamed));
        // Past the time something staged is left: by the store's own clock, whatever the machine's speed.
        place.Clock.Pass(TimeSpan.FromMinutes(AppArtifactLimits.StagingMinutes) + TimeSpan.FromDays(1));
        var second = Kept(restarted.Recover());
        Assert.Equal((1, 0, 0, 0), (second.Staged, second.Unreferenced, second.Temporary, second.Expired));
        Assert.False(File.Exists(stagedPath));
        Assert.Equal(AppArtifactRefused.NotStaged, No(restarted.Finalize(staged)));
        Assert.True(File.Exists(stranger) && File.Exists(Path.Combine(inner, "f.txt")));
        Assert.True(second.Skipped >= 2);
        // What is kept is as it was.
        Assert.Equal(EvidenceBytes(), Kept(restarted.Read(Ref(kept))).Bytes);
        Assert.Equal("a line", Text(Kept(restarted.Read(Ref(printed))).Bytes));
        Assert.True(Kept(restarted.Proof(Run, Go)).Stands);
    }

    // ---------------------------------------------------------------- links, and names that are no ids

    [Theory]
    [InlineData(AppArtifacts.StagingFolder)]
    [InlineData(AppArtifacts.KeptFolder)]
    [InlineData("")]
    public void A_folder_of_the_store_that_is_a_link_is_refused_and_nothing_is_written_or_removed_behind_it(string which)
    {
        using var place = new Place();
        var store = place.Store();
        var link = which.Length == 0 ? place.Root() : Path.Combine(place.Root(), which);
        if (which.Length > 0) Keep(store, Console("a line"));
        File.WriteAllText(Path.Combine(place.Outside, "theirs.txt"), "somebody's");
        File.WriteAllText(Path.Combine(place.Outside, new string('a', 32) + ".0" + AppArtifacts.StagedEnding), "somebody's, under a name of the store's");
        File.WriteAllText(Path.Combine(place.Outside, new string('b', 32) + AppArtifacts.KeptEnding), "somebody's, under a name of the store's");
        if (Directory.Exists(link)) Directory.Delete(link, recursive: true);
        if (!LinkFolder(link, place.Outside)) return;   // this account can't make one here: nothing to show
        try
        {
            place.Clock.Pass(TimeSpan.FromDays(2));
            Assert.Equal(AppArtifactRefused.Linked, No(store.Keep(Console("another line", "go-2"))));
            Assert.Equal(AppArtifactRefused.Linked, No(store.Recover()));
            Assert.Equal(AppArtifactRefused.Linked, No(store.List(Run)));
            Assert.Equal(AppProofState.Invalid, Kept(store.Proof(Run, Go)).State);
            Assert.Equal(3, Directory.GetFiles(place.Outside).Length);
            Assert.Equal("somebody's", File.ReadAllText(Path.Combine(place.Outside, "theirs.txt")));
        }
        finally { Unlink(link); }
    }

    [Fact]
    public void A_link_planted_among_what_is_staged_or_kept_is_never_gone_through()
    {
        using var place = new Place();
        var store = place.Store();
        var kept = Keep(store, Evidence());
        File.WriteAllText(Path.Combine(place.Outside, "theirs.txt"), "somebody's");
        var links = new[] { Path.Combine(place.Root(), AppArtifacts.StagingFolder, "planted"), Path.Combine(place.Root(), AppArtifacts.KeptFolder, "planted") };
        Directory.CreateDirectory(Path.GetDirectoryName(links[0])!);
        var made = links.Where(l => LinkFolder(l, place.Outside)).ToList();
        try
        {
            place.Clock.Pass(TimeSpan.FromDays(2));
            Kept(store.Recover());
            Assert.Equal("somebody's", File.ReadAllText(Path.Combine(place.Outside, "theirs.txt")));
            Assert.True(Kept(store.Proof(Run, Go)).Stands);
        }
        finally { made.ForEach(Unlink); }

        // A kept file that has a second name somewhere else is in that place too: it is not read as what was kept.
        var second = Path.Combine(place.Outside, "also-here.dat");
        if (!SecondName(second, place.KeptFile(kept.Id))) return;
        Assert.Equal(AppArtifactRefused.Altered, No(store.Read(Ref(kept))));
        Assert.Equal((AppProofState.Invalid, AppArtifactRefused.Altered), (Kept(store.Proof(Run, Go)).State, Kept(store.Proof(Run, Go)).Code));
        Assert.Equal(EvidenceBytes(), File.ReadAllBytes(second));
    }

    [Theory]
    [InlineData("..\\..\\run.json")]
    [InlineData("../../../etc/passwd")]
    [InlineData("C:\\Windows\\System32\\calc.exe")]
    [InlineData("/etc/passwd")]
    [InlineData("\\\\server\\share\\x")]
    [InlineData("con")]
    [InlineData("nul.dat")]
    [InlineData("0123456789abcdef0123456789abcdef.")]
    [InlineData("0123456789abcdef0123456789abcdef ")]
    [InlineData("0123456789abcdef0123456789abcdef:stream")]
    [InlineData("0123456789abcdef0123456789abcdef::$DATA")]
    [InlineData("0123456789ABCDEF0123456789ABCDEF")]
    [InlineData("0123456789abcdef0123456789abcde")]
    [InlineData("0123456789abcdef0123456789abcdef\n")]
    [InlineData("０１２３４５６７８９abcdef0123456789abcdef")]
    [InlineData("file:///C:/Users/seeded.person/secrets.txt")]
    [InlineData("http://evil.example/collect")]
    [InlineData("index")]
    [InlineData("")]
    public void What_is_no_id_is_never_looked_for(string hostile)
    {
        using var place = new Place();
        var store = place.Store();
        Keep(store, Evidence());
        Assert.False(AppArtifacts.IsId(hostile));
        Assert.Equal(AppArtifactRefused.NotAnId, No(store.Read(new AppArtifactRef(Run, hostile))));
        Assert.Equal(AppArtifactRefused.NotAnId, No(store.Look(new AppArtifactRef(Run, hostile))));
        Assert.Equal(AppArtifactRefused.NotAnId, No(store.Export(Person, new AppArtifactRef(Run, hostile))));
        Assert.Equal(AppArtifactRefused.NotAnId, No(store.Delete(Person, new AppArtifactRef(Run, hostile))));
    }

    // ---------------------------------------------------------------- whose it is

    [Fact]
    public void One_run_s_store_gives_nothing_for_another_run_s_id_and_no_store_reads_another_run_s_folder()
    {
        using var place = new Place();
        Directory.CreateDirectory(place.FolderOf("run2"));
        var (a, b) = (place.Store(), place.Store("run2"));
        var kept = Keep(a, Evidence());
        Keep(b, Console("run two's line"));
        // Run two's store, asked for run one's id: as run one's reference, and as though it were its own.
        Assert.Equal(AppArtifactRefused.NotThisRuns, No(b.Read(Ref(kept))));
        Assert.Equal(AppArtifactRefused.NotThisRuns, No(b.Read(new AppArtifactRef("run2", kept.Id, kept.Digest))));
        Assert.Equal(AppArtifactRefused.NotThisRuns, No(b.Look(new AppArtifactRef("run2", kept.Id))));
        Assert.Equal(AppArtifactRefused.NotThisRuns, No(b.Export(Person, new AppArtifactRef("run2", kept.Id))));
        Assert.Equal(AppArtifactRefused.NotThisRuns, No(b.Delete(Person, new AppArtifactRef("run2", kept.Id))));
        Assert.Equal(AppArtifactRefused.NotThisRuns, No(b.List(Run)));
        Assert.Equal(AppArtifactRefused.NotThisRuns, No(b.Proof(Run, Go)));
        Assert.Equal(AppArtifactRefused.NotThisRuns, No(b.Observation(Run, Go, Scenario)));
        Assert.Equal(AppProofState.NotKept, Kept(b.Proof("run2", Go)).State);
        // Run one's own store, asked for the id it holds, with the right digest, as a reference of run two: the run that is named has to be the store's, whatever the store holds under the id.
        Assert.Equal(AppArtifactRefused.NotThisRuns, No(a.Read(new AppArtifactRef("run2", kept.Id, kept.Digest))));
        Assert.Equal(AppArtifactRefused.NotThisRuns, No(a.Read(new AppArtifactRef("run2", kept.Id))));
        Assert.Equal(AppArtifactRefused.NotThisRuns, No(a.Look(new AppArtifactRef("run2", kept.Id, kept.Digest))));
        Assert.Equal(AppArtifactRefused.NotThisRuns, No(a.Export(Person, new AppArtifactRef("run2", kept.Id, kept.Digest))));
        Assert.Equal(AppArtifactRefused.NotThisRuns, No(a.Delete(Person, new AppArtifactRef("run2", kept.Id, kept.Digest))));
        Assert.Equal(kept.Id, Kept(a.Read(Ref(kept))).Artifact.Id);
        // A store told it is run two's, made over run one's folder: the folder says whose it is.
        var over = new AppArtifacts(place.FolderOf(Run), "run2", [place.Repo], place.Clock, machine: Machine);
        Assert.Equal(AppArtifactRefused.NotThisRuns, No(over.Read(new AppArtifactRef("run2", kept.Id))));
        Assert.Equal(AppArtifactRefused.NotThisRuns, No(over.Keep(Console("a line"))));
        Assert.Equal(AppArtifactRefused.NotThisRuns, No(over.List("run2")));
        Assert.Equal(AppArtifactRefused.NotThisRuns, No(over.Recover()));
        Assert.Equal(AppProofState.Invalid, Kept(over.Proof("run2", Go)).State);
        // A reference with another digest than what is kept is to something else.
        Assert.Equal(AppArtifactRefused.Altered, No(a.Read(new AppArtifactRef(Run, kept.Id, "sha256:" + new string('0', 64)))));
        // And a store that was told no run, or a place where the work is done, does nothing.
        Assert.Equal(AppRefused.NotAllowed, No(new AppArtifacts(place.FolderOf(Run), " ", [place.Repo]).List(" ")));
        Assert.Equal(AppRefused.Misplaced, No(new AppArtifacts(Path.Combine(place.Repo, "inside"), Run, [place.Repo]).Keep(Console("a line"))));
        Assert.Equal(AppRefused.Misplaced, No(new AppArtifacts(Path.Combine(place.Repo, "inside"), Run, [place.Repo]).AllowCapture(Person)));
        Assert.Equal(AppRefused.Misplaced, No(new AppArtifacts(Path.Combine(place.Repo, "inside"), Run, [place.Repo]).Recover()));
        Assert.False(Directory.Exists(Path.Combine(place.Repo, "inside")));
    }

    [Fact]
    public void A_folder_that_lost_its_word_is_read_by_nobody()
    {
        using var place = new Place();
        var store = place.Store();
        var kept = Keep(store, Evidence());
        File.Delete(Path.Combine(place.Root(), AppArtifacts.OfFile));
        Assert.Equal(AppArtifactRefused.NotThisRuns, No(store.Read(Ref(kept))));
        File.WriteAllText(Path.Combine(place.Root(), AppArtifacts.OfFile), "{\"run\":");
        Assert.Equal(AppRefused.Unreadable, No(store.Read(Ref(kept))));
        Assert.Equal(AppProofState.Invalid, Kept(store.Proof(Run, Go)).State);
    }

    // ---------------------------------------------------------------- a proof, and what it rests on

    [Fact]
    public void A_record_altered_by_one_byte_or_removed_makes_the_go_s_proof_invalid_and_no_evidence_of_it_is_handed_to_the_judge()
    {
        using var place = new Place();
        var store = place.Store();
        var pinned = Feature;
        var (evidence, trace) = (Keep(store, Evidence()), Keep(store, Trace(TraceOf())));
        Assert.True(Kept(store.Proof(Run, Go)).Stands);
        var first = Only(Judge(pinned, Candidate(), store));
        Assert.True(AppFact.Passed == first.State, first.State + ": " + string.Join(" / ", first.Reasons.Select(r => r.Code + " " + r.Why)));

        // One byte of the evidence record: the count the scenario expects, made to read as held where it was not, or anything else.
        var path = place.KeptFile(evidence.Id);
        var bytes = File.ReadAllBytes(path);
        bytes[^10] ^= 0x01;
        File.WriteAllBytes(path, bytes);
        var proof = Kept(store.Proof(Run, Go));
        Assert.Equal((AppProofState.Invalid, AppArtifactRefused.Altered, false), (proof.State, proof.Code, proof.Stands));
        Assert.Equal(AppArtifactRefused.Altered, No(store.Read(Ref(evidence))));
        var delivered = Kept(store.Observation(Run, Go, Scenario));
        Assert.Equal(AppDeliveredState.Unreadable, delivered.State);
        var observed = delivered.Observation!;
        Assert.Null(observed.Evidence);
        Assert.Equal((Go, Scenario), (observed.Invocation, observed.Scenario));
        Assert.NotEqual(AppFact.Passed, Only(Judge(pinned, Candidate(), store)).State);

        // Put back, and the trace altered instead: the go has a trace, and its proof rests on that too.
        bytes[^10] ^= 0x01;
        File.WriteAllBytes(path, bytes);
        Assert.True(Kept(store.Proof(Run, Go)).Stands);
        File.AppendAllText(place.KeptFile(trace.Id), " ");
        Assert.Equal((AppProofState.Invalid, AppArtifactRefused.Altered), (Kept(store.Proof(Run, Go)).State, Kept(store.Proof(Run, Go)).Code));
        Assert.Null(Kept(store.Observation(Run, Go, Scenario)).Observation!.Evidence);

        // Removed: lost, and said as that. A go nothing was ever kept for has no proof at all.
        File.Delete(path);
        Assert.Equal((AppProofState.Invalid, AppArtifactRefused.Missing), (Kept(store.Proof(Run, Go)).State, Kept(store.Proof(Run, Go)).Code));
        Assert.Equal(AppArtifactRefused.Missing, No(store.Read(Ref(evidence))));
        Assert.Equal(AppProofState.NotKept, Kept(store.Proof(Run, "go-never")).State);
        // Nothing was kept for it: that is no delivery at all, and is not handed on as one that can't be read.
        Assert.Equal(new AppDelivered(AppDeliveredState.None, null), Kept(store.Observation(Run, "go-never", Scenario)));
    }

    /// <summary>What the scenario comes to when the judge is given exactly what the store gives for the go.</summary>
    private static AppJudgment Judge(AppPinned pinned, AppTarget target, AppArtifacts store, params string[] goes) =>
        Ask(new AppJudgeRequest(true, [new AppAsked(pinned)], target.Hosting(pinned, goes.Length == 0 ? [Go] : goes), Delivered(store, goes.Length == 0 ? [Go] : goes)));

    [Fact]
    public void What_is_optional_and_missing_expired_or_removed_is_said_and_the_proof_stands()
    {
        using var place = new Place();
        var store = place.Store();
        Kept(store.AllowCapture(Person));
        Keep(store, Evidence());
        var (printed, shot, crash) = (Keep(store, Console("a line")), Keep(store, Shot()), Keep(store, Crash("it fell over")));

        File.Delete(place.KeptFile(printed.Id));
        var proof = Kept(store.Proof(Run, Go));
        Assert.True(proof.Stands);
        Assert.Equal(AppPresence.Missing, proof.Attachments.Single(a => a.Artifact.Id == printed.Id).Presence);
        Assert.Equal(AppArtifactRefused.Missing, No(store.Read(Ref(printed))));

        // The person removes one: only the person, only what is optional, and its entry stays.
        foreach (var other in new[] { AppSpecs.Writer, AppSpecs.Designer, AppSpecs.Host })
            Assert.Equal(AppRefused.NotAllowed, No(store.Delete(other, Ref(crash))));
        var gone = Kept(store.Delete(Person, Ref(crash)));
        Assert.Equal((AppPresence.Deleted, Start), (gone.Gone!.Why, gone.Gone.At));
        Assert.Equal((crash.Digest, crash.Bytes, crash.Kind), (gone.Digest, gone.Bytes, gone.Kind));
        Assert.False(File.Exists(place.KeptFile(crash.Id)));
        Assert.Equal(AppArtifactRefused.Deleted, No(store.Read(Ref(crash))));
        Assert.Equal(gone, Kept(store.Delete(Person, Ref(crash))));
        var record = Kept(store.Proof(Run, Go)).Records.Single().Artifact;
        Assert.Equal(AppArtifactRefused.RequiredRecord, No(store.Delete(Person, Ref(record))));

        // A picture's time is up after fourteen days: from then on it is not given, and clearing away removes it and says when.
        place.Clock.Pass(TimeSpan.FromDays(AppArtifactLimits.ScreenshotDays) - TimeSpan.FromSeconds(1));
        Assert.Equal(AppPresence.Present, Kept(store.Look(Ref(shot))).Presence);
        place.Clock.Pass(TimeSpan.FromSeconds(1));
        Assert.Equal(AppPresence.Expired, Kept(store.Look(Ref(shot))).Presence);
        Assert.Equal(AppArtifactRefused.Expired, No(store.Read(Ref(shot))));
        Assert.Equal(AppArtifactRefused.Expired, No(store.Export(Person, Ref(shot))));
        var cleared = Kept(store.Recover());
        Assert.Equal((1, 0), (cleared.Expired, cleared.Unreferenced));
        Assert.False(File.Exists(place.KeptFile(shot.Id)));
        var entry = Kept(store.Look(Ref(shot)));
        Assert.Equal((AppPresence.Expired, shot.Digest, shot.Bytes, place.Clock.Wall), (entry.Presence, entry.Artifact.Digest, entry.Artifact.Bytes, entry.Artifact.Gone!.At));

        // Years on, the records are there and the proof stands.
        place.Clock.Pass(TimeSpan.FromDays(3650));
        Kept(store.Recover());
        proof = Kept(store.Proof(Run, Go));
        Assert.True(proof.Stands);
        Assert.Equal([AppPresence.Expired, AppPresence.Expired, AppPresence.Deleted], proof.Attachments.Select(a => a.Presence));
        Assert.NotNull(Kept(store.Observation(Run, Go, Scenario)).Observation!.Evidence);
    }

    // ---------------------------------------------------------------- the list is the host's

    [Fact]
    public void With_the_host_s_key_a_list_something_else_wrote_is_not_gone_by()
    {
        using var place = new Place();
        var key = Enumerable.Range(1, 32).Select(i => (byte)i).ToArray();
        var store = place.Store(key: key);
        var kept = Keep(store, Evidence());
        Assert.True(Kept(store.Proof(Run, Go)).Stands);
        var written = File.ReadAllText(place.Index());
        Assert.Contains("\"check\"", written);

        // A worker replaces the record and writes its digest into the list: without the key, the list no longer comes to its check value.
        var forged = EvidenceBytes(Go, null, (Count, "7"));
        File.WriteAllBytes(place.KeptFile(kept.Id), forged);
        var list = JsonNode.Parse(written)!.AsObject();
        list["artifacts"]![0]!["digest"] = "sha256:" + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(forged));
        list["artifacts"]![0]!["bytes"] = forged.Length;
        File.WriteAllText(place.Index(), list.ToJsonString());
        Assert.Equal(AppArtifactRefused.IndexAltered, No(store.Read(Ref(kept))));
        Assert.Equal((AppProofState.Invalid, AppArtifactRefused.IndexAltered), (Kept(store.Proof(Run, Go)).State, Kept(store.Proof(Run, Go)).Code));
        var unread = Kept(store.Observation(Run, Go, Scenario));
        Assert.Equal((AppDeliveredState.Unreadable, null), (unread.State, unread.Observation!.Evidence));
        Assert.Equal(AppArtifactRefused.IndexAltered, No(store.Keep(Console("a line"))));
        Assert.Equal(AppArtifactRefused.IndexAltered, No(store.Recover()));
        Assert.True(File.Exists(place.KeptFile(kept.Id)), "Clearing away removed something while the list could not be gone by.");

        // A list with no check value at all, one written under another key, and a list taken away whole: none makes a proof.
        list.Remove("check");
        File.WriteAllText(place.Index(), list.ToJsonString());
        Assert.Equal(AppArtifactRefused.IndexAltered, No(store.List(Run)));
        Assert.Equal(AppArtifactRefused.IndexAltered, No(place.Store(key: [.. key.Reverse()]).List(Run)));
        // (A list taken away is not "nothing kept": the folder is never without one.)
        File.Delete(place.Index());
        Assert.Equal((AppProofState.Invalid, AppArtifactRefused.IndexMissing), (Kept(store.Proof(Run, Go)).State, Kept(store.Proof(Run, Go)).Code));
        // The limit, said as it is: with no key the same change is not seen, since nothing holds the list to anything.
        File.WriteAllText(place.Index(), list.ToJsonString());
        Assert.True(Kept(place.Store().Proof(Run, Go)).Stands);
    }

    [Fact]
    public void A_list_that_is_damaged_or_says_something_no_list_says_is_gone_by_in_nothing()
    {
        using var place = new Place();
        var store = place.Store();
        var kept = Keep(store, Evidence());
        var written = File.ReadAllText(place.Index());
        void Changed(Action<JsonObject> change, string code)
        {
            var list = JsonNode.Parse(written)!.AsObject();
            change(list);
            File.WriteAllText(place.Index(), list.ToJsonString());
            Assert.Equal(code, No(store.Read(Ref(kept))));
            Assert.Equal(AppProofState.Invalid, Kept(store.Proof(Run, Go)).State);
        }
        Changed(l => l["run"] = "run2", AppArtifactRefused.NotThisRuns);
        Changed(l => l["schema"] = 2, AppRefused.Unreadable);
        Changed(l => l["artifacts"]![0]!["id"] = "..\\..\\run", AppRefused.Unreadable);
        Changed(l => l["artifacts"]![0]!["kind"] = "video", AppRefused.Unreadable);
        Changed(l => l["artifacts"]![0]!["mediaType"] = "text/html", AppRefused.Unreadable);
        Changed(l => l["artifacts"]![0]!["required"] = false, AppRefused.Unreadable);
        Changed(l => l["artifacts"]![0]!["redaction"] = "clean", AppRefused.Unreadable);
        Changed(l => l["artifacts"]![0]!["path"] = "C:\\somewhere", AppRefused.Unreadable);
        Changed(l => l["artifacts"]!.AsArray().Add(l["artifacts"]![0]!.DeepClone()), AppRefused.Unreadable);
        File.WriteAllText(place.Index(), written[..(written.Length / 2)]);
        Assert.Equal(AppRefused.Unreadable, No(store.Read(Ref(kept))));
        File.WriteAllText(place.Index(), written);
        Assert.Equal(EvidenceBytes(), Kept(store.Read(Ref(kept))).Bytes);
    }

    // ---------------------------------------------------------------- at once, and while held

    [Fact]
    public async Task Two_writers_at_once_each_keep_what_they_staged_and_a_reader_meanwhile_reads_whole_things_or_is_told_busy()
    {
        using var place = new Place();
        var done = false;
        var problems = new System.Collections.Concurrent.ConcurrentQueue<string>();
        async Task Writer(int n) => await Task.Run(() =>
        {
            var store = place.Store();
            for (var i = 0; i < 12; i++)
            {
                var staged = Patiently(() => store.Stage(Console($"writer {n} line {i}", $"go-{n}-{i}")));
                if (staged.Value == null) { problems.Enqueue("stage: " + staged.Code + " " + staged.Why); continue; }
                var kept = Patiently(() => store.Finalize(staged.Value));
                if (kept.Value == null) problems.Enqueue("finalize: " + kept.Code + " " + kept.Why);
            }
        });
        var reader = Task.Run(() =>
        {
            var store = place.Store();
            while (!Volatile.Read(ref done))
            {
                var listed = store.List(Run);
                if (listed.Value == null) { if (listed.Code != AppRefused.Busy) problems.Enqueue("list: " + listed.Code + " " + listed.Why); continue; }
                foreach (var state in listed.Value)
                {
                    // Whatever the list names is there, whole: it was moved into place before the list named it.
                    if (state.Presence != AppPresence.Present) problems.Enqueue($"listed and {state.Presence}: {state.Why}");
                    var read = store.Read(Ref(state.Artifact));
                    if (read.Value == null && read.Code != AppRefused.Busy) problems.Enqueue("read: " + read.Code + " " + read.Why);
                    else if (read.Value != null && !Text(read.Value.Bytes).StartsWith("writer ", StringComparison.Ordinal)) problems.Enqueue("a torn read");
                }
            }
        });
        await Task.WhenAll(Writer(1), Writer(2));
        Volatile.Write(ref done, true);
        await reader;
        Assert.Empty(problems);
        var all = All(place.Store());
        Assert.Equal(24, all.Count);
        Assert.Equal(24, all.Select(a => a.Artifact.Id).Distinct().Count());
        Assert.All(all, a => Assert.Equal(AppPresence.Present, a.Presence));
        Assert.Empty(Directory.GetFiles(Path.Combine(place.Root(), AppArtifacts.StagingFolder)));
    }

    [Fact]
    public void The_list_or_a_kept_file_that_something_else_holds_is_answered_as_busy_and_nothing_is_thrown()
    {
        using var place = new Place();
        var store = place.Store();
        var kept = Keep(store, Evidence());
        using (new FileStream(place.Index(), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.Equal(AppRefused.Busy, No(store.Read(Ref(kept))));
            Assert.Equal(AppRefused.Busy, No(store.List(Run)));
            Assert.Equal(AppRefused.Busy, No(store.Proof(Run, Go)));
            Assert.Equal(AppRefused.Busy, No(store.Observation(Run, Go, Scenario)));
            Assert.Equal(AppRefused.Busy, No(store.Keep(Console("a line"))));
            Assert.Null(store.Capture);
        }
        using (new FileStream(place.KeptFile(kept.Id), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.Equal(AppRefused.Busy, No(store.Read(Ref(kept))));
            Assert.Equal(AppRefused.Busy, No(store.Proof(Run, Go)));
        }
        Assert.True(Kept(store.Proof(Run, Go)).Stands);
    }

    [Fact]
    public void While_another_holds_the_store_s_lock_a_change_is_answered_as_busy()
    {
        using var place = new Place();
        var store = place.Store();
        var kept = Keep(store, Evidence());
        using (new JournalFiles().Lock(Path.Combine(place.Root(), ".lock")))
        {
            Assert.Equal(AppRefused.Busy, No(store.Keep(Console("a line"))));
            Assert.Equal(AppRefused.Busy, No(store.Recover()));
            // Reading takes no lock.
            Assert.Equal(EvidenceBytes(), Kept(store.Read(Ref(kept))).Bytes);
        }
        Keep(store, Console("a line"));
    }

    [Fact]
    public void The_run_s_text_logs_are_another_thing_and_are_left_as_they_are()
    {
        using var temp = new TempFolder();
        var engineering = new EngineeringStore(temp.Path);
        var log = engineering.WriteArtifact(Run, "what a check printed");
        var store = AppArtifacts.Of(engineering, Run, []);
        var kept = Keep(store, Console("what the application printed"));
        Assert.Equal("what a check printed", engineering.ReadArtifact(Run, log));
        Assert.Null(engineering.ReadArtifact(Run, kept.Id));
        Assert.Equal(AppArtifactRefused.NotThisRuns, No(store.Read(new AppArtifactRef(Run, log))));
        Assert.Equal([log + ".txt"], Directory.GetFiles(Path.Combine(temp.Path, EngineeringStore.FolderName, Run, EngineeringStore.ArtifactFolder)).Select(Path.GetFileName));
    }
}
