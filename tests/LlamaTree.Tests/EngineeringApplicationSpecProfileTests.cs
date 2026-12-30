using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering.ApplicationTests;
using LlamaTree.Teams.Engineering.Facts;
using static LlamaTree.Tests.AppSpecs;

namespace LlamaTree.Tests;

/// <summary>
/// The trusted profiles a scenario's names are resolved against: what is built and started is an executable and a
/// list of arguments the host keeps outside the repository, never something a scenario or the work under test
/// says; a command line, a shell and anything to be filled in that the host didn't declare are refused; and the
/// identity kept with an approved scenario is of the scenario and of the profile, driver and fixture it runs with.
/// </summary>
public class EngineeringApplicationSpecProfileTests
{
    private static JsonObject Profile(JsonObject catalog, int at = 0) => catalog["profiles"]![at]!.AsObject();

    private static AppPinned Pinned(Action<JsonObject>? scenario = null, Action<JsonObject>? catalog = null) => Ok(Trusted(catalog).Pin(Ok(AppActions.Read(Booking(scenario)))));

    [Fact]
    public void A_profile_is_resolved_by_the_host_to_an_executable_and_a_list_of_arguments()
    {
        using var temp = new TempFolder();
        var trusted = Trusted();
        var pinned = Ok(trusted.Pin(FactFixtures.Spec()));
        var copy = Path.Combine(temp.Path, "a copy with spaces");
        var built = Path.Combine(copy, "src", "Booking.Desktop", "bin", "Debug", "net10.0-windows", "Booking.Desktop.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(built)!);
        File.WriteAllBytes(built, NativeHead);
        var values = new Dictionary<string, string> { ["copy"] = copy, ["store"] = "/tmp/store; rm -rf ~ && echo \"$HOME\"", ["port"] = "50123" };

        var launch = Ok(trusted.Launch(pinned.Spec, values));

        // The program is the file the profile names in full, with the contents it was approved with.
        Assert.Equal((Tool, ToolDigest), (launch.Executable, launch.Digest));
        // Each argument is one text, whatever a value holds: nothing is taken apart, and nothing is given to a shell.
        Assert.Equal([copy + "/src/Booking.Service/bin/Debug/net10.0/Booking.Service.dll", "--store", "/tmp/store; rm -rf ~ && echo \"$HOME\"", "--seed", "one-booking-0900-1200-utc", "--port", "50123"], launch.Arguments);
        Assert.Equal(["build", copy + "/Booking.slnx"], Ok(trusted.Build(pinned.Spec, values)).Arguments);
        // A program inside the copy is named from the copy, in this system's own way.
        var window = Ok(trusted.Pin(Ok(AppActions.Read(Window().ToJsonString()))));
        var started = Ok(trusted.Launch(window.Spec, values));
        Assert.Equal((built, AppExecutables.DigestOf(built)), (started.Executable, started.Digest));   // with the digest of what the build produced, for whoever starts it to record
        Assert.Null(trusted.Build(window.Spec, values).Value);   // a profile that builds nothing
        Assert.Null(trusted.Build(window.Spec, values).Code);

        // Something the host didn't give is not left open, and a scenario that doesn't say its versions starts nothing.
        Assert.Equal(AppRefused.UnresolvedPlaceholder, Refused(trusted.Launch(pinned.Spec, new Dictionary<string, string> { ["copy"] = copy, ["store"] = "s" })));
        Assert.Equal(AppRefused.UnresolvedPlaceholder, Refused(trusted.Launch(pinned.Spec, new Dictionary<string, string> { ["copy"] = copy, ["store"] = "s\nt", ["port"] = "1" })));
        Assert.Equal(AppRefused.NotPinned, Refused(trusted.Launch(FactFixtures.Spec(), values)));
        // Nothing of the command comes from the scenario: one that tries to say a program has no property to say it in.
        Assert.Equal(FactProblem.Unknown, Refused(AppActions.Read(Booking(n => n["launch"] = new JsonObject { ["executable"] = "calc.exe", ["arguments"] = new JsonArray() }))));
        Assert.Equal(AppRefused.UnknownProfile, Refused(trusted.Pin(Ok(AppActions.Read(Booking(n => n["profile"] = "calc.exe"))))));
    }

    [Fact]
    public void A_command_line_a_shell_or_something_the_host_didnt_declare_is_refused_in_a_profile()
    {
        static JsonObject Launch(JsonObject c) => Profile(c)["launch"]!.AsObject();
        var changes = new (Action<JsonObject> Change, string Code)[]
        {
            (c => Profile(c)["command"] = "dotnet run --project src/Booking.Service | tee log", AppRefused.Shell),          // a command string
            (c => Profile(c)["launch"] = "dotnet src/Booking.Service.dll --store {store}", AppRefused.Shell),
            (c => Profile(c)["build"] = "dotnet build && dotnet test", AppRefused.Shell),
            (c => Launch(c)["arguments"] = "--store {store} --seed {fixture}", AppRefused.Shell),
            (c => Launch(c)["executable"] = "dotnet run", AppRefused.Shell),                                                // a line where the program belongs
            (c => Launch(c)["executable"] = "dotnet;calc", AppRefused.Shell),
            (c => Launch(c)["executable"] = "dotnet | tee", AppRefused.Shell),
            (c => Launch(c)["executable"] = "sh", AppRefused.Shell),
            (c => Launch(c)["executable"] = "/bin/bash", AppRefused.Shell),
            (c => Launch(c)["executable"] = @"C:\Windows\System32\cmd.exe", AppRefused.Shell),
            (c => Launch(c)["executable"] = "PowerShell.exe", AppRefused.Shell),
            (c => Launch(c)["executable"] = "pwsh", AppRefused.Shell),
            (c => Launch(c)["executable"] = "{copy}/run.sh", AppRefused.Shell),
            (c => Launch(c)["executable"] = "{copy}/start.cmd", AppRefused.Shell),
            (c => Launch(c)["script"] = "start.ps1", AppRefused.Script),
            (c => Launch(c)["shell"] = true, AppRefused.Shell),
            (c => Profile(c)["sql"] = "insert into bookings values (1)", AppRefused.Sql),
            (c => c["fixtures"]![0]!["sql"] = "insert into bookings values (1)", AppRefused.Sql),
            (c => Profile(c)["url"] = "https://example.invalid/app", AppRefused.ExternalUrl),
            (c => Launch(c)["arguments"]![1] = "{home}", AppRefused.UndeclaredSubstitution),                                // not something the host fills in
            (c => Launch(c)["arguments"]![1] = "{scenario}", AppRefused.UndeclaredSubstitution),
            (c => Launch(c)["executable"] = "{store}/app", AppRefused.LaunchTarget),                                        // only the copy holds what is built
            (c => Launch(c)["executable"] = "bin/app", AppRefused.LaunchTarget),                                            // neither a bare name, a full path nor inside the copy
            (c => Launch(c)["executable"] = @"..\app.exe", AppRefused.LaunchTarget),
            (c => Launch(c)["executable"] = "{copy}/../outside/app", AppRefused.LaunchTarget),
            (c => Launch(c)["executable"] = "dotnet", AppRefused.LaunchTarget),                                             // a bare name: looked for when it is started
            (c => Launch(c)["digest"] = null, AppRefused.LaunchTarget),                                                     // a full path without the digest of the file
            (c => Launch(c)["arguments"]![0] = "a\nb", AppRefused.LaunchTarget),
            (c => Launch(c)["arguments"] = new JsonArray("a", 1), FactProblem.Invalid),
            (c => Launch(c).Remove("arguments"), FactProblem.Missing),
            // Each kind by its full path with the digest of a file beside it, so that the one thing wrong is what it is, and not that it is a bare name as well.
            (c => Launch(c)["executable"] = "/usr/bin/pwsh", AppRefused.Shell),                                             // a shell
            (c => Launch(c)["executable"] = @"C:\tools\PowerShell.exe", AppRefused.Shell),
            (c => Launch(c)["executable"] = "/usr/bin/env", AppRefused.Shell),                                              // what starts something else
            (c => Launch(c)["executable"] = @"C:\tools\wscript.exe", AppRefused.Shell),                                     // a script host
            (c => Launch(c)["executable"] = @"C:\tools\start.ps1", AppRefused.Shell),                                       // a script for one
            (c => { Launch(c)["executable"] = "{copy}/tools/run.py"; Launch(c)["digest"] = null; }, AppRefused.Shell),
            (c => Launch(c)["arguments"]!.AsArray().Add("{copy}/{nothing}"), AppRefused.UndeclaredSubstitution),            // beside what the host does fill in
            (c => Profile(c)["build"]!["arguments"]!.AsArray().Add("{out}"), AppRefused.UndeclaredSubstitution),            // in what builds it as in what starts it
            (c => Profile(c)["build"]!["executable"] = "bash", AppRefused.Shell),
        };
        // The control, without which a refusal above could be of the catalog and not of the change: unchanged, and with each of the host's own names in an argument, it is read.
        Trusted();
        Trusted(c => { foreach (var name in AppPlaceholder.All) Launch(c)["arguments"]!.AsArray().Add("--" + name + "={" + name + "}"); });
        foreach (var ((change, code), i) in changes.Select((c, i) => (c, i)))
        {
            var catalog = Catalog();
            change(catalog);
            Assert.Equal((i, code), (i, Refused(AppTrusted.Read(catalog.ToJsonString()))));
        }
        // What is filled in is a whole {name} of the host's and nothing else. No shell reads an argument, so what only looks like something a shell
        // or a template would fill in is the text it is and reaches the program as written: it is not refused, and it is not filled in.
        foreach (var text in new[] { "${STORE}", "%TEMP%", "{{store}}", "$(pwd)", "{\"a\":1}", "{0}: {1}", "%Y%m%d", "@team", "Please wait..", "1..5" })
        {
            var read = Trusted(c => Launch(c)["arguments"]!.AsArray().Add(text));
            var filled = Ok(read.Profiles[0].Launch.With(AppPlaceholder.All.ToDictionary(p => p, p => "v-" + p)));
            Assert.Equal(text, filled.Arguments[^1]);
        }
        // A full path may have spaces in it: it is one program all the same.
        Trusted(c => Launch(c)["executable"] = @"C:\Program Files\dotnet\dotnet.exe");
        Trusted(c => Launch(c)["executable"] = "/usr/local/share/dot net/dotnet");
        Assert.Equal(FactProblem.Missing, Refused(AppTrusted.Read(Catalog().ToJsonString().Replace("\"digest\":null,", ""))));   // what the copy holds has no digest, and says so
    }

    [Fact]
    public void The_trusted_profiles_are_read_strictly()
    {
        var changes = new (Action<JsonObject> Change, string Code)[]
        {
            (c => c["schema"] = 2, FactProblem.Newer),
            (c => c["schema"] = 0, FactProblem.Version),
            (c => c.Remove("schema"), FactProblem.Missing),
            (c => c.Remove("drivers"), FactProblem.Missing),
            (c => Profile(c).Remove("cleanup"), FactProblem.Missing),
            (c => Profile(c).Remove("build"), FactProblem.Missing),                         // nothing to build is said, as null
            (c => Profile(c)["judge"] = "candidate", FactProblem.Unknown),
            (c => c["drivers"]![0]!["path"] = "tools/driver", FactProblem.Unknown),
            (c => Profile(c)["version"] = 0, FactProblem.Invalid),
            (c => Profile(c)["id"] = "booking api", FactProblem.Invalid),
            (c => Profile(c)["kind"] = "service", FactProblem.Invalid),
            (c => Profile(c)["cleanup"] = new JsonArray("stopProcess", "wipeDisk"), FactProblem.Invalid),
            (c => Profile(c)["fixtures"] = new JsonArray(), FactProblem.Invalid),
            (c => Profile(c)["files"] = new JsonArray(new JsonObject { ["name"] = "../seed.json", ["digest"] = "sha256:" + new string('0', 64) }), FactProblem.Invalid),
            (c => Profile(c)["files"] = new JsonArray(new JsonObject { ["name"] = "seed.json", ["digest"] = "0000" }), FactProblem.Invalid),
            (c => c["profiles"]!.AsArray().Add(Profile(c).DeepClone()), FactProblem.Invalid),   // one version is one content
            (c => c["drivers"]![0]!["build"] = "v1", FactProblem.Invalid),
            (c => c["drivers"]![0]!["id"] = "selenium", AppRefused.UnknownDriver),
            (c => c["drivers"]![0]!["kind"] = "browser", AppRefused.KindMismatch),
            (c => Profile(c)["drivers"] = new JsonArray("browser"), AppRefused.KindMismatch),   // a service is not driven as a page
            (c => Profile(c)["drivers"] = new JsonArray("curl"), AppRefused.UnknownDriver),
        };
        foreach (var ((change, code), i) in changes.Select((c, i) => (c, i)))
        {
            var catalog = Catalog();
            change(catalog);
            Assert.Equal((i, code), (i, Refused(AppTrusted.Read(catalog.ToJsonString()))));
        }
        Assert.Equal(FactProblem.Duplicate, Refused(AppTrusted.Read(Catalog().ToJsonString().Replace("\"schema\":1,", "\"schema\":1,\"profiles\":[],"))));
        Assert.Equal(FactProblem.NotJson, Refused(AppTrusted.Read("dotnet run")));
        // Written again, it is read as the same.
        var trusted = Trusted();
        Assert.Equal(trusted.Profiles.Select(p => p.Digest), Ok(AppTrusted.Read(trusted.ToJson().ToJsonString())).Profiles.Select(p => p.Digest));
    }

    [Fact]
    public void The_trusted_profiles_are_never_inside_the_repository_or_a_worktree()
    {
        using var temp = new TempFolder();
        var (repo, worktree, data) = (Path.Combine(temp.Path, "repo"), Path.Combine(temp.Path, "repo-eng-1"), Path.Combine(temp.Path, "data", "app-profiles"));
        var seed = Encoding.UTF8.GetBytes("""{"bookings":[{"start":"2030-01-15T09:00:00Z","end":"2030-01-15T12:00:00Z"}]}""");
        var catalog = Catalog();
        catalog["fixtures"]![0]!["files"] = new JsonArray(new JsonObject { ["name"] = "one-booking.json", ["digest"] = "sha256:" + Convert.ToHexStringLower(SHA256.HashData(seed)) });
        foreach (var folder in new[] { data, Path.Combine(repo, ".llamatree", "app-profiles"), Path.Combine(worktree, "profiles") })
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, AppTrusted.CatalogFile), catalog.ToJsonString());
            File.WriteAllBytes(Path.Combine(folder, "one-booking.json"), seed);
        }
        string[] checkouts = [repo, worktree];

        var loaded = Ok(AppTrusted.Load(data, checkouts));
        Assert.Equal("one-booking.json", loaded.Fixtures[0].Files.Single().Name);
        // What the repository under test carries is not a trusted profile, wherever in it it lies, and whatever it says.
        Assert.Equal(AppRefused.Misplaced, Refused(AppTrusted.Load(Path.Combine(repo, ".llamatree", "app-profiles"), checkouts)));
        Assert.Equal(AppRefused.Misplaced, Refused(AppTrusted.Load(Path.Combine(worktree, "profiles"), checkouts)));
        Assert.Equal(AppRefused.Misplaced, Refused(AppTrusted.Load(temp.Path, checkouts)));   // nor a folder the work is done inside of
        // Nor under a second spelling of it: a folder is the folder it really is.
        var link = Path.Combine(temp.Path, "elsewhere");
        if (OperatingSystem.IsWindows()) FileSystemFixtures.Junction(link, Path.Combine(repo, ".llamatree"));
        else Directory.CreateSymbolicLink(link, Path.Combine(repo, ".llamatree"));
        try
        {
            Assert.Equal(AppRefused.Misplaced, Refused(AppTrusted.Load(Path.Combine(link, "app-profiles"), checkouts)));
            if (OperatingSystem.IsWindows()) Assert.Equal(AppRefused.Misplaced, Refused(AppTrusted.Load(@"\\.\" + Path.Combine(repo, ".llamatree", "app-profiles"), checkouts)));
        }
        finally { Directory.Delete(link); }

        // A file it refers to that changed after it was approved, or went: nothing is seeded from it.
        File.WriteAllText(Path.Combine(data, "one-booking.json"), """{"bookings":[]}""");
        Assert.Equal(AppRefused.ChangedSinceKept, Refused(AppTrusted.Load(data, checkouts)));
        File.Delete(Path.Combine(data, "one-booking.json"));
        Assert.Equal(AppRefused.ChangedSinceKept, Refused(AppTrusted.Load(data, checkouts)));
        Assert.Equal(AppRefused.Unreadable, Refused(AppTrusted.Load(Path.Combine(temp.Path, "nowhere"), checkouts)));
    }

    [Fact]
    public void A_scenario_is_pinned_only_to_a_profile_a_driver_and_a_fixture_that_are_approved_here()
    {
        var pinned = Pinned();

        Assert.Equal((AppKind.Api, 1, 1, 1), (pinned.Spec.Kind, pinned.Spec.ProfileVersion, pinned.Spec.DriverVersion, pinned.Spec.FixtureVersion));
        Assert.Equal(["booking-store", "loopback-port"], pinned.Spec.Resources);          // what its profile needs to itself, filled in
        Assert.Null(pinned.Spec.Authority);                                              // pinned is not approved
        Assert.Equal(["releasePort", "removeStore", "stopProcess"], pinned.Cleanup);
        Assert.Equal(["getJson", "postJson"], pinned.Actions);
        // The plan's pinned fixture is this very scenario, so its digest is the one every ticket's fixtures name.
        Assert.Equal(FactFixtures.Spec(FactFixtures.PinnedSpec).Digest, pinned.Spec.Digest);
        // The window's driver needs the desktop to itself, and that is filled in too.
        Assert.Equal(["booking-store", "desktop-session"], Ok(Trusted().Pin(Ok(AppActions.Read(Window().ToJsonString())))).Spec.Resources);

        string No(Action<JsonObject>? scenario = null, Action<JsonObject>? catalog = null) => Refused(Trusted(catalog).Pin(Ok(AppActions.Read(Booking(scenario)))));
        Assert.Equal(AppRefused.UnknownProfile, No(n => n["profile"] = "booking-api-v2"));
        Assert.Equal(AppRefused.UnknownVersion, No(n => n["profileVersion"] = 2));
        Assert.Equal(AppRefused.UnknownVersion, No(n => n["driverVersion"] = 2));
        Assert.Equal(AppRefused.UnknownVersion, No(n => n["fixtureVersion"] = 3));
        Assert.Equal(AppRefused.UnknownDriver, No(catalog: c => c["drivers"]!.AsArray().RemoveAt(0)));              // not installed here
        Assert.Equal(AppRefused.UnknownFixture, No(n => n["fixture"] = "two-bookings"));
        Assert.Equal(AppRefused.FixtureNotOffered, No(catalog: c => Profile(c)["fixtures"] = new JsonArray("empty")));
        Assert.Equal(AppRefused.KindMismatch, No(n => n["profile"] = "booking-page-v1"));                             // a page's profile, driven as a service
        Assert.Equal(AppRefused.ResourceMissing, No(n => n["resources"] = new JsonArray("booking-store")));
        Assert.Equal(AppRefused.UnknownAction, Refused(Trusted().Pin(FactFixtures.Spec() with { Driver = "browser" })));   // held to its driver's actions first
        // More than it needs may be named, and the newest version is taken where none is said.
        Assert.Equal(["booking-store", "clock", "loopback-port"], Pinned(n => n["resources"] = new JsonArray("loopback-port", "clock", "booking-store")).Spec.Resources);
        Assert.Equal(2, Pinned(catalog: c => { var p = Profile(c).DeepClone(); p["version"] = 2; c["profiles"]!.AsArray().Add(p); }).Spec.ProfileVersion);
    }

    [Fact]
    public void The_identity_kept_with_a_scenario_is_stable_and_changes_with_one_expectation_the_seed_the_drivers_version_or_the_approved_program()
    {
        var first = Pinned();

        // The same scenario and the same profiles, read again and laid out otherwise, are one identity.
        Assert.Equal((first.Spec.Digest, first.Environment, first.Identity), (Pinned().Spec.Digest, Pinned().Environment, Pinned().Identity));
        var again = Ok(Ok(AppTrusted.Read(Trusted().ToJson().ToJsonString())).Pin(Ok(AppActions.Read(first.Spec.ToJson().ToJsonString()))));
        Assert.Equal(first.Identity, again.Identity);
        var reversed = new JsonObject([.. FactFixtures.Node(FactFixtures.BookingSpec).Reverse().Select(p => KeyValuePair.Create(p.Key, p.Value?.DeepClone()))]);
        Assert.Equal(first.Identity, Ok(Trusted().Pin(Ok(AppActions.Read(reversed.ToJsonString())))).Identity);
        // Who approves it is no part of it.
        Assert.Equal(first.Spec.Digest, first.Spec.Approve(AppAuthorityRole.Owner, "approval-1").Digest);
        Assert.True(Canonical.IsDigest(first.Identity) && Canonical.IsDigest(first.Environment));
        Assert.Equal(AppPinned.IdentityOf(first.Spec.Digest, first.Environment), first.Identity);

        static JsonObject Second(JsonObject c, string list)
        {
            var copy = JsonNode.Parse(c[list]![0]!.ToJsonString())!.AsObject();
            copy["version"] = 2;
            c[list]!.AsArray().Add(copy);
            return copy;
        }
        var changed = new (string What, AppPinned Pinned)[]
        {
            ("one expectation", Pinned(n => n["steps"]![1]!["expect"]!["json"]!["count"] = 2)),
            ("a status", Pinned(n => n["steps"]![0]!["expect"]!["status"] = 400)),
            ("what is sent", Pinned(n => n["steps"]![0]!["body"]!["end"] = "2030-01-15T12:00:00Z")),
            ("the seed, by name", Pinned(n => n["fixture"] = "empty")),
            ("the seed's contents under the same name and version", Pinned(catalog: c => c["fixtures"]![0]!["files"] = new JsonArray(new JsonObject { ["name"] = "seed.json", ["digest"] = "sha256:" + new string('a', 64) }))),
            ("the seed's version", Pinned(catalog: c => Second(c, "fixtures"))),
            ("the driver's version, with another build", Pinned(catalog: c => Second(c, "drivers")["build"] = "sha256:" + new string('9', 64))),
            ("the driver's build under the same version", Pinned(catalog: c => c["drivers"]![0]!["build"] = "sha256:" + new string('8', 64))),
            ("the approved program", Pinned(catalog: c => Profile(c)["launch"]!["executable"] = OtherTool)),
            ("the approved program's contents at the same path", Pinned(catalog: c => Profile(c)["launch"]!["digest"] = "sha256:" + new string('c', 64))),
            ("an argument of the approved program", Pinned(catalog: c => Profile(c)["launch"]!["arguments"]!.AsArray().Add("--verbose"))),
            ("what builds it", Pinned(catalog: c => Profile(c)["build"] = null)),
            ("the approved program's version, with another program", Pinned(catalog: c => Second(c, "profiles")["launch"]!["executable"] = OtherTool)),
            ("a file the profile refers to", Pinned(catalog: c => Profile(c)["files"] = new JsonArray(new JsonObject { ["name"] = "appsettings.json", ["digest"] = "sha256:" + new string('b', 64) }))),
            ("required made advisory", Pinned(n => n["required"] = false)),
            // Each version alone, with nothing else of it changed: the number is part of what is approved, not only what it stands for.
            ("the driver's version alone", Pinned(catalog: c => Second(c, "drivers"))),
            ("the approved program's version alone", Pinned(catalog: c => Second(c, "profiles"))),
            ("an expectation taken away", Pinned(n => n["steps"]![1]!.AsObject().Remove("expect"))),
            ("the scenario's own version", Pinned(n => n["version"] = 2)),
        };
        // What is named in the test's name is there by name, each changed alone.
        foreach (var named in new[] { "one expectation", "the seed, by name", "the driver's version alone", "the approved program" }) Assert.Contains(changed, c => c.What == named);
        Assert.Equal((2, first.Driver.Build), (changed.Single(c => c.What == "the driver's version alone").Pinned.Spec.DriverVersion, changed.Single(c => c.What == "the driver's version alone").Pinned.Driver.Build));
        Assert.Equal((2, first.Profile.Launch.ToJson().ToJsonString()), (changed.Single(c => c.What == "the approved program's version alone").Pinned.Spec.ProfileVersion, changed.Single(c => c.What == "the approved program's version alone").Pinned.Profile.Launch.ToJson().ToJsonString()));
        var seen = new Dictionary<string, string> { [first.Identity] = "the scenario as it is" };
        foreach (var (what, pinned) in changed)
        {
            Assert.True(seen.TryAdd(pinned.Identity, what), $"Changing {what} left the identity that of {seen.GetValueOrDefault(pinned.Identity)}.");
            Assert.Equal(pinned.Identity, AppPinned.IdentityOf(pinned.Spec.Digest, pinned.Environment));
        }
        // What only the trusted profiles changed leaves the scenario's own digest, and is caught by the environment's.
        Assert.Equal(first.Spec.Digest, changed.Single(c => c.What == "the approved program").Pinned.Spec.Digest);
        Assert.NotEqual(first.Environment, changed.Single(c => c.What == "the approved program").Pinned.Environment);
        // A new version of the driver or the program is said in the scenario itself, so its own digest moves too.
        Assert.NotEqual(first.Spec.Digest, changed.Single(c => c.What == "the driver's version alone").Pinned.Spec.Digest);
        Assert.NotEqual(first.Spec.Digest, changed.Single(c => c.What == "the approved program's version alone").Pinned.Spec.Digest);
    }
}
