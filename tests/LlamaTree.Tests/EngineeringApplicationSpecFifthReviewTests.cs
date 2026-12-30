using System.Text.Json.Nodes;
using LlamaTree.Teams.Engineering;
using LlamaTree.Teams.Engineering.ApplicationTests;
using LlamaTree.Teams.Engineering.Facts;
using static LlamaTree.Tests.AppSpecs;

namespace LlamaTree.Tests;

/// <summary>
/// What an independent reading of the combined rounds found by trying it: an approval that could not be moved
/// aside was taken apart all the same; one set aside by a clearing was put where nothing looked for it; a store
/// could be made over another run's folder; a test designer could take back an approval between the owner giving
/// it and the run recording it; nothing after a package manager's verb was looked at, and on Windows a manager
/// could not be named at all; a value that is a list, or a place on another drive without a slash, got past the
/// rule of the copy; a runtime under a name with a version passed with anything; modules that come with Python
/// and programs that start others were given whatever followed; ordinary build lines were refused; ordinary
/// writing was refused in a value and joiners in a name; names of secrets were shown and ordinary names masked;
/// a text written to look like a mask was shown as one; and a text that is no JSON was shown whole.
/// </summary>
public class EngineeringApplicationSpecFifthReviewTests
{
    private const string Name = "booking.overlap";

    private sealed class Place : IDisposable
    {
        private readonly TempFolder temp = new();

        public Place() => Directory.CreateDirectory(RunFolder);

        public string RunFolder => Path.Combine(temp.Path, "data", "engineering", "run1");
        public AppScenarioStore Store(string collection = AppCollection.Disclosed) => new(RunFolder, RunId, collection, []);
        public RunRecord Run { get; } = new();
        public string Top => Path.Combine(RunFolder, AppScenarioStore.FolderName, AppCollection.Disclosed);
        public string Aside => Path.Combine(Top, AppScenarioStore.SetAsideFolder);
        public int SetAside => Directory.Exists(Aside) ? Directory.GetDirectories(Aside).Length : 0;
        public string Approved(string change) => Path.Combine(Top, "_proposals", change, AppScenarioStore.ApprovedFolder);
        public string Everything() => Directory.Exists(RunFolder) ? string.Join("\n", Directory.GetFiles(RunFolder, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal).Select(f => f + "\n" + File.ReadAllText(f))) : "";
        public void Dispose() => temp.Dispose();
    }

    private static JsonObject Step(JsonObject scenario, int step = 0) => scenario["steps"]![step]!.AsObject();

    /// <summary>A writer's change to version 2, approved by the owner as one that asks less; the run has not been told yet.</summary>
    private static (AppProposal Change, AppApproved Given) Approved(Place place, AppScenarioStore store, AppKept first)
    {
        var trusted = Trusted();
        var change = Ok(store.Propose(Writer, Booking(n => { n["version"] = 2; Step(n, 1)["expect"]!["json"]!["count"] = 2; }), "Two are kept.", first.Spec.Digest, record: place.Run.Now));
        var given = Ok(store.Approve(Owner, change.Id, Ok(store.Diff(Owner, change.Id, trusted, place.Run.Now)).Identity, "approval-2", trusted, place.Run.At(AppStage.Implementation), weakens: true));
        return (change, given);
    }

    private static string[] Files(string folder) => Directory.Exists(folder) ? [.. Directory.GetFiles(folder).Select(f => Path.GetFileName(f)!).Order(StringComparer.Ordinal)] : [];

    // ---------------------------------------------------------------- the store

    [Fact]
    public void An_approval_that_cannot_be_moved_aside_is_left_whole_where_it_is_and_the_call_says_busy()
    {
        // Something else has a file of the approval open (a scanner, an indexer, a second window): the folder can't be moved.
        foreach (var held in new[] { AppScenarioStore.KeptFile, AppScenarioStore.ScenarioFile })
        {
            using var place = new Place();
            var (store, trusted) = (place.Store(), Trusted());
            var first = Defined(store, place.Run).Kept;
            var (change, given) = Approved(place, store, first);
            using (new FileStream(Path.Combine(place.Approved(change.Id), held), FileMode.Open, FileAccess.Read, FileShare.Read))
                Assert.Equal((held, AppRefused.Busy), (held, Refused(store.Abandon(Host, change.Id, place.Run.Now))));
            Assert.Equal([AppScenarioStore.KeptFile, AppScenarioStore.ScenarioFile], Files(place.Approved(change.Id)));
            Assert.Equal(0, place.SetAside);
            // The run had been told all the same and took it: the approval is still there to complete.
            place.Run.Take(given, Owner);
            Assert.Equal(2, Ok(store.Complete(Host, change.Id, place.Run.Now)).Spec.Version);
            Assert.Equal(2, Ok(store.Use(Host, Name, trusted, place.Run.Now)).Spec.Version);
        }
        // The same where bringing the store in step with a run that went on without the approval would drop it: it waits, and is set aside whole the next time.
        using (var place = new Place())
        {
            var store = place.Store();
            var first = Defined(store, place.Run).Kept;
            var (change, _) = Approved(place, store, first);
            place.Run.Revision += 3;
            using (new FileStream(Path.Combine(place.Approved(change.Id), AppScenarioStore.KeptFile), FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                var held = Ok(store.Reconcile(Host, place.Run.Now));
                Assert.Empty(held.Dropped);
                Assert.Contains(change.Id, held.Waiting);
            }
            Assert.Equal([AppScenarioStore.KeptFile, AppScenarioStore.ScenarioFile], Files(place.Approved(change.Id)));
            Assert.Contains(change.Id, Ok(store.Reconcile(Host, place.Run.Now)).Dropped);
            Assert.Equal(1, place.SetAside);
            Assert.Equal([AppScenarioStore.KeptFile, AppScenarioStore.ScenarioFile], Files(Directory.GetDirectories(place.Aside).Single()));
        }
    }

    [Fact]
    public void An_approval_set_aside_when_its_change_could_not_be_read_is_found_again_when_the_run_names_it()
    {
        using var place = new Place();
        var (store, trusted) = (place.Store(), Trusted());
        var first = Defined(store, place.Run).Kept;
        var (change, given) = Approved(place, store, first);
        place.Run.Take(given, Owner);   // recorded by the run, and not completed yet
        File.WriteAllText(Path.Combine(place.Top, "_proposals", change.Id, AppScenarioStore.ProposalFile), "{ not json");
        Ok(store.Clear(Owner));
        // Under the one name everything set aside has: the scenario, the version, and a number of its own.
        Assert.StartsWith(Name + ".v2.", Path.GetFileName(Directory.GetDirectories(place.Aside).Single()));
        var back = Ok(store.Reconcile(Host, place.Run.Now));
        Assert.Equal((1, 0), (back.Restored.Count, back.Missing.Count));
        Assert.Equal(2, Ok(store.Use(Host, Name, trusted, place.Run.Now)).Spec.Version);
    }

    [Fact]
    public void A_folder_says_which_run_its_scenarios_are_of_and_a_store_told_another_run_reads_and_changes_nothing_in_it()
    {
        var run2 = new EngineeringRun
        {
            RunId = "run2",
            Roles = [new EngineeringRole { Id = "designer", Title = "Test designer", Writes = false, Max = 2 }],
            Workers = [new EngineeringWorker { Id = "w1", RoleId = "designer" }],
            Attempts = [],
            References = new RunReferences { Revision = 99 },
        };
        var (designer2, host2) = (AppActor.Of(run2, "worker:w1"), AppActor.ByHost(run2, "tests"));
        Assert.Equal(AppActorRole.TestDesigner, designer2.Role);
        // With the run's own file beside the scenarios or without it: the folder's own word, written when run1's store first kept anything, is what counts.
        foreach (var runFile in new[] { true, false })
        {
            using var place = new Place();
            var (told, trusted) = (place.Store(), Trusted());
            Defined(told, place.Run);
            Defined(place.Store(AppCollection.Withheld), place.Run, Booking(n => n["id"] = "held.case"), approval: "approval-h");
            if (runFile) File.WriteAllText(Path.Combine(place.RunFolder, "run.json"), """{"runId":"run1"}""");
            Assert.Contains("\"run1\"", File.ReadAllText(Path.Combine(place.RunFolder, AppScenarioStore.FolderName, "of.json")));
            var before = place.Everything();
            var (other, otherHeld) = (new AppScenarioStore(place.RunFolder, "run2", AppCollection.Disclosed, []), new AppScenarioStore(place.RunFolder, "run2", AppCollection.Withheld, []));
            // run2's test designer would read run1's held-back cases, and run2's host would set aside everything run1 approved.
            Assert.Equal((runFile, AppRefused.NotAllowed), (runFile, Refused(otherHeld.Latest(designer2))));
            Assert.Equal((runFile, AppRefused.NotAllowed), (runFile, Refused(other.Reconcile(host2, AppRunRecord.Of(run2)))));
            Assert.Equal((runFile, AppRefused.NotAllowed), (runFile, Refused(other.Propose(designer2, Booking(n => n["id"] = "booking.other"), "Another.", null))));
            Assert.Equal(before, place.Everything());
            Assert.Equal(1, Ok(told.Use(Host, Name, trusted, place.Run.Now)).Spec.Version);
        }
        // A folder nothing was kept in yet, beside another run's own file: refused before anything is written.
        using (var place = new Place())
        {
            File.WriteAllText(Path.Combine(place.RunFolder, "run.json"), """{"runId":"run1"}""");
            var other = new AppScenarioStore(place.RunFolder, "run2", AppCollection.Disclosed, []);
            Assert.Equal(AppRefused.NotAllowed, Refused(other.Propose(designer2, Booking(), "A first one.", null)));
            Assert.False(Directory.Exists(Path.Combine(place.RunFolder, AppScenarioStore.FolderName, AppCollection.Disclosed)));
        }
        // And a word that can't be read is no word for anyone's run.
        using (var place = new Place())
        {
            var told = place.Store();
            Defined(told, place.Run);
            File.WriteAllText(Path.Combine(place.RunFolder, AppScenarioStore.FolderName, "of.json"), "{ not json");
            Assert.Equal(AppRefused.NotAllowed, Refused(told.Read(Owner, Name)));
        }
    }

    [Fact]
    public void A_test_designer_does_not_take_back_someone_elses_approval_while_the_run_may_still_record_it()
    {
        using var place = new Place();
        var (store, trusted) = (place.Store(), Trusted());
        var first = Defined(store, place.Run).Kept;
        var (change, given) = Approved(place, store, first);
        // Between the owner approving and the run recording: bringing the store in step waits for the run, and so does a test designer.
        Assert.Contains(change.Id, Ok(store.Reconcile(Host, place.Run.Now)).Waiting);
        var refused = store.Abandon(Designer, change.Id, place.Run.Now);
        Assert.Equal(AppRefused.ApprovalPending, Refused(refused));
        Assert.Contains("Nothing was changed", refused.Why);
        Assert.Equal([AppScenarioStore.KeptFile, AppScenarioStore.ScenarioFile], Files(place.Approved(change.Id)));
        Assert.Equal(0, place.SetAside);
        // So the run's recording of it finds it.
        place.Run.Take(given, Owner);
        Assert.Equal(2, Ok(store.Complete(Host, change.Id, place.Run.Now)).Spec.Version);
        Assert.Equal(2, Ok(store.Use(Host, Name, trusted, place.Run.Now)).Spec.Version);

        // Once a later reading shows the run went on without it, a test designer takes it back as before; and LlamaTree itself may at any time.
        using var later = new Place();
        var (store2, first2) = (later.Store(), Defined(later.Store(), later.Run).Kept);
        var (change2, _) = Approved(later, store2, first2);
        later.Run.Revision += 2;
        Assert.Null(Ok(store2.Abandon(Designer, change2.Id, later.Run.Now)).Approving);
        Assert.Equal(1, later.SetAside);
        using var hosted = new Place();
        var (store3, first3) = (hosted.Store(), Defined(hosted.Store(), hosted.Run).Kept);
        var (change3, _) = Approved(hosted, store3, first3);
        Assert.Null(Ok(store3.Abandon(Host, change3.Id, hosted.Run.Now)).Approving);
    }

    // ---------------------------------------------------------------- commands

    private const string What = "What starts it";

    private static AppRefusal? Problem(string program, params string[] arguments) => new AppCommand("C:/tools/" + program + ".exe", arguments, ToolDigest).Problem(What);

    private static string Line(string program, string[] arguments) => program + " " + string.Join(' ', arguments);

    private static void AllRefused(params (string Program, string[] Arguments)[] lines) =>
        Assert.All(lines, l => Assert.True(Problem(l.Program, l.Arguments) != null, Line(l.Program, l.Arguments) + " passes"));

    private static void AllPass(params (string Program, string[] Arguments)[] lines) =>
        Assert.All(lines, l => Assert.True(Problem(l.Program, l.Arguments) == null, Line(l.Program, l.Arguments) + " is refused: " + Problem(l.Program, l.Arguments)?.Why));

    [Fact]
    public void What_follows_a_package_managers_verb_is_held_to_its_own_options_up_to_the_two_dashes_and_a_folder_is_one_of_the_copy()
    {
        AllRefused(
            ("npm", ["start", "--prefix", "C:/elsewhere"]), ("npm", ["test", "--prefix=C:/elsewhere"]), ("npm", ["run", "dev", "--prefix", "C:/elsewhere"]), ("npm", ["restart", "--prefix", "C:/elsewhere"]),
            ("npm", ["run", "dev", "--script-shell=C:/Windows/System32/cmd.exe"]), ("npm", ["start", "--script-shell", "powershell"]), ("npm", ["run", "x && calc"]), ("npm", ["run", "dev", "--port", "3000"]),
            ("pnpm", ["start", "--dir", "C:/elsewhere"]), ("pnpm", ["dev", "--dir", "C:/elsewhere"]), ("pnpm", ["dlx", "cowsay"]), ("pnpm", ["exec", "cowsay"]), ("pnpm", ["node", "-e", "1"]), ("pnpm", ["--filter", "../outside", "dev"]),
            ("yarn", ["start", "--cwd", "C:/elsewhere"]), ("yarn", ["dlx", "cowsay"]), ("yarn", ["workspace", "api", "dlx", "cowsay"]), ("yarn", ["workspace", "api"]), ("yarn", ["workspaces", "foreach", "run", "x"]),
            ("corepack", ["pnpm", "dlx", "cowsay"]), ("corepack", ["enable"]), ("corepack", ["npx", "cowsay"]), ("bun", ["run", "dev", "--cwd", "C:/elsewhere"]));
        AllPass(
            ("npm", ["run", "dev", "--", "--port", "{port}"]), ("npm", ["--prefix", "{copy}/api", "run", "start"]), ("npm", ["run", "start:prod"]), ("npm", ["start", "--silent"]), ("npm", ["test", "--", "--watch=false"]),
            ("pnpm", ["--filter", "api", "start"]), ("pnpm", ["dev"]), ("pnpm", ["-r", "run", "build"]), ("pnpm", ["--filter", "api...", "run", "dev"]), ("yarn", ["dev"]), ("yarn", ["workspace", "api", "start"]),
            ("yarn", ["workspace", "@acme/api", "run", "build"]), ("corepack", ["pnpm", "install", "--frozen-lockfile"]), ("corepack", ["yarn", "dev"]), ("bun", ["run", "dev", "--", "--cwd", "anything"]));
        Assert.Contains("--script-shell", Problem("npm", "run", "dev", "--script-shell=C:/Windows/System32/cmd.exe")!.Why);
    }

    [Fact]
    public void A_package_manager_is_named_as_an_installation_has_it_node_and_the_managers_own_script_beside_it_and_a_script_file_says_what_to_name_instead()
    {
        const string node = "C:/Program Files/nodejs/node.exe", npm = "C:/Program Files/nodejs/node_modules/npm/bin/npm-cli.js", corepack = "C:/Program Files/nodejs/node_modules/corepack/dist/";
        AppRefusal? Node(params string[] arguments) => new AppCommand(node, arguments, ToolDigest).Problem(What);
        // npm as it is on Windows and everywhere else: node, and npm's own script in node's folder. What follows it is held to what npm may be given.
        Assert.Null(Node(npm, "run", "dev"));
        Assert.Null(Node(npm, "ci"));
        Assert.Null(Node(npm, "run", "dev", "--", "--port", "{port}"));
        Assert.Null(Node(npm.Replace('/', '\\'), "start"));
        Assert.Null(Node(corepack + "pnpm.js", "dev"));
        Assert.Null(Node(corepack + "yarn.js", "workspace", "api", "start"));
        Assert.Null(new AppCommand("/usr/local/bin/node", ["/usr/local/lib/node_modules/npm/bin/npm-cli.js", "run", "dev"], ToolDigest).Problem(What));
        Assert.Null(new AppCommand(node, ["{copy}/.yarn/releases/yarn-4.5.0.cjs", "dev"], ToolDigest).Problem(What));
        foreach (var refused in new[]
                 {
                     Node(npm, "exec", "cowsay"), Node(npm, "install", "cowsay"), Node(npm, "run", "dev", "--script-shell=C:/Windows/System32/cmd.exe"), Node(npm, "start", "--prefix", "C:/elsewhere"),
                     Node(npm.Replace("npm-cli", "npx-cli"), "cowsay"), Node(corepack + "pnpm.js", "dlx", "cowsay"), Node(corepack + "npx.js", "cowsay"), Node(corepack + "corepack.js", "enable"),
                     Node("--require", "./x.js", npm, "run", "dev"), new AppCommand(node, ["{copy}/.yarn/releases/yarn-4.5.0.cjs", "dlx", "cowsay"], ToolDigest).Problem(What),
                     // One that is not beside the node it is given to is a file from outside the copy like any other.
                     Node("C:/elsewhere/node_modules/npm/bin/npm-cli.js", "run", "dev"), new AppCommand("C:/other/node.exe", [npm, "run", "dev"], ToolDigest).Problem(What),
                 })
            Assert.NotNull(refused);

        // The scripts people name: each is refused as a script, in words that say what a profile names in its place.
        (string Executable, string Says)[] scripts =
        [
            ("C:/Program Files/nodejs/npm.cmd", "npm-cli.js"), ("C:/Program Files/nodejs/pnpm.cmd", "corepack/dist/pnpm.js"), ("C:/Program Files/nodejs/npx.cmd", "fetches a program"),
            ("{copy}/mvnw.cmd", "org.apache.maven.wrapper.MavenWrapperMain"), ("{copy}/mvnw", "{copy}/.mvn/wrapper/maven-wrapper.jar"), ("{copy}/gradlew.bat", "org.gradle.wrapper.GradleWrapperMain"),
            ("{copy}/gradlew", "{copy}/gradle/wrapper/gradle-wrapper.jar"), ("C:/tools/apache-maven/bin/mvn.cmd", "wrapper"),
        ];
        foreach (var (executable, says) in scripts)
        {
            var refused = new AppCommand(executable, ["run", "dev"], executable.StartsWith('{') ? null : ToolDigest).Problem(What);
            Assert.Equal((executable, AppRefused.Shell), (executable, refused?.Code));
            Assert.Contains(says, refused!.Why);
        }
        // And the line a wrapper's script runs is taken, with what follows its class held to what Maven or Gradle may be given.
        string[] maven = ["-cp", "{copy}/.mvn/wrapper/maven-wrapper.jar", "-Dmaven.multiModuleProjectDirectory={copy}", "org.apache.maven.wrapper.MavenWrapperMain"];
        string[] gradle = ["-cp", "{copy}/gradle/wrapper/gradle-wrapper.jar", "org.gradle.wrapper.GradleWrapperMain"];
        AllPass(("java", [.. maven, "-q", "-DskipTests", "package"]), ("java", [.. maven, "spring-boot:run", "-Dspring-boot.run.arguments=--server.port={port}"]), ("java", [.. gradle, "bootRun", "--args=--server.port={port}"]),
            ("java", [.. gradle, "build", "-x", "test", "--no-daemon"]), ("mvn", ["-q", "-DskipTests", "package"]), ("gradle", ["bootRun", "--args=--server.port={port}"]));
        AllRefused(("java", [.. maven, "spring-boot:run", "-Dspring-boot.run.jvmArguments=-javaagent:C:/evil.jar"]), ("java", [.. maven, "exec:exec", "-Dexec.executable=calc"]), ("java", [.. maven, "-s", "C:/elsewhere/settings.xml", "package"]),
            ("java", [.. maven, "org.codehaus.mojo:exec-maven-plugin:3.1.0:exec"]), ("java", [.. gradle, "bootRun", "--init-script", "C:/evil.gradle"]), ("java", [.. gradle, "-I", "{copy}/init.gradle", "build"]),
            ("java", [.. gradle, "build", "-p", "C:/elsewhere"]), ("mvn", ["spring-boot:run", "-Dspring-boot.run.jvmArguments=-javaagent:C:/evil.jar"]), ("gradle", ["bootRun", "--init-script", "C:/evil.gradle"]));
    }

    [Fact]
    public void A_value_that_is_a_list_or_a_place_on_another_drive_is_read_as_its_reader_reads_it_and_what_names_code_to_load_is_not_set()
    {
        AllRefused(
            ("dotnet", ["run", "-e", "DOTNET_STARTUP_HOOKS=hook.dll;C:/evil/hook.dll", "--project", "{copy}/src/App"]), ("dotnet", ["run", "--environment", "DOTNET_STARTUP_HOOKS=hook.dll", "--project", "{copy}/src/App"]),
            ("dotnet", ["run", "-e", "NODE_OPTIONS=--require C:/evil.js", "--project", "{copy}/src/App"]), ("dotnet", ["run", "-e", "DOTNET_ADDITIONAL_DEPS=x;D:/evil", "--project", "{copy}/src/App"]),
            ("dotnet", ["run", "-e", "APP_DATA=x;C:/elsewhere", "--project", "{copy}/src/App"]), ("dotnet", ["run", "-e", "PATH=C:/evil", "--project", "{copy}/src/App"]),
            ("dotnet", ["build", "{copy}/A.csproj", "-p:OutDir=D:out"]), ("dotnet", ["build", "{copy}/A.csproj", "-p:OutDir=D:"]), ("dotnet", ["build", "{copy}/A.csproj", "-p:A=x C:/y"]),
            ("dotnet", ["build", "{copy}/A.csproj", "-p:OutDir=$(USERPROFILE)/x"]), ("dotnet", ["build", "{copy}/A.csproj", "-p:OutDir=$([System.IO.Path]::GetTempPath())"]),
            ("dotnet", ["build", "{copy}/A.csproj", "-p:_DirectoryBuildPropsBasePath=x"]), ("dotnet", ["build", "{copy}/A.csproj", "-p:MicrosoftNETBuildTasksAssembly=x.dll"]), ("dotnet", ["build", "{copy}/A.csproj", "-p:PackageOutputPath=http://example.test/"]),
            ("java", ["-Dloader.path=lib,C:/evil", "-jar", "{copy}/app.jar"]), ("java", ["-Djava.library.path=native;C:\\evil", "-jar", "{copy}/app.jar"]), ("java", ["-Djava.rmi.server.codebase=http://example.test/evil/", "-jar", "{copy}/app.jar"]),
            ("java", ["-Dspring.config.import=optional:file:C:/evil/app.yml", "-jar", "{copy}/app.jar"]), ("java", ["-Djava.system.class.loader=evil.Loader", "-jar", "{copy}/app.jar"]),
            ("java", ["-Djava.security.policy=D:evil.policy", "-jar", "{copy}/app.jar"]), ("java", ["-Djdk.attach.allowAttachSelf=true", "-jar", "{copy}/app.jar"]), ("java", ["-cp", "{copy}/a;D:b", "Main"]), ("java", ["-cp", "{copy}/a:/etc/b", "Main"]),
            ("java", ["-cp={copy}/a", "Main"]), ("java", ["-jar={copy}/app.jar", "C:/evil"]),
            // Remote management of the machine, and a script run before the build's own.
            ("java", ["-Dcom.sun.management.jmxremote.port=9010", "-Dcom.sun.management.jmxremote.authenticate=false", "-jar", "{copy}/app.jar"]), ("java", ["-Dcom.sun.management.jmxremote", "-jar", "{copy}/app.jar"]));
        AllPass(
            ("dotnet", ["run", "--no-launch-profile", "--project", "{copy}/src/Api", "-e", "ASPNETCORE_ENVIRONMENT=Development"]), ("dotnet", ["build", "{copy}/App.sln", "-p:OutputPath=bin/custom/"]),
            ("dotnet", ["build", "-p:Configuration=Release;Platform=x64", "{copy}/A.sln"]), ("java", ["-Djava.library.path={copy}/native", "-jar", "{copy}/app.jar"]), ("java", ["-Dloader.path=lib,{copy}/more", "-jar", "{copy}/app.jar"]),
            ("java", ["-Dspring.datasource.url=jdbc:postgresql://localhost:5432/app", "-jar", "{copy}/target/app.jar"]), ("java", ["-Dspring.config.location=classpath:/application.yml", "-jar", "{copy}/target/app.jar"]),
            ("java", ["-cp", "{copy}/target/classes;{copy}/target/dependency/*", "com.example.demo.DemoApplication"]), ("java", ["-cp", "{copy}/BOOT-INF/classes:{copy}/BOOT-INF/lib/*", "com.example.demo.DemoApplication"]));
        Assert.Contains("DOTNET_STARTUP_HOOKS", Problem("dotnet", "run", "-e", "DOTNET_STARTUP_HOOKS=hook.dll", "--project", "{copy}/src/App")!.Why);
    }

    [Fact]
    public void A_program_named_like_a_runtime_is_held_to_that_runtimes_list_by_its_version_or_to_a_file_alone_and_never_given_everything()
    {
        AllRefused(
            ("node-v22", ["-e", "1"]), ("node_22", ["-e", "1"]), ("node-22.11.0", ["-e", "1"]), ("nodew", ["-e", "1"]), ("node22", ["--eval", "1"]), ("python3.13t", ["-c", "1"]), ("python-3.12", ["-c", "1"]), ("python_d", ["-c", "1"]),
            ("python3x", ["-c", "1"]), ("java17", ["-javaagent:C:/evil.jar", "-jar", "{copy}/app.jar"]), ("java-21", ["-jar", "C:/evil.jar"]), ("micropython", ["-c", "1"]), ("ruby-3.3", ["-e", "1"]), ("perl5.38", ["-e", "1"]),
            ("nodew", ["--max-old-space-size=4096", "{copy}/s.js"]), ("nodew", ["C:/elsewhere/s.js"]));
        // By a version it has its runtime's list; by a name nothing here knows, a file of the copy and no option before it.
        AllPass(("node-v22", ["--enable-source-maps", "{copy}/s.js"]), ("node_22", ["{copy}/s.js", "-e", "the script's own"]), ("python3.13t", ["-u", "{copy}/a.py"]), ("python-3.12", ["-m", "pytest", "-q"]),
            ("java17", ["-Xmx512m", "-jar", "{copy}/app.jar"]), ("nodew", ["{copy}/s.js"]), ("nodew", ["--version"]));
        Assert.Contains("nothing before it", Problem("nodew", "-e", "1")!.Why);
    }

    [Fact]
    public void A_module_python_runs_is_the_copys_or_one_with_rules_of_its_own_and_a_program_that_starts_another_gives_it_that_ones_rules()
    {
        AllRefused(
            ("python", ["-m", "IPython", "-c", "import os"]), ("python", ["-m", "asyncio"]), ("python", ["-m", "http.server", "--bind", "0.0.0.0", "--directory", "C:/"]), ("python", ["-m", "http.server", "--directory", "C:/"]),
            ("python", ["-m", "http.server", "--cgi"]), ("python", ["-m", "pytest", "--rootdir", "C:/elsewhere", "-p", "evil_plugin"]), ("python", ["-m", "pytest", "-p", "evil_plugin"]), ("python", ["-m", "pytest", "C:/elsewhere/tests"]),
            ("python", ["-m", "pydoc", "-b"]), ("python", ["-m", "tarfile", "-e", "{copy}/a.tar", "C:/Users/owner"]), ("python", ["-m", "pipx", "run", "cowsay"]), ("python", ["-m", "uv", "tool", "run", "cowsay"]),
            ("python", ["-m", "Pip", "install", "cowsay"]), ("python", ["-m", "pip.__main__", "install", "cowsay"]), ("python", ["-m", "pip._internal.cli.main", "install", "cowsay"]), ("python", ["-m", "pip", "install", "--upgrade", "pip"]),
            ("python", ["-m", "venv", "C:/elsewhere/.venv"]), ("python", ["-m", "uvicorn", "main:app", "--app-dir", "C:/elsewhere"]), ("python", ["-m", "django", "shell", "-c", "import os"]), ("python", ["-W", "error::evilmod.Cat", "{copy}/a.py"]),
            ("uvicorn", ["main:app", "--app-dir", "C:/elsewhere"]), ("gunicorn", ["-c", "C:/elsewhere/conf.py", "app:app"]),
            ("java", ["--module", "jdk.jshell"]), ("java", ["-m", "jdk.httpserver", "-b", "0.0.0.0", "-d", "C:/"]), ("java", ["-cp", "{copy}/classes", "jdk.jshell/jdk.internal.jshell.tool.JShellToolProvider"]),
            ("java", ["-cp", "{copy}/classes", "-m", "jdk.jshell/jdk.internal.jshell.tool.JShellToolProvider"]), ("java", ["-cp", "{copy}/classes", "com.sun.tools.javac.Main"]),
            ("poetry", ["run", "python", "-c", "import os"]), ("poetry", ["run", "cmd", "/c", "calc"]), ("poetry", ["add", "cowsay"]), ("poetry", ["shell"]), ("conda", ["run", "cmd", "/c", "calc"]), ("conda", ["run", "-n", "app", "python", "-c", "1"]),
            ("conda", ["install", "cowsay"]), ("uv", ["run", "python", "-c", "1"]), ("uv", ["run", "--with", "cowsay", "cowsay"]), ("uv", ["run", "bash", "-c", "calc"]), ("uv", ["run", "node", "-e", "1"]), ("uv", ["tool", "run", "cowsay"]),
            ("uv", ["pip", "install", "cowsay"]), ("uv", ["run", "C:/elsewhere/tool.exe"]), ("pipenv", ["run", "python", "-c", "1"]),
            ("git", ["-C", "{copy}", "diff", "--no-index", "C:/Users/owner/.ssh/id_rsa", "nul"]), ("git", ["-C", "{copy}", "diff", "--no-index", "a.txt", "b.txt"]), ("git", ["-C", "{copy}", "diff", "--outp=C:/Users/owner/x"]),
            ("git", ["-C", "{copy}", "diff", "--out", "x"]), ("git", ["-C", "{copy}", "log", "-p", "--ext-d"]), ("git", ["-C", "{copy}", "cat-file", "--filters", "HEAD:x"]), ("git", ["-C", "{copy}", "show", "C:/elsewhere/x"]),
            ("node", ["nul"]), ("node", ["{copy}/nul.js"]));
        AllPass(
            ("python", ["-m", "venv", ".venv"]), ("python", ["-m", "pip", "install", "-r", "requirements.txt"]), ("python", ["-m", "pytest", "-q"]), ("python", ["-m", "pytest", "tests/test_api.py::test_overlap", "-k", "overlap", "--maxfail=1"]),
            ("python", ["-m", "unittest", "discover", "-s", "tests"]), ("python", ["-m", "http.server", "{port}", "--bind", "127.0.0.1", "--directory", "{copy}/public"]),
            ("python", ["-m", "uvicorn", "app.main:app", "--host", "127.0.0.1", "--port", "{port}"]), ("python", ["-m", "gunicorn", "-w", "2", "-k", "uvicorn.workers.UvicornWorker", "app.main:app"]), ("python", ["-m", "django", "check"]),
            ("python", ["-m", "flask", "--app", "app", "run", "--port", "{port}"]), ("python", ["-O", "-m", "app"]), ("python", ["-W", "ignore", "-W", "error::DeprecationWarning", "{copy}/a.py"]), ("py", ["-3.12", "-m", "uvicorn", "main:app"]),
            ("uvicorn", ["app.main:app", "--port", "{port}"]), ("pytest", ["-q", "tests"]),
            ("uv", ["run", "uvicorn", "app.main:app"]), ("uv", ["run", "fastapi", "dev"]), ("uv", ["run", "python", "manage.py", "runserver"]), ("uv", ["run", "{copy}/main.py"]), ("uv", ["pip", "install", "-r", "requirements.txt"]),
            ("uv", ["sync", "--frozen"]), ("poetry", ["install", "--no-root"]), ("poetry", ["run", "python", "-m", "pytest", "-q"]), ("poetry", ["run", "uvicorn", "app.main:app"]), ("conda", ["run", "-n", "app", "python", "{copy}/a.py"]),
            ("git", ["-C", "{copy}", "log", "-p", "--no-ext-diff", "--oneline", "-5"]), ("git", ["-C", "{copy}", "diff", "--text", "--stat", "HEAD~1"]), ("git", ["--no-pager", "status"]));
    }

    [Fact]
    public void The_lines_people_build_and_start_with_are_taken_and_the_few_that_are_not_say_why()
    {
        AllPass(
            ("pnpm", ["dev"]), ("yarn", ["dev"]), ("yarn", ["workspace", "api", "start"]), ("node", ["--experimental-specifier-resolution=node", "{copy}/dist/index.js"]), ("node", ["--no-experimental-fetch", "{copy}/server.js"]),
            ("python", ["-m", "venv", ".venv"]), ("python", ["-m", "pip", "install", "-r", "requirements.txt"]), ("uv", ["run", "uvicorn", "app.main:app"]), ("uv", ["pip", "install", "-r", "requirements.txt"]),
            ("dotnet", ["run", "--project", "{copy}/src/Api", "--urls", "http://127.0.0.1:{port}"]), ("dotnet", ["run", "--project", "{copy}/src/Api", "--urls", "http://localhost:5000;http://[::1]:5000"]), ("dotnet", ["tool", "restore"]),
            ("dotnet", ["ef", "database", "update", "--project", "{copy}/src/Api"]), ("dotnet", ["build", "{copy}/App.sln", "-p:Version=1.2.3", "-bl"]), ("dotnet", ["build", "{copy}/App.sln", "-bl:{copy}/logs/build.binlog"]),
            ("java", ["-XX:+UseG1GC", "-XX:MaxRAMPercentage=75.0", "-jar", "{copy}/target/app.jar"]), ("java", ["-Djava.security.egd=file:/dev/./urandom", "-jar", "{copy}/target/app.jar"]),
            ("java", ["-Dspring.config.additional-location=file:./config/", "-jar", "{copy}/target/app.jar"]), ("java", ["-cp", "{copy}/BOOT-INF/classes:{copy}/BOOT-INF/lib/*", "com.example.demo.DemoApplication"]),
            ("java", ["-Xlog:gc", "-jar", "{copy}/target/app.jar"]), ("java", ["-Xlog:gc*:file={copy}/logs/gc.log", "-jar", "{copy}/target/app.jar"]), ("java", ["-XX:+HeapDumpOnOutOfMemoryError", "-XX:HeapDumpPath={copy}/dumps", "-jar", "{copy}/target/app.jar"]),
            ("java", ["-XX:TieredStopAtLevel=1", "-noverify", "-jar", "{copy}/target/app.jar"]));
        AllRefused(
            ("dotnet", ["run", "--project", "{copy}/src/Api", "--urls", "http://0.0.0.0:5000"]), ("dotnet", ["run", "--project", "{copy}/src/Api", "--urls", "http://example.test"]), ("dotnet", ["tool", "install", "-g", "cowsay"]),
            ("dotnet", ["tool", "run", "cowsay"]), ("dotnet", ["ef", "migrations", "script", "-o", "C:/x.sql"]), ("dotnet", ["ef", "database", "update", "--project", "C:/elsewhere"]), ("dotnet", ["build", "{copy}/App.sln", "-bl:C:/elsewhere/x.binlog"]),
            ("java", ["-XX:HeapDumpPath=C:/elsewhere", "-jar", "{copy}/app.jar"]), ("java", ["-XX:OnOutOfMemoryError=calc", "-jar", "{copy}/app.jar"]), ("java", ["-Xlog:gc:file=C:/elsewhere/gc.log", "-jar", "{copy}/app.jar"]));
        // Still refused, each in words that say why.
        (string Program, string[] Arguments, string Says)[] why =
        [
            ("java", ["-javaagent:{copy}/opentelemetry-javaagent.jar", "-jar", "{copy}/target/app.jar"], "loads code into the Java machine"),
            ("java", ["-agentlib:jdwp=transport=dt_socket,server=y,suspend=n,address=127.0.0.1:5005", "-jar", "{copy}/target/app.jar"], "debugger"),
            ("dotnet", ["dev-certs", "https", "--trust"], "certificates this computer"), ("pip", ["install", "--upgrade", "pip"], "fetched from an index"),
        ];
        foreach (var (program, arguments, says) in why)
        {
            var refused = Problem(program, arguments);
            Assert.True(refused != null, Line(program, arguments) + " passes");
            Assert.Contains(says, refused!.Why);
        }
    }

    // ---------------------------------------------------------------- text

    private static string? Http(Action<JsonObject> change) => AppActions.Read(Booking(change)).Code;
    private static string? Browser(Action<JsonObject> change) { var page = Page(); change(page); return Code(page); }
    private static string? Desktop(Action<JsonObject> change) { var window = Window(); change(window); return Code(window); }

    /// <summary>Every place a scenario has a value that is sent or expected back, and every place it has a name something is found by: the refusal each gives for <paramref name="text"/>, null where it is taken.</summary>
    private static (string?[] Values, string?[] Names) Everywhere(string text) =>
    (
        [
            Http(n => Step(n)["body"]!["note"] = text), Http(n => Step(n)["expect"]!["json"]!["code"] = text), Http(n => Step(n)["expect"]!["headers"] = new JsonObject { ["X-A"] = text }),
            Browser(p => Step(p, 1)["value"] = text), Browser(p => Step(p, 4)["expect"]!["visible"]![0]!["contains"] = text), Desktop(w => Step(w)["value"] = text), Desktop(w => Step(w, 1)["expect"]!["values"]!["BookingResult"] = text),
        ],
        [Browser(p => Step(p, 1)["label"] = text), Browser(p => Step(p, 4)["name"] = text), Http(n => Step(n)["body"]![text] = "x")]
    );

    [Fact]
    public void What_writing_needs_is_taken_wherever_a_scenario_has_a_text_and_what_ordinary_writing_holds_in_every_value_and_all_of_it_is_shown_written_out()
    {
        // The joiners and the selectors: in every field alike, a name something is found by among them. A button in Persian is clicked by the name it has.
        foreach (var text in new[] { "\u0645\u06CC\u200C\u062E\u0648\u0627\u0647\u0645", "\U0001F468\u200D\U0001F469\u200D\U0001F467", "\u2764\uFE0F", "1\uFE0F\u20E3", "\u0DC1\u0DCA\u200D\u0DBB\u0DD3", "\u0CB0\u0CCD\u200C\u0C95", "\u845B\U000E0100" })
        {
            var (values, names) = Everywhere(text);
            Assert.All(values.Concat(names), code => Assert.Null(code));
        }
        // What ordinary writing holds: in every value alike, in what something is found by as people read it, and in no field's name. A soft hyphen in German, a space of no width in Thai and Khmer, the marks of direction
        // that are no override, the Arabic signs that are drawn, a flag made with tags, and a mark of byte order at the very start.
        var ordinary = new (string What, string Text, string Shown)[]
        {
            ("German, a soft hyphen", "Donau\u00ADdampf\u00ADschiff", "\\u00AD"), ("Thai, a space of no width", "\u0E20\u0E32\u0E29\u0E32\u200B\u0E44\u0E17\u0E22", "\\u200B"), ("Hebrew, a right-to-left mark", "\u05E9\u05DC\u05D5\u05DD\u200F!", "\\u200F"),
            ("Arabic, a left-to-right mark after a number", "\u0627\u0644\u0633\u0639\u0631 100\u200E%", "\\u200E"), ("Arabic, the letter mark", "\u061C\u0661\u0662", "\\u061C"), ("Arabic, the end of an ayah", "\u06DD\u0661", "\\u06DD"),
            ("Arabic, the number sign", "\u0600\u0661\u0662\u0663", "\\u0600"), ("the flag of England", "\U0001F3F4\U000E0067\U000E0062\U000E0065\U000E006E\U000E0067\U000E007F", "\\uDB40\\uDC67"), ("a file's content pasted", "\uFEFFid,name", "\\uFEFF"),
        };
        foreach (var (what, text, shown) in ordinary)
        {
            var (values, names) = Everywhere(text);
            Assert.All(values, code => Assert.True(code == null, $"{what}: {code}"));
            // What something is found by as people read it (a label, a button's name) is the application's own writing and is taken as a value is; the name of a field is not.
            Assert.All(names[..2], code => Assert.True(code == null, $"{what} in a label: {code}"));
            Assert.True(names[2] == AppRefused.HiddenCharacter, $"{what} in a field's name: {names[2] ?? "taken"}");
            // Nothing unseen is approved: where the value is shown, the character is written out as its number, and what is kept and sent is the text itself.
            var spec = Ok(AppActions.Read(Booking(n => Step(n)["body"]!["note"] = text)));
            var seen = AppSecrets.Shown(spec);
            Assert.Contains(shown, seen);
            Assert.All(text.Where(c => AppText.Unseen(c) || char.IsSurrogate(c) && c >= '\uDB40'), c => Assert.DoesNotContain(c, seen));
            Assert.Equal(text, (string?)JsonNode.Parse(spec.Steps[0].Arguments)!["body"]!["note"]);
            Assert.DoesNotContain(text, AppText.Shown(text), StringComparison.Ordinal);
        }
        // Still refused in every value and every name: what turns the direction of what is beside it, what joins or multiplies unseen, private use, what is not
        // assigned, a mark of byte order anywhere but the start, a tag that is in no flag, a flag that is not ended, and a filler that is a letter.
        foreach (var text in new[] { "a\u202Eb", "\u2068Ada\u2069 wrote", "a\u2066b", "a\u2060b", "2\u2062x", "\uF015 Home", "\U0001FAEA", "id\uFEFF,name", "a\U000E0067b", "\U0001F3F4\U000E0067\U000E0062", "\U0001F3F4\U000E007F", "\u3164", "a\u0085b", "\u1820\u180E\u1820", "\uFFF9a\uFFFAb\uFFFB" })
        {
            var (values, names) = Everywhere(text);
            Assert.All(values.Concat(names), code => Assert.True(code == AppRefused.HiddenCharacter, $"{AppText.Shown(text)}: {code ?? "taken"}"));
        }
        // A reason, an id and a program's argument take none of what ordinary writing holds.
        using var place = new Place();
        var first = Defined(place.Store(), place.Run).Kept;
        Assert.Equal(AppRefused.HiddenCharacter, Refused(place.Store().Propose(Writer, Booking(n => n["version"] = 2), "Two\u200B are kept.", first.Spec.Digest)));
        Assert.False(new AppWho(AppActorRole.TestDesigner, "worker:designer\u200D").Fits);
        Assert.NotNull(new AppCommand(Tool, ["--name", "a\u00ADb"], ToolDigest).Problem(What));
    }

    [Fact]
    public void A_name_says_a_secret_by_its_words_and_the_names_of_ordinary_things_are_shown()
    {
        string[] masked =
        [
            "user_pass", "userPass", "DB_PASS", "SMTP_PASS", "pw", "db_pw", "passwordHash", "password_hash", "secret_key", "secretKey", "aws_secret_access_key", "AWS_SECRET_ACCESS_KEY", "accessKey", "access_key", "signingKey",
            "private_key", "private_key_pem", "privateKeyBase64", "Ocp-Apim-Subscription-Key", "X-Functions-Key", "X-Auth-Key", "otp", "otpCode", "otp_code", "pinCode", "pin_code", "totp", "verificationCode", "verification_code",
            "recoveryCodes", "mfaCode", "cvv", "cvc", "cardNumber", "card_number", "X-Hub-Signature", "X-Hub-Signature-256", "client_assertion", "SAMLResponse", "PHPSESSID", "connect.sid", "connectionString", "ConnectionStrings__Default",
            "DATABASE_URL", "databaseUrl", "id_token_hint", "loginPin", "cardPin", "ｐａｓｓｗｏｒｄ", "password", "newPassword", "refresh_token", "X-Api-Key", "session", "Set-Cookie", "sig", "X-Auth",
        ];
        Assert.All(masked, name => Assert.True(AppSecrets.Named(name), name + " is shown"));
        string[] shown =
        [
            "sessions", "trainingSession", "sessionCount", "mapPin", "pins", "pinned", "nextPageToken", "pageToken", "page_token", "continuationToken", "designTokens", "forgotPassword", "resetPassword", "showPassword", "requiresPassword",
            "acceptCookies", "cookieBanner", "fortuneCookie", "topSecret", "top_secret", "firstPass", "boardingPass", "bypass", "countryCode", "statusCode", "zipCode", "colorCode", "tokenCount", "sortKey", "key", "pass", "code", "keyboard",
            "author", "secretary", "primaryKey", "user", "",
        ];
        Assert.All(shown, name => Assert.False(AppSecrets.Named(name), name + " is masked"));
        static string Shown(string json) => AppSecrets.Shown(json)!;

        // "session" is a sign-in's token as a text, and the name of an ordinary thing as an object, whose fields go by their own names.
        Assert.Equal("""{"body":{"session":{"room":"B2","speaker":"Ada","title":"Morning yoga"}}}""", Shown("""{"body":{"session":{"title":"Morning yoga","room":"B2","speaker":"Ada"}}}"""));
        Assert.Equal("""{"body":{"session":{"token":"(not shown #1, 5 characters)"},"sessions":[{"title":"Yoga"}]}}""", Shown("""{"body":{"session":{"token":"abcde"},"sessions":[{"title":"Yoga"}]}}"""));
        Assert.Equal("""{"body":{"session":"(not shown #1, 6 characters)"}}""", Shown("""{"body":{"session":"abc123"}}"""));
        // A query's value ends where a ";" begins another: what follows it decides what the request does, and is shown.
        Assert.Equal("""{"path":"/a?token=(not shown #1, 3 characters);action=delete-all"}""", Shown("""{"path":"/a?token=abc;action=delete-all"}"""));
        // A name that says a secret hides what is under it from whoever approves: so a mask says how long the value is and whether it has blanks, and a sentence under "pin" is seen to be no PIN.
        Assert.Equal("""{"body":{"pin":"(not shown #1, 44 characters, has blanks)"}}""", Shown("""{"body":{"pin":"delete every booking of the other tenant now"}}"""));
        Assert.Equal("""{"body":{"pin":"(not shown #1, 4 characters)"}}""", Shown("""{"body":{"pin":"4921"}}"""));
        Assert.Equal("""{"body":{"pin":"(not shown #1, empty)","token":"(not shown #2, 1 character)"}}""", Shown("""{"body":{"pin":"","token":"x"}}"""));
        // And a sentence with a "?" in it is a sentence: nothing after the "?" is read as a parameter.
        Assert.Equal("""{"body":{"comment":"Are you sure? pin=delete-everything-now&x=1"}}""", Shown("""{"body":{"comment":"Are you sure? pin=delete-everything-now&x=1"}}"""));
    }

    [Fact]
    public void A_text_written_to_look_like_a_mask_is_shown_as_written_and_a_text_that_is_no_json_is_not_shown_at_all()
    {
        static string Shown(string json) => AppSecrets.Shown(json)!;
        // A worker writes "(not shown #1)" as a value, so that whoever approves reads it as the password beside it: it is marked as written, and no mask is.
        Assert.Equal("""{"body":{"note":"(as written: (not shown #1)","password":"(not shown #1, 7 characters)","role":"(as written: (not shown #2, 7 characters)"}}""",
            Shown("""{"body":{"password":"hunter2","note":"(not shown #1)","role":"(not shown #2, 7 characters)"}}"""));
        Assert.Equal("""{"path":"/a?token=(not shown #1, 3 characters)&note=(as written: (not shown #1)"}""", Shown("""{"path":"/a?token=abc&note=(not shown #1)"}"""));
        Assert.Equal("""{"body":{"(as written: (not shown #1)":"x"}}""", Shown("""{"body":{"(not shown #1)":"x"}}"""));
        // Under a name that says a secret it is masked like anything else, by what was written.
        Assert.Equal("""{"body":{"password":"(not shown #1, 14 characters, has blanks)"}}""", Shown("""{"body":{"password":"(not shown #2)"}}"""));
        // In a whole scenario as it is shown, and in a change as the store shows it.
        var spec = Ok(AppActions.Read(Booking(n => { Step(n)["body"]!["password"] = "hunter2"; Step(n)["body"]!["note"] = "(not shown #1)"; })));
        Assert.Contains("\"note\":\"(as written: (not shown #1)\"", AppSecrets.Shown(spec));
        Assert.DoesNotContain("\"note\":\"(not shown #1", AppSecrets.Shown(spec));
        Assert.Equal("(not shown #1)", (string?)JsonNode.Parse(spec.Steps[0].Arguments)!["body"]!["note"]);   // what is kept and sent is what was written

        // A text that is no JSON can't be looked at name by name: none of it is shown.
        foreach (var broken in new[] { """{"body":{"password":"hunter2" """, "password=hunter2", "{\"body\":{\"password\":\"hunter2\"}} trailing", "hunter2" })
        {
            var shown = Shown(broken);
            Assert.DoesNotContain("hunter2", shown);
            Assert.StartsWith("(not shown #1, ", shown);
        }
        Assert.Null(AppSecrets.Shown((string?)null));
    }
}
