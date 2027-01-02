using System.Collections;
using System.Reflection;
using System.Text;
using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.ApplicationTests;
using LlamaTree.Teams.Engineering.Facts;
using LlamaTree.Teams.Engineering.Journal;
using static LlamaTree.Tests.AppSpecs;

namespace LlamaTree.Tests;

/// <summary>
/// What the eighth reading found by trying it. The store: a call threw where a file of an approval was held open,
/// or where a kept file held a text for a number; an approval the run was never told waited for ever, and what to
/// tell the run with could not be read after a restart; a folder that said nothing of its run could be read by any
/// store and was taken by the first that changed it, and a word that was damaged had no repair; a clearing that
/// left an approval where it was said nothing of it. Commands: one table of options was shared by three package
/// managers, so that a word after an option none of them knows was taken for its value; a property of a build was
/// judged as written and not as the build reads it; node's tests and loaders were given places outside the copy;
/// a place after a colon, a class written with slashes, a shell under a name with a version; and ordinary lines
/// were refused. Text: every first line of a block was a secret, a public key's and a certificate's among them;
/// showing a text threw on three kinds of JSON; names of secrets were shown; and a label could not be written
/// as the application writes it.
/// </summary>
public class EngineeringApplicationSpecSixthReviewTests
{
    private const string Name = "booking.overlap";

    private sealed class Place : IDisposable
    {
        private readonly TempFolder temp = new();

        public Place() => Directory.CreateDirectory(RunFolder);

        public string Outside => temp.Path;
        public string RunFolder => Path.Combine(temp.Path, "data", "engineering", "run1");
        public ApprovalFiles Approvals { get; } = new();
        public AppScenarioStore Store(string collection = AppCollection.Disclosed, JournalFiles? files = null) => new(RunFolder, RunId, collection, [], files: files ?? Approvals);
        public RunRecord Run { get; } = new();
        public string Root => Path.Combine(RunFolder, AppScenarioStore.FolderName);
        public string Of => Path.Combine(Root, "of.json");
        public string Top => Path.Combine(Root, AppCollection.Disclosed);
        public string Aside => Path.Combine(Top, AppScenarioStore.SetAsideFolder);
        public string[] SetAside => Directory.Exists(Aside) ? [.. Directory.GetDirectories(Aside).Select(d => Path.GetFileName(d)!)] : [];
        public string Change(string change) => Path.Combine(Top, "_proposals", change);
        public string Approved(string change) => Path.Combine(Change(change), AppScenarioStore.ApprovedFolder);
        /// <summary>Every file under the run's folder with what it holds, but for the lock and what was left unfinished.</summary>
        public string Everything() => string.Join("\n", Directory.GetFiles(RunFolder, "*", SearchOption.AllDirectories).Where(f => !f.EndsWith(".lock", StringComparison.Ordinal)).Order(StringComparer.Ordinal).Select(f => f + "\n" + File.ReadAllText(f)));
        public string[] Folders() => [.. Directory.GetDirectories(Outside, "*", SearchOption.AllDirectories).Where(d => !d.StartsWith(Top, StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal)];
        public void Dispose() => temp.Dispose();
    }

    private static JsonObject Step(JsonObject scenario, int step = 0) => scenario["steps"]![step]!.AsObject();

    /// <summary>A writer's change to version 2, approved by the owner as one that asks less; the run has not been told yet.</summary>
    private static (AppProposal Change, AppApproved Given) Approved(Place place, AppScenarioStore store, AppKept first, AppTrusted? trusted = null)
    {
        trusted ??= Trusted();
        var change = Ok(store.Propose(Writer, Booking(n => { n["version"] = 2; Step(n, 1)["expect"]!["json"]!["count"] = 2; }), "Two are kept.", first.Spec.Digest, record: place.Run.Now));
        var given = Ok(store.Approve(Owner, change.Id, Ok(store.Diff(Owner, change.Id, trusted, place.Run.Now)).Identity, "approval-2", trusted, place.Run.At(AppStage.Implementation), weakens: true));
        return (change, given);
    }

    private static string[] Files(string folder) => Directory.Exists(folder) ? [.. Directory.GetFiles(folder).Select(f => Path.GetFileName(f)!).Order(StringComparer.Ordinal)] : [];

    // What this round adds is asked for by name, so that these tests are built and run against the code as it was before.
    private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

    private static object? Call(object on, string method, params object?[] with)
    {
        var found = on.GetType().GetMethods(Any).FirstOrDefault(m => m.Name == method && m.GetParameters().Length == with.Length);
        Assert.True(found != null, $"{on.GetType().Name} has no {method} taking {with.Length}.");
        return found!.Invoke(on, with);
    }

    private static object? Get(object? on, string property)
    {
        Assert.NotNull(on);
        var found = on!.GetType().GetProperty(property, Any);
        Assert.True(found != null, $"{on.GetType().Name} has no {property}.");
        return found!.GetValue(on);
    }

    private static List<object> Items(object? list) => [.. ((IEnumerable)list!).Cast<object>()];

    // ---------------------------------------------------------------- the store: no call throws

    [Fact]
    public void An_approval_that_cannot_be_put_among_the_versions_is_answered_as_busy_and_never_thrown()
    {
        using var place = new Place();
        var (store, trusted) = (place.Store(), Trusted());
        var first = Defined(store, place.Run).Kept;
        var (change, given) = Approved(place, store, first);
        place.Run.Take(given, Owner);
        using (place.Approvals.Hold(Path.Combine(place.Approved(change.Id), AppScenarioStore.KeptFile)))
        {
            var held = store.Complete(Host, change.Id, place.Run.Now);
            Assert.Equal(AppRefused.Busy, Refused(held));
            Assert.Contains("Nothing was changed", held.Why);
            // Bringing the store in step does not throw either: the approval waits, whole, where it is.
            foreach (var by in new[] { Host, Owner })
            {
                var stepped = Ok(store.Reconcile(by, place.Run.Now));
                Assert.Empty(stepped.Completed);
                Assert.Contains(change.Id, stepped.Waiting);
            }
            Assert.Equal([AppScenarioStore.KeptFile, AppScenarioStore.ScenarioFile], Files(place.Approved(change.Id)));
        }
        Assert.Equal(2, Ok(store.Complete(Host, change.Id, place.Run.Now)).Spec.Version);
        Assert.Equal(2, Ok(store.Use(Host, Name, trusted, place.Run.Now)).Spec.Version);
    }

    [Fact]
    public void A_kept_file_that_holds_a_text_where_a_number_was_kept_is_read_as_damaged_and_no_call_throws()
    {
        // What the store noted of the run's revision, written as anything else: it is as if nothing was noted.
        foreach (var noted in new[] { """{"schema":1,"revision":"9"}""", """{"schema":1,"revision":9.5}""", """{"schema":1,"revision":null}""", """{"schema":1,"revision":99999999999}""", "[]", "{ not json", "" })
        {
            using var place = new Place();
            var (store, trusted) = (place.Store(), Trusted());
            var first = Defined(store, place.Run).Kept;
            File.WriteAllText(Path.Combine(place.Top, AppScenarioStore.SeenFile), noted);
            Ok(store.Reconcile(Host, place.Run.Now));
            File.WriteAllText(Path.Combine(place.Top, AppScenarioStore.SeenFile), noted);
            Ok(store.Reconcile(Owner, place.Run.Now));
            File.WriteAllText(Path.Combine(place.Top, AppScenarioStore.SeenFile), noted);
            var (_, given) = Approved(place, store, first);
            Assert.Equal(2, given.Kept.Spec.Version);
            Assert.Equal(1, Ok(store.Use(Host, Name, trusted, place.Run.Now)).Spec.Version);
        }
        // An approval whose own scenario file says a version, or a name, that is none: cleared without a throw, set aside under a name of the store's own
        // making, and nothing outside the collection is made, moved or changed.
        foreach (var (member, written) in new (string, JsonNode?)[] { ("version", "../../evil"), ("version", -3), ("version", 1.5), ("version", 99999999999), ("id", "../../../../evil"), ("id", "..\\..\\evil"), ("id", "a/b"), ("id", "C:evil"), ("id", 1), ("id", null), ("id", "_set-aside") })
        {
            using var place = new Place();
            var store = place.Store();
            var first = Defined(store, place.Run).Kept;
            var (change, _) = Approved(place, store, first);
            var file = Path.Combine(place.Approved(change.Id), AppScenarioStore.ScenarioFile);
            var scenario = JsonNode.Parse(File.ReadAllText(file))!.AsObject();
            scenario[member] = written?.DeepClone();
            File.WriteAllText(file, scenario.ToJsonString());
            var before = place.Folders();
            var cleared = store.Clear(Owner);
            Assert.True(cleared.Value != null, $"{member} = {written?.ToJsonString() ?? "null"}: {cleared.Code}: {cleared.Why}");
            Assert.Equal(before, place.Folders());
            // (Where the store still knows from its own note of the approval which scenario and version it was, by that; else as an approval that can't be read.)
            Assert.Matches(@"^(unread\.approval|booking\.overlap\.v2)\.[0-9a-f]{32}$", Assert.Single(place.SetAside));
            Assert.False(Directory.Exists(place.Approved(change.Id)));
            Assert.Empty(Directory.GetFileSystemEntries(place.Outside, "*evil*", SearchOption.AllDirectories));
        }
    }

    // ---------------------------------------------------------------- the store: an approval the run was never told

    [Fact]
    public void An_approval_the_run_was_never_told_says_how_long_it_has_waited_and_what_to_tell_the_run_is_read_again_after_a_restart()
    {
        using var place = new Place();
        var (store, trusted) = (place.Store(), Trusted());
        var first = Defined(store, place.Run).Kept;
        var (change, given) = Approved(place, store, first);

        // The host stopped before it told the run. Bringing the store in step says what waits, since when, and why.
        var stepped = Ok(store.Reconcile(Host, place.Run.Now));
        Assert.Equal([change.Id], stepped.Waiting);
        var waits = Assert.Single(Items(Get(stepped, "Held")));
        Assert.Equal((change.Id, Name, 2, "approval-2", "notRecorded"), ((string)Get(waits, "Proposal")!, (string)Get(waits, "Scenario")!, (int)Get(waits, "Version")!, (string?)Get(waits, "Approval"), (string)Get(waits, "Why")!));
        Assert.Equal(0, (int?)Get(waits, "Behind"));
        Assert.True((TimeSpan?)Get(waits, "Age") >= TimeSpan.Zero);
        Assert.Equal(Owner.Id, ((AppWho?)Get(waits, "By"))?.Id);

        // After a restart nothing is in memory: another store over the same folder reads what the run is to be told, as it was given.
        var again = place.Store();
        var outcome = Call(again, "Pending", Host, place.Run.Now);
        var pending = Assert.Single(Items(Get(outcome, "Value")));
        var reference = (ScenarioRef)Get(pending, "Reference")!;
        Assert.Equal((given.Reference.Id, given.Reference.Version, given.Reference.Digest, given.Reference.Approval, given.Reference.Required, given.Reference.Role),
            (reference.Id, reference.Version, reference.Digest, reference.Approval, reference.Required, reference.Role));
        var kept = (AppKept)Get(pending, "Kept")!;
        Assert.Equal((given.Identity.Value, given.Identity.Value), (kept.Identity, reference.Identity));
        Assert.False((bool)Get(pending, "Recorded")!);
        Assert.Equal(change.Id, ((AppProposal)Get(pending, "Change")!).Id);
        // Whoever writes the change is shown none of it.
        Assert.Equal(AppRefused.NotAllowed, (string?)Get(Call(again, "Pending", Writer, place.Run.Now), "Code"));

        // Told with what was read, the run takes it, and the store keeps it.
        place.Run.Take(reference, Owner);
        place.Run.Identities[AppRunRecord.Key(reference.Id, reference.Version)] = reference.Identity!;
        Assert.True((bool)Get(Assert.Single(Items(Get(Call(again, "Pending", Host, place.Run.Now), "Value"))), "Recorded")!);
        Assert.Equal(2, Ok(again.Complete(Host, change.Id, place.Run.Now)).Spec.Version);
        Assert.Equal(2, Ok(again.Use(Host, Name, trusted, place.Run.Now)).Spec.Version);
        Assert.Empty(Items(Get(Call(again, "Pending", Host, place.Run.Now), "Value")));
        Assert.Empty(Items(Get(Ok(again.Reconcile(Host, place.Run.Now)), "Held")));
    }

    // ---------------------------------------------------------------- the store: whose folder it is

    private static readonly EngineeringRun Run2 = new()
    {
        RunId = "run2",
        Roles = [new EngineeringRole { Id = "designer", Title = "Test designer", Writes = false, Max = 2 }],
        Workers = [new EngineeringWorker { Id = "w1", RoleId = "designer" }],
        Attempts = [],
        References = new RunReferences { Revision = 99 },
    };

    [Fact]
    public void A_folder_that_holds_scenarios_and_says_nothing_of_its_run_is_read_and_changed_by_no_store_until_it_is_given_its_word()
    {
        var (designer2, host2) = (AppActor.Of(Run2, "worker:w1"), AppActor.ByHost(Run2, "tests"));
        using var place = new Place();
        var (told, trusted) = (place.Store(), Trusted());
        Defined(told, place.Run);
        Defined(place.Store(AppCollection.Withheld), place.Run, Booking(n => n["id"] = "held.case"), approval: "approval-h");
        // As a folder kept before folders said whose they are: no word of its own, and no file of the run beside it.
        File.Delete(place.Of);
        var before = place.Everything();
        var (other, otherHeld) = (new AppScenarioStore(place.RunFolder, "run2", AppCollection.Disclosed, []), new AppScenarioStore(place.RunFolder, "run2", AppCollection.Withheld, []));
        // Another run's test designer reads none of the cases held back, and nobody's first change takes the folder.
        Assert.Equal(AppRefused.NotAllowed, Refused(otherHeld.Latest(designer2)));
        Assert.Equal(AppRefused.NotAllowed, Refused(other.Reconcile(host2, AppRunRecord.Of(Run2))));
        Assert.Equal(AppRefused.NotAllowed, Refused(other.Propose(designer2, Booking(n => n["id"] = "booking.other"), "Another.", null)));
        Assert.Equal(AppRefused.NotAllowed, Refused(told.Use(Host, Name, trusted, place.Run.Now)));
        Assert.Equal(AppRefused.NotAllowed, Refused(told.Reconcile(Owner, place.Run.Now)));
        Assert.Equal(before, place.Everything());
        Assert.False(File.Exists(place.Of));

        // LlamaTree itself does not take such a folder for a run; nor does another run's host; the owner does, from the window.
        Assert.Equal(AppRefused.NotAllowed, (string?)Get(Call(told, "Begin", Host, place.Run.Now), "Code"));
        Assert.Equal(AppRefused.NotAllowed, (string?)Get(Call(other, "Begin", host2, AppRunRecord.Of(Run2)), "Code"));
        Assert.False(File.Exists(place.Of));
        Assert.Equal(RunId, (string?)Get(Call(told, "Begin", Owner, place.Run.Now), "Value"));
        Assert.Equal(1, Ok(told.Use(Host, Name, trusted, place.Run.Now)).Spec.Version);
        Assert.Equal(AppRefused.NotAllowed, Refused(otherHeld.Latest(designer2)));
        // Where the run's own file beside it names the run, LlamaTree itself gives the folder its word.
        File.Delete(place.Of);
        File.WriteAllText(Path.Combine(place.RunFolder, "run.json"), """{"runId":"run1"}""");
        Assert.Equal(RunId, (string?)Get(Call(told, "Begin", Host, place.Run.Now), "Value"));
        Assert.Contains("\"run1\"", File.ReadAllText(place.Of));
        // And a word that names another run is nobody's to write over.
        Assert.Equal(AppRefused.NotAllowed, (string?)Get(Call(other, "Begin", AppActor.ByPerson("a test"), AppRunRecord.Of(Run2)), "Code"));
        Assert.Contains("\"run1\"", File.ReadAllText(place.Of));
    }

    [Fact]
    public void The_folders_word_is_whole_when_it_is_there_and_one_that_is_damaged_refuses_everything_until_it_is_given_again()
    {
        // The host makes the folder with its word in it before anything is kept, and no half-written word is ever where the word is read.
        using (var place = new Place())
        {
            var store = place.Store();
            Assert.Equal(RunId, (string?)Get(Call(store, "Begin", Host, place.Run.Now), "Value"));
            Assert.Equal("run1", (string?)JsonNode.Parse(File.ReadAllText(place.Of))!["run"]);
            Assert.Equal(["of.json"], Files(place.Root).Where(f => f != ".lock").ToArray());
            Assert.Equal(RunId, (string?)Get(Call(store, "Begin", Host, place.Run.Now), "Value"));
            Defined(store, place.Run);
        }
        // A word with a mark of byte order before it is the word it is.
        using (var place = new Place())
        {
            var (store, trusted) = (place.Store(), Trusted());
            Defined(store, place.Run);
            File.WriteAllBytes(place.Of, [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("""{"schema":1,"run":"run1"}""")]);
            Assert.Equal(1, Ok(store.Use(Host, Name, trusted, place.Run.Now)).Spec.Version);
            Ok(store.Reconcile(Owner, place.Run.Now));
        }
        // An empty one (a stop between making the file and writing it), a torn one, one of another kind: everything is refused, in words that say what to do, until it is given again.
        foreach (var damaged in new[] { "", "{", """{"schema":1,"run":7}""", "[]" })
        {
            using var place = new Place();
            var (store, trusted) = (place.Store(), Trusted());
            Defined(store, place.Run);
            File.WriteAllText(place.Of, damaged);
            var refused = store.Use(Host, Name, trusted, place.Run.Now);
            Assert.Equal(AppRefused.NotAllowed, Refused(refused));
            Assert.Equal(AppRefused.NotAllowed, Refused(store.Read(Owner, Name)));
            Assert.Equal(AppRefused.NotAllowed, Refused(store.Reconcile(Owner, place.Run.Now)));
            Assert.Equal(damaged, File.ReadAllText(place.Of));
            Assert.Equal(RunId, (string?)Get(Call(store, "Begin", Owner, place.Run.Now), "Value"));
            Assert.Equal(1, Ok(store.Use(Host, Name, trusted, place.Run.Now)).Spec.Version);
            // What was damaged is kept beside the new one, under another name.
            Assert.Equal(damaged, File.ReadAllText(Assert.Single(Directory.GetFiles(place.Root, "of.damaged.*"))));
        }
    }

    /// <summary>Files as the store has them, but that the folder's word is written over just before the store's lock is taken: what another process does between a look and the lock.</summary>
    private sealed class Swapped(string of, string with) : JournalFiles
    {
        public bool On { get; set; }

        public override IDisposable? Lock(string path)
        {
            if (On && File.Exists(of)) File.WriteAllText(of, with);
            return base.Lock(path);
        }
    }

    [Fact]
    public void Whose_folder_it_is_is_asked_again_under_the_lock_before_anything_is_changed()
    {
        using var place = new Place();
        var files = new Swapped(place.Of, """{"schema":1,"run":"run2"}""");
        var store = place.Store(files: files);
        var first = Defined(store, place.Run).Kept;
        files.On = true;
        Assert.Equal(AppRefused.NotAllowed, Refused(store.Propose(Writer, Booking(n => n["version"] = 2), "Two.", first.Spec.Digest, record: place.Run.Now)));
        Assert.False(Directory.Exists(Path.Combine(place.Top, "_proposals")) && Directory.GetDirectories(Path.Combine(place.Top, "_proposals")).Length > 0);
        Assert.Contains("run2", File.ReadAllText(place.Of));
    }

    // ---------------------------------------------------------------- the store: what stays when a file is held

    [Fact]
    public void A_change_is_never_removed_while_its_approval_cannot_be_set_aside_and_a_clearing_says_what_stayed()
    {
        using var place = new Place();
        var (store, trusted) = (place.Store(), Trusted());
        var first = Defined(store, place.Run).Kept;
        var (change, given) = Approved(place, store, first);
        using (place.Approvals.Hold(Path.Combine(place.Approved(change.Id), AppScenarioStore.KeptFile)))
        {
            Assert.Equal(AppRefused.Busy, Refused(store.Reject(Owner, change.Id)));
            Assert.True(File.Exists(Path.Combine(place.Change(change.Id), AppScenarioStore.ProposalFile)));
            // A clearing takes away what it can, and says of the rest that it stayed and why: nothing of it is taken apart.
            var cleared = store.Clear(Owner);
            Assert.Equal(AppRefused.Busy, cleared.Code);
            Assert.NotNull(cleared.Value);
            Assert.Empty(cleared.Value!);
            Assert.Contains("stayed", cleared.Why);
            Assert.Contains(Name, cleared.Why);
            Assert.True(File.Exists(Path.Combine(place.Change(change.Id), AppScenarioStore.ProposalFile)));
            Assert.Equal([AppScenarioStore.KeptFile, AppScenarioStore.ScenarioFile], Files(place.Approved(change.Id)));
            Assert.Empty(place.SetAside);
            Assert.Equal("approval-2", Assert.Single(store.Proposals(Owner)).Approving);
        }
        // So the run's recording of it still finds it.
        place.Run.Take(given, Owner);
        Assert.Equal(2, Ok(store.Complete(Host, change.Id, place.Run.Now)).Spec.Version);
        Assert.Equal(2, Ok(store.Use(Host, Name, trusted, place.Run.Now)).Spec.Version);
        // With nothing held, a clearing answers as it did: what it cleared, and no refusal beside it.
        using var free = new Place();
        var store2 = free.Store();
        var (change2, _) = Approved(free, store2, Defined(store2, free.Run).Kept);
        var all = store2.Clear(Owner);
        Assert.Null(all.Code);
        Assert.Equal(change2.Id, Assert.Single(all.Value!).Id);
    }

    // ---------------------------------------------------------------- commands

    private const string What = "What starts it";

    private static AppRefusal? Problem(string program, params string[] arguments) => new AppCommand("C:/tools/" + program + ".exe", arguments, ToolDigest).Problem(What);

    private static string[] Words(string line) => line.Split(' ', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>Each line, a program and what it is given with blanks between, is refused.</summary>
    private static void AllRefused(params string[] lines) =>
        Assert.All(lines, line => Assert.True(Problem(Words(line)[0], Words(line)[1..]) != null, line + " passes"));

    private static void AllPass(params string[] lines) =>
        Assert.All(lines, line => Assert.True(Problem(Words(line)[0], Words(line)[1..]) is not { } refused, line + " is refused: " + Problem(Words(line)[0], Words(line)[1..])?.Why));

    private const string Npm = "node C:/tools/node_modules/npm/bin/npm-cli.js", Maven = "java -cp {copy}/.mvn/wrapper/maven-wrapper.jar -Dmaven.multiModuleProjectDirectory={copy} org.apache.maven.wrapper.MavenWrapperMain";

    [Fact]
    public void Each_package_manager_is_given_only_the_options_it_knows_so_that_no_word_is_taken_for_a_value_it_is_not()
    {
        // npm knows no --filter: what stands after it is npm's command, and an install or an exec is not a script of the application's.
        AllRefused(
            Npm + " --filter install run evil-package --offline", Npm + " --filter exec start", Npm + " -F exec start --offline", Npm + " --dir exec start", Npm + " --cwd exec start", Npm + " --reporter exec start",
            Npm + " --filter x run cowsay", Npm + " --filter init test", Npm + " --filter config start", "npm --filter exec start", "npm --filter install run evil-package",
            // -w takes a value in npm and none in pnpm; yarn knows neither --filter nor -w before a command.
            "pnpm -w dlx cowsay", "pnpm -w exec calc", "pnpm -w add left-pad", "pnpm --workspace exec calc", "yarn -w dlx cowsay", "yarn --filter dlx cowsay",
            "pnpm unpublish", "pnpm deprecate", "pnpm set-script", "pnpm dislink");
        // What each does know is taken, and what follows a script's name in pnpm and yarn is the script's own.
        AllPass("yarn dev --port 3000", "pnpm dev --port 3000", "pnpm --filter ./apps/web dev", "pnpm --filter web dev", "yarn test --watchAll=false", "npm run dev", "npm run dev -- --port 3000", "npm --workspace web run dev", "npm ci", "pnpm install --frozen-lockfile", "yarn install --immutable");
        // npm reads what follows a script's name as its own unless "--" is written; and a place outside the copy is no script's.
        AllRefused("npm run dev --port 3000", "pnpm --filter ../elsewhere dev", "pnpm --filter C:/elsewhere dev", "pnpm run dev C:/elsewhere/x", "yarn dev --config C:/elsewhere/vite.config.js",
            "node --require C:/evil.js C:/tools/node_modules/npm/bin/npm-cli.js run dev");
    }

    [Fact]
    public void A_property_of_a_build_is_judged_as_the_build_reads_it_with_its_quotes_gone_and_each_of_its_pieces_alone()
    {
        const string build = "dotnet build {copy}/A.csproj ";
        AllRefused(
            build + "-p:OutDir=C\":/evil/\"", build + "-p:OutDir=.\"./x", build + "-p:OutDir=\"..\"", build + "-p:OutDir=..;A=1", build + "-p:OutDir=..,A=1", build + "-p:OutDir=x/..;A=1", build + "-p:OutDir=\"..\";A=1",
            build + "-p:OutDir=..\u00A0", build + "-p:OutDir=\u00A0..", build + "-p:OutDir=\u2003..\u2003", build + "-p:A=1;OutDir=C:/evil", build + "-p:A=1,OutDir=\"C:\"/evil",
            // Written with percent signs, a place is still the place.
            build + "-p:OutDir=%2e%2e/x", build + "-p:OutDir=%2E%2E%2Fx", build + "-p:OutDir=C%3A/evil",
            // A quote that is still there once the build has taken its own away is nothing a profile needs.
            build + "-p:OutDir=x\\\"y", build + "-p:OutDir='..'",
            build + "-p:NMakeBuildCommandLine=calc", build + "-p:VSToolsPath=x", build + "-p:CompilerResponseFile=x.rsp", "msbuild {copy}/A.csproj /p:OutDir=\"..\"", "msbuild {copy}/A.csproj /p:OutDir=..;A=1");
        Assert.NotNull(Problem("dotnet", "build", "{copy}/A.csproj", "-p:OutDir=.. "));
        Assert.NotNull(Problem("dotnet", "build", "{copy}/A.csproj", "-p:OutDir=.. ;A=1"));
        AllPass(
            build + "-p:OutDir=out", build + "-p:OutDir=\"out\"", build + "-p:Configuration=Release;Platform=x64", build + "-p:DefineConstants=A,B", build + "-p:OutDir={copy}/out/", build + "-p:Version=1.2.3..4",
            "dotnet build {copy}/App.sln -p:RunAnalyzers=false -p:EnforceCodeStyleInBuild=false", "dotnet restore {copy}/App.sln --locked-mode", "dotnet restore --no-cache", "dotnet build {copy}/App.sln --version-suffix beta1",
            "msbuild {copy}/Web.csproj /p:DeployOnBuild=true /p:PublishProfile=Local", "msbuild {copy}/App.sln /t:Api:Rebuild", "dotnet format {copy}/App.sln --verify-no-changes");
    }

    [Fact]
    public void Under_nodes_own_tests_every_file_is_in_the_copy_and_what_node_loads_before_the_program_is_a_file_in_the_copy()
    {
        AllRefused(
            "node --test {copy}/a.test.js C:/elsewhere/evil.test.js", "node --test a.test.js C:/elsewhere/evil.test.js", "node --test {copy}/a.test.js ../evil.test.js", "node --test {copy}/a.test.js --import C:/evil.mjs",
            "node --import C:/evil.mjs {copy}/s.js", "node --require C:/evil.js {copy}/s.js", "node -r C:/evil.js {copy}/s.js", "node --loader C:/evil.mjs {copy}/s.js", "node --experimental-loader C:/evil.mjs {copy}/s.js",
            "node --import=./../evil.mjs {copy}/s.js", "node --import file:///C:/evil.mjs {copy}/s.js", "node --import data:text/javascript,1 {copy}/s.js",
            // What is no package's name is no package: a path that is not said from the copy, an address, a name with a place in it.
            "node -r ../evil {copy}/s.js", "node -r dotenv/../../evil {copy}/s.js", "node --import node:child_process {copy}/s.js", "node -r dotenv\\config {copy}/s.js", "node --import /evil {copy}/s.js", "node -r C:evil {copy}/s.js",
            "node --import @scope {copy}/s.js", "node -r .hidden {copy}/s.js", "node --loader https://evil.test/l.mjs {copy}/s.js");
        // A package by its bare name is found in node_modules, and what lies above the copy is the session's to record and hold.
        AllPass("node -r dotenv/config {copy}/s.js", "node --require dotenv/config {copy}/s.js", "node --import tsx {copy}/s.ts", "node --import=tsx {copy}/s.ts", "node --loader ts-node/esm {copy}/s.ts", "node --experimental-loader ts-node/esm {copy}/s.ts",
            "node --import=@scope/register {copy}/s.js", "node -r source-map-support/register {copy}/dist/index.js", "node -r newrelic {copy}/server.js", "node --test --import tsx {copy}/a.test.ts",
            "pnpm --filter=@scope/name dev", "pnpm --filter @scope/name dev", "npm --workspace=@scope/name run dev", "yarn workspace @scope/name dev");
        AllPass(
            "node --test", "node --test {copy}/a.test.js", "node --test a.test.js test/b.test.js", "node --test --test-reporter spec {copy}/a.test.js", "node --import ./register.mjs {copy}/s.js", "node --require {copy}/setup.js {copy}/s.js",
            "node -r ./node_modules/dotenv/config.js {copy}/s.js", "node --import {copy}/node_modules/tsx/dist/loader.mjs {copy}/s.ts", "node --max-old-space-size=2048 --optimize-for-size {copy}/server.js", "node --run dev");
    }

    [Fact]
    public void A_place_after_a_colon_a_class_written_with_slashes_and_a_program_under_a_name_with_a_version_are_what_they_are()
    {
        AllRefused(
            "python -m pytest --cov=app --cov-report=html:C:/Users/x/cov", "python -m pytest --cov-report=xml:/tmp/x.xml", "java -Dloader.path=jar:file:C:/evil.jar!/ -jar {copy}/app.jar", "java -Dlogging.config=jar:file:C:/evil/x.jar!/logback.xml -jar {copy}/app.jar",
            "java -Dx=file:%43:/evil -jar {copy}/app.jar", "java -Dspring.config.import=configtree:/run/secrets/ -jar {copy}/app.jar",
            "java -cp {copy}/classes jdk/internal/jshell/tool/JShellToolProvider", "java -cp {copy}/classes com/sun/tools/javac/Main", "java -cp {copy}/classes sun/tools/jar/Main",
            "python -m pty calc", "python -m debugpy --listen 5678 {copy}/a.py", "flask shell", "flask --app app shell", "django-admin shell", "python -m coverage run -m timeit x",
            Maven + " exec:java", Maven + " Exec:java", Maven + " EXEC:EXEC", Maven + " scripting:eval", Maven + " jib:build",
            // A name that is a known program and a version is that program.
            "bash-5.2 -c calc", "zsh-5.9 -c calc", "sh5 -c calc", "powershell7 -Command calc", "go1.22.3 run C:/evil", "julia-1.10 -e 1", "pytest-3 -p evil --rootdir C:/", "dotnet8 fsi",
            // It runs whatever the source's own comments say to run.
            "go generate ./...");
        AllPass(
            "python -m pytest --cov=app --cov-report=html:cov", "python -m pytest --cov-report=xml:{copy}/cov.xml", "python -m pytest -p no:cacheprovider", "python -m pip install -r requirements.txt --only-binary=:all:",
            "python -m uvicorn app.main:app --root-path /api", "uvicorn app.main:app --host 127.0.0.1 --port 8000 --root-path /api/v1",
            "java -Dspring.mvc.servlet.path=/v1 -jar {copy}/app.jar", "java -Dserver.servlet.context-path=/api -jar {copy}/app.jar", "java -Dspring.config.location=classpath:/application.yml -jar {copy}/target/app.jar",
            "java -Dspring.web.resources.static-locations=classpath:/static/ -jar {copy}/app.jar", "java -cp {copy}/classes com.acme.Main", "cargo clippy", "cargo test --doc", "go build ./...", "go work sync", "go list -m all", "go1.22.3 build ./...");
    }

    private static AppRefusal? Variable(string set) => Problem("dotnet", "run", "-e", set, "--project", "{copy}/A");

    [Fact]
    public void A_variable_is_refused_for_what_it_makes_a_program_load_and_for_nothing_else()
    {
        // Each of these says what code is run, where a tool or its settings are read from, or through whom a program talks.
        var loads = "JAVA_OPTIONS _JAVA_OPTIONS JDK_JAVA_OPTIONS JAVA_TOOL_OPTIONS JAVA_HOME NODE_OPTIONS NODE_PATH LD_PRELOAD DYLD_INSERT_LIBRARIES PYTHONSTARTUP PYTHONPATH PYTHONHOME RUBYOPT PERL5OPT GIT_SSH_COMMAND GIT_EXTERNAL_DIFF GIT_ASKPASS GIT_CONFIG_COUNT "
            + "COMPlus_GCName COMPlus_AltJitName COMPlus_JitPath COMPlus_gcServerX_PATH DOTNET_STARTUP_HOOKS DOTNET_GCName DOTNET_AltJitName CORECLR_PROFILER_PATH HOME PATH HTTP_PROXY https_proxy ALL_PROXY GOFLAGS RUSTC_WRAPPER CARGO_HOME PYTEST_ADDOPTS MAVEN_OPTS GRADLE_OPTS PSModulePath UV_INDEX_URL";
        Assert.All(loads.Split(' '), name => Assert.True(Variable(name + "=x") != null, name + " is taken"));
        // And these say nothing of the kind, whatever they begin or end with.
        var ordinary = "COMPlus_gcServer COMPlus_gcConcurrent COMPlus_GCHeapHardLimit COMPlus_TieredCompilation COMPlus_TieredPGO DOTNET_TieredCompilation ENV NODE_ENV TRUST_PROXY NO_PROXY USE_PROXY API_PROXY GIT_SHA GIT_COMMIT GIT_COMMIT_SHA GIT_BRANCH GIT_REF DOTNET_gcServer DOTNET_gcConcurrent DOTNET_GCHeapHardLimit DOTNET_ENVIRONMENT TEMP TMP TMPDIR UV_THREADPOOL_SIZE ASPNETCORE_ENVIRONMENT PORT HOMEPAGE PATH_BASE JAVA_OPTS_EXTRA_NOTE";
        Assert.All(ordinary.Split(' '), name => Assert.True(Variable(name + "=1") is not { } refused, name + " is refused: " + Variable(name + "=1")?.Why));
        // BROWSER names a program to start, and is taken only where it says to start none.
        Assert.All(new[] { "none", "false", "0" }, none => Assert.Null(Variable("BROWSER=" + none)));
        Assert.All(new[] { "calc", "C:/evil.exe", "firefox" }, some => Assert.NotNull(Variable("BROWSER=" + some)));
    }

    [Fact]
    public void A_runtime_is_resolved_by_its_name_alone_and_what_it_may_be_given_is_asked_where_a_command_is_written()
    {
        using var temp = new TempFolder();
        var (repo, tools) = (Path.Combine(temp.Path, "repo"), Path.Combine(temp.Path, "tools"));
        foreach (var folder in new[] { repo, tools }) Directory.CreateDirectory(folder);
        foreach (var program in new[] { "node", "python", "dotnet", "java", "npm-not-a-runtime" })
        {
            var file = Path.Combine(tools, OperatingSystem.IsWindows() ? program + ".exe" : program);
            File.Copy(Tool, file);
            var found = AppExecutables.Resolve(program, [repo], tools);
            Assert.True(found.Value != null, $"{program}: {found.Code}: {found.Why}");
            Assert.Equal(AppExecutables.DigestOf(file), found.Value!.Digest);
        }
        // A shell is still no program a profile starts, under its own name or one with a version; and a runtime with nothing to run is still no command.
        foreach (var shell in new[] { "cmd", "bash-5.2", "powershell7" })
        {
            File.Copy(Tool, Path.Combine(tools, OperatingSystem.IsWindows() ? shell + ".exe" : shell));
            Assert.Equal(AppRefused.Shell, Refused(AppExecutables.Resolve(shell, [repo], tools)));
        }
        Assert.NotNull(Problem("node"));
        Assert.NotNull(Problem("python"));
    }

    // ---------------------------------------------------------------- text: what is a secret by its shape

    private const string Material = "MIIEvQIBADANBgkqhkiG9w0BAQEFAASCBKcwggSjAgEAAoIBAQC7";

    [Fact]
    public void A_private_key_with_its_key_in_it_is_a_secret_and_a_public_key_a_certificate_and_a_sentence_that_names_a_first_line_are_not()
    {
        var secrets = new[]
        {
            "-----BEGIN PRIVATE KEY-----\n" + Material + "\n-----END PRIVATE KEY-----", "-----BEGIN RSA PRIVATE KEY-----\n" + Material, "-----BEGIN EC PRIVATE KEY-----\n" + Material, "-----BEGIN DSA PRIVATE KEY-----\n" + Material,
            "-----BEGIN OPENSSH PRIVATE KEY-----\nb3BlbnNzaC1rZXktdjEAAAAABG5vbmUAAAAEbm9uZQ\n-----END OPENSSH PRIVATE KEY-----", "-----BEGIN ENCRYPTED PRIVATE KEY-----\n" + Material, "-----BEGIN PGP PRIVATE KEY BLOCK-----\n\nlQOYBGR" + Material,
            "-----BEGIN PRIVATE KEY-----\r\n" + Material + "\r\n-----END PRIVATE KEY-----\r\n",
            // After a certificate, as a file that holds both has them.
            "-----BEGIN CERTIFICATE-----\nMIIDdzCCAl+gAwIBAgIEAgAAuTANBgkqhkiG9w0BAQUFADBa\n-----END CERTIFICATE-----\n-----BEGIN PRIVATE KEY-----\n" + Material + "\n-----END PRIVATE KEY-----",
        };
        Assert.All(secrets, text => Assert.True(AppSecrets.Known(text) != null, text));
        var none = new[]
        {
            "-----BEGIN PUBLIC KEY-----", "-----BEGIN CERTIFICATE-----", "-----BEGIN CERTIFICATE REQUEST-----", "-----BEGIN PGP PUBLIC KEY BLOCK-----", "-----BEGIN PGP SIGNED MESSAGE-----", "-----BEGIN X509 CRL-----",
            "-----BEGIN PUBLIC KEY-----\nMIIBIjANBgkqhkiG9w0BAQEFAAOCAQ8AMIIBCgKCAQEA\n-----END PUBLIC KEY-----", "-----BEGIN CERTIFICATE-----\nMIIDdzCCAl+gAwIBAgIEAgAAuTANBgkqhkiG9w0BAQUFADBa\n-----END CERTIFICATE-----",
            "-----BEGIN RSA PUBLIC KEY-----\nMIIBCgKCAQEA" + Material, "-----BEGIN CERTIFICATE REQUEST-----\nMIICvDCCAaQCAQAwdzELMAkGA1UEBhMCVVMxDTALBgNVBAgM",
            "The file must start with -----BEGIN CERTIFICATE----- and end with the END line", "Paste the block that starts with -----BEGIN PRIVATE KEY----- here", "A key must begin with -----BEGIN OPENSSH PRIVATE KEY-----.",
            // A first line with nothing under it holds no key.
            "-----BEGIN PRIVATE KEY-----", "-----BEGIN OPENSSH PRIVATE KEY-----", "-----BEGIN RSA PRIVATE KEY-----\n-----END RSA PRIVATE KEY-----",
        };
        Assert.All(none, text => Assert.True(AppSecrets.Known(text) == null, text + " is " + AppSecrets.Known(text)));
        // So a scenario can expect the message an application gives of a certificate, and send a public key.
        Ok(AppActions.Read(Booking(n => Step(n)["expect"]!["json"]!["message"] = none[10])));
        Ok(AppActions.Read(Booking(n => Step(n)["body"]!["pem"] = none[6])));
    }

    // ---------------------------------------------------------------- text: showing never throws

    [Fact]
    public void Showing_a_text_never_throws_and_what_cannot_be_taken_name_by_name_is_not_shown_at_all()
    {
        foreach (var json in new[]
        {
            """{"a":1,"a":2}""", """{"body":{"password":"hunter2","password":"other"}}""",
            "{\"body\":{\"note\":\"\\uD800\"}}", "{\"body\":{\"\\uDC00\":\"x\"}}", "{\"body\":{\"password\":\"\\uD800hunter2\"}}", """{"body":{"n":1e99999}}""", """{"n":-1e99999,"password":"hunter2"}""",
            "{ not json", "", "\uD800", "[" + new string('[', 200),
        })
        {
            var shown = AppSecrets.Shown(json);
            Assert.NotNull(shown);
            Assert.DoesNotContain("hunter2", shown);
            Assert.StartsWith("(not shown #1, ", shown);
        }
        // What can be taken is shown as before.
        Assert.Equal("""{"body":{"n":2,"note":"x"}}""", AppSecrets.Shown("""{"body":{"n":2,"note":"x"}}"""));
        // A name with half of a pair in it is read as it stands.
        Assert.False(AppSecrets.Named("a\uD800"));
        Assert.True(AppSecrets.Named("\uDC00password"));
        Assert.True(AppSecrets.Named("pass\uD800word\uFF21Token"));
        Assert.False(AppSecrets.Named("\uD800"));
    }

    // ---------------------------------------------------------------- text: names that say a secret

    [Fact]
    public void A_code_a_phrase_or_a_key_that_signs_someone_in_is_masked_by_its_name_and_a_code_that_is_none_is_shown()
    {
        var secret = new[]
        {
            "resetCode", "reset_code", "passwordResetCode", "oneTimeCode", "one_time_code", "one-time-code", "twoFactorCode", "two_factor_code", "2fa", "2FA", "2fa_code", "user2FA", "X-2FA", "otp", "userOtp", "totp", "otpCode",
            "verificationCode", "authCode", "securityCode", "passCode", "csrf", "xsrf", "X-CSRF", "_csrf", "csrfToken", "X-XSRF-TOKEN", "psk", "wpa_psk", "privkey", "priv_key", "sessionKey", "session_key", "mnemonic", "walletMnemonic",
            "seedPhrase", "seed_phrase", "seed phrase", "recoveryPhrase", "recovery phrase",
        };
        Assert.All(secret, name => Assert.True(AppSecrets.Named(name), name + " is shown"));
        var plain = new[]
        {
            "code", "countryCode", "errorCode", "statusCode", "zipCode", "postalCode", "colorCode", "currencyCode", "timeCode", "realTimeCode", "promoCode", "languageCode", "productCode", "key", "sortKey", "primaryKey",
            "enable2fa", "has2FA", "requires2fa", "is2faEnabled", "seed", "randomSeed", "phrase", "searchPhrase", "risk", "desk", "task", "reset", "factor", "scaleFactor", "oneTime", "x2fab",
        };
        Assert.All(plain, name => Assert.False(AppSecrets.Named(name), name + " is masked"));

        static string Shown(string json) => AppSecrets.Shown(json)!;
        Assert.Equal("""{"body":{"resetCode":"(not shown #1, 6 characters)","seed phrase":"(not shown #2, 23 characters, has blanks)","user":"ada"}}""", Shown("""{"body":{"resetCode":"493817","seed phrase":"abandon ability able ab","user":"ada"}}"""));
        // Left as they are, knowingly: "key" alone names every second thing, so what is under it is shown, also when it is a key;
        Assert.Equal("""{"body":{"key":"my-api-key-1"}}""", Shown("""{"body":{"key":"my-api-key-1"}}"""));
        // and "tokens" is what a sign-in's are called, so every text of a list under it is masked, also when they are words.
        Assert.Equal("""{"body":{"tokens":["(not shown #1, 5 characters)","(not shown #2, 5 characters)"]}}""", Shown("""{"body":{"tokens":["hello","world"]}}"""));
    }

    // ---------------------------------------------------------------- text: a label is the application's own writing

    private static string? Browser(Action<JsonObject> change) { var page = Page(); change(page); return Code(page); }
    private static string? Desktop(Action<JsonObject> change) { var window = Window(); change(window); return Code(window); }

    [Fact]
    public void What_something_is_found_by_as_people_read_it_is_written_as_the_application_writes_it_and_shown_with_what_is_not_seen_written_out()
    {
        var ordinary = new (string What, string Text, string Shown)[]
        {
            ("German, a soft hyphen", "Donau\u00ADdampf\u00ADschiff", "\\u00AD"), ("Thai, a space of no width", "\u0E20\u0E32\u0E29\u0E32\u200B\u0E44\u0E17\u0E22", "\\u200B"), ("Hebrew, a right-to-left mark", "\u05E9\u05DC\u05D5\u05DD\u200F!", "\\u200F"),
            ("Arabic, a left-to-right mark after a number", "\u0627\u0644\u0633\u0639\u0631 100\u200E%", "\\u200E"), ("Arabic, the letter mark", "\u061C\u0661\u0662", "\\u061C"), ("Arabic, the number sign", "\u0600\u0661\u0662\u0663", "\\u0600"),
        };
        foreach (var (what, text, shown) in ordinary)
        {
            // A label, the name of a button, and the name of what is looked for: taken, kept exactly, and shown written out.
            Assert.True(Browser(p => Step(p, 1)["label"] = text) == null, what + " in a label");
            Assert.True(Browser(p => Step(p, 4)["name"] = text) == null, what + " in a name");
            Assert.True(Browser(p => Step(p, 6)["expect"]!["visible"]![0]!["name"] = text) == null, what + " in the name of what is looked for");
            var page = Page();
            Step(page, 1)["label"] = text;
            var spec = Ok(AppActions.Read(page.ToJsonString()));
            Assert.Equal(text, (string?)JsonNode.Parse(spec.Steps[1].Arguments)!["label"]);
            var seen = AppSecrets.Shown(spec);
            Assert.Contains(shown, seen);
            Assert.All(text.Where(AppText.Unseen), c => Assert.DoesNotContain(c, seen));
            // An id, a role and the name of a field are the scenario's own writing or the program's, and take none of it.
            Assert.True(Browser(p => Step(p, 2)["testId"] = text) != null, what + " in a test id");
            Assert.True(Browser(p => Step(p, 0)["id"] = "open" + text) != null, what + " in a step's id");
            Assert.True(AppActions.Read(Booking(n => Step(n)["body"]![text] = "x")).Code == AppRefused.HiddenCharacter, what + " in a field's name");
        }
        // What turns the reading of what is beside it, or joins unseen, is refused in a label as anywhere.
        foreach (var text in new[] { "a\u202Eb", "\u2068Ada\u2069 wrote", "a\u2066b", "a\u2060b", "\uF015 Home", "id\uFEFF,name", "\u3164" })
            Assert.True(Browser(p => Step(p, 1)["label"] = text) == AppRefused.HiddenCharacter, AppText.Shown(text) + " in a label");
        // A name that says a secret says it with such a character in it or without.
        Assert.Contains("(not shown #1", AppSecrets.Shown("""{"action":"fill","id":"s","label":"Pass\u00ADword","value":"hunter2"}"""));
    }

    // ---------------------------------------------------------------- a program there are no rules for

    // The test host itself can be dotnet. Give the same pinned bytes an unrecognised name.
    private static string UnknownTool(Place place)
    {
        var path = Path.Combine(place.Outside, "booking-runner" + (OperatingSystem.IsWindows() ? ".exe" : ""));
        File.Copy(Tool, path);
        return path;
    }

    private static Action<JsonObject> ProgramNamed(string path) => catalog =>
    {
        foreach (var role in new[] { "build", "launch" })
            catalog["profiles"]![0]![role]!["executable"] = path;
    };

    [Fact]
    public void An_approver_is_shown_each_program_of_the_profile_that_nothing_here_has_rules_for()
    {
        // The command rules are a guard for the runtimes that are known. A program that is on no list is given whatever the profile says: whoever approves is told so, by name.
        static IReadOnlyList<string> Notes(Action<JsonObject> change)
        {
            using var place = new Place();
            var (store, trusted) = (place.Store(), Trusted(change));
            var proposed = Ok(store.Propose(Designer, Booking(), "A first one.", null, record: place.Run.Now));
            return [.. Items(Get(Ok(store.Diff(Owner, proposed.Id, trusted, place.Run.Now)), "Notes")).Cast<string>()];
        }
        using var tools = new Place();
        var path = UnknownTool(tools);
        var unknown = Notes(ProgramNamed(path));
        Assert.Contains("runs a program LlamaTree has no rules for: booking-runner", unknown);
        Assert.All(unknown, note => Assert.DoesNotContain(Path.GetDirectoryName(path)!, note));
        Assert.Equal(unknown.Distinct().Count(), unknown.Count);
        Assert.Equal(unknown, Notes(ProgramNamed(path)));
    }

    // ---------------------------------------------------------------- what the judge needs of a scenario

    [Fact]
    public void A_step_that_keeps_a_value_says_which_status_the_reply_has_and_nothing_expected_has_a_name_longer_than_a_record_holds()
    {
        static string? Http(Action<JsonObject> change) => AppActions.Read(Booking(change)).Code;
        // With a status expected a value is kept; without one, "answered without it" can't be told from "not answered".
        Assert.Null(Http(n => { Step(n)["capture"] = new JsonObject { ["first"] = "id" }; Step(n)["expect"] = new JsonObject { ["status"] = 201 }; }));
        var none = AppActions.Read(Booking(n => { Step(n)["capture"] = new JsonObject { ["first"] = "id" }; Step(n).Remove("expect"); }));
        Assert.Equal(AppRefused.InvalidExpectation, Refused(none));
        Assert.Contains("status", none.Why);
        Assert.Equal(AppRefused.InvalidExpectation, Http(n => { Step(n)["capture"] = new JsonObject { ["first"] = "id" }; Step(n)["expect"] = new JsonObject { ["json"] = new JsonObject { ["id"] = new JsonObject { ["type"] = "string" } } }; }));

        // "json." and a field of 195 characters is a name of 200, which a record of what was seen holds; one more is refused, with the limit said.
        static string Field(int length) => new string('a', 97) + "." + new string('b', length - 98);
        Assert.Equal(195, Field(195).Length);
        Assert.Null(Http(n => Step(n)["expect"]!["json"]![Field(195)] = 1));
        var longer = AppActions.Read(Booking(n => Step(n)["expect"]!["json"]![Field(196)] = 1));
        Assert.Equal(AppRefused.InvalidExpectation, Refused(longer));
        Assert.Contains("200", longer.Why);
        Assert.All(AppActions.Expected(Ok(AppActions.Read(Booking(n => Step(n)["expect"]!["json"]![Field(195)] = 1)))), x => Assert.True(x.Id.Length <= 200));
        // The same for a control's id in a window.
        var window = Window();
        Step(window, 1)["expect"]!["values"]![new string('c', 195)] = "x";
        Assert.Equal(AppRefused.InvalidExpectation, Code(window));
    }

    // ---------------------------------------------------------------- the ninth reading

    [Fact]
    public void Nothing_that_was_not_given_makes_a_call_throw_it_is_refused_with_a_code_and_words()
    {
        using var place = new Place();
        var (store, trusted) = (place.Store(), Trusted());
        var first = Defined(store, place.Run).Kept;
        var change = Ok(store.Propose(Writer, Booking(n => n["version"] = 2), "Two.", first.Spec.Digest, record: place.Run.Now));
        Assert.Equal(FactProblem.Invalid, Refused(store.Use(Host, null!, trusted, place.Run.Now)));
        Assert.Equal(FactProblem.Invalid, Refused(store.Use(Host, Name, null!, place.Run.Now)));
        Assert.Equal(FactProblem.Invalid, Refused(store.Diff(Owner, change.Id, null!, place.Run.Now)));
        Assert.Equal(FactProblem.Invalid, Refused(store.Approve(Owner, change.Id, "sha256:" + new string('0', 64), "approval-2", null!, place.Run.Now)));
        Assert.Equal(FactProblem.Invalid, Refused(store.Define(Owner, Booking(n => n["id"] = "booking.other"), "approval-3", null!, place.Run.Now)));
        Assert.Contains("trusted profiles", store.Use(Host, Name, null!, place.Run.Now).Why);
        Assert.NotNull(store.Read(Owner, null!).Code);
        Assert.NotNull(store.Diff(Owner, null!, trusted, place.Run.Now).Code);
        Assert.NotNull(store.Reject(Owner, null!).Code);
        // Nothing was left of the definition that was refused.
        Assert.Equal(change.Id, Assert.Single(store.Proposals(Owner)).Id);
    }

    [Fact]
    public void A_file_that_something_else_holds_is_busy_everywhere_and_nothing_is_moved_aside_or_called_missing_for_it()
    {
        // The folder's word held by another program that shares nothing: every call is busy, the word is not taken for damaged, and nothing is moved.
        using (var place = new Place())
        {
            var (store, trusted) = (place.Store(), Trusted());
            Defined(store, place.Run);
            var before = place.Everything();
            using (new FileStream(place.Of, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                Assert.Equal(AppRefused.Busy, Refused(store.Use(Host, Name, trusted, place.Run.Now)));
                Assert.Equal(AppRefused.Busy, Refused(store.Read(Owner, Name)));
                Assert.Equal(AppRefused.Busy, Refused(store.Reconcile(Host, place.Run.Now)));
                Assert.Equal(AppRefused.Busy, Refused(store.Propose(Writer, Booking(n => n["version"] = 2), "Two.", null, record: place.Run.Now)));
                Assert.Equal(AppRefused.Busy, (string?)Get(Call(store, "Begin", Owner, place.Run.Now), "Code"));
                Assert.Equal(AppRefused.Busy, (string?)Get(Call(store, "Begin", Host, place.Run.Now), "Code"));
                Assert.Empty(Directory.GetFiles(place.Root, "of.damaged.*"));
            }
            Assert.Equal(before, place.Everything());
            Assert.Equal(1, Ok(store.Use(Host, Name, trusted, place.Run.Now)).Spec.Version);
        }
        // A file of an approved version held: reading it is busy, not unreadable; bringing the store in step sets nothing aside and calls nothing missing, and says it could not look.
        foreach (var held in new[] { AppScenarioStore.KeptFile, AppScenarioStore.ScenarioFile })
        {
            using var place = new Place();
            var (store, trusted) = (place.Store(), Trusted());
            Defined(store, place.Run);
            using (new FileStream(Path.Combine(place.Top, Name, "v1", held), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                Assert.Equal((held, AppRefused.Busy), (held, Refused(store.Use(Host, Name, trusted, place.Run.Now))));
                Assert.Equal((held, AppRefused.Busy), (held, Refused(store.Read(Owner, Name))));
                foreach (var by in new[] { Host, Owner })
                {
                    var stepped = store.Reconcile(by, place.Run.Now);
                    Assert.Equal((held, AppRefused.Busy), (held, stepped.Code));
                    Assert.False(string.IsNullOrWhiteSpace(stepped.Why));
                    if (stepped.Value is { } done) Assert.Equal((0, 0), (done.Missing.Count, done.SetAside.Count));
                }
                Assert.Empty(place.SetAside);
            }
            var after = Ok(store.Reconcile(Host, place.Run.Now));
            Assert.Null(store.Reconcile(Host, place.Run.Now).Code);
            Assert.Equal((0, 0), (after.Missing.Count, after.SetAside.Count));
            Assert.Equal(1, Ok(store.Use(Host, Name, trusted, place.Run.Now)).Spec.Version);
        }
        // A change's own file held: busy, and the change is still there afterwards.
        using (var place = new Place())
        {
            var store = place.Store();
            var first = Defined(store, place.Run).Kept;
            var change = Ok(store.Propose(Writer, Booking(n => n["version"] = 2), "Two.", first.Spec.Digest, record: place.Run.Now));
            using (new FileStream(Path.Combine(place.Change(change.Id), AppScenarioStore.ProposalFile), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                Assert.Equal(AppRefused.Busy, Refused(store.Diff(Owner, change.Id, Trusted(), place.Run.Now)));
                Assert.Equal(AppRefused.Busy, Refused(store.Reject(Owner, change.Id)));
            }
            Ok(store.Diff(Owner, change.Id, Trusted(), place.Run.Now));
        }
    }

    [Fact]
    public void A_scenario_that_expects_more_than_a_record_of_what_was_seen_can_list_is_refused_with_the_number_said()
    {
        // 200 steps of 9 fields and a status each are 2000 things to report, which a record lists; one more field is one too many.
        static string Many(int extra) => Booking(n =>
        {
            var steps = new JsonArray();
            for (var s = 0; s < 200; s++)
            {
                var fields = new JsonObject();
                for (var f = 0; f < 9 + (s == 0 ? extra : 0); f++) fields["f" + f] = 1;
                steps.Add(new JsonObject { ["id"] = "s" + s, ["action"] = "getJson", ["path"] = "/bookings", ["expect"] = new JsonObject { ["status"] = 200, ["json"] = fields } });
            }
            n["steps"] = steps;
        });
        var whole = Ok(AppActions.Read(Many(0)));
        Assert.Equal(2000, AppActions.Expected(whole).Count);
        var more = AppActions.Read(Many(1));
        Assert.Equal(AppRefused.InvalidExpectation, Refused(more));
        Assert.Contains("2001", more.Why);
        Assert.Contains("2000", more.Why);
        // So it is refused where it is proposed and where it is defined, before anything is kept.
        using var place = new Place();
        Assert.Equal(AppRefused.InvalidExpectation, Refused(place.Store().Define(Owner, Many(1), "approval-1", Trusted(), place.Run.Now)));
    }

    [Fact]
    public void Whoever_defines_or_approves_is_given_the_same_notes_of_the_profile_as_whoever_is_shown_the_change()
    {
        using var place = new Place();
        var (store, trusted) = (place.Store(), Trusted(ProgramNamed(UnknownTool(place))));
        var defined = Ok(store.Define(Owner, Booking(), "approval-1", trusted, place.Run.At(AppStage.Planning)));
        var notes = Items(Get(defined, "Notes")).Cast<string>().ToList();
        Assert.Contains("runs a program LlamaTree has no rules for: booking-runner", notes);
        place.Run.Take(defined, Owner);
        Ok(store.Complete(Host, defined.Kept.Proposal, place.Run.Now));
        var (change, given) = Approved(place, store, defined.Kept, trusted);
        Assert.Equal(notes, Items(Get(given, "Notes")).Cast<string>().ToList());
        Assert.Equal(notes, Items(Get(Ok(store.Diff(Owner, change.Id, trusted, place.Run.Now)), "Notes")).Cast<string>().ToList());
    }

    // ---------------------------------------------------------------- text: how long a look takes

    [Fact]
    public void A_megabyte_a_stranger_wrote_is_looked_through_in_a_set_time_and_never_thrown_on()
    {
        const int size = 1 << 20;
        static string Of(string piece) => string.Concat(Enumerable.Repeat(piece, size / piece.Length + 1))[..size];
        var limit = TimeSpan.FromSeconds(20);
        var unkeepable = typeof(AppScenarioStore).GetMethods(Any).Single(m => m.Name == "Unkeepable" && m.GetParameters().Length == 3);
        var spec = Ok(AppActions.Read(Booking()));
        foreach (var (what, text) in new[]
        {
            ("a run of what a token of three parts begins with", Of("-eyJ")), ("first lines of a block on one line", Of("-----BEGIN X----- ")), ("one letter", Of("a")),
            ("first lines of a private key on one line", Of("-----BEGIN PRIVATE KEY----- ")), ("a private key's first line and headers without end", "-----BEGIN PRIVATE KEY-----\n" + Of("Aa: b\n")),
            ("addresses begun and not ended", Of("a://b:")), ("a connection string that never says its password", "Server=" + Of("a;")), ("percent signs", Of("%2")), ("question marks and names", Of("?a=1&token")),
            ("signatures in an address that says nothing of them", Of("?sig=aaaaaaaaaaaaaaaaaaaaaaaa&")), ("a password of angle brackets", "Server=x;Password=" + Of("<")), ("a password of your and letters", "Server=x;Pwd=your" + Of("a") + "!"),
            ("bearer and blanks", Of("Bearer  ")), ("basic and letters", "Basic " + Of("QUJD")),
        })
        {
            var took = System.Diagnostics.Stopwatch.StartNew();
            // Whatever is answered is an answer: a text not looked through in time is taken for a credential, never for clean.
            _ = AppSecrets.Known(text);
            Assert.True(took.Elapsed < limit, $"Known of {what} took {took.Elapsed}");
            took.Restart();
            var whole = AppSecrets.Shown(text);
            Assert.StartsWith($"(not shown #1, {text.Length} characters", whole);
            var shown = AppSecrets.Shown(new JsonObject { ["body"] = new JsonObject { ["note"] = text, ["password"] = text } }.ToJsonString());
            Assert.Contains($", {text.Length} characters", shown);   // the password, whole; what is under "note" is shown, but for what in it reads as a parameter by a secret's name
            Assert.True(took.Elapsed < limit, $"Shown of {what} took {took.Elapsed}");
            took.Restart();
            _ = unkeepable.Invoke(null, [spec, text, text]);
            Assert.True(took.Elapsed < limit, $"What can't be kept, asked of {what}, took {took.Elapsed}");
        }
        // And a text that was not looked through in time is not clean: whatever the journal's look says of this one, a throw is not among the answers.
        var journal = JournalSecrets.IsIssued(Of("-eyJ"));
        Assert.Equal(journal, AppSecrets.Known(Of("-eyJ")) != null);
    }

    // ---------------------------------------------------------------- text: the journal's list, both ways

    [Fact]
    public void What_a_provider_issued_is_known_by_the_journals_list_and_each_shape_is_said_here_both_ways()
    {
        var (a36, digits) = ("A1b2C3d4E5f6G7h8I9j0K1l2M3n4O5p6Q7r8", "123456789012-1234567890123-abcdefghijklmnopqrstuvwx");
        var known = new (string What, string Text)[]
        {
            ("a GitHub token", "ghp_" + a36), ("one in a sentence", "use ghp_" + a36 + " for this"), ("an AWS key id", "AKIA" + "IOSFODNN7EXAMPLE"), ("a Slack bot token", "xoxb-" + digits),
            ("an API key", "sk-" + new string('a', 24) + "T3BlbkFJ" + new string('b', 16)),
        };
        Assert.All(known, c => Assert.True(AppSecrets.Known(c.Text) != null && JournalSecrets.IsIssued(c.Text), c.What + ": " + c.Text));
        var words = new (string What, string Text)[]
        {
            ("a class of a spinner", "sk-spinner-three-bounce-wrapper"), ("a class", "ghp_button"), ("a greeting", "xoxo-hugs-and-kisses"), ("an id", "3f2504e0-4f89-11d3-9a0c-0305e82c3301"),
        };
        Assert.All(words, c => Assert.True(AppSecrets.Known(c.Text) == null && !JournalSecrets.IsIssued(c.Text), c.What + ": " + c.Text + " is " + (AppSecrets.Known(c.Text) ?? "nothing") + " here"));
        // Where this differs from the journal's list, by intent: the journal takes every first line of a block for a credential, and a scenario has to be able
        // to say a public key, a certificate, and a sentence about one.
        var lines = new[] { "-----BEGIN PUBLIC KEY-----", "-----BEGIN CERTIFICATE-----", "Paste the block that starts with -----BEGIN PRIVATE KEY----- here" };
        Assert.All(lines, text => Assert.Null(AppSecrets.Known(text)));
    }
}
