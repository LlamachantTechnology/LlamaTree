using System.ComponentModel;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace LlamaTree.Teams.Engineering;

// Where a step's tests took their code from, as evidence: what was built, whether tests ran, which application code
// the test process loaded, and whether the behaviour asked for was covered. Four facts, each kept apart, because each
// can be true without the next: a command can build the copy and test another folder; a test file inside the copy
// can load an application assembly from outside it; a build that stops before any test says nothing of the tests.

/// <summary>How far one fact about a step is known.</summary>
internal static class OriginState
{
    /// <summary>Something observed shows it.</summary>
    public const string Shown = "shown";
    /// <summary>Nothing observed shows it either way. Not a failure, and never taken for <see cref="Shown"/>.</summary>
    public const string NotShown = "not-shown";
    /// <summary>Something observed shows the opposite (code loaded from another folder, or with other contents than were built).</summary>
    public const string Contradicted = "contradicted";
    /// <summary>The question doesn't arise for this kind of step (nothing is built for a language that runs from source).</summary>
    public const string NotApplicable = "not-applicable";
}

/// <summary>One fact about a step, and what it rests on, as a sentence.</summary>
internal sealed record OriginFact(string State, string Why)
{
    public static OriginFact Shown(string why) => new(OriginState.Shown, why);
    public static OriginFact NotShown(string why) => new(OriginState.NotShown, why);
    public static OriginFact Contradicted(string why) => new(OriginState.Contradicted, why);
    public static OriginFact NotApplicable(string why) => new(OriginState.NotApplicable, why);
}

/// <summary>What the four facts come to together (<see cref="OriginRules.Grade"/>).</summary>
internal static class OriginGrade
{
    /// <summary>Built from the copy, tests ran, and the application code they loaded is that build, by content: observed, not inferred.</summary>
    public const string Strict = "strict";
    /// <summary>As <see cref="Strict"/>, from a probe that is still a preview (Python, Node): where a module resolves from, not what was loaded.</summary>
    public const string Preview = "preview";
    /// <summary>A file broken in the copy made the tests themselves come out differently: they read the copy. Which files they loaded wasn't observed.</summary>
    public const string Noticed = "noticed";
    /// <summary>
    /// The test process loaded the copy's own build, and every project in the copy is a test project: the code those
    /// tests are there to test may be none of the copy's (a package, another repository), and was matched to no build.
    /// A pass, and never called strict (<see cref="StepOrigin.Limit"/>).
    /// </summary>
    public const string TestsOnly = "tests-only";
    /// <summary>Nothing shows where the tests took their code from.</summary>
    public const string Unproven = "unproven";
    /// <summary>The tests used code that isn't the candidate's: from another folder, or with other contents than were built.</summary>
    public const string NotCandidate = "not-candidate";
}

/// <summary>An assembly or module the test process used, held against the copy and its build.</summary>
/// <param name="Hash">SHA-256 of the file's contents, lower-case hex; null when it couldn't be read.</param>
/// <param name="InCopy">Whether its path is inside the copy the step ran in.</param>
/// <param name="Matches">Whether its contents are those of the build recorded for the copy.</param>
internal sealed record ModuleSeen(string Name, string Path, string? Hash, bool InCopy, bool Matches);

/// <summary>One file broken in a copy to see whether a step notices, and what came of it for that step.</summary>
/// <param name="Noticed">Whether the step stopped ending well, or ran fewer tests; null when it didn't run.</param>
/// <param name="BeforeTests">Whether it stopped with no test run: the command read the copy, and its tests were never reached.</param>
internal sealed record ProbeTried(string File, bool? Noticed, bool BeforeTests, string? LogRef = null);

/// <summary>
/// The origin of one required step: four facts, the way they were established, and what was looked at. Made to be kept
/// in the run as it is (it holds only text, numbers and lists).
/// </summary>
/// <param name="Adapter">How it was established: "dotnet" (loaded assemblies observed), "python" or "node" (where a module resolves), "probe" (a file broken in a copy), "none".</param>
/// <param name="Preview">Whether the adapter is a preview: its result is shown, and never called strict.</param>
/// <param name="Build">Whether the candidate was built from the copy.</param>
/// <param name="Tests">Whether tests ran.</param>
/// <param name="Loaded">Whether the application code the tests loaded is the candidate's.</param>
/// <param name="Behaviour">Whether the behaviour asked for was covered (<see cref="AcceptanceRules"/>): filled in from the kept examples, not from the step.</param>
internal sealed record StepOrigin(int Step, string Adapter, bool Preview, OriginFact Build, OriginFact Tests, OriginFact Loaded, OriginFact Behaviour,
    IReadOnlyList<ModuleSeen>? Modules = null, IReadOnlyList<ProbeTried>? Probed = null, string? Limit = null)
{
    // Limit: why the step is short of strict though each of its facts is shown, in words; null when nothing limits it
    // (and in a run kept before this was noted). Set where what was observed is the copy's own build of test projects
    // only (OriginGrade.TestsOnly).

    /// <summary>Said of <see cref="Behaviour"/> until the kept examples have been applied to the same tree.</summary>
    public static readonly OriginFact NoBehaviour = OriginFact.NotShown("The kept examples haven't been applied to this tree.");

    /// <summary>Said of <see cref="Behaviour"/> by the checks themselves, which hold no examples of the behaviour asked for: the question doesn't arise for them yet.</summary>
    public static readonly OriginFact BehaviourNotAsked = OriginFact.NotApplicable("No examples of the behaviour asked for are held against a check's step yet.");

    /// <summary>
    /// Whether something that watched the step itself (not a file broken in a copy afterwards) says where its tests
    /// took their code from, one way or the other: then no file needs breaking to find out.
    /// </summary>
    public bool IsSettled() => Adapter is not ("probe" or "none") && Loaded.State is OriginState.Shown or OriginState.Contradicted;

    /// <summary>A step whose origin couldn't be looked into, with why: nothing is shown, and nothing is held against the step itself.</summary>
    public static StepOrigin Unseen(int step, string adapter, bool preview, int? executed, string why) => new(step, adapter, preview, OriginFact.NotShown(why),
        executed > 0 ? OriginFact.Shown($"{executed} test{(executed == 1 ? "" : "s")} ran.") : OriginFact.NotShown(executed == 0 ? "No test ran." : "Nothing says any test ran."), OriginFact.NotShown(why), BehaviourNotAsked);
}

/// <summary>What <see cref="OriginRules.Assess"/> makes of a step that ended well.</summary>
/// <param name="Outcome">A <see cref="CheckOutcome"/>: passed, or incomplete.</param>
/// <param name="Grade">An <see cref="OriginGrade"/>.</param>
internal sealed record OriginVerdict(string Outcome, string Grade, string Note);

/// <summary>
/// The rules that turn a step's four facts into a grade, and say whether a step that ended well may count as a pass.
/// They are stricter than <see cref="CheckPolicy"/> version 2 in two ways, each a change of policy: a step that
/// stopped before any test ran, with a file broken in the copy, has shown that the command builds the copy and nothing
/// about where its tests take their code from; and a test file named inside the copy doesn't say which application
/// code it loaded.
/// </summary>
internal static class OriginRules
{
    /// <summary>
    /// The version <see cref="CheckPolicy.Version"/> becomes when these rules decide a pass. 3: the four facts and
    /// the grade. 4: a file the runner says it tested is the tests' own and never the application under test, and a
    /// copy whose every project is a test project is tests only (<see cref="OriginGrade.TestsOnly"/>), not strict.
    /// A step graded strict under 3 may be either of those, with nothing kept that tells: it is read as every pass
    /// by earlier rules is, and retaken before it can stand behind "verified". 5: a changed file is the code of
    /// every project whose own file names it, wherever it lies and whatever it is called (a source file in no
    /// project's folder with "test" among its name's letters was passed over), and inside a project's folder only
    /// prose is documentation (a text file or a picture was); a project is passed over as the tests' own only where
    /// it declares itself a test project or the runner said so (a word of a test framework in its file was enough),
    /// and a changed file an unread item may name is nobody's for certain. A step graded strict under 4 may have had the
    /// application the work changed never loaded, with nothing kept that tells: read as earlier rules' too. 6: a
    /// changed file must be some project's for certain, with everything in the copy that may build it in read (an
    /// unread item was held only against names it ended with, a None item stood for a compiling one, and a file
    /// that was no project's and no source was passed over), and a project is the tests' own only on what identifies
    /// that very project (a test framework's package did, and a file of the same name the runner tested elsewhere).
    /// A step graded strict under 5 may rest on any of those, with nothing kept that tells: read as earlier rules' too.
    /// 7: only what a test process itself loaded counts, one that loaded a test project's own build by its contents
    /// (any process that loaded a file of a test's name did, a build tool that loaded the application among them);
    /// a file the runner named is the project whose build was loaded (it was the project whose folder the file lay
    /// in); and the copy's build files are read as XML, with whatever isn't understood held in doubt (they were
    /// matched by pattern, and an item, a declaration, a joined folder name, a shared build file among the
    /// documentation or a linked folder could be missed for how it was written). A step graded strict under 6 may
    /// rest on any of those, with nothing kept that tells: read as earlier rules' too. 8: a file written outright is
    /// never passed over (under 7, for a while, what a Copy task was given and an item of the copy's own kind were,
    /// readable or not), a property a reference to the project gives isn't settled by the project's own file, the
    /// kinds of item the build reads by itself are those Microsoft's targets refer to (the compiler's direct inputs
    /// were missing), and a project's ".user" file is a build file wherever it lies. A step graded strict under 7
    /// may rest on any of those, with nothing kept that tells: read as earlier rules' too. 9: nothing the copy's own
    /// files write is passed over for what the check's command line may give (a property is the command line's only
    /// where it is given for certain, and then its value is read), a path that climbs out of the copy and may come
    /// back in is held in doubt, the file a reference to an assembly names and a project another refers to are read,
    /// and a build is a project's only where that project's compiler writes (under 8 an older build staged under any
    /// folder named obj could be taken for it). A step graded strict under 8 may rest on any of those, with nothing
    /// kept that tells: read as earlier rules' too. 10: a property the command line gives never takes the place of
    /// the one the project's own file gives (an item through it names both files), a command that may run on a build
    /// made before settles nothing, a project another refers to has to be written as a path that can be read, every
    /// file an item is said to depend on counts, and a build is a project's only where the build's own list of the
    /// files it wrote names that very file (under 9 a build staged in the project's own obj could be taken for it).
    /// A step graded strict under 9 may rest on any of those, with nothing kept that tells: read as earlier rules' too.
    /// 11: the project's own folder by its property ("$(ProjectDir)") is read as a property of the project's own file
    /// is: one way it may stand, beside any value the command line or an earlier step gives, and in doubt where the
    /// build may be one made before (under 10 it was the project's folder whatever an earlier build was given, and
    /// the given folder alone where one was given); and an assembly's name or a file the build reads that the command
    /// line gives as a property counts as the project's file giving it would. A step graded strict under 10 may rest
    /// on either, with nothing kept that tells: read as earlier rules' too. 12: whitespace in a build file or a given
    /// value is what MSBuild makes of it or a doubt, never trimmed away ("$( Shared )" is no reference to Shared, and a
    /// value keeps the spaces around it; under 11 both were read as if written without), and what the command line of
    /// this step or an earlier one gives, or may give, that moves what the compiler writes counts as a build file's
    /// doing so (under 11 a build another project of the same name had sent into a project's obj was that project's);
    /// and the options of dotnet that give a property count as giving it. A step graded strict under 11 may rest on
    /// any of those, with nothing kept that tells: read as earlier rules' too. 13: where two projects' files are
    /// called the same, a build whose list is of that name is either's, moved by a known way or not (under 12 it was
    /// the project's in whose obj it lay unless a way of moving it was recognised, and "FileBasedAppArtifactsPath" or
    /// a configuration written as a path wasn't); a property that renames the list leaves everything in doubt; and
    /// off Windows a file or folder with a backslash in its name does too (it was read as two names). A step graded
    /// strict under 12 may rest on any of those, with nothing kept that tells: read as earlier rules' too.
    /// 14: where two projects build an assembly of one name, whatever their files are called, a build of that name is
    /// any of theirs (under 13 only projects whose files were called the same were held so, and a project called
    /// otherwise could send a copy of its output over the application's build, whose list still named the path); and
    /// a file called like a project's assembly that a build file names from outside the project's folder leaves
    /// everything in doubt. A step graded strict under 13 may rest on either, with nothing kept that tells: read as
    /// earlier rules' too.
    /// 15: whatever in the copy can be seen to put a file called like a project's assembly, or like the list its build
    /// keeps, into a build's output other than by that project's compiling leaves the project's builds uncertain (a
    /// file of the name the commit holds, an item that names one wherever it lies, a name given on copying, a Copy
    /// task's destination; under 14 a file of the name under the project's own folder was taken for its output, and
    /// names given on copying weren't read). A step graded strict under 14 may rest on that, with nothing kept that
    /// tells: read as earlier rules' too.
    /// 16: an uncertain project's build is evidence of nothing anywhere (no test process, no test project the runner
    /// named, no build made in the copy, no application loaded), and a step whose test process loaded a file of an
    /// uncertain project's name is not strict whatever the work changed; no file of an assembly's name is taken for
    /// the project's own output (under 15 an untracked one with the contents of the listed build was, which the file
    /// copied over that build has); the commit's files are asked by name from Git's whole list, not only where the
    /// copy is walked; the name written anywhere in a build file or on a command line of the check leaves the project
    /// uncertain, with no expression read; and names that may be taken for one another are compared without regard
    /// to case on every system. A step graded strict under 15 may rest on any of those, with nothing kept that tells:
    /// read as earlier rules' too.
    /// 17: every text that may name a file is read in every spelling (MSBuild's "%XX" taken off, on command lines and
    /// in the commit's names as in build files); a build file the commit holds, a command line names or a solution
    /// lists is read wherever it lies, or leaves everything in doubt; a file loaded or named under an uncertain
    /// project's name is asked after before anything is left out for what it is called; contents are credited to a
    /// project only where it is the one, of every project whose name may be taken for the file's, that built them; and
    /// what the environment gives is given to every build of the check, one made before the step too. A step graded
    /// strict under 16 may rest on any of those, with nothing kept that tells: read as earlier rules' too.
    /// 18: what can't be told apart or wasn't found is left out of strict and not worked out: a file loaded or named
    /// under a name that may be taken for a project's and isn't it to the letter, or with a "%" in its path (kept
    /// from the trace on); a name more than one project may have is nobody's, before any contents are looked at
    /// (under 17 the one whose builds held the contents was credited); a project whose own name has escaping in it is
    /// uncertain, and escaping deeper than is taken off leaves everything in doubt; a solution is read by its format
    /// where a step may be given it, and anything in it not read for certain leaves everything in doubt, as does a
    /// file or folder a command line names that can't be looked at. A step graded strict under 17 may rest on any of
    /// those, with nothing kept that tells: read as earlier rules' too.
    /// 19: what wasn't read whole never reads better than the whole would: a step whose output wasn't kept whole (a
    /// part dropped, a line shortened, the reading given up) isn't strict, where under 18 the names the runner gave
    /// were left out and the rest decided without them; a file loaded with a "%" anywhere in its path is kept from the
    /// trace however deep its escaping goes (under 18 one deeper than is taken off was dropped); a solution's lines
    /// end at a carriage return alone too (under 18 such a solution read as naming no project), and any other
    /// line-ending character in one leaves everything in doubt; the mark that leaves everything in doubt holds for the
    /// whole step whatever the work changed, and where nothing is asked of the work (under 18 only a changed file met
    /// it); and a trace its process still holds to write to is read as a part. A step graded strict under 18 may rest
    /// on any of those, with nothing kept that tells: read as earlier rules' too.
    /// 20: the evidence that is there has to be whole, and every test file named has to be seen: what a process wrote
    /// of its loads counts as all of them only where it is whole by its format (begun, every block there to its end,
    /// ended; under 19 one that stopped short was read as far as it went, and an empty one was passed over); every
    /// file the runner said it tested has to be seen loaded as the build of the one project that builds it (under 19
    /// one seen in no process was passed over); a file the runner named outside the copy isn't strict here either;
    /// and what the runner named is read once, for whether it tested elsewhere and for this alike (under 19 it was
    /// read twice, and a reading given up the first time left the first question unasked). A step graded strict
    /// under 19 may rest on any of those, with nothing kept that tells: read as earlier rules' too.
    /// 21: a name never stands in for the file it names, and nothing seen against the step is passed over for which
    /// process it was seen in: each file the runner named is bound to what that very file holds, so two named files
    /// of one name each need a process that loaded their own contents (under 20 one process seen answered for both);
    /// a path is taken from what a process wrote only as the whole text stored there, and a text that ends like an
    /// assembly and isn't a path as a whole leaves the process's loads unknown (under 20 the part after a character a
    /// path isn't read across was taken for the path, and hashed); and a file under a project's own name with other
    /// contents than its build, a name that can't be told apart or an uncertain project's name, loaded by any
    /// process of the step, leaves it not strict (under 20 only processes that loaded a test's file were looked at).
    /// A step graded strict under 20 may rest on any of those, with nothing kept that tells: read as earlier rules' too.
    /// 22: what each file the runner named holds is found out once, and everything goes by that one answer: under 21
    /// it was asked again at each use, a reading that failed was taken to differ from any other, and two named files
    /// of the same contents whose reading failed in turn could each be found to hold what one process had loaded.
    /// Now a named file whose contents aren't known leaves none of the named files anyone's. A step graded strict
    /// under 21 may rest on that, with nothing kept that tells: read as earlier rules' too.
    /// 23: what reads a step's builds is given the environment the step's process was started with, the very one,
    /// and every name in it is one a build may have been given as a property. Under 22 it was given the environment
    /// the checks were run from, which lacks what the runner itself gives a step (the two that make .NET's tools
    /// speak English, and what a watched step is given: see <see cref="CheckRunner.StepEnvironment"/>), so a build
    /// file that reads one of those names was settled on its own default while the build had the runner's value,
    /// and a step could be strict though the work changed a file of an application its tests never loaded. A step
    /// graded strict under 22 may rest on that, with nothing kept that tells: read as earlier rules' too.
    /// 24: the person's examples are shown to hold only by an evaluator that reported every one of them as holding,
    /// each by its name (<see cref="ExampleReports"/>). Under 23 an evaluator that ended with 0 was every example
    /// holding, however many of them it tried, and a result could be verified on examples nothing had looked at. What
    /// was kept of such a go is read as an evaluator that ended well and reported nothing
    /// (<see cref="BehaviourOutcome.EndedWell"/>), by what it holds; and a pass of the checks under 23 is read as
    /// earlier rules' as with every number before.
    /// </summary>
    public const int PolicyVersion = 24;

    public static string Grade(StepOrigin o)
    {
        if (o.Loaded.State == OriginState.Contradicted || o.Build.State == OriginState.Contradicted) return OriginGrade.NotCandidate;
        if (o.Tests.State != OriginState.Shown || o.Loaded.State != OriginState.Shown) return OriginGrade.Unproven;
        if (o.Adapter == "probe") return OriginGrade.Noticed;
        if (o.Build.State is not (OriginState.Shown or OriginState.NotApplicable)) return OriginGrade.Unproven;
        return o.Preview ? OriginGrade.Preview : o.Limit != null ? OriginGrade.TestsOnly : OriginGrade.Strict;
    }

    /// <summary>
    /// Why a step that passed with <paramref name="grade"/> is short of strict, in words for the person; null for
    /// <see cref="OriginGrade.Strict"/>. Only a strict step can stand behind "Verified": each of these is a pass of
    /// the checks, called what it is.
    /// </summary>
    public static string? Short(string grade, StepOrigin? o = null) => grade switch
    {
        OriginGrade.Strict => null,
        OriginGrade.Preview => "where its application module is found from was asked of a second process (a preview), and what its tests loaded wasn't observed",
        OriginGrade.Noticed => "a file broken in a copy changed how its tests came out, which shows that they read the copy, and not which application code they loaded",
        OriginGrade.TestsOnly => o?.Limit is { Length: > 0 } limit ? char.ToLowerInvariant(limit[0]) + limit[1..].TrimEnd('.') : "every project in the copy is a test project, so the code under test was matched to no build",
        _ => "where its tests took their code from wasn't recorded",
    };

    /// <summary>
    /// Whether a step that ended well, with <paramref name="o"/> known of it, counts as a pass, and the sentence that
    /// says why. <paramref name="line"/> is the step's command as the board shows it.
    /// </summary>
    public static OriginVerdict Assess(string line, StepOrigin o)
    {
        var grade = Grade(o);
        return grade switch
        {
            OriginGrade.NotCandidate => new(CheckOutcome.Incomplete, grade, $"\"{line}\" didn't test this candidate: {(o.Loaded.State == OriginState.Contradicted ? o.Loaded.Why : o.Build.Why)} "
                + "Change the command so that it builds and tests the folder it runs in."),
            OriginGrade.Strict => new(CheckOutcome.Passed, grade, $"\"{line}\" tested this candidate: {o.Loaded.Why}"),
            OriginGrade.Preview => new(CheckOutcome.Passed, grade, $"\"{line}\": {o.Loaded.Why} This is a preview: it says where the code is found from, not what was loaded."),
            OriginGrade.Noticed => new(CheckOutcome.Passed, grade, $"\"{line}\": {o.Loaded.Why}"),
            OriginGrade.TestsOnly => new(CheckOutcome.Passed, grade, $"\"{line}\": {o.Loaded.Why} {o.Limit} This is a pass, and isn't called strict."),
            _ when o.Tests.State != OriginState.Shown => new(CheckOutcome.Incomplete, grade, $"\"{line}\": {o.Tests.Why} Nothing can be said of where its tests take their code from."),
            _ when o.Build.State == OriginState.Shown => new(CheckOutcome.Incomplete, grade, $"\"{line}\" builds the copy it is given ({o.Build.Why.TrimEnd('.')}), and nothing shows that its tests use what it built: {o.Loaded.Why} "
                + "A pass from it isn't taken as one. Accept it as it is with the reason, or give checks whose tests can be seen to use the copy."),
            _ => new(CheckOutcome.Incomplete, grade, $"Nothing shows that \"{line}\" tests the copy it's given: {o.Loaded.Why} Accept it as it is with the reason, or give checks that can be seen to read the copy."),
        };
    }

    /// <summary>
    /// A step whose tests are known by number only, and no fewer than before: whether that may stand. It may while the
    /// work left the tests it had alone, since then none was swapped for another. Once the work removed or changed a
    /// test (<paramref name="flags"/>, from <see cref="PatchFlags"/>), the same number can be other tests, and it
    /// isn't a pass: null when it stands, else the sentence that says why not.
    /// </summary>
    public static string? CountOnly(string line, IReadOnlyList<PatchFlag> flags)
    {
        var touched = flags.Where(f => f.Kind is PatchFlagKind.TestRemoved or PatchFlagKind.AssertionChanged or PatchFlagKind.TestSkipped or PatchFlagKind.FilterChanged).ToList();
        if (touched.Count == 0) return null;
        return $"\"{line}\" ran as many tests as before, and only how many is known, not which, while the work itself {touched[0].What} ({touched[0].Path})"
            + (touched.Count > 1 ? $" and {touched.Count - 1} more of the kind" : "") + ": the same number can be other tests. Have the step name its tests (a report file), or accept it as it is with the reason.";
    }
}

/// <summary>Paths held against the copy's folder, the same way on every system.</summary>
internal static class OriginPaths
{
    /// <summary>
    /// <paramref name="path"/> with one kind of separator, without "." and ".." and a closing separator; on macOS without
    /// the /private that the temporary folders' real names begin with. <paramref name="windows"/>: whether it is a
    /// Windows path (this system's kind when not given).
    /// </summary>
    public static string Normal(string path, bool? windows = null)
    {
        var w = windows ?? OperatingSystem.IsWindows();
        var p = path.Trim();
        if (w)
        {
            p = p.Replace('\\', '/');
            if (p.StartsWith("//?/UNC/", StringComparison.OrdinalIgnoreCase)) p = "//" + p[8..];
            else if (p.StartsWith("//?/", StringComparison.Ordinal)) p = p[4..];
        }
        var lead = p.StartsWith("//", StringComparison.Ordinal) ? "//" : p.StartsWith('/') ? "/" : "";
        var parts = new List<string>();
        foreach (var s in p.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (s == ".") continue;
            if (s == "..") { if (parts.Count > 0) parts.RemoveAt(parts.Count - 1); }
            else parts.Add(s);
        }
        var full = lead + string.Join('/', parts);
        if (!w)
            foreach (var real in new[] { "/private/var", "/private/tmp", "/private/etc" })
                if (full == real || full.StartsWith(real + "/", StringComparison.Ordinal)) full = full["/private".Length..];
        return full;
    }

    /// <summary>Whether <paramref name="path"/> is <paramref name="folder"/> or inside it. Without regard to case on Windows, to the letter elsewhere.</summary>
    public static bool Inside(string path, string folder, bool? windows = null)
    {
        var w = windows ?? OperatingSystem.IsWindows();
        var (p, f) = (Normal(path, w), Normal(folder, w));
        var how = w ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return f.Length > 0 && (p.Equals(f, how) || p.StartsWith(f + "/", how));
    }

    /// <summary>
    /// <paramref name="folder"/> as the system itself names it. On Windows a folder can be reached by a short form of
    /// a long name ("RUNNER~1"), which the temporary folder's path often has, while a program asked where a file is
    /// answers with the long one: each part is put as the folder above it lists it. Elsewhere, and where a part
    /// can't be listed, as it was given.
    /// </summary>
    public static string Listed(string folder)
    {
        if (!OperatingSystem.IsWindows()) return folder;
        try
        {
            var full = Path.GetFullPath(folder);
            var root = Path.GetPathRoot(full) ?? "";
            var at = root;
            foreach (var part in full[root.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
                at = part.Contains('~') && Directory.GetFileSystemEntries(at, part) is [var one] ? one : Path.Combine(at, part);
            return at;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return folder; }
    }

    /// <summary>
    /// <paramref name="folder"/> by its real path: the one the system gives a process whose working folder it is,
    /// and so the one a build writes into its lists and a runtime says it loaded files from. Where a folder above
    /// it, or the folder itself, is a link (on macOS the temporary folder lies under /var, which is a link to
    /// /private/var), a process started there names everything under the folder the link leads to. Each part of
    /// the path that is a link is replaced by where it leads, from the top down, until none is. Only the path TO
    /// the folder is resolved: nothing inside it is, and a link inside a copy is still what it was. Where no part
    /// is a link, or one can't be read, the folder is given back as it was written. On Windows a folder written
    /// with a prefix that names it as a device or takes the path as it stands ("\\.\C:\…", "\\?\C:\…", "\\?\UNC\server\…") is put without it: the
    /// files are reached either way, and no build or process names them with it.
    /// </summary>
    /// <param name="links">
    /// Whether links are followed: where not given, everywhere but on Windows, where a process started in a folder
    /// reached through a link names it as it was reached (a test gives true, to have a junction stand for a link).
    /// </param>
    public static string Real(string folder, bool? links)
    {
        if (OperatingSystem.IsWindows())
        {
            if (folder.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)) folder = @"\\" + folder[8..];
            else if (folder.StartsWith(@"\\?\", StringComparison.Ordinal) || folder.StartsWith(@"\\.\", StringComparison.Ordinal)) folder = folder[4..];
        }
        if (!(links ?? !OperatingSystem.IsWindows())) return folder;
        try
        {
            var (full, changed) = (Path.GetFullPath(folder), false);
            // A link may lead to a path with a link in it: gone through again from the top, a set number of times.
            for (var hop = 0; hop < 40; hop++)
            {
                var root = Path.GetPathRoot(full) ?? "";
                var parts = full[root.Length..].Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);
                var (at, next) = (root, (string?)null);
                for (var i = 0; i < parts.Length && next == null; i++)
                {
                    var here = Path.Combine(at, parts[i]);
                    if (new DirectoryInfo(here).LinkTarget is { Length: > 0 } target)
                        next = Path.GetFullPath(Path.Combine([Path.GetFullPath(target, at.Length > 0 ? at : root), .. parts[(i + 1)..]]));
                    else at = here;
                }
                if (next == null) return changed ? at : folder;
                (full, changed) = (next, true);
            }
            return folder;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException) { return folder; }
    }

    /// <summary>As <see cref="Real(string, bool?)"/>, with links followed where this system's processes follow them.</summary>
    public static string Real(string folder) => Real(folder, null);

    /// <summary>The last part of <paramref name="path"/>, whichever separator it uses.</summary>
    public static string NameOf(string path) => path[(path.LastIndexOfAny(['/', '\\']) + 1)..];

    /// <summary>SHA-256 of a file's contents as lower-case hex; null when it can't be read.</summary>
    public static string? HashOf(string file)
    {
        try
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException) { return null; }
    }

    public static string HashOf(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
}

/// <summary>
/// A file broken in a copy, as origin evidence for one step: what it shows, and what it doesn't. Used where no adapter
/// observes what the tests loaded.
/// </summary>
internal static class ProbeOrigin
{
    /// <param name="executed">How many tests the step ran on the candidate as it is; null when nothing says.</param>
    /// <param name="tried">Each file broken, in the order tried, with what this step did.</param>
    public static StepOrigin Decide(int step, int? executed, IReadOnlyList<ProbeTried> tried)
    {
        var tests = executed > 0 ? OriginFact.Shown($"{executed} test{(executed == 1 ? "" : "s")} ran.") : OriginFact.NotShown(executed == 0 ? "No test ran." : "Nothing says any test ran.");
        var list = string.Join(", then ", tried.Select(t => t.File));
        OriginFact build, loaded;
        if (tried.FirstOrDefault(t => t.Noticed == true && !t.BeforeTests) is { } changed)
        {
            build = OriginFact.Shown($"It stopped ending well when {changed.File} was broken in a copy.");
            loaded = OriginFact.Shown($"With {changed.File} broken in a copy its tests ran and came out differently: they read the copy. Which files they loaded wasn't observed.");
        }
        else if (tried.FirstOrDefault(t => t.Noticed == true) is { } stopped)
        {
            build = OriginFact.Shown($"It stopped when {stopped.File} was broken in a copy, before any test ran");
            loaded = OriginFact.NotShown($"With {stopped.File} broken it stopped before any test ran, as a command that builds first does. That is evidence of the build, and none of where the tests take their code from.");
        }
        else if (tried.Any(t => t.Noticed == false))
        {
            build = OriginFact.NotShown($"It went on passing with {list} broken on purpose in a copy.");
            loaded = OriginFact.NotShown($"It went on passing with {list} broken on purpose in a copy: either it doesn't cover {(tried.Count == 1 ? "that file" : "those files")}, or it tests some other folder; nothing shows which.");
        }
        else if (tried.Count > 0)
        {
            // Broken, and the step ended well without showing how many tests it ran in a way that can be relied on (or
            // didn't run to its end): not seen either way.
            build = OriginFact.NotShown($"With {list} broken on purpose in a copy, whether it notices couldn't be seen.");
            loaded = OriginFact.NotShown($"With {list} broken on purpose in a copy it ended well and showed nothing that can be relied on of the tests it ran, so whether it notices isn't known.");
        }
        else
        {
            build = OriginFact.NotShown("No file was broken in a copy to see whether it notices.");
            loaded = OriginFact.NotShown("No file could be broken in a copy to see whether it notices.");
        }
        return new StepOrigin(step, "probe", false, build, tests, loaded, StepOrigin.NoBehaviour, Probed: tried);
    }
}

// ---------------------------------------------------------------- .NET: the assemblies the test process loaded

/// <summary>An assembly a project in the copy builds, with the contents of each build of it found in the copy.</summary>
/// <param name="Name">The file's name ("App.dll").</param>
/// <param name="Test">Whether its project declares itself a test project (<see cref="DotNetOrigin.BuildFile.Declares"/>): the tests themselves, not the code they are there to test.</param>
/// <param name="Mentions">
/// Whether its project file speaks of a test framework without declaring a test project (a friend assembly's name, a
/// comment, a reference under a condition). That settles nothing: its own build is not taken for the code under
/// test, and it is not passed over as an owner of what the work changed.
/// </param>
/// <param name="Hashes">SHA-256 of each intermediate output the compiler wrote for it in the copy (one for each target framework and configuration built). None: it wasn't built there.</param>
/// <param name="Folder">Its project's folder from the top of the copy, with / between its parts ("" for the top itself); null where that isn't known.</param>
/// <param name="Includes">The files its own project file names as items (<see cref="Included"/>), inside its folder or outside; null where the file wasn't read for them.</param>
internal sealed record BuiltAssembly(string Name, bool Test, IReadOnlyList<string> Hashes, string? Folder = null, IReadOnlyList<Included>? Includes = null, bool Mentions = false)
{
    /// <summary>Why none of its builds is known to be its own compiling, where something in the copy can be seen to put another file of its name into a build's output; null where nothing can.</summary>
    public string? Uncertain { get; init; }
}

/// <summary>A file, or files by a pattern, that an MSBuild file names as an item to build from.</summary>
/// <param name="Item">The item's kind, as the file has it ("Compile", "EmbeddedResource", "None"); for a file named by a property, the property's name ("ApplicationIcon").</param>
/// <param name="Pattern">
/// The path from the top of the copy, with / between its parts and MSBuild's wildcards as they were written
/// ("shared/**/*.cs"); <see cref="DotNetOrigin.Unread"/> where which files it names couldn't be told.
/// </param>
internal sealed record Included(string Item, string Pattern);

/// <summary>What was built in the copy at <paramref name="Folder"/>, by content: one entry for each project found there.</summary>
/// <param name="Loose">
/// The items that aren't one project's to answer for: each that a file other than a project's own names (a props or
/// targets file, a shared project's list, which any project may read), and each of any file that couldn't be read
/// (<see cref="DotNetOrigin.Unread"/>). Null where the copy wasn't read for them.
/// </param>
internal sealed record BuildManifest(string Folder, IReadOnlyList<BuiltAssembly> Assemblies, IReadOnlyList<Included>? Loose = null);

/// <summary>What the work being checked changed, against the commit it is held to.</summary>
/// <param name="Paths">Every path that differs, with how; null when Git couldn't say.</param>
internal sealed record WorkChanged(IReadOnlyList<ChangedPath>? Paths);

/// <summary>A file one process loaded, as the runtime named it, with its contents' hash (null when it couldn't be read).</summary>
internal sealed record LoadedModule(string Path, string? Hash);

/// <summary>What one process loaded, of the assemblies asked about.</summary>
/// <param name="Process">The trace it was read from ("load-1234.nettrace").</param>
/// <param name="Partial">What it wrote couldn't be read, or was longer than is read: it may have loaded more than is listed.</param>
internal sealed record ProcessLoads(string Process, IReadOnlyList<LoadedModule> Modules, bool Partial = false);

/// <summary>
/// For a step that runs "dotnet test": which application assembly the process that ran the tests loaded, held against
/// what was built in the copy by content.
/// </summary>
/// <remarks>
/// <para>How it is observed. The step is given three environment variables that make every .NET process it starts
/// write a trace of the assemblies it loads (the runtime's own event stream, EventPipe, with the loader's events
/// only), each to a file of its own in a folder outside the copy. Nothing in the person's project changes: no package,
/// no setting, no file. The process that ran the tests is the one that loaded a test assembly; what it loaded of the
/// copy's projects is hashed where the runtime says it was loaded from and compared with what the compiler wrote in
/// the copy (the intermediate output under obj, which nothing but a build in the copy puts there).</para>
/// <para>Why this and not something else. A startup hook would report the same from inside the process, and needs a
/// compiled assembly that every target framework can load, which this machine may be unable to build without the
/// network. Reading the test project's .deps.json and its output folder says what would be loaded, and not what was.
/// The trace is what the runtime itself says it loaded.</para>
/// <para>What it can't see. A process on .NET Framework, or one built to ignore these variables, writes no trace:
/// then nothing is shown, and the step stays unproven. An assembly loaded from memory has no path. The hash is taken
/// after the step ends, so a file replaced between its loading and the end of the step is seen as replaced. And a
/// process that means to deceive can write what it likes into the copy: this tells a wrong setup from a right one,
/// not an attacker from a colleague.</para>
/// </remarks>
/// <summary>
/// What is known of the properties a check's command gives the build from outside the copy's files.
/// </summary>
/// <param name="Possibly">Whether a property of a name may be given: anything on the command line or in the environment that could be read so.</param>
/// <param name="Value">What the command line gives a property for certain, as a global property no build file can change; null where it gives none, or not for certain.</param>
internal sealed record GivenProperties(Func<string, bool> Possibly, IReadOnlyDictionary<string, string> Certain)
{
    /// <summary>Properties that may be given, by name, with none given for certain.</summary>
    public static GivenProperties Maybe(Func<string, bool> named) => new(named, new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)) { Besides = named };

    /// <summary>Nothing is known of what the build that is tested was given: the command runs on one made before it, or may.</summary>
    public static GivenProperties NotKnown { get; } = Maybe(_ => true) with { Unknown = true };

    /// <summary>Whether a property may be given by something other than what gives it for certain: the environment, or another argument.</summary>
    public Func<string, bool> Besides { get; init; } = _ => false;

    /// <summary>The build that is tested may have been made before this command, with whatever it was given then.</summary>
    public bool Unknown { get; init; }

    /// <summary>The other values an earlier step of the same check gave a property for certain: each is one more value the build that is loaded may have been given.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> Others { get; init; } = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Something on this command's line or an earlier step's, or in the environment, may send what the compiler writes elsewhere than each project's own obj.</summary>
    public bool Redirects { get; init; }

    /// <summary>
    /// Whether the environment the check runs in has a variable of a name: MSBuild takes each for a property, in every
    /// build any step of the check makes, so this holds for the check as a whole, a build made before the step too.
    /// </summary>
    public Func<string, bool> Ambient { get; init; } = _ => false;

    /// <summary>Everything written on the command lines of the check so far, this step's and each earlier one's, whatever the command: the program and each argument as written.</summary>
    public IReadOnlyList<string> Lines { get; init; } = [];

    /// <summary>Whether an earlier step of the same check may have given a property in a way that isn't read: its value then isn't known at all.</summary>
    public Func<string, bool> Unsure { get; init; } = _ => false;

    /// <summary>What the command line gives the property <paramref name="name"/> for certain, or null.</summary>
    public string? Value(string name) => Certain.TryGetValue(name, out var value) ? value : null;
}

internal static partial class DotNetOrigin
{
    /// <summary>The most of one trace that is read. A trace of the loader's events alone is far smaller.</summary>
    public const int MaxTrace = 128 << 20;

    /// <summary>
    /// The <see cref="Included.Pattern"/> of an item whose files couldn't be told for certain (<see cref="Pattern"/>),
    /// and of whatever else in a build file isn't followed (<see cref="BuildFile.Unfollowed"/>, a file brought in that
    /// wasn't read, a link among the copy's files, a folder that couldn't be listed). It
    /// may name any file, and nothing of how it was written is kept: a property can hold a list of files or lead
    /// anywhere, so what is written after one says nothing of what the item names. No pattern that could be read
    /// is a question mark alone, but for MSBuild's own "?" at the top of the copy, which is then taken for unread.
    /// </summary>
    public const string Unread = "?";

    /// <summary>Whether <paramref name="step"/> is one this adapter observes: "dotnet test" or "dotnet vstest".</summary>
    public static bool Applies(CheckStep step) =>
        Path.GetFileNameWithoutExtension(step.Executable).Equals("dotnet", StringComparison.OrdinalIgnoreCase)
        && step.Arguments.FirstOrDefault()?.ToLowerInvariant() is "test" or "vstest";

    /// <summary>
    /// What a step is given beside its own environment so that the processes it starts say what they load, into
    /// <paramref name="traceFolder"/> (outside the copy). The last three keep the build's helper processes from staying
    /// behind with the trace still open; they change how fast a build is, and not what it builds.
    /// </summary>
    /// <remarks>
    /// The test runner (VSTest) waits a tenth of a second for its test process to end once the tests are done, and
    /// stops it then. A process stopped so has not finished writing what it loaded, and what is there of it is a part
    /// (<see cref="Whole"/>), never strict. A test process on a busy machine takes longer than that to end in order,
    /// so the same check would be strict one time and not the next. The runner is told to wait longer
    /// (<see cref="TestHostShutdown"/>, the variable it reads for this), which changes no test's result: they are all
    /// reported before. A process that doesn't end by then is stopped as before, and the step is not strict. Where
    /// the environment the checks run in (<paramref name="ambient"/>; this process's where not given) already says how
    /// long, that is left as it is.
    /// </remarks>
    public static IReadOnlyDictionary<string, string> Environment(string traceFolder, Func<string, string?>? ambient = null)
    {
        var given = Traced(traceFolder);
        if (string.IsNullOrEmpty((ambient ?? System.Environment.GetEnvironmentVariable)(TestHostShutdown))) given[TestHostShutdown] = TestHostShutdownMs.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return given;
    }

    /// <summary>The variable VSTest reads for how long, in milliseconds, it waits for its test process to end before stopping it (100 where not set).</summary>
    public const string TestHostShutdown = "VSTEST_TESTHOST_SHUTDOWN_TIMEOUT";

    /// <summary>How long a traced step's test process is given to end in order.</summary>
    public const int TestHostShutdownMs = 10_000;

    private static Dictionary<string, string> Traced(string traceFolder) => new()
    {
        ["DOTNET_EnableEventPipe"] = "1",
        // The runtime's own provider, the loader's events only (keyword 8), at the level that includes them (4).
        ["DOTNET_EventPipeConfig"] = "Microsoft-Windows-DotNETRuntime:8:4",
        ["DOTNET_EventPipeOutputPath"] = Path.Combine(traceFolder, "load-{pid}.nettrace"),
        // Without the list of every method the runtime would add as each process ends: the loads are all that is read.
        ["DOTNET_EventPipeRundown"] = "0",
        ["MSBUILDDISABLENODEREUSE"] = "1",
        ["DOTNET_CLI_USE_MSBUILD_SERVER"] = "0",
        ["UseSharedCompilation"] = "false",
    };

    // A word of testing anywhere in a project file. It settles nothing by itself (BuiltAssembly.Mentions).
    [GeneratedRegex(@"Microsoft\.NET\.Test\.Sdk|<IsTestProject>\s*true|MSTest|xunit|NUnit|TUnit|Microsoft\.Testing\.Platform", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TestWord();

    /// <summary>The package that makes a project one "dotnet test" runs. A test framework's package (NUnit, xunit) declares nothing: a library refers to one for its assertions.</summary>
    private const string TestSdk = "Microsoft.NET.Test.Sdk";

    /// <summary>The namespace MSBuild's files were written in before they needed none. An element of any other is nothing of MSBuild's.</summary>
    private const string MSBuildNamespace = "http://schemas.microsoft.com/developer/msbuild/2003";

    // Properties whose value is a file the build reads into the assembly: each is read as an item of that name is.
    private static readonly HashSet<string> FileProperties = new(StringComparer.OrdinalIgnoreCase)
    {
        "ApplicationIcon", "ApplicationManifest", "Win32Manifest", "Win32Resource", "AssemblyOriginatorKeyFile", "CodeAnalysisRuleSet", "AppConfig",
    };

    // Properties that give the assembly's file another name than AssemblyName does.
    private static readonly HashSet<string> Renaming = new(StringComparer.OrdinalIgnoreCase) { "TargetName", "TargetFileName", "TargetExt" };

    // The tasks of a target that make no items and no properties for the build when written with no Output inside:
    // they speak, or copy, make, touch and delete files, or run a command. What such a task reads or writes isn't
    // followed (a command may read any file and write any): that is a stated limit, the same for a command a project
    // runs as for a build file outside the copy. Any other task (one that makes items or properties, one that writes
    // a file from text, one of the repository's own) may bring a file into a build unseen, and leaves the mark.
    private static readonly HashSet<string> PlainTasks = new(StringComparer.Ordinal) { "Message", "Warning", "Error", "Copy", "MakeDir", "Delete", "Touch", "Exec" };

    // The kinds of item Microsoft's own build files refer to, as "@(Kind)" or "%(Kind.…)": every one in the .targets,
    // .props and .tasks files of the .NET SDKs 10.0.301 and 11.0.101 as installed (MSBuild's common, C#, Visual Basic
    // and F# targets, and the Microsoft.NET.Sdk, Web, Razor, StaticWebAssets, BlazorWebAssembly, WebAssembly, Worker,
    // Publish, WindowsDesktop and SourceLink SDKs), but for those that begin with "_", which are held anyway. A
    // snapshot, taken once by a scan of those files and kept here: a later SDK may read a kind this doesn't have,
    // which is then a build file outside the copy doing so. Some are names of what is said of an item and no kind;
    // holding them too asks for more and never less.
    private const string SdkKinds =
        "ActualEmbeddedResources AdditionalEmbeddedResource AdditionalFileItems AdditionalFiles AdditionalProbingPath AdditionalPropertiesFromProject " +
        "AdditionalTargetFrameworkInfoProperty AddModules AllItemsFullPathWithTargetPath AllPublishItemsFullPathWithTargetPath AllResolvedPackagesPublished " +
        "AllResolvedPackagesPublishedAfterFilter AlResponseFile Analyzer AndroidAsset AndroidResource AnnotatedProjects ApiCompatAssemblyReferencesWithTargetFramework " +
        "ApiCompatExcludeAttributesFile ApiCompatSuppressionFile AppConfigWithTargetPath AppHostPack ApplicationDefinition ApplicationManifest AssembliesGeneratedDuringBuild " +
        "AssembliesMetadata AssembliestoCrossgen AssemblyAttribute AssemblyAttributes AssemblyForLocalTypeReference AssemblyMetadata AssetFile AssetKind AssetRole " +
        "AssetsFilePackageFolder AssetToCompress AssetTraitName AssetTraitValue BaseApplicationManifest BasePath BlazorWebAssemblyLazyLoad BootstrapperPackage BuildAssemblyName " +
        "BuildAssemblyPath BuildManifestPath BuildOutputInPackage BuildReference BuiltProjectOutputGroupDependency BuiltProjectOutputGroupKeyOutput BuiltProjectOutputGroupOutput " +
        "BundledDotNetCliToolReference BundleResource Clean CLREmbeddedResources CLRResources CLRSatelliteEmbeddedResources ClsidMap CodeAnalysisDictionary ComClassReference " +
        "COMFileReference ComHostPack ComHostTypeLibrary Compile CompileAfter CompileBefore CompiledLicenseFile CompilerVisibleItemMetadata CompilerVisibleProperty " +
        "ComputedApplicationManifest COMReference COMReferenceFromNative ComReferenceWrappers ContainerAppCommand ContainerAppCommandArgs ContainerDefaultArgs ContainerEntrypoint " +
        "ContainerEntrypointArgs ContainerEnvironmentVariable ContainerEnvironmentVariables ContainerImageTags ContainerLabel ContainerPort Content " +
        "ContentFilesProjectOutputGroupOutput ContentRoot ContentWithTargetPath CopyLocal CopyToOutputDirectory CopyToPublishDirectory CopyUpToDateMarker CoreCompileCache " +
        "CreateDirectory Crossgen2Pack Crossgen2Tool CrossgenResolvedAssembliesToPublish CrossgenTool CscCommandLineArgs CssScope CsWinRTGeneratorAdditionalArgument " +
        "CsWinRTGeneratorInteropAssemblyPath Culture CustomAdditionalCompileInputs CustomAdditionalCompileOutputs CustomTransforms DebugSymbolsProjectOutputGroupDependency " +
        "DebugSymbolsProjectOutputGroupOutput DeduplicatedCompileItems DeduplicatedContentItems DeduplicatedEmbeddedResourceItems DeduplicatedNuGetAuditSuppressions " +
        "DeduplicatedPackageDownloads DeduplicatedPackageReferences DeduplicatedPackageVersions DeduplicatedPageItems DeduplicatedPrunePackageReference DefiningProjectExtension " +
        "DependencyFileCompilerOptions DeployManifest DesignData DesignDataWithDesignTimeCreatableTypes DesignerRuntimeImplementationProjectOutputGroupOutput " +
        "DesignTimeFacadeDirectories DesignTimeFacadeDirectoryRoots DesignTimeReference DestinationConnectionStrings DestinationRelativePath DestinationSubDirectory Directory " +
        "DisabledLanguageFeatures DiscoveryPattern DocFileItem DocumentationProjectOutputGroupDependency DocumentationProjectOutputGroupOutput DotnetCliToolReference " +
        "DotNetPublishFiles EditorConfigFiles EfMigrations Embed EmbeddedDocumentation EmbeddedFiles EmbeddedResource EmbeddedText EntryPointForLauncher EnvironmentTransforms " +
        "EolWorkload EscapedKey EscapedValue Exclude ExpectedPlatformPackages Extension ExtraBuildControlFiles FileAssociation Filename FilesCopiedToPublishDir FilesToBundle " +
        "FileType FileWrites FileWritesShareable FilteredAnalyzer FilteredRestoreGraphProjectInputItems FilteredRestoreGraphProjectInputItemsWithoutDuplicates FinalDocFile " +
        "FinalOutputPath Font FrameworkReference FscCommandLineArgs FscCompilerTools FsGeneratedSource FullFrameworkAssemblyTables FullPath GeneratedBaml " +
        "GeneratedBamlWithLocalType GeneratedContainer GeneratedDeclaration GeneratedJavascript GeneratedLocalizationFiles GeneratedOutput GenerateRuntimeConfigurationFilesInputs " +
        "GlobalAnalyzerConfigFiles GlobalPackageReference GlobalPropertiesToRemove HostILCompilerPack Identity IjwHostPack ImplicitPackageReferenceVersion Import InnerOutput " +
        "InstalledAssemblySubsetTables InstalledAssemblyTables InstalledSDKLocations IntermediateAssembly IntermediateRefAssembly IntermediateSatelliteAssembliesWithTargetPath " +
        "InternalsVisibleTo InvalidProjectReferences IsRidAgnostic IsVersion5 Key KnownAppHostPack KnownAspNetCorePack KnownCrossgen2Pack KnownFrameworkReference " +
        "KnownILCompilerPack KnownILLinkPack KnownReferencePaths KnownRuntimePack KnownWebAssemblySdkPack LatestTargetFrameworkDirectories Link LinkBase LinkResource " +
        "ListOfPackageReference MainAssembly MainEmbeddedFiles ManagedAssemblyToLink ManagedImplementation ManagedWinRTComponentImplementations ManifestNonResxWithCultureOnDisk " +
        "ManifestNonResxWithNoCultureOnDisk ManifestResourceName ManifestResourceWithCulture ManifestResourceWithNoCulture MappedPath MissingWorkloadPack MSBuildSourceTargetName " +
        "MsDeployAdditionalDestinationProviderSettings MsDeployDeclareParameters MsDeployDestinationProviderSetting MsDeployReplaceRules MsDeploySkipRules MsDeploySourceManifest " +
        "MsDeploySourceProviderSetting MvcRazorFilesToCompile NativeCopyLocalItems NativeLinkerInputPath NativeReference NativeReferenceFile NetCoreRuntimeJsonFilesForClickOnce " +
        "NonCultureResourceDirectory None NonResxWithCulture NonResxWithNoCulture NormalizedSupportedTargetPlatformVersion NuGetAuditSuppress NuGetPackageVersion NuGetPackInput " +
        "NuGetPackOutput NuGetPreprocessorValue OffByDefaultAnalyzer OriginalIdentity OriginalImageTags OriginalItemSpec OutputAppConfigFile OutputResource " +
        "PackageConflictOverrides PackageConflictPlatformManifests PackageDependencies PackageDownload PackageReference PackageReferenceForCrossGen PackageReferencesToStore " +
        "PackageReferenceToUpdate PackagesThatWereResolved PackageValidationBaselineFrameworkToIgnore PackageValidationReferencePath PackageVersion PackAsToolShimAppHostPack Page " +
        "ParametersXMLFiles Path Platform PlatformManifestsFromTargetingPacks PotentialEditorConfigFiles PreprocessorValue PriFilesOutputGroupOutput ProfileTransforms " +
        "ProjectCapability ProjectConfiguration ProjectDepsFilesForClickOnce ProjectReference ProjectReferenceWithConfiguration ProjectRuntimeConfigFilesForClickOnce " +
        "ProjectsWithNearestPlatform ProjectsWithPlatformAssignment ProjectTransforms PropertyNames PrunePackageReference PublishedContent PublishedSingleFileToBeCopied " +
        "PublishFile PublishItemsOutputGroupOutputs PublishReadyToRunCompositeExclusions PublishReadyToRunCompositeRoots PublishReadyToRunExclude " +
        "PublishReadyToRunPartialAssemblies PublishReadyToRunPgoFiles PublishTelemetry R2RTelemetry RazorCompile RazorComponent RazorComponentWithTargetPath RazorConfiguration " +
        "RazorEmbeddedFiles RazorEmbeddedResource RazorExtension RazorGenerate RazorGenerateWithTargetPath RazorIntermediateAssembly RazorReferencePath " +
        "RazorTargetAssemblyAttribute RecursiveDir RedistList Reference ReferenceAssembly ReferenceCOMWrappersToCopyLocal ReferenceCopyLocalPaths " +
        "ReferenceCopyLocalPathsOutputGroupOutput ReferenceDependencyPaths ReferencedNuGetPackages ReferencePath ReferencePathWithRefAssemblies ReferenceSatellitePaths " +
        "ReferencesCopiedInThisBuild ReferencesFromSDK ReferenceToInboxTP RegFreeComManifest RelativeDir RelativePath ResolveAssemblyReferenceUnresolvedAssemblyConflicts " +
        "ResolvedAnalyzers ResolvedAppHostPack ResolvedComHostPack ResolvedCompileFileDefinitions ResolvedCompileFileDefinitionsToAdd ResolvedCrossgen2Pack ResolvedFileToPublish " +
        "ResolvedFileToPublishRemoved ResolvedFrameworkAssemblies ResolvedFrameworkReference ResolvedIjwHostPack ResolvedIsolatedComModules ResolvedPackagesFromMapper " +
        "ResolvedPackagesPublished ResolvedRazorConfiguration ResolvedRazorExtension ResolvedRedistFiles ResolvedRuntimePack ResolvedSDKReference ResolvedSingleFileHostPack " +
        "ResolvedTargetingPack Resource ResourceCopyLocalItems RestoreGraphProjectInputItems ResxWithCulture ResxWithNoCulture RootDir RuntimeCopyLocalItems RuntimeFramework " +
        "RuntimeHostConfigurationOption RuntimePack RuntimePackAsset RuntimeReferenceOnlySDKDependencies RuntimeStorePackages RuntimeTargetsCopyLocalItems " +
        "SatelliteAssemblyAttribute SatelliteDllsProjectOutputGroupDependency SatelliteDllsProjectOutputGroupOutput SatelliteDllsProjectOutputGroupOutputIntermediate " +
        "SatelliteEmbeddedFiles Satellite_LinkResource Satellite_SourceModule SavedIdentity ScopedCssInput SdkBuildWarning SDKRedistOutputGroupOutput SDKReference " +
        "SdkSupportedTargetPlatformVersion SerializationAssembly ServiceWorker SetConfiguration SetPlatform SGenFilesOutputGroupDependency SGenFilesOutputGroupOutput " +
        "SingleFileHostPack SourceFilesProjectOutputGroupOutput SourceId SourceLinkAzureReposGitHost SourceLinkBitbucketGitHost SourceLinkGitHubHost SourceLinkGitLabHost " +
        "SourceRoot SourceType SplashScreen StaticWebAsset StaticWebAssetAdditionalEndpointDefinition StaticWebAssetContentTypeMapping StaticWebAssetDiscoveryPattern " +
        "StaticWebAssetEndpoint StaticWebAssetFingerprintInferenceExpression StaticWebAssetFingerprintPattern StaticWebAssetGroup StaticWebAssetGroupDefinition " +
        "StaticWebAssetMergeTarget StaticWebAssetPackageFile StaticWebAssetPackageManifest StaticWebAssetProjectConfiguration StaticWebAssetsCrossTargetingProjectConfiguration " +
        "StaticWebAssetsEmbeddedConfiguration SuggestedBindingRedirects SuggestedWorkload SuggestedWorkloadFromReference SupportedByMinNonEolTargetFrameworkForAot " +
        "SupportedByMinNonEolTargetFrameworkForSingleFile SupportedByMinNonEolTargetFrameworkForTrimming SupportedNETCoreAppTargetFramework SupportedNETFrameworkTargetFramework " +
        "SupportedNETStandardTargetFramework SupportedPlatform SupportedTargetFramework SupportedTargetFrameworkAlias SupportsAot SupportsSingleFile SupportsTrimming " +
        "TargetFrameworkMonikers TargetILCompilerPack TargetingPack TargetOutputPath TargetPath TargetPathWithTargetPlatformMoniker TargetPlatformMonikers " +
        "TfmSpecificDebugSymbolsFile TfmSpecificFrameworkAssemblyReferences TfmSpecificPackageFile TfmSpecificPackageFileWithRecursiveDir TFTelemetry " +
        "ToolPackageRuntimeIdentifiersToPack TransitiveFrameworkReference Type UnavailableRuntimePack UpdatedAnnotatedProjects UserRuntimeAssembly Using Value VbcCommandLineArgs " +
        "Version WasmAssembliesToBundle WasmBootConfigExtension WasmNativeAsset Watch WebAssemblyProjectReference WebReferenceUrl WindowsSdkSupportedTargetPlatformVersion " +
        "WinFXEmbeddedResource WinMDExpArtifacts WinMDExpFinalOutputDocItem WinMDExpFinalOutputPdbItem WinMDExpOutputPdbItem WinMDExpOutputWindowsMetadataFileItem " +
        "WinMDOutputDocumentationFileItem WithCulture XamlAppDef XamlIntermediateAssembly XamlPage";
    // The kinds of item a build reads by itself: those above, and what other SDKs and well-known packages compile,
    // embed, give to the compiler, or carry into the output.
    private static readonly HashSet<string> BuiltKinds = new(SdkKinds.Split(' ', StringSplitOptions.RemoveEmptyEntries), StringComparer.OrdinalIgnoreCase)
    {
        "Compile", "EmbeddedResource", "Content", "None", "AdditionalFiles", "Analyzer", "Reference", "Page", "Resource", "ApplicationDefinition", "SplashScreen",
        "EditorConfigFiles", "GlobalAnalyzerConfigFiles", "EmbeddedFiles", "LinkerArg", "NativeLibrary", "NativeReference", "COMReference", "COMFileReference",
        "Protobuf", "Antlr4", "EntityDeploy", "XamlAppDef", "WCFMetadata", "WebReferences", "BaseApplicationManifest", "AppxManifest", "PRIResource",
        "ReferencePath", "ReferenceCopyLocalPaths", "IntermediateAssembly", "ResolvedFileToPublish", "DocFileItem", "ClCompile", "ClInclude", "ResourceCompile",
        "TypeScriptCompile", "StaticWebAsset", "ContentWithTargetPath", "Watch", "UpToDateCheckInput", "UpToDateCheckBuilt", "TrimmerRootDescriptor", "SourceRoot",
        "AvaloniaResource", "AvaloniaXaml", "MauiXaml", "MauiImage", "MauiAsset", "MauiFont", "MauiCss", "MauiIcon", "MauiSplashScreen", "BundleResource",
        "AndroidResource", "AndroidAsset", "AndroidJavaSource", "AndroidLibrary", "RazorComponent", "RazorGenerate", "CompileBefore", "CompileAfter", "Import",
    };

    /// <summary>
    /// Whether items of <paramref name="kind"/> are built from by themselves: one of <see cref="BuiltKinds"/>, a
    /// property that names a file, a kind an SDK keeps for itself ("_"), or one whose name says what it is for.
    /// </summary>
    internal static bool ReadByTheBuild(string kind) => Built(kind);

    /// <summary>
    /// Whether <paramref name="path"/> is a build file any project may be given: nobody's own wherever it lies, read
    /// here for what it holds, and never documentation. One list for all three.
    /// </summary>
    internal static bool SharedBuildFile(string path) => Path.GetExtension(path).ToLowerInvariant() is ".props" or ".targets" or ".projitems" or ".proj" or ".user";


    // What a reference to a project carries that becomes properties of the project referred to, each a list of "Name=value".
    private static bool GivesProperties(string metadata) => metadata.Equals("Properties", StringComparison.OrdinalIgnoreCase) || metadata.Equals("AdditionalProperties", StringComparison.OrdinalIgnoreCase)
        || metadata.StartsWith("Set", StringComparison.OrdinalIgnoreCase);

    // Properties Microsoft's targets make from the copy's own names and folders where nothing else gives them: no
    // build file in the copy need write one for its value to be the copy's.
    private static readonly HashSet<string> OfTheCopy = new(StringComparer.OrdinalIgnoreCase)
    {
        "ProjectDir", "ProjectPath", "ProjectName", "ProjectFileName", "ProjectExt", "SolutionDir", "SolutionPath", "SolutionName", "SolutionFileName", "SolutionExt",
        "AssemblyName", "TargetName", "RootNamespace",
    };

    // The properties among them whose value is a folder that can be told from the copy alone, each by what a project's
    // own file would have to write for the same value. It is read as that writing is: one way the property may stand,
    // beside any value the check's command line or an earlier step gives, and in doubt where something may give it
    // unread or the build may be one made before. The rest of them are names, files, or folders of a solution that no
    // project's file tells: none is ever read as a value, and a path written through one is held in doubt.
    // (What MSBuild keeps for itself, "$(MSBuildProjectDirectory)" and the like, nothing can give: "-p:" with such a
    // name is refused with MSB4177, and an environment variable of the name is passed over.)
    private static readonly Dictionary<string, string> Defaults = new(StringComparer.OrdinalIgnoreCase) { ["ProjectDir"] = "$(MSBuildProjectDirectory)/" };

    // The folders properties come to, one way they may stand; Closed, those whose value as written ends with a
    // separator, so that what is written straight after one ("$(ProjectDir)Rates.cs") is a path from that folder.
    private sealed class Folders() : Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)
    {
        public HashSet<string> Closed { get; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private static bool Closed(IReadOnlyDictionary<string, IReadOnlyList<string>>? settled, string name) => settled is Folders folders && folders.Closed.Contains(name);

    /// <summary>Whether a file's or a folder's own name holds a backslash where that is a letter of the name and no separator: anywhere but on Windows.</summary>
    internal static bool SplitByBackslash(string name, bool windows) => !windows && name.Contains('\\');

    // A property that says where what the compiler writes goes: by a name with "IntermediateOutputPath" or
    // "ArtifactsPath" in it ("FileBasedAppArtifactsPath" too) or one that begins with "Artifacts", the switch that
    // turns that layout on, or where what restoring writes goes.
    private static bool Redirecting(string name) => name.Contains("IntermediateOutputPath", StringComparison.OrdinalIgnoreCase) || name.Contains("ArtifactsPath", StringComparison.OrdinalIgnoreCase)
        || name.StartsWith("Artifacts", StringComparison.OrdinalIgnoreCase) || name.Equals("UseArtifactsOutput", StringComparison.OrdinalIgnoreCase) || name.Equals("MSBuildProjectExtensionsPath", StringComparison.OrdinalIgnoreCase);

    // The properties Microsoft's build files join to that place as one more folder each (Microsoft.NET.DefaultOutputPaths.targets,
    // Microsoft.Common.CurrentVersion.targets): one whose value is anything but a single plain name ("Debug", "net10.0",
    // "win-x64") can lead out of the project's own obj, and moves the output as the others do.
    private static readonly HashSet<string> OutputParts = new(StringComparer.OrdinalIgnoreCase) { "Configuration", "Platform", "PlatformName", "_PlatformToAppendToOutputPath", "TargetFramework", "RuntimeIdentifier" };

    private static bool OneName(string value) => value.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '+' or '.') && !value.Contains("..", StringComparison.Ordinal);

    private static bool Built(string kind) => BuiltKinds.Contains(kind) || FileProperties.Contains(kind) || kind.StartsWith('_')
        || new[] { "Compile", "Resource", "Reference", "Content", "Analyzer", "Xaml", "Asset", "Source", "Generat" }.Any(word => kind.Contains(word, StringComparison.OrdinalIgnoreCase));

    // What the list a build keeps of the files it wrote is called, after its project file's name.
    private const string ListSuffix = ".FileListAbsolute.txt";

    /// <summary>The kind under which the files a Copy task names are kept: the project that copies a file is taken for an owner of it. No item can be called this.</summary>
    internal const string Copied = "(Copy)";

    // Properties a project may set that Microsoft's targets, read after the project's file, set again or add to: what
    // the project wrote isn't what an item written through one comes to. And whatever MSBuild keeps for itself.
    private static bool SetLater(string name) => name.StartsWith("MSBuild", StringComparison.OrdinalIgnoreCase) || name.StartsWith('_')
        || name.EndsWith("OutputPath", StringComparison.OrdinalIgnoreCase) || name.Contains("Publish", StringComparison.OrdinalIgnoreCase)
        || new[] { "OutDir", "TargetDir", "TargetPath", "ProjectDir", "ProjectPath", "SolutionDir", "AppendedPath" }.Contains(name, StringComparer.OrdinalIgnoreCase);


    /// <summary>
    /// What one MSBuild file holds, read as the XML it is, so that how an element is written (the order of its
    /// attributes, a ">" in a condition, a comment, a character written as a reference) changes nothing of what is
    /// read. Every element is either understood or leaves <see cref="Unfollowed"/> set: nothing is passed over in silence.
    /// </summary>
    internal sealed class BuildFile
    {
        /// <summary>The first AssemblyName given as plain text, outside any target.</summary>
        public string? Name;
        /// <summary>IsTestProject as a plain true, or a reference to Microsoft.NET.Test.Sdk, under no condition and in no target.</summary>
        public bool Declares;
        /// <summary>Something that leaves a declaration in doubt, here or in whichever project reads this file: IsTestProject given any other way (another value, under a condition, in a target), or the test package taken away.</summary>
        public bool Denies;
        /// <summary>Something that isn't followed and may bring a file into a build: an element that isn't MSBuild's where it stands, a task that may make items or properties or isn't one of MSBuild's plain ones (<see cref="PlainTasks"/>), an SDK that isn't Microsoft's.</summary>
        public bool Unfollowed;
        /// <summary>It says where what the compiler writes goes (the folder under which a build is otherwise its own project's), so a build found in a project's folder may be another project's.</summary>
        public bool Redirects;
        /// <summary>Each item's kind and its Include as written (a list is split by whoever reads it), conditioned or not: an item under a condition may be there, which asks for more and never less.</summary>
        public List<(string Item, string Include)> Items { get; } = [];
        /// <summary>Each file brought in, as written.</summary>
        public List<string> Imports { get; } = [];
        /// <summary>The Include of each reference to another project, as written.</summary>
        public List<string> References { get; } = [];
        /// <summary>Something says of a reference whether its project is built with the one that refers to it (BuildReference).</summary>
        public bool Unbuilt;
        /// <summary>
        /// Everything written in the file as MSBuild may read it, unparsed: each attribute's value and each element's
        /// own text (joined across comments), as the XML reader gives them, in every spelling (<see cref="OriginNames.Spellings"/>). A name is looked for in this as text, whatever expression it is part of.
        /// </summary>
        public List<string> Text { get; } = [];
        /// <summary>Some text in the file has escaping written over escaping deeper than is taken off (<see cref="OriginNames.Settled"/>).</summary>
        public bool Unsettled;

        /// <summary>
        /// The names files are given as they are put into a build's output: what an item is called on being copied
        /// ("TargetPath", "Link", "DestinationSubPath") and what a Copy task's destination file is called, each the
        /// name alone, whatever folder is written before it.
        /// </summary>
        public List<string> Lands { get; } = [];
        /// <summary>
        /// Each property given anywhere in the file, in the order written, with its value as written. Settles: given at
        /// the top of a project's own file, under no condition or under none but "only if it is empty" ('$(Name)' == '').
        /// </summary>
        public List<(string Name, string Value, bool Settles)> Properties { get; } = [];
        /// <summary>
        /// Everything written in the file where a kind of item may be referred to or named: each attribute's value and
        /// each piece of text, but for the attributes of a task that makes no items (<see cref="PlainTasks"/>), which
        /// builds nothing in. A kind whose name stands in none of these is read by nothing in the file: not as
        /// "@(Kind)" or "%(Kind.…)", and not by its bare name either, as a property that hands kinds of item to the
        /// compiler holds it.
        /// </summary>
        public List<string> Written { get; } = [];
        /// <summary>What the attributes of the tasks that make no items hold: where a kind of the copy's own is used and builds nothing in.</summary>
        public List<string> Plainly { get; } = [];
        /// <summary>The names of the properties its references to other projects give those projects (ProjectReference's Properties, AdditionalProperties, SetPlatform and the like).</summary>
        public HashSet<string> Gives { get; } = new(StringComparer.OrdinalIgnoreCase);
        /// <summary>A reference gives properties by a list that can't be read: it may give any name.</summary>
        public bool GivesAny;
    }

    /// <summary>
    /// Reads an MSBuild file's <paramref name="bytes"/>. Null when it isn't XML (a document type is not read
    /// either) or isn't a project: whoever asks takes that for a file that may name anything.
    /// </summary>
    /// <param name="project">Whether it is a project's own file, and not one any project may be given.</param>
    internal static BuildFile? ReadBuildFile(byte[] bytes, bool project)
    {
        XElement root;
        var (plainNames, ownName, plainTasks) = (0, false, new HashSet<XElement>());
        try
        {
            using var reader = XmlReader.Create(new MemoryStream(bytes), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            if (XDocument.Load(reader).Root is not { } top) return null;
            root = top;
        }
        catch (XmlException) { return null; }
        var file = new BuildFile();
        foreach (var e in root.DescendantsAndSelf())
            foreach (var written in e.Attributes().Select(a => a.Value).Append(string.Concat(e.Nodes().OfType<XText>().Select(t => t.Value))).Where(w => w.Length > 0))
            {
                file.Text.AddRange(OriginNames.Spellings(written));
                if (!OriginNames.Settled(written)) file.Unsettled = true;
            }
        // An element's name where it is MSBuild's (no namespace, or the one its files used to be written in), and null otherwise.
        static string? Known(XElement e) => e.Name.NamespaceName is "" or MSBuildNamespace ? e.Name.LocalName : null;
        static bool Conditioned(XElement e) => e.Attributes().Any(a => a.Name.LocalName.Equals("Condition", StringComparison.OrdinalIgnoreCase));
        static string? Attribute(XElement e, string name) => e.Attributes().FirstOrDefault(a => a.Name.NamespaceName.Length == 0 && a.Name.LocalName.Equals(name, StringComparison.OrdinalIgnoreCase))?.Value;
        void Sdks(string? names)
        {
            // "Name" or "Name/version", several with ";" between. Microsoft's own and MSTest's are known to build what a project's folder and its items hold; another may do anything.
            var all = (names ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (all.Length == 0 || all.Any(n => !(n.StartsWith("Microsoft.", StringComparison.OrdinalIgnoreCase) || n.Split('/')[0].Trim().Equals("MSTest.Sdk", StringComparison.OrdinalIgnoreCase)))) file.Unfollowed = true;
        }
        void Properties(XElement group, bool conditioned, bool inTarget)
        {
            foreach (var p in group.Elements())
            {
                if (Known(p) is not { } name) { file.Unfollowed = true; continue; }
                // The value as written: MSBuild keeps the spaces and line ends around it, so nothing here takes them off.
                // One with any around it is no "true", no plain name and no file that can be told.
                var value = p.Value;
                var bare = value == value.Trim();
                if (name.Equals("IsTestProject", StringComparison.OrdinalIgnoreCase))
                {
                    if (!conditioned && !inTarget && !Conditioned(p) && !p.HasElements && value.Equals("true", StringComparison.OrdinalIgnoreCase)) file.Declares = true;
                    else file.Denies = true;
                }
                else if (name.Equals("AssemblyName", StringComparison.OrdinalIgnoreCase))
                {
                    // The name is certain as plain text given once, in the project's own file and under no condition, and
                    // as the project's own name ("$(MSBuildProjectName)", which is what it is when nothing gives it) with no
                    // plain name beside it. Given any other way (again, by another property, in a file any project reads)
                    // the assembly may be called something else, and a build under one name be another project's.
                    var plain = value.Length > 0 && bare && value.IndexOfAny(['$', '@', '%']) < 0 && !p.HasElements;
                    var own = project && !p.HasElements && value.Equals("$(MSBuildProjectName)", StringComparison.OrdinalIgnoreCase);
                    if (plain && !inTarget) file.Name ??= value;
                    if (own) ownName = true;
                    else if (!project || !plain || conditioned || inTarget || Conditioned(p) || ++plainNames > 1) file.Unfollowed = true;
                }
                else if (Renaming.Contains(name)) file.Unfollowed = true;
                else if (Redirecting(name) || (OutputParts.Contains(name) && !OneName(value))) file.Redirects = true;
                else if (FileProperties.Contains(name) && value.Length > 0)
                {
                    if (bare && !value.Contains(';')) file.Items.Add((name, value)); else file.Unfollowed = true;
                }
                // "If it is empty", to the letter inside the quotes: with a space beside the reference the two are never equal, and the property is never given.
                var self = Attribute(p, "Condition") is { } condition && Regex.IsMatch(condition, @"^\s*'\$\(" + Regex.Escape(name) + @"\)'\s*==\s*''\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                file.Properties.Add((name, value, project && !conditioned && !inTarget && !p.HasElements && (self || !Conditioned(p))));
            }
        }
        // What a reference to another project gives that project as properties, by an attribute or an element inside
        // it: each comes before whatever the project's own file gives the name. A list that isn't plain "Name=value"
        // throughout (a property in it can hold more of them) may give any name.
        void Reference(XElement reference)
        {
            foreach (var (name, value) in reference.Attributes().Where(a => a.Name.NamespaceName.Length == 0).Select(a => (a.Name.LocalName, a.Value)).Concat(reference.Elements().Select(e => (e.Name.LocalName, e.Value))))
            {
                // Where a reference to an assembly says its file is: a file the project builds from, as an item of it is.
                // One value as written and no list: with spaces around it or ";" in it, it names a file that isn't told here.
                if (name.Equals("HintPath", StringComparison.OrdinalIgnoreCase))
                {
                    if (value == value.Trim() && !value.Contains(';')) file.Items.Add(("Reference", value)); else file.Unfollowed = true;
                }
                // A reference whose project isn't built with the one that refers to it: what is loaded of it may be a build made before.
                if (name.Equals("BuildReference", StringComparison.OrdinalIgnoreCase)) file.Unbuilt = true;
                // Properties the project referred to is not to be given though the command line gives them: there they are the project's own file's again.
                if (name.Equals("GlobalPropertiesToRemove", StringComparison.OrdinalIgnoreCase) || name.Equals("UndefineProperties", StringComparison.OrdinalIgnoreCase))
                    foreach (var one in value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                        if (Regex.IsMatch(one, @"^[A-Za-z_][\w\-]*$", RegexOptions.CultureInvariant)) file.Gives.Add(one);
                        else file.GivesAny = true;
                if (!GivesProperties(name)) continue;
                foreach (var one in value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    if (one.IndexOfAny(['$', '@', '%']) < 0 && Regex.Match(one, @"^([A-Za-z_][\w\-]*)\s*=", RegexOptions.CultureInvariant) is { Success: true } m) file.Gives.Add(m.Groups[1].Value);
                    else file.GivesAny = true;
            }
        }
        // The name a file is given where it lands: the part after the last separator, where that is plain text. One
        // that keeps the file's own name ("%(Filename)%(Extension)") is no other name. Any other may be any name:
        // in doubt where it has to be read (what an item is called on being copied), passed over where it is a task's
        // own business (a Copy to a list of files made from items, which is not followed, as a command isn't).
        void Landing(string value, bool read)
        {
            if (value.Length == 0) return;
            var name = value[(value.LastIndexOfAny(['/', '\\']) + 1)..];
            if (value != value.Trim() || value.Contains(';')) file.Unfollowed |= read;
            else if (name.Length > 0 && name.IndexOfAny(['$', '@', '%', '*', '?']) < 0) file.Lands.Add(name);
            else if (!Regex.IsMatch(name, @"^(?:%\(\s*RecursiveDir\s*\))?%\(\s*Filename\s*\)%\(\s*Extension\s*\)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            {
                // Plain text after a property or the like ("$(OutDir)Suite.dll"): the name is that text where what stands before it is a folder.
                if (name[(name.LastIndexOf(')') + 1)..] is { Length: > 0 } tail && tail.IndexOfAny(['$', '@', '%', '*', '?', '\'']) < 0) file.Lands.Add(tail);
                file.Unfollowed |= read;
            }
        }
        static bool Renames(string name) => name.Equals("TargetPath", StringComparison.OrdinalIgnoreCase) || name.Equals("Link", StringComparison.OrdinalIgnoreCase) || name.Equals("DestinationSubPath", StringComparison.OrdinalIgnoreCase);
        void Renamed(XElement item)
        {
            foreach (var value in item.Attributes().Where(a => a.Name.NamespaceName.Length == 0 && Renames(a.Name.LocalName)).Select(a => a.Value).Concat(item.Elements().Where(e => Renames(e.Name.LocalName)).Select(e => e.Value)))
                Landing(value, true);
        }
        void Items(XElement group, bool conditioned, bool inTarget)
        {
            foreach (var i in group.Elements())
            {
                if (Known(i) is not { } kind) { file.Unfollowed = true; continue; }
                var include = Attribute(i, "Include");
                // Whatever the kind: what is said of an item goes with it into a list of references made from it ("@(Kind)").
                Reference(i);
                Renamed(i);
                if (NotFiles.Contains(kind))
                {
                    if (kind.Equals("ProjectReference", StringComparison.OrdinalIgnoreCase) && include != null) file.References.Add(include);
                    if (!kind.Equals("PackageReference", StringComparison.OrdinalIgnoreCase)) continue;
                    static bool Sdk(string? list) => list?.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Contains(TestSdk, StringComparer.OrdinalIgnoreCase) == true;
                    if (Sdk(include) && !conditioned && !inTarget && !Conditioned(i)) file.Declares = true;
                    // Taken away again, by its name or by something that may hold it.
                    if (Attribute(i, "Remove") is { } removed && (Sdk(removed) || removed.IndexOfAny(['$', '@', '*', '?', '%']) >= 0)) file.Denies = true;
                    continue;
                }
                // An element with no Include takes items away or changes what is said of them (Remove, Update): it names no new file.
                if (include != null) file.Items.Add((kind, include));
                // But for the file an item is said to depend on, which the build opens to name a resource: beside the item, whichever items these are.
                // Each one said, as an attribute or inside the item, under whatever condition: any of them may hold.
                foreach (var upon in i.Attributes().Where(a => a.Name.LocalName.Equals("DependentUpon", StringComparison.OrdinalIgnoreCase)).Select(a => a.Value)
                    .Concat(i.Elements().Where(e => e.Name.LocalName.Equals("DependentUpon", StringComparison.OrdinalIgnoreCase)).Select(e => e.Value)).Where(u => u.Length > 0))
                {
                    // Kept as written, spaces around it and all: such a one names a file that isn't told here.
                    if (upon != upon.Trim() || upon.Contains(';')) { file.Unfollowed = true; continue; }
                    foreach (var one in (include ?? Attribute(i, "Update") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    {
                        var v = one.Replace('\\', '/');
                        var (at, name) = (v[..(v.LastIndexOf('/') + 1)], v[(v.LastIndexOf('/') + 1)..]);
                        var dot = name.LastIndexOf('.');
                        // What is said of an item may be written with spaces inside the brackets ("%( Filename )"), unlike a property.
                        var beside = Regex.Replace(upon, @"%\(\s*Filename\s*\)", _ => dot > 0 ? name[..dot] : name, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                        file.Items.Add((kind, at + Regex.Replace(beside, @"%\(\s*Extension\s*\)", _ => dot > 0 ? name[dot..] : "", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)));
                    }
                }
            }
        }
        void Import(XElement import)
        {
            if (Attribute(import, "Sdk") is { } sdk) Sdks(sdk);
            else if (Attribute(import, "Project") is { Length: > 0 } project) file.Imports.Add(project);
            else file.Unfollowed = true;
        }
        void Target(XElement target)
        {
            foreach (var e in target.Elements())
                switch (Known(e))
                {
                    case "PropertyGroup": Properties(e, true, true); break;
                    case "ItemGroup": Items(e, true, true); break;
                    case "OnError": break;
                    case { } task when PlainTasks.Contains(task) && !e.HasElements:
                        plainTasks.Add(e);
                        // What a Copy names plainly is read as an item of the project that copies it: copied into its folder before it compiles, the file is built in there.
                        if (task == "Copy" && Attribute(e, "SourceFiles") is { Length: > 0 } copied) file.Items.Add((Copied, copied));
                        // And what it calls each file it writes, where that is written outright: a file of that name is put somewhere by the build.
                        if (task == "Copy" && Attribute(e, "DestinationFiles") is { } destinations)
                            foreach (var one in destinations.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)) Landing(one, false);
                        break;
                    default: file.Unfollowed = true; break;
                }
        }
        // What stands at the top of a project, and inside a part of it chosen by condition.
        void Body(XElement parent, bool conditioned)
        {
            foreach (var e in parent.Elements())
            {
                var under = conditioned || Conditioned(e);
                switch (Known(e))
                {
                    case "PropertyGroup": Properties(e, under, false); break;
                    case "ItemGroup": Items(e, under, false); break;
                    // What is said of items by default, what an editor keeps, and a task's definition (a task that is used is in a target, and unfollowed there): none names a file to build.
                    case "ProjectExtensions": break;
                    // What is said of every item of a kind by default names no file; of a reference to a project, it may give that project properties.
                    case "ItemDefinitionGroup":
                        foreach (var kind in e.Elements())
                        {
                            Reference(kind);
                            Renamed(kind);
                            // A file every item of a kind depends on by default: beside which item isn't said here.
                            if (kind.Elements().Any(m => m.Name.LocalName.Equals("DependentUpon", StringComparison.OrdinalIgnoreCase))) file.Unfollowed = true;
                        }
                        break;
                    // Unless it gives one of the plain tasks' names to a task of its own, which is then not the plain one.
                    case "UsingTask":
                        if (Attribute(e, "TaskName") is not { } defines || PlainTasks.Contains(defines[(defines.LastIndexOf('.') + 1)..].Trim(), StringComparer.OrdinalIgnoreCase)) file.Unfollowed = true;
                        break;
                    case "Import": Import(e); break;
                    case "ImportGroup":
                        foreach (var i in e.Elements())
                            if (Known(i) == "Import") Import(i);
                            else file.Unfollowed = true;
                        break;
                    case "Sdk": Sdks(Attribute(e, "Name")); break;
                    case "Choose":
                        foreach (var part in e.Elements())
                            if (Known(part) is "When" or "Otherwise") Body(part, true);
                            else file.Unfollowed = true;
                        break;
                    case "Target": Target(e); break;
                    default: file.Unfollowed = true; break;
                }
            }
        }
        if (Known(root) != "Project") return null;
        // A project that keeps properties of its own against the command line's: which value holds in it isn't followed.
        if (Attribute(root, "TreatAsLocalProperty") != null) file.Unfollowed = true;
        if (Attribute(root, "Sdk") is { } named) Sdks(named);
        Body(root, false);
        // The project's own name and a plain one both given: which of them holds isn't known.
        if (ownName && plainNames > 0) file.Unfollowed = true;
        foreach (var e in root.DescendantsAndSelf())
        {
            (plainTasks.Contains(e) ? file.Plainly : file.Written).AddRange(e.Attributes().Select(a => a.Value));
            // Two attributes whose names differ only by case ("Include" and "include"): which of them MSBuild reads as what isn't asked here, where the first is taken.
            if (e.Attributes().GroupBy(a => a.Name.LocalName, StringComparer.OrdinalIgnoreCase).Any(g => g.Count() > 1)) file.Unfollowed = true;
            file.Written.AddRange(e.Nodes().OfType<XText>().Select(text => text.Value));
        }
        return file;
    }

    /// <summary>
    /// What the projects in the copy at <paramref name="folder"/> build, and each build of it found there: the
    /// compiler's own output under a folder named obj (reference assemblies left out). A file the commit itself holds
    /// (<paramref name="tracked"/>, by its path from the copy's top with forward slashes) is not a build, wherever it is.
    /// </summary>
    /// <param name="windows">Whether names are held without regard to case, as Windows holds them (this system's kind when not given): elsewhere App.dll and app.dll are two files.</param>
    /// <summary>
    /// What is given to <paramref name="step"/>'s build from outside the copy's files: which properties for certain,
    /// with their values, and whether one of a name may be, as far as that
    /// can be seen: on its command line ("-p:Name=…", in any spelling: any argument that holds the name with "=" after it counts, and a
    /// file of switches, "@file", may give any), or as a variable of the environment it runs in. That is
    /// <paramref name="environment"/>: the very one the step's process was started with
    /// (<see cref="CheckRunner.StepEnvironment"/>), which holds what the runner itself gives a step beside what the
    /// checks are run from. A build takes every variable of it as a property of that name, whoever put it there, so
    /// every name in it is one a build may have been given, and a build file's own default for such a name is never
    /// what the name is settled on. Where none is given, it is what a step that isn't watched is started with. The
    /// steps before this one were started from the same place with no more than this one, so its names stand for
    /// theirs. Either comes before what a project's file gives a property only if it is empty, and the command
    /// line before whatever the file gives.
    /// </summary>
    public static GivenProperties Given(CheckStep step, IReadOnlyList<CheckStep>? earlier = null, IReadOnlyDictionary<string, string>? environment = null)
    {
        // Whether one of dotnet's own options on the line (before any "--") gives the property: the option written
        // alone, with "=" or ":" and its value after it, or, a short one, with anything straight after it.
        static bool Option(CheckStep s, string name) => OptionProperties.Any(o => o.Names.Contains(name, StringComparer.OrdinalIgnoreCase)
            && s.Arguments.TakeWhile(a => a != "--").Any(a => o.Options.Any(option => option.StartsWith("--", StringComparison.Ordinal)
                ? a.Equals(option, StringComparison.OrdinalIgnoreCase) || a.StartsWith(option + "=", StringComparison.OrdinalIgnoreCase) || a.StartsWith(option + ":", StringComparison.OrdinalIgnoreCase)
                : a.StartsWith(option, StringComparison.Ordinal) && !a.StartsWith("--", StringComparison.Ordinal))));
        // The environment the step's process runs in: what it was started with, or, with none given, what a step is started with by the same making.
        var ambient = new List<KeyValuePair<string, string>>(environment ?? CheckRunner.StepEnvironment());
        var variables = ambient.Select(v => v.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        static bool Dotnet(CheckStep s) => Path.GetFileNameWithoutExtension(s.Executable).Equals("dotnet", StringComparison.OrdinalIgnoreCase) && Path.GetFileName(s.Executable).Length is 6 or 10;
        // Whether a command's own line may give a property of a name, read as widely as it can be; but for the arguments in "written", which were read whole as properties.
        static bool Line(CheckStep s, string name, HashSet<string>? written = null) => s.Executable.Contains('=') || Option(s, name)
            || s.Arguments.Any(a => written?.Contains(a) != true && (a.StartsWith('@') || Regex.IsMatch(a, @"(?<!\w)" + Regex.Escape(name) + @"\s*=", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)));
        bool Possibly(string name) => variables.Contains(name) || Line(step, name);
        // Whether anything on a command's line, or in the environment, may send what the compiler writes somewhere
        // else than the project's own folder named obj: a property that does, by any of the names a build file's is
        // known by (Redirecting), written in any way that may be read as giving it; dotnet's own "--artifacts-path";
        // or a file of switches, which may hold either. ("-o" moves what is copied to bin, and leaves obj where it is.)
        // So does a value that is no single plain name for one of the folders joined to that place (OutputParts): as a
        // property written in any way, or as the value of the option of dotnet that gives it ("-c ../x").
        static bool Parted(CheckStep s)
        {
            var arguments = s.Arguments.TakeWhile(a => a != "--").ToList();
            for (var i = 0; i < arguments.Count; i++)
            {
                var a = arguments[i];
                foreach (var option in new[] { "--configuration", "--framework", "--runtime", "--arch", "--os", "-c", "-f", "-r", "-a" })
                {
                    string? value = null;
                    if (a.Equals(option, option.Length == 2 ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase)) value = i + 1 < arguments.Count ? arguments[i + 1] : "";
                    else if (option.Length > 2 ? a.StartsWith(option + "=", StringComparison.OrdinalIgnoreCase) || a.StartsWith(option + ":", StringComparison.OrdinalIgnoreCase) : a.StartsWith(option, StringComparison.Ordinal))
                        value = a[option.Length..].TrimStart('=', ':');
                    if (value != null && !OneName(value)) return true;
                }
            }
            return false;
        }
        bool Moves(CheckStep s) => s.Executable.Contains('=') || Parted(s) || s.Arguments.Any(a => a.StartsWith('@') || a.StartsWith("--artifacts-path", StringComparison.OrdinalIgnoreCase)
            || Regex.IsMatch(a, @"(?:IntermediateOutputPath|ArtifactsPath)[\w\-]*\s*=|(?<![\w\-])(?:Artifacts[\w\-]*|UseArtifactsOutput|MSBuildProjectExtensionsPath)\s*=", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
            || Regex.Matches(a, @"(?<![\w\-])([A-Za-z_][\w\-]*)\s*=([^;]*)", RegexOptions.CultureInvariant).Any(m => OutputParts.Contains(m.Groups[1].Value) && !OneName(m.Groups[2].Value)));
        var moves = variables.Any(Redirecting) || OutputParts.Any(n => ambient.Any(v => n.Equals(v.Key, StringComparison.OrdinalIgnoreCase) && !OneName(v.Value)))
            || Moves(step) || (earlier ?? []).Any(Moves);
        // For certain: a dotnet command with the property written as one ("-p:Name=value", "/p:", "-property:",
        // "--property:"; several with ";" between), before any "--" (what follows is the tests'), with no file of
        // switches on the line (it may give the name again), and nothing in the argument that could be read another
        // way (a quote, a comma, "%", a part with no "="). A global property: no build file changes it, and it holds
        // in every project built, unless something between keeps it from one. Written twice with two values, it is
        // not certain: MSBuild takes the last, but which a build was given is not asked of the order here.
        static (Dictionary<string, string> Certain, HashSet<string> Written) Read(CheckStep s)
        {
            var (certain, written, unsure) = (new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase), new HashSet<string>(StringComparer.Ordinal), new HashSet<string>(StringComparer.OrdinalIgnoreCase));
            if (!Dotnet(s) || s.Arguments.Any(a => a.StartsWith('@'))) return (certain, written);
            foreach (var a in s.Arguments.TakeWhile(a => a != "--"))
            {
                if (Regex.Match(a, @"^(?:-p|/p|-property|/property|--property):(.*)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline) is not { Success: true } m) continue;
                var parts = m.Groups[1].Value.Split(';', StringSplitOptions.RemoveEmptyEntries);
                var read = parts.Select(p => Regex.Match(p, @"^([A-Za-z_][\w\-]*)=([^""',%]*)$", RegexOptions.CultureInvariant)).ToList();
                foreach (var one in read.Where(r => r.Success))
                    if (read.All(r => r.Success))
                    {
                        if (certain.TryGetValue(one.Groups[1].Value, out var before) && before != one.Groups[2].Value) unsure.Add(one.Groups[1].Value);
                        certain[one.Groups[1].Value] = one.Groups[2].Value;
                        written.Add(a);
                    }
                    else unsure.Add(one.Groups[1].Value);
                // What couldn't be read may hold any name: nothing before it on the line is certain any longer.
                if (!read.All(r => r.Success)) foreach (var name in certain.Keys.ToList()) unsure.Add(name);
            }
            foreach (var name in unsure) certain.Remove(name);
            return (certain, written);
        }
        // A command that runs tests on a build made before it ("--no-build", "dotnet vstest") says nothing of what
        // that build was given: anything may have been, and nothing is known to have been.
        // So does one given a property that keeps the build, or the build of the projects referred to, from being
        // made (BuildSkipping), in any way that may be read as giving it.
        var notKnown = false;
        if (!Dotnet(step) || step.Arguments.Count == 0 || step.Arguments[0] != "test" || step.Arguments.TakeWhile(a => a != "--").Any(a => a.Equals("--no-build", StringComparison.OrdinalIgnoreCase))
            || BuildSkipping.Any(Possibly)
            // MSBuild's own switches for a build that takes the projects referred to from results kept before, and builds none of them.
            || step.Arguments.TakeWhile(a => a != "--").Any(a => Regex.IsMatch(a, @"^(?:-|--|/)(?:isolate|isolateProjects|inputResultsCaches|irc)(?:$|[:=])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)))
            notKnown = true;
        var (certain, written) = Read(step);
        bool Besides(string name) => variables.Contains(name) || Line(step, name, written);
        // The steps of the same check that ran in the copy before this one: a build one of them made may be the one
        // that is loaded, whatever this command would have built, and nothing here shows it was made again. What
        // such a step gave for certain, where this step doesn't give the same, is one more value the property may
        // have; what it may have given in a way that isn't read (anything on its line with the name and "=", a
        // file of switches, a command that isn't dotnet's with the name on its line) leaves the property in doubt.
        // Only a step's own command line is read: what a script gives the builds it starts isn't seen.
        var read = (earlier ?? []).Select(e => (Step: e, Read: Read(e))).ToList();
        var others = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in read.SelectMany(e => e.Read.Certain.Keys).Distinct(StringComparer.OrdinalIgnoreCase))
            if (read.Where(e => e.Read.Certain.ContainsKey(name)).Select(e => e.Read.Certain[name]).Where(v => !(certain.TryGetValue(name, out var mine) && mine == v)).Distinct().ToList() is { Count: > 0 } values) others[name] = values;
        bool Unsure(string name) => read.Any(e => Line(e.Step, name, e.Read.Certain.ContainsKey(name) ? e.Read.Written : null));
        // Where nothing is known of the build, what the steps before gave is still one thing it may have been given, and what this line names another.
        string[] lines = [.. (earlier ?? []).Append(step).SelectMany(s => s.Arguments.Prepend(s.Executable))];
        if (notKnown) return GivenProperties.NotKnown with { Others = others, Unsure = name => Line(step, name) || Unsure(name), Redirects = moves, Lines = lines, Ambient = variables.Contains };
        return new GivenProperties(Possibly, certain) { Besides = Besides, Others = others, Unsure = Unsure, Redirects = moves, Lines = lines, Ambient = variables.Contains };
    }

    // The options of "dotnet build" and "dotnet test" that give the build a property under another name than the
    // property's own, with the properties each gives, as SDK 11.0.101 gives them (tried with each): such an option is
    // one more way the line may give the property. The rest of their options (the tests' settings, filter, loggers,
    // results and diagnostics, "--no-restore", "--no-incremental", "--interactive", verbosity, "--disable-build-servers",
    // "--nologo") change neither what is built nor from where; "--no-build" is read by itself, and
    // "--artifacts-path" also where it moves what the compiler writes.
    private static readonly (string[] Options, string[] Names)[] OptionProperties =
    [
        (["-c", "--configuration"], ["Configuration"]),
        (["-f", "--framework"], ["TargetFramework"]),
        (["-r", "--runtime", "-a", "--arch", "--os", "--ucr", "--use-current-runtime"], ["RuntimeIdentifier", "UseCurrentRuntimeIdentifier", "SelfContained"]),
        (["--sc", "--self-contained", "--no-self-contained"], ["SelfContained"]),
        (["--version-suffix"], ["VersionSuffix"]),
        (["-o", "--output"], ["OutputPath", "OutDir", "_CommandLineDefinedOutputPath"]),
        (["--artifacts-path"], ["ArtifactsPath", "UseArtifactsOutput"]),
        (["--no-dependencies"], ["BuildProjectReferences"]),
    ];

    // Properties that keep a build, or the build of the projects a project refers to, from being made, as the
    // installed targets read them (Microsoft.TestPlatform.targets: VSTestNoBuild; Microsoft.NET.Sdk.props: NoBuild;
    // Microsoft.Common.CurrentVersion.targets: BuildProjectReferences, BuildingInsideVisualStudio, DesignTimeBuild):
    // what is loaded may then be a build made before, with other properties than the command's.
    private static readonly string[] BuildSkipping = ["VSTestNoBuild", "NoBuild", "BuildProjectReferences", "BuildingInsideVisualStudio", "DesignTimeBuild"];

    /// <param name="real">
    /// What gives a folder's real path (<see cref="OriginPaths.Real(string)"/> where not given; a test gives its own).
    /// The copy's folder is put through it once, here, before anything is read: everything after is compared with
    /// what the build and the step's processes said, and they name the copy by its real path.
    /// </param>
    public static BuildManifest Manifest(string folder, Func<string, bool>? tracked = null, bool? windows = null, GivenProperties? given = null, IEnumerable<string>? held = null, Func<string, string>? real = null)
    {
        folder = (real ?? OriginPaths.Real)(folder);
        // Whether two names may be taken for one another is asked without regard to case on every system (a file of
        // one may be put where the other is looked for on another system, or by a tool that doesn't tell them apart);
        // whose a file is, and whether a list names it, goes by the name exactly as the copy's file system holds it. (OriginNames.Same and Holds.)
        // What every file the commit holds is called, wherever it lies: in a folder that isn't gone into, or gone by now.
        var heldAs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in held ?? [])
            foreach (var spelt in OriginNames.Spellings(path))
                heldAs.TryAdd(spelt[(spelt.Replace('\\', '/').LastIndexOf('/') + 1)..], path);
        var (possibly, unknown) = (given?.Possibly, given?.Unknown == true);
        var how = windows ?? OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        // Names are compared as the copy's file system holds them: where case tells two apart, they are two.
        var names = how == StringComparison.OrdinalIgnoreCase ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        // Each project by its own folder: two of the same name, or of names that differ only by case, are two projects, each with its own builds.
        var projects = new List<(string Name, string Dir, bool Declares, List<string> Hashes, List<Included> Includes, bool Mentions, string File)>();
        var dlls = new List<string>();
        // Every file in the copy that is called as an assembly or as a build's list is, by its path from the top.
        var alike = new List<string>();
        // What the files are called that items name outside the copy, each named outright.
        var beyond = new List<string>();
        var loose = new List<Included>();
        // The files any project may be given that were read here, and each file some build file brings in.
        var (read, imports, denied, redirected) = (new HashSet<string>(names), new List<string?>(), false, false);
        // The projects' own files that were read, each project another refers to, and the name of the copy's own folder: a path that climbs out of the copy can come back in by it.
        var (readProjects, referred, top) = (new HashSet<string>(names), new List<string?>(), Path.GetFileName(Path.TrimEndingDirectorySeparator(folder)));
        string From(string dir) => Path.GetRelativePath(folder, dir).Replace('\\', '/') is var rel && rel == "." ? "" : rel;
        var files = new List<(BuildFile? File, string Dir, List<Included>? Own)>();
        var defined = new Dictionary<string, int>();
        var (written, plainly, gives, givesAny) = ("", "", new HashSet<string>(), false);
        // Whether a kind's name stands in what is written: as a word of its own, with "->" after it or not ("@(Kind->'…')").
        static bool Used(string text, string kind) => Regex.IsMatch(text, @"(?<![\w\-])" + Regex.Escape(kind) + @"(?![\w]|-(?!>))", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        void Mark() { if (!loose.Contains(Nothing)) loose.Add(Nothing); }
        // Whether a property comes from outside the copy's files as far as can be told: the check's command line or
        // environment gives it, or no build file in the copy gives it and no reference between projects does, so it
        // is Microsoft's targets', a package's or the machine's. Not one MSBuild makes from the copy's own names.
        bool Outside(string name) => !name.StartsWith("MSBuild", StringComparison.OrdinalIgnoreCase) && !OfTheCopy.Contains(name)
            && !defined.ContainsKey(name) && !gives.Contains(name) && !givesAny && given?.Value(name) == null && !unknown
            && given?.Others.ContainsKey(name) != true && given?.Unsure(name) != true;
        // The folder a value the command line gives for certain comes to, read from the project in the folder dir: a
        // path from the root of a disk by where it lies from the copy's top, another from the project's folder. Null
        // where it can't be told (it is text as written, so a "$" in it is no property).
        IReadOnlyList<string>? Global(string value, string dir)
        {
            var v = value;
            // As written: a space before or after it is part of the value, and the system would take it off a path from the root of a disk unasked.
            if (v.Length == 0 || v != v.Trim() || v.IndexOfAny(['$', '%', '@', '*', '?', ';']) >= 0) return null;
            if (!Path.IsPathRooted(v) && !v.StartsWith('/') && !v.StartsWith('\\')) return Parts(v, From(dir), true, new Dictionary<string, IReadOnlyList<string>>());
            try
            {
                var rel = Path.GetRelativePath(folder, Path.GetFullPath(v));
                // On another disk: above the top, and nothing written after it leads back by a name.
                if (Path.IsPathRooted(rel)) return null;
                return rel == "." ? [] : Parts("$(MSBuildThisFileDirectory)" + rel, "", true, new Dictionary<string, IReadOnlyList<string>>());
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or IOException or System.Security.SecurityException) { return null; }
        }
        // Whether an Include's value holds something the copy's files don't say: a list of items or what is said of
        // one, or a property from outside the copy (Outside). The folders MSBuild gives and the properties the
        // project's file settles are the copy's own, and what is left with only those is written outright; so is
        // a property some build file in the copy gives, read here or not, and one worked out by a function. A file
        // written outright is never passed over, readable or not.
        bool Unwritten(string value, IReadOnlyDictionary<string, IReadOnlyList<string>> settled)
        {
            var (v, outside, inside) = (value, false, false);
            v = Regex.Replace(v, @"\$\(([A-Za-z_][\w\-]*)\)", m =>
            {
                var name = m.Groups[1].Value;
                if (settled.ContainsKey(name) || name.Equals("MSBuildThisFileDirectory", StringComparison.OrdinalIgnoreCase) || name.Equals("MSBuildProjectDirectory", StringComparison.OrdinalIgnoreCase)) return "";
                if (Outside(name)) outside = true; else inside = true;
                return "";
            }, RegexOptions.CultureInvariant);
            if (inside || v.Contains("$(", StringComparison.Ordinal)) return false;
            return outside || v.Contains("@(", StringComparison.Ordinal) || v.Contains("%(", StringComparison.Ordinal);
        }
        // What one build file holds, each item as a path from the top of the copy: a project's own to its project,
        // and one that can't be read, or is a file's that any project may read, to nobody in particular.
        void Take(BuildFile? file, string dir, List<Included>? own)
        {
            if (file is not { Unfollowed: false }) Mark();
            if (file == null) return;
            redirected |= file.Redirects;
            // The item's value is read once for each way the properties may stand. What the command line gives for
            // certain reaches a build only if nothing between kept it (a reference that takes it away, a property
            // that does, a build made before), which isn't shown; so where the copy's own file gives the name too,
            // the item is read both ways, by the value given and by the file's own, and names both files; and the
            // copy gives a name by a file of its own or by a default it determines itself (the project's folder
            // for "$(ProjectDir)"), which is read as the project's file giving it would be. A name the copy gives
            // in neither way has the given value alone. Where the build that was loaded may have been made
            // before this command (unknown), nothing is settled either way.
            // "chosen" holds, for each given name the copy gives too, the value taken this way: one of those given, or null for the file's own.
            // A name with a default the copy itself determines (Defaults) is one the project's own file gives,
            // written last: where no build file of the copy gives it, the project's own value of it is the default.
            var defaults = own == null ? [] : Defaults.Where(d => !defined.ContainsKey(d.Key)).Select(d => (Name: d.Key, d.Value)).ToList();
            bool Local(string name) => defined.ContainsKey(name) || defaults.Any(d => d.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            Folders Settle(Dictionary<string, string?> chosen)
            {
                var settled = new Folders();
                if (own == null || given == null || unknown) return settled;
                void Set(string name, IReadOnlyList<string> parts, string as_written)
                {
                    settled[name] = parts;
                    if (as_written is { Length: > 0 } w && w[^1] is '/' or '\\') settled.Closed.Add(name); else settled.Closed.Remove(name);
                }
                // A name no file in the copy gives, and that has no default there, has the value this command gives it, unless an earlier step gave it otherwise: then it is in doubt.
                foreach (var (name, value) in given.Certain)
                    if (!chosen.ContainsKey(name) && !Local(name) && !given.Others.ContainsKey(name) && !given.Unsure(name) && !givesAny && !gives.Contains(name) && Global(value, dir) is { } parts) Set(name, parts, value);
                foreach (var (name, value) in chosen)
                    if (value != null && !given.Unsure(name) && !givesAny && !gives.Contains(name) && Global(value, dir) is { } parts) Set(name, parts, value);
                // The file's own, in the order written, and then the defaults: Microsoft's targets give those after the
                // project's file is read, so no property written in it is worked out from one (there it is still
                // empty, or what was given), and an item is, items being read once every property is.
                foreach (var (name, value, holds) in file.Properties.Select(p => (p.Name, p.Value, p.Settles && defined[p.Name] == 1 && !SetLater(p.Name))).Concat(defaults.Select(d => (d.Name, d.Value, true))))
                {
                    var certain = given.Certain.ContainsKey(name);
                    if (chosen.TryGetValue(name, out var taken) ? taken != null : certain) continue;
                    if (holds && !givesAny && !gives.Contains(name) && !given.Unsure(name) && !(certain ? given.Besides(name) : possibly!(name)) && Parts(value, From(dir), true, settled) is { } parts) Set(name, parts, value);
                }
                return settled;
            }
            // Each given name the copy gives too may have reached the build or not by itself (a reference can take
            // one away and leave another), and may have been given another value by an earlier step: every choice
            // of them is one way. More than a few ways, and they aren't gone through: nothing is certain then.
            var both = given == null ? [] : given.Certain.Keys.Concat(given.Others.Keys).Distinct(StringComparer.OrdinalIgnoreCase).Where(Local)

                .Select(name => (Name: name, Values: new string?[] { null }.Concat(given.Certain.TryGetValue(name, out var mine) ? [mine] : Array.Empty<string?>()).Concat(given.Others.TryGetValue(name, out var more) ? more : []).ToList())).ToList();
            var choices = new List<Dictionary<string, string?>> { new(StringComparer.OrdinalIgnoreCase) };
            foreach (var (name, values) in both)
            {
                if (choices.Count * values.Count > 32) { Mark(); break; }
                choices = [.. choices.SelectMany(c => values.Select(v => new Dictionary<string, string?>(c, StringComparer.OrdinalIgnoreCase) { [name] = v }))];
            }
            var ways = choices.Select(Settle).ToList();
            foreach (var settled in ways)
            {
                foreach (var (kind, include) in file.Items)
                    foreach (var value in include.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    {
                        if (Pattern(value, From(dir), own != null, settled, top) is not { } pattern)
                        {
                            // It names nothing in the copy; but what it is called is still the name of a file a build is given.
                            if (value.Replace('\\', '/') is var written && written[(written.LastIndexOf('/') + 1)..] is { Length: > 0 } called && Plain(called) && called.IndexOfAny(['*', '?']) < 0) beyond.Add(called);
                            continue;
                        }
                        // Unread is passed over in one case only: what it names isn't written in the copy's files (a
                        // property nothing in the copy gives, a list of items), and nothing builds from it: it is what a Copy task
                        // was given, or of a kind of the copy's own that Microsoft's targets don't read, that tasks which
                        // make no items use, and that nothing else in any build file of the copy so much as names. That
                        // is what a command may read, the stated limit. A file written outright is never passed over.
                        if (pattern == Unread && Unwritten(value, settled) && (kind == Copied || (!Built(kind) && Used(plainly, kind) && !Used(written, kind)))) continue;
                        var item = new Included(kind, pattern);
                        var list = pattern == Unread || own == null ? loose : own;
                        if (!list.Contains(item)) list.Add(item);
                    }
                // A project referred to is found as an item's file is, and has to be found: one written any other way
                // than as a path that can be read (a list of items, a transform of one, a property that isn't settled)
                // may be any project, in the copy or in a folder that isn't gone into.
                foreach (var reference in file.References.SelectMany(r => r.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)))
                    referred.Add(Pattern(reference, From(dir), own != null, settled, top));
            }
            // A file brought in is found from the folder of the file that brings it in, whichever file that is; the project's folder is known only in the project's own.
            // No property is read in one: a file is brought in where its line stands, before what is written below it and
            // before any default (there "$(ProjectDir)" is empty, or what was given), so a path through a property is unread.
            foreach (var import in file.Imports)
                imports.Add(own == null && import.StartsWith("$(MSBuildProjectDirectory)", StringComparison.OrdinalIgnoreCase) ? Unread : Pattern(import, From(dir), true, top: top));
            // Read by any project, it may be read after the project's own file and say otherwise.
            if (own == null && file.Denies) denied = true;
        }
        static bool Link(FileSystemInfo e)
        {
            try { return e.Attributes.HasFlag(FileAttributes.ReparsePoint) || e.LinkTarget != null; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return true; }
        }
        // Each build file that was read, or marked as one that can't be, by its path from the top; each folder gone
        // into for build files.
        var (taken, walked) = (new HashSet<string>(names), new HashSet<string>(names));
        static bool BuildFileName(string path) => Path.GetExtension(path).ToLowerInvariant() is ".csproj" or ".fsproj" or ".vbproj" or ".rsp" || SharedBuildFile(path);
        // A build file is read the same wherever it was found: by the walk, in the commit's list, or on a command line.
        void ReadFile(string f, string dir)
        {
            var ext = Path.GetExtension(f).ToLowerInvariant();
            if (!BuildFileName(f) || !taken.Add(From(f))) return;
            if (ext is ".csproj" or ".fsproj" or ".vbproj")
            {
                // A project is there to answer for its folder whatever its file holds: one that can't be read, or isn't XML, is listed by its file's name with nothing declared.
                byte[] bytes;
                try { bytes = File.ReadAllBytes(f); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { bytes = []; }
                var file = ReadBuildFile(bytes, true);
                var includes = new List<Included>();
                files.Add((file, dir, includes));
                if (file != null) readProjects.Add(From(f));
                var declares = file is { Declares: true, Denies: false };
                projects.Add(((file?.Name ?? Path.GetFileNameWithoutExtension(f)) + ".dll", dir, declares, [], includes, TestWord().IsMatch(Encoding.UTF8.GetString(bytes)), Path.GetFileName(f)));
            }
            // A file of switches MSBuild reads beside the projects (Directory.Build.rsp) can set any property unseen.
            else if (ext == ".rsp") Mark();
            else
            {
                // Read by whichever project it is given to (a project's ".user" file by that project, unasked). One that can't be read may name anything.
                try
                {
                    files.Add((ReadBuildFile(File.ReadAllBytes(f), false), dir, null));
                    read.Add(From(f));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Mark(); }
            }
        }
        void Walk(string dir, bool inObj)
        {
            if (!inObj) walked.Add(From(dir));
            FileSystemInfo[] entries;
            try { entries = new DirectoryInfo(dir).GetFileSystemInfos(); }
            // A folder that can't be listed may hold a project or a build file that was never read.
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { Mark(); return; }
            foreach (var e in entries)
            {
                // A link among the copy's folders or files: a path through it names a file that lies somewhere else,
                // so no path says for certain which file it is, and nothing behind it is the copy's. It is marked and
                // not gone into or read. What a build left under obj is no source of anything, and a link there no build.
                // A name with a backslash in it, where that is a letter of the name: paths are parted at every backslash
                // here, as a project file written on Windows means them, so such a name is read as two and what lies
                // under or beside it can't be told.
                if (!inObj && SplitByBackslash(e.Name, how == StringComparison.OrdinalIgnoreCase)) Mark();
                if (Link(e))
                {
                    if (!inObj) Mark();
                    continue;
                }
                if (e is DirectoryInfo)
                {
                    if (e.Name is ".git" or "node_modules" || (inObj && e.Name is "ref" or "refint")) continue;
                    Walk(e.FullName, inObj || e.Name.Equals("obj", StringComparison.OrdinalIgnoreCase));
                    continue;
                }
                var (f, ext) = (e.FullName, e.Extension.ToLowerInvariant());
                if (ext == ".dll" || e.Name.EndsWith(ListSuffix, StringComparison.OrdinalIgnoreCase)) alike.Add(From(f));
                if (inObj)
                {
                    if (ext == ".dll") dlls.Add(f);
                    // A build file the commit itself holds there: a project reads what lies under its obj by name
                    // unasked (as it reads what restoring its packages writes there), and this one is the copy's own
                    // writing. It is not read here, so it may name anything.
                    else if (SharedBuildFile(f) && tracked != null && tracked(From(f))) Mark();
                }
                else ReadFile(f, dir);
            }
        }
        Walk(folder, false);
        // A build file the walk didn't come to (it lies in a folder that isn't gone into) and that the commit holds, a
        // command line names or a solution lists is read where it lies, as any other is. One that can't be (it is
        // gone, lies outside the copy, under a folder named obj or behind a link) may say anything: everything is
        // in doubt. What lies in such a folder untracked and unnamed is nothing the check is known to build.
        void Reach(string path)
        {
            string full, rel;
            try { (full, rel) = (Path.GetFullPath(path), From(Path.GetFullPath(path))); }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException) { Mark(); return; }
            if (taken.Contains(rel)) return;
            var parts = rel.Split('/');
            if (rel == ".." || rel.StartsWith("../", StringComparison.Ordinal) || Path.IsPathRooted(rel) || parts.SkipLast(1).Any(s => s.Equals("obj", StringComparison.OrdinalIgnoreCase))) { Mark(); return; }
            try
            {
                var at = folder;
                foreach (var part in parts.SkipLast(1))
                    if ((at = Path.Combine(at, part)) is var below && new DirectoryInfo(below) is var d && (!d.Exists || Link(d))) { Mark(); return; }
                var info = new FileInfo(full);
                if (!info.Exists || Link(info)) { Mark(); return; }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException) { Mark(); return; }
            ReadFile(full, Path.GetDirectoryName(full)!);
        }
        foreach (var path in held ?? [])
            if (BuildFileName(path)) Reach(Path.Combine(folder, path.Replace('/', Path.DirectorySeparatorChar)));
        // A solution is read where a step may be given it: named on a command line, lying in a folder one names, or in
        // the copy's top folder (what a command given no project builds there). Each project it names has to be a
        // build file read here. It is read by its own format and no further: whatever in it isn't read for certain (a
        // path with anything in it left to work out, a line or element of no known kind, a file that isn't what its
        // name says, a project of a kind not read here) leaves everything in doubt. A solution nothing names, lying
        // elsewhere, is nothing a step builds.
        var solved = new HashSet<string>(names);
        static bool SolutionName(string path) => Path.GetExtension(path).ToLowerInvariant() is ".sln" or ".slnx" or ".slnf";
        void ReadSolution(string full)
        {
            if (!solved.Add(full)) return;
            static string? Under(string dir, string? path)
            {
                if (path is not { Length: > 0 } || path.IndexOfAny(['%', '&', '$', '*', '?', '<', '>', '|', '"']) >= 0) return null;
                try { return Path.GetFullPath(Path.Combine(dir, path.Replace('\\', Path.DirectorySeparatorChar))); }
                catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException) { return null; }
            }
            void Project(string dir, string? path)
            {
                if (Under(dir, path) is { } to && Path.GetExtension(to).ToLowerInvariant() is ".csproj" or ".fsproj" or ".vbproj" or ".proj") Reach(to);
                else Mark();
            }
            try
            {
                var (text, dir) = (File.ReadAllText(full), Path.GetDirectoryName(full)!);
                switch (Path.GetExtension(full).ToLowerInvariant())
                {
                    case ".slnx":
                    {
                        using var reader = XmlReader.Create(new StringReader(text), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
                        if (XDocument.Load(reader).Root is not { } top || top.Name != "Solution") { Mark(); return; }
                        foreach (var e in top.DescendantsAndSelf())
                            if (e.Name.NamespaceName.Length > 0 || e.Name.LocalName is not ("Solution" or "Configurations" or "BuildType" or "Platform" or "ProjectType" or "Folder" or "File" or "Project" or "BuildDependency" or "Build" or "Deploy" or "Properties" or "Property")) Mark();
                            else if (e.Name.LocalName == "Project") Project(dir, e.Attribute("Path")?.Value);
                            else if (e.Name.LocalName == "BuildDependency") Project(dir, e.Attribute("Project")?.Value);
                        break;
                    }
                    case ".sln":
                        if (!text.Contains("Microsoft Visual Studio Solution File", StringComparison.Ordinal)) { Mark(); return; }
                        // Each project is one line, as MSBuild itself reads them: a line ends at a line feed, at a carriage return
                        // alone, or at the two together. Any other character something may end a line at (next line, line and
                        // paragraph separator, form feed, vertical tab) isn't worked out: everything is in doubt. A folder of
                        // the solution (its own kind) is no project.
                        if (text.IndexOfAny(['\u0085', '\u2028', '\u2029', '\f', '\v']) >= 0) { Mark(); return; }
                        foreach (var line in text.Split(["\r\n", "\r", "\n"], StringSplitOptions.None).Select(l => l.Trim()).Where(l => l.StartsWith("Project(", StringComparison.Ordinal)))
                            if (Regex.Match(line, @"^Project\(""\{([0-9A-Fa-f\-]{36})\}""\)\s*=\s*""[^""]*""\s*,\s*""([^""]*)""\s*,\s*""\{[0-9A-Fa-f\-]{36}\}""$", RegexOptions.CultureInvariant) is not { Success: true } m) Mark();
                            else if (!m.Groups[1].Value.Equals("2150E333-8FDC-42A3-9474-1A3956D46DE8", StringComparison.OrdinalIgnoreCase)) Project(dir, m.Groups[2].Value);
                        break;
                    default:
                    {
                        // A filter: the solution it is a part of, and the projects of that it keeps, each from the solution's folder.
                        using var doc = JsonDocument.Parse(text);
                        if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("solution", out var solution) || solution.ValueKind != JsonValueKind.Object
                            || !solution.TryGetProperty("path", out var path) || path.ValueKind != JsonValueKind.String || !solution.TryGetProperty("projects", out var list) || list.ValueKind != JsonValueKind.Array
                            || Under(dir, path.GetString()) is not { } whole || Path.GetExtension(whole).ToLowerInvariant() is not (".sln" or ".slnx") || !File.Exists(whole)) { Mark(); return; }
                        ReadSolution(whole);
                        foreach (var p in list.EnumerateArray())
                            if (p.ValueKind == JsonValueKind.String) Project(Path.GetDirectoryName(whole)!, p.GetString());
                            else Mark();
                        break;
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or XmlException or JsonException or System.Security.SecurityException) { Mark(); }
        }
        // What a command line of the check names, this step's or an earlier one's, in any spelling and as a whole or in
        // its parts: a build file is read as above, and a solution as a solution; a folder brings in the solutions
        // lying in it, and one that wasn't gone into for build files and holds one (a project there is what a command
        // given the folder builds) leaves everything in doubt. So does a file or folder that is there and can't be
        // looked at; a word that names nothing (no such file, or no name a file can have) is no path.
        foreach (var word in (given?.Lines ?? []).SelectMany(OriginNames.Spellings).SelectMany(l => l.Split([' ', '\t', '\r', '\n', '"', '\'', ';', ',', '='], StringSplitOptions.RemoveEmptyEntries)
            .Append(l).Concat(l.Length > 0 && l[0] is '-' or '/' && l.IndexOf(':') is > 0 and var colon ? [l[(colon + 1)..]] : [])).Where(w => w.Length > 0).Distinct(StringComparer.Ordinal).ToList())
        {
            string full;
            try { full = Path.GetFullPath(word, folder); }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException) { continue; }
            try
            {
                if (!File.GetAttributes(full).HasFlag(FileAttributes.Directory))
                {
                    if (SolutionName(full)) ReadSolution(full);
                    else if (BuildFileName(full)) Reach(full);
                    continue;
                }
                var lying = Directory.GetFiles(full);
                foreach (var solution in lying.Where(SolutionName)) ReadSolution(solution);
                if (lying.Any(BuildFileName) && !(From(full) is var rel && rel != ".." && !rel.StartsWith("../", StringComparison.Ordinal) && !Path.IsPathRooted(rel) && walked.Contains(rel))) Mark();
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException or PathTooLongException or ArgumentException or NotSupportedException) { }
            // What the system itself takes for no file's name (Windows: a name it can't be, a drive letter that isn't one).
            catch (IOException ex) when ((ex.HResult & 0xFFFF) is 2 or 3 or 15 or 87 or 123 or 161 or 267) { }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { Mark(); }
        }
        try
        {
            foreach (var solution in Directory.GetFiles(folder).Where(SolutionName)) ReadSolution(solution);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { Mark(); }
        // Escaping written over escaping deeper than is taken off, in a build file, on a command line or in a name the
        // commit holds: what it comes to isn't known, so no name is known not to be written there.
        if (files.Any(x => x.File?.Unsettled == true) || (given?.Lines ?? []).Any(l => !OriginNames.Settled(l)) || (held ?? []).Any(p => !OriginNames.Settled(p))) Mark();
        // Each file is read for its items once all are known: how often a property is given in the copy, and which
        // kinds of item anything refers to otherwise than in a task that makes no items, are asked of all of them.
        defined = files.SelectMany(x => x.File?.Properties ?? []).GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);
        (written, plainly) = (string.Join('\n', files.SelectMany(x => x.File?.Written ?? [])), string.Join('\n', files.SelectMany(x => x.File?.Plainly ?? [])));
        // What references between the copy's projects give as properties comes before what a project's own file gives:
        // no such name is settled, and none at all where a list couldn't be read. A name, a place for the output or
        // a kind given that way is as uncertain as one given by a file every project reads.
        (gives, givesAny) = (files.SelectMany(x => x.File?.Gives ?? []).ToHashSet(StringComparer.OrdinalIgnoreCase), files.Any(x => x.File?.GivesAny == true));
        if (givesAny || gives.Contains("AssemblyName") || gives.Any(Renaming.Contains) || gives.Any(FileProperties.Contains)) Mark();
        // So is one the check's command line gives, or may give, now or in an earlier step: the assembly's name is the
        // project's own by default as its folder is, and here no other name is followed, so any giving leaves it in
        // doubt. A file given as a property is read for every project beside the one its own file names, by each
        // value given for certain; one given in a way or with a value that can't be read is in doubt.
        if (given != null)
        {
            // What the environment gives is given to every build of the check, one made before this step too.
            bool May(string name) => (!unknown && possibly!(name)) || given.Ambient(name) || given.Others.ContainsKey(name) || given.Unsure(name);
            if (May("AssemblyName") || Renaming.Any(May)) Mark();
            // And whether a project is a test project, given so, is no longer what its own file says.
            if (May("IsTestProject")) denied = true;
            foreach (var name in FileProperties.Where(May))
            {
                var certain = unknown ? null : given.Value(name);
                if (given.Unsure(name) || given.Ambient(name) || (!unknown && (certain == null || given.Besides(name)))) Mark();
                foreach (var value in (certain == null ? [] : new[] { certain }).Concat(given.Others.TryGetValue(name, out var more) ? more : []))
                    foreach (var (_, dir, own) in files.Where(x => x.Own != null))
                    {
                        if (value.Length == 0) continue;
                        var path = Global(value, dir) switch { null => Unread, { Count: 0 } => Unread, var parts when parts[0] != ".." => string.Join('/', parts), var parts => ComesBack(parts, top) ? Unread : null };
                        if (path == Unread) Mark();
                        else if (path != null && !own!.Contains(new Included(name, path))) own.Add(new Included(name, path));
                    }
            }
        }
        // What the check's command line gives, or may, now or in an earlier step, moves the output as a build file's giving does.
        if (gives.Any(Redirecting) || gives.Any(OutputParts.Contains) || given?.Redirects == true) redirected = true;
        // The one property that calls a build's list of what it wrote otherwise than by its project file's name
        // ("CleanFile", Microsoft.Common.CurrentVersion.targets): given anywhere, or possibly, no list says whose a build is.
        if (defined.ContainsKey("CleanFile") || gives.Contains("CleanFile") || (given != null && ((!unknown && possibly!("CleanFile")) || given.Ambient("CleanFile") || given.Others.ContainsKey("CleanFile") || given.Unsure("CleanFile")))) Mark();
        if (gives.Contains("IsTestProject")) denied = true;
        // A build file that keeps a build from being made, or a reference's project from being built with the one
        // that refers to it: the build that is loaded may be one made before, with whatever it was given then.
        unknown |= BuildSkipping.Any(n => defined.ContainsKey(n) || gives.Contains(n)) || files.Any(x => x.File?.Unbuilt == true);
        foreach (var (file, dir, own) in files) Take(file, dir, own);
        // A file brought in is followed only where it is one that was read here: a path that can't be told, or leads
        // out of the copy, or holds a wildcard, or names a file that isn't there, isn't of a kind read here, or lies
        // in a folder this doesn't go into (a link, .git, node_modules, obj) may bring in anything.
        if (imports.Any(i => i == null || i == Unread || i.IndexOfAny(['*', '?']) >= 0 || !read.Contains(i))) Mark();
        // So is a project another refers to: it is built with the one that refers to it, and what it builds from is
        // known only where its file was read here. One outside the copy is a build file outside the copy. And an
        // item of any kind that names a project's file may be made a reference to it ("@(Kind)").
        static bool ProjectFile(string path) => Path.GetExtension(path).ToLowerInvariant() is ".csproj" or ".fsproj" or ".vbproj";
        if (referred.Any(r => r != null && (r == Unread || r.IndexOfAny(['*', '?']) >= 0 || !(read.Contains(r) || readProjects.Contains(r))))) Mark();
        if (projects.SelectMany(p => p.Includes).Concat(loose).Any(i => i.Pattern != Unread && ProjectFile(i.Pattern) && !readProjects.Contains(i.Pattern))) Mark();
        foreach (var dll in dlls)
        {
            var twins = projects.Where(p => OriginNames.Same(p.Name, Path.GetFileName(dll))).ToList();
            var named = twins.Where(p => p.Name.Equals(Path.GetFileName(dll), how)).ToList();
            if (twins.Count == 0) continue;
            if (tracked != null && tracked(Path.GetRelativePath(folder, dll).Replace('\\', '/'))) continue;
            if (OriginPaths.HashOf(dll) is not { } hash) continue;
            // A build is a project's where the build itself says so: the list of the files it wrote, which it keeps
            // beside its output under the project file's name ("App.csproj.FileListAbsolute.txt"), names this very
            // file by its full path. The list has to be the build's own writing (not a file the commit holds), and
            // the file has to lie under the folder named obj of the project's own folder, the project being the one
            // of that name in the nearest folder above it; or anywhere, once a build file says where the compiler's
            // output goes, and then it may be any project's of that name and that file's name. A file of that name
            // with no such list (one staged under any obj by a task, one beside a list that was copied there, emptied,
            // or written for another place) is nobody's build: loaded, it is other contents than the project's.
            bool Listed((string Name, string Dir, bool Declares, List<string> Hashes, List<Included> Includes, bool Mentions, string File) p)
            {
                var list = Path.Combine(Path.GetDirectoryName(dll)!, p.File + ListSuffix);
                try
                {
                    if (tracked == null ? false : tracked(From(list))) return false;
                    var info = new FileInfo(list);
                    if (!info.Exists || info.Length == 0 || Link(info)) return false;
                    var full = Path.GetFullPath(dll);
                    return File.ReadLines(list).Any(line => line.Equals(full, how));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException) { return false; }
            }
            // The list says where a build wrote, and not whose contents lie there now: any project can send a copy of
            // its output to any folder, and one whose assembly is called the same writes over this very file. So
            // where two or more projects in the copy build an assembly of this name (names that differ only by case
            // are one name here, on every system), whatever their files are called, a build of the name that any of their lists names is
            // any of theirs, wherever it lies, and each is given it: none is then shown loaded as its own. A project
            // whose assembly's name is its alone is the only one that writes a file of that name by building.
            if (twins.Count > 1)
            {
                if (twins.Any(Listed))
                    foreach (var p in twins)
                        if (!p.Hashes.Contains(hash)) p.Hashes.Add(hash);
                continue;
            }
            if (named.Count == 0) continue;
            if (redirected)
            {
                foreach (var p in named.Where(Listed))
                    if (!p.Hashes.Contains(hash)) p.Hashes.Add(hash);
                continue;
            }
            for (var at = Path.GetDirectoryName(dll); at != null && at.Length >= folder.Length; at = Path.GetDirectoryName(at))
                if (named.Where(p => p.Dir.Equals(at, how)).ToList() is { Count: > 0 } here)
                {
                    if (Path.GetRelativePath(at, dll).Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)[0].Equals("obj", StringComparison.OrdinalIgnoreCase))
                        foreach (var p in here.Where(Listed))
                            if (!p.Hashes.Contains(hash)) p.Hashes.Add(hash);
                    break;
                }
        }
        // Whatever in the copy can be seen to put a file called like a project's assembly, or like the list its build
        // keeps, into some build's output other than by that project's compiling: the list beside a build says where
        // the build wrote and not what lies there now, and where an output goes can be changed by any command line, so
        // only the name is asked, never the folder, and without regard to case. Such a project's builds are uncertain,
        // every one:
        //  - a file of the name that the commit holds, wherever it lies: asked of the commit's own list of names, so
        //    in a folder that isn't gone into, or gone by now, as much as one that was walked;
        //  - an item of any build file that names a file of the name, outright or by a pattern that takes in one lying
        //    in the copy, whatever the file is and whatever it holds: a file of the name under the project's own bin
        //    with the contents of its build is one more (what lies at the listed path may have been copied from it);
        //  - a file given the name as it is copied, by what is said of an item or by a Copy task's destination;
        //  - the name written anywhere in a build file, in any attribute or text, whatever it is part of (a property,
        //    a transform, a condition, a command): no expression is read to see what it comes to;
        //  - the name written anywhere on a command line of the check, this step's or an earlier one's.
        // A name put together where it is used (from properties, or item by item) is in none of these.
        var lands = files.SelectMany(x => x.File?.Lands ?? []).ToList();
        var texts = files.SelectMany(x => x.File?.Text ?? []).ToList();
        var items = projects.SelectMany(q => q.Includes).Concat(loose).Where(i => i.Pattern != Unread).ToList();
        string? Doubt((string Name, string Dir, bool Declares, List<string> Hashes, List<Included> Includes, bool Mentions, string File) p)
        {
            static string Last(string path) => path[(path.LastIndexOf('/') + 1)..];
            // A name with MSBuild's escaping in it is another name to a build than it is to a file system: not told from any here.
            if (OriginNames.Escaped(p.Name) || OriginNames.Escaped(p.File)) return $"the name of {(OriginNames.Escaped(p.Name) ? p.Name : p.File)} has an escaped character in it (\"%\" and two digits), which a build reads as another name";
            foreach (var name in new[] { p.Name, p.File + ListSuffix })
            {
                if (heldAs.TryGetValue(name, out var listed)) return $"the commit holds a file called {name} ({listed})";
                var lying = alike.Where(a => OriginNames.Same(Last(a), name)).ToList();
                if (tracked != null && lying.FirstOrDefault(tracked) is { } kept) return $"the commit holds a file called {name} ({kept})";
                if (lands.Any(l => OriginNames.Same(l, name))) return $"a build file of the copy gives a file the name {name} as it copies it";
                if (beyond.Any(b => OriginNames.Same(b, name))) return $"a build file of the copy names a file called {name} outside the copy";
                foreach (var i in items)
                    if (i.Pattern.IndexOfAny(['*', '?']) < 0 ? OriginNames.Same(Last(i.Pattern), name) : lying.Any(a => Names(i, a)))
                        return $"a build file of the copy names a file called {name} ({i.Pattern})";
                if (texts.Any(w => OriginNames.Holds(w, name))) return $"a build file of the copy has {name} written in it";
                if (given?.Lines.Any(l => OriginNames.Holds(l, name)) == true) return $"a command line of the check has {name} written on it";
            }
            return null;
        }
        return new BuildManifest(folder, [.. projects.OrderBy(p => p.Name, StringComparer.Ordinal).ThenBy(p => p.Dir, StringComparer.Ordinal)
            .Select(p => new BuiltAssembly(p.Name, p.Declares && !denied, p.Hashes, From(p.Dir), p.Includes, !(p.Declares && !denied) && p.Mentions) { Uncertain = Doubt(p) })], loose);
    }

    /// <summary>The mark of something in the copy's build files that isn't an item and wasn't followed: of no kind, and unread.</summary>
    private static readonly Included Nothing = new("", Unread);

    // Items whose Include is a name and no file: a package, a namespace, an attribute. A reference to another project
    // is that project's file, and that project's own to answer for.
    private static readonly HashSet<string> NotFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        "PackageReference", "PackageVersion", "PackageDownload", "GlobalPackageReference", "ProjectReference", "FrameworkReference", "KnownFrameworkReference", "Using",
        "InternalsVisibleTo", "AssemblyAttribute", "AssemblyMetadata", "Folder", "Service", "SupportedPlatform", "ProjectCapability", "DotNetCliToolReference", "TrimmerRootAssembly",
        "RuntimeHostConfigurationOption",
    };

    /// <summary>
    /// One value of an item's Include, written in an MSBuild file in the folder <paramref name="at"/> (from the top
    /// of the copy, "" for the top), as a path from the top of the copy with MSBuild's wildcards left in it. Null
    /// when it names nothing in the copy (it leads above the top). <see cref="Unread"/> unless which files it names
    /// is certain: it is written from the file's own folder (in a <paramref name="project"/>'s own file, also from
    /// the project's, which is the same), and each part of it is a plain name (<see cref="Plain"/>), "." or "..".
    /// A property the project's own file settles (<paramref name="settled"/>, as <see cref="Manifest"/> finds them)
    /// stands for the folder it comes to, at the start and with a separator after it or at the end of its own value
    /// ("$(ProjectDir)" where it is the project's own folder is one of them).
    /// Anything else may name any file: any other property (it can hold a list, or lead anywhere; one that isn't
    /// settled, and one joined to what follows with no separator between), an escaped character, a
    /// list of other items, a path from the root of a disk, a name the system reads as another (a short name, a
    /// closing dot or space, a stream), and in a file that isn't a project's own a path from the folder of
    /// whichever project reads it.
    /// </summary>
    internal static string? Pattern(string value, string at, bool project, IReadOnlyDictionary<string, IReadOnlyList<string>>? settled = null, string? top = null)
    {
        var v = value.Replace('\\', '/');
        // A property the project's own file settles (Manifest), at the start and with a separator after it: the folder it comes to, and what is written after it from there.
        if (project && settled != null && v.StartsWith("$(", StringComparison.Ordinal) && v.IndexOf(')') is > 2 and var close && settled.TryGetValue(v[2..close], out var folder))
        {
            if (v.Length > close + 1 && v[close + 1] != '/' && !Closed(settled, v[2..close])) return Unread;
            return From(folder, v[(close + 1)..]) is not { } from ? Unread : from.Count == 0 ? null : from[0] != ".." ? string.Join('/', from) : ComesBack(from, top) ? Unread : null;
        }
        // The two folders MSBuild itself gives and no file can set. The file's own ends with a separator, so what is
        // written after it is a path from there; the project's doesn't, so what follows must begin with one
        // ("$(MSBuildProjectDirectory).Shared" is another folder, beside the project's).
        const string ThisFile = "$(MSBuildThisFileDirectory)", ProjectFolder = "$(MSBuildProjectDirectory)";
        if (v.StartsWith(ThisFile, StringComparison.OrdinalIgnoreCase)) v = v[ThisFile.Length..];
        else if (project && v.StartsWith(ProjectFolder, StringComparison.OrdinalIgnoreCase))
        {
            v = v[ProjectFolder.Length..];
            if (v.Length > 0 && v[0] != '/') return Unread;
        }
        else if (!project || v.StartsWith('/')) return Unread;
        return From(at.Split('/', StringSplitOptions.RemoveEmptyEntries), v) is not { } parts ? Unread : parts.Count == 0 ? null : parts[0] != ".." ? string.Join('/', parts) : ComesBack(parts, top) ? Unread : null;
    }

    /// <summary>
    /// Whether a path that leads above the top of the copy (<paramref name="parts"/>, ".." for each folder above it,
    /// then names) may lead back into it: after as many names as it climbed there is more, and the last of those
    /// names is the copy's own folder's (<paramref name="top"/>) or a wildcard that takes it in; or "**", which
    /// takes in folders at any depth, stands before that name's place. Where the copy's folder's name isn't known,
    /// only a wildcard can.
    /// </summary>
    private static bool ComesBack(IReadOnlyList<string> parts, string? top)
    {
        var up = parts.TakeWhile(p => p == "..").Count();
        var names = parts.Skip(up).ToList();
        if (names.Take(up).Any(n => n.Contains("**", StringComparison.Ordinal))) return true;
        if (names.Count <= up) return false;
        // The names before it are folders above the copy, which nothing here knows: any of them is taken to fit.
        var own = names[up - 1];
        return own.IndexOfAny(['*', '?']) >= 0 || (top != null && own.Equals(top, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// The parts of the path that <paramref name="written"/> (with / between its parts) comes to from the folder
    /// <paramref name="from"/>, itself in parts from the top of the copy. A path that leads above the top begins
    /// with ".." for each folder above it. Null where it can't be told: a part that isn't a plain name
    /// (<see cref="Plain"/>), or ".." after a wildcard.
    /// </summary>
    private static List<string>? From(IReadOnlyList<string> from, string written)
    {
        var parts = from.ToList();
        foreach (var part in written.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part == ".") continue;
            if (part != "..")
            {
                if (!Plain(part)) return null;
                parts.Add(part);
            }
            else if (parts.Count == 0 || parts[^1] == "..") parts.Add("..");
            else if (parts[^1].IndexOfAny(['*', '?']) >= 0) return null;
            else parts.RemoveAt(parts.Count - 1);
        }
        return parts;
    }

    /// <summary>
    /// The folder a property's <paramref name="value"/> comes to, as <see cref="From"/> gives a path, where that is
    /// certain: written as an item's Include must be to be read, one value and no list, with no wildcard. Null otherwise.
    /// </summary>
    private static IReadOnlyList<string>? Parts(string value, string at, bool project, IReadOnlyDictionary<string, IReadOnlyList<string>> settled)
    {
        var v = value.Replace('\\', '/');
        if (v.Length == 0 || v.IndexOfAny(['*', '?', ';']) >= 0) return null;
        const string ThisFile = "$(MSBuildThisFileDirectory)", ProjectFolder = "$(MSBuildProjectDirectory)";
        IReadOnlyList<string> start = at.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (v.StartsWith(ThisFile, StringComparison.OrdinalIgnoreCase)) v = v[ThisFile.Length..];
        else if (v.StartsWith(ProjectFolder, StringComparison.OrdinalIgnoreCase))
        {
            v = v[ProjectFolder.Length..];
            if (v.Length > 0 && v[0] != '/') return null;
        }
        else if (v.StartsWith("$(", StringComparison.Ordinal))
        {
            if (v.IndexOf(')') is not (> 2 and var close) || !settled.TryGetValue(v[2..close], out var folder) || (v.Length > close + 1 && v[close + 1] != '/' && !Closed(settled, v[2..close]))) return null;
            (start, v) = (folder, v[(close + 1)..]);
        }
        else if (!project || v.StartsWith('/')) return null;
        return From(start, v);
    }

    /// <summary>
    /// Whether one part of a path is a name that names one file or folder and no other: letters and digits of the
    /// plain alphabet, ".", "_", "-", "+", "#" and spaces within it, and MSBuild's wildcards. Not a name Windows
    /// reads as another (one that ends with a dot or a space, a short name with "~", a stream after ":"), nor
    /// anything MSBuild reads as more than text ("$", "%", ";", and "@" with "(" after it: by itself "@" is a letter
    /// like another, as in "node_modules/@xterm"), nor a letter that can be written two ways.
    /// </summary>
    private static bool Plain(string part) => part[0] != ' ' && part[^1] is not ('.' or ' ') && !part.Contains("@(", StringComparison.Ordinal)
        && part.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-' or '+' or '#' or ' ' or '*' or '?' or '@');

    /// <summary>
    /// Whether <paramref name="item"/> names <paramref name="path"/> (from the top of the copy, with /): by its
    /// pattern as MSBuild reads one ("**" any folders, "*" and "?" within a name), without regard to case on any
    /// system, since a name that differs only by case is at most taken for one more project's code, which asks for
    /// more to have been loaded and never less. One that couldn't be read (<see cref="Unread"/>) names no path here:
    /// it may name any, and whoever asks holds that against every changed file.
    /// </summary>
    internal static bool Names(Included item, string path)
    {
        var pattern = item.Pattern;
        if (pattern == Unread) return false;
        if (pattern.IndexOfAny(['*', '?']) < 0) return pattern.Equals(path, StringComparison.OrdinalIgnoreCase);
        var regex = new StringBuilder("^");
        for (var i = 0; i < pattern.Length; i++)
        {
            if (pattern[i] == '*' && i + 1 < pattern.Length && pattern[i + 1] == '*')
            {
                var folders = i + 2 < pattern.Length && pattern[i + 2] == '/';
                regex.Append(folders ? "(?:.*/)?" : ".*");
                i += folders ? 2 : 1;
            }
            else regex.Append(pattern[i] switch { '*' => "[^/]*", '?' => "[^/]", var c => Regex.Escape(c.ToString()) });
        }
        return Regex.IsMatch(path, regex.Append('$').ToString(), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    [GeneratedRegex(@"^(?:[A-Za-z]:[\\/]|\\\\|/)[^\u0000-\u001f""<>|*?]*(?:\.(?:dll|exe)|%[^\u0000-\u001f""<>|*?]*)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ModulePath();

    /// <summary>
    /// The files a trace names as loaded. The loader's events carry each file's full path as text (two bytes a
    /// character) ended by a zero character, after a field that is zero or another text's end: so a path is taken
    /// only as the whole of what stands between two zero characters, at either alignment, without reading the rest
    /// of the format, which changes between versions of the runtime while the paths stay text. Such a text is a path
    /// where all of it is one: rooted (a drive, two backslashes, or a slash) and with none of the characters a path
    /// isn't read across (those below a space, and " &lt; &gt; | * ?) anywhere in it. No part of a text is ever taken
    /// for a path: one that ends like an assembly (".dll", ".exe") and isn't a path as a whole (an older file in a
    /// folder called "old?dir", whose path from the "?" on may be another file's) is said (<paramref name="unsure"/>),
    /// and what the process loaded isn't then known. A path with a "%" anywhere in it is kept too, whatever it ends with.
    /// </summary>
    internal static IReadOnlyList<string> ModulePaths(ReadOnlySpan<byte> trace) => ModulePaths(trace, out _);

    /// <inheritdoc cref="ModulePaths(ReadOnlySpan{byte})"/>
    internal static IReadOnlyList<string> ModulePaths(ReadOnlySpan<byte> trace, out bool unsure)
    {
        unsure = false;
        var found = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var offset in new[] { 0, 1 })
        {
            if (trace.Length <= offset) continue;
            var text = Encoding.Unicode.GetString(trace[offset..(trace.Length - ((trace.Length - offset) & 1))]);
            for (var at = 0; at < text.Length;)
            {
                var end = text.IndexOf('\0', at);
                var ended = end >= 0;
                if (!ended) end = text.Length;
                var stored = text.AsSpan(at, end - at);
                var assembly = stored.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) || stored.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
                if (stored.Length >= 5 && (assembly || stored.Contains('%')))
                {
                    // Short enough to be a path, ended as a text is, and a path from its first character to its last.
                    if (ended && stored.Length <= 32767 && ModulePath().IsMatch(stored))
                    {
                        var path = stored.ToString();
                        if (seen.Add(path)) found.Add(path);
                    }
                    else if (assembly) unsure = true;
                }
                at = end + 1;
            }
        }
        return found;
    }

    /// <summary>
    /// Whether <paramref name="trace"/> is a whole trace, by the format the runtime writes (Nettrace, version 4, which
    /// .NET writes when told through the environment to trace to a file): its beginning ("Nettrace", then
    /// "!FastSerialization.1"); then objects, each begun and ended by the format's tags, the first of them the Trace
    /// object of the length version 4 gives it and the others blocks (of events, metadata, stacks, sequence points)
    /// that each say their own length; then the tag that ends the stream, as the last byte there is. The runtime
    /// writes that tag when the process ends its tracing in order, so one that stops anywhere before (the process was
    /// stopped, the file was cut, a block is there only in part), one of no block of events, one with anything after
    /// its end and one of any other form is not whole. Nothing inside a block is read here.
    /// </summary>
    internal static bool Whole(ReadOnlySpan<byte> trace)
    {
        ReadOnlySpan<byte> begins = [.. "Nettrace"u8, 20, 0, 0, 0, .. "!FastSerialization.1"u8];
        if (!trace.StartsWith(begins)) return false;
        long at = begins.Length;
        var (traced, events) = (false, 0);
        while (true)
        {
            if (at >= trace.Length) return false;
            var tag = trace[(int)at++];
            // The end of the stream: the Trace object and events before it, and nothing after it.
            if (tag == 1) return at == trace.Length && traced && events > 0;
            // An object: its kind (begun, of no kind itself, two versions, its name, ended), what it holds, its end.
            if (tag != 5 || at + 14 > trace.Length || trace[(int)at] != 5 || trace[(int)at + 1] != 1) return false;
            var (version, length) = (BitConverter.ToInt32(trace.Slice((int)at + 2, 4)), BitConverter.ToInt32(trace.Slice((int)at + 10, 4)));
            at += 14;
            if (length is < 1 or > 64 || at + length + 1 > trace.Length || trace[(int)(at + length)] != 6) return false;
            var name = Encoding.ASCII.GetString(trace.Slice((int)at, length));
            at += length + 1;
            if (name == "Trace")
            {
                // Once, first, and of the version whose length is known: the time it began, the clock, the process.
                if (traced || version != 4) return false;
                (traced, at) = (true, at + 48);
            }
            else if (traced && name is "EventBlock" or "MetadataBlock" or "StackBlock" or "SPBlock")
            {
                if (at + 4 > trace.Length) return false;
                var size = BitConverter.ToInt32(trace.Slice((int)at, 4));
                if (size < 0) return false;
                // What a block holds begins at the next multiple of four bytes from the start of the stream.
                at = ((at + 4 + 3) & ~3L) + size;
                if (name == "EventBlock") events++;
            }
            else return false;
            if (at >= trace.Length || trace[(int)at++] != 6) return false;
        }
    }

    /// <summary>
    /// What each process that wrote a trace into <paramref name="traceFolder"/> loaded, of the files named in
    /// <paramref name="names"/> ("App.dll"): each with the hash of the file where the runtime found it.
    /// </summary>
    public static IReadOnlyList<ProcessLoads> Loads(string traceFolder, IReadOnlyCollection<string> names)
    {
        var wanted = new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);
        // A file with a "%" anywhere in its path is kept whatever it is called and however deep any escaping in it goes:
        // nothing is taken off it to decide, nothing here says what a build would call it, and the decision isn't strict on it.
        static bool Percent(string path) => path.Contains('%');
        var all = new List<ProcessLoads>();
        string[] traces;
        try { traces = Directory.Exists(traceFolder) ? Directory.GetFiles(traceFolder, "*.nettrace") : []; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return all; }
        // Whether a trace is still held by something that may write to it (its process hasn't ended, or hasn't let go
        // yet): asked by opening it in a way no writer allows, which Windows refuses while there is one; a moment is
        // given for a process that is ending, once for all of them. Where the system doesn't say (Linux, macOS), it isn't known.
        var waited = false;
        bool Held(string trace)
        {
            for (var tries = 0; ; tries++)
                try { using var alone = new FileStream(trace, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete); return false; }
                catch (FileNotFoundException) { return false; }
                catch (IOException ex) when ((ex.HResult & 0xFFFF) is 32 or 33 && !waited && tries < 20) { Thread.Sleep(100); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { waited = true; return true; }
        }
        foreach (var trace in traces.OrderBy(t => t, StringComparer.Ordinal))
        {
            byte[] bytes;
            var cut = Held(trace);
            try
            {
                // A process that outlived the step may still hold its trace open: what it wrote so far is read, and said to be only a part.
                using var stream = new FileStream(trace, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                cut |= stream.Length > MaxTrace;
                bytes = new byte[Math.Min(stream.Length, MaxTrace)];
                stream.ReadExactly(bytes);
            }
            // What a process wrote that can't be read is not passed over: the process is kept, as one whose loads aren't known.
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { all.Add(new ProcessLoads(Path.GetFileName(trace), [], Partial: true)); continue; }
            // What was read counts as all the process loaded only where it is whole by its own format.
            cut |= !Whole(bytes);
            var modules = ModulePaths(bytes, out var unsure).Where(p => wanted.Contains(OriginPaths.NameOf(p)) || Percent(p)).Select(p => new LoadedModule(p, OriginPaths.HashOf(p))).ToList();
            // A text in it that ends like an assembly and isn't a path as a whole: what the process loaded isn't known.
            cut |= unsure;
            // One longer than is read is read as far as that, and said to be only a part. One that is whole and names nothing asked after is a process that loaded none of it.
            if (modules.Count > 0 || cut) all.Add(new ProcessLoads(Path.GetFileName(trace), modules, cut));
        }
        return all;
    }

    /// <summary>
    /// The origin of a "dotnet test" step, from what was built in the copy, what each traced process loaded, the files
    /// the runner said it tested ("Test run for …") and how many tests ran. Nothing here touches a process, and a disk only as <paramref name="hashOf"/> says.
    /// </summary>
    /// <remarks>
    /// The process that ran the tests is each one that loaded a test project's own build, by its contents (a project
    /// that declares itself one, or the one whose build was loaded under the name of a file the runner named); what
    /// any other process loaded is looked at for something wrong and counts for nothing else. In it, every assembly that a project in the copy builds is held against that project's build in the
    /// copy by content: the same contents are the candidate's wherever the file lies (a runner may copy what it tests
    /// to a folder of its own first); other contents are not, inside the copy (a build left over, or one brought in
    /// from elsewhere) or outside it (another checkout). The code under test is the projects that aren't test
    /// projects and whose assembly the runner didn't name as a file it tested; where there are none, the test
    /// projects themselves, which is then said (<see cref="StepOrigin.Limit"/>) and never strict.
    /// </remarks>
    /// <param name="windows">Whether paths and names are Windows' (this system's kind when not given): there a file's name is held without regard to case, elsewhere to the letter, so App.dll and app.dll are two assemblies.</param>
    /// <param name="work">
    /// What the work being checked changed (<see cref="WorkChanged"/>). Given, the code under test is the work's: every
    /// project of the copy that isn't a test project and has a file the work changed (in its folder, or named by its
    /// own project file from elsewhere) must be among what a test process loaded, as its own build in the copy. Another project's build (a helper the tests lean on) doesn't
    /// stand in for one the work changed. Where the work changed no such project (tests, documentation), any of the
    /// copy's application builds shows that the copy's build is what ran, and that is said. Null: nothing is held to
    /// it (a go on the commit a run starts from has no work to ask after).
    /// </param>
    /// <param name="cut">
    /// Whether what the step printed wasn't read whole (a part dropped for length, a line shortened, the step stopped
    /// before it ended, or the reading of it given up): <paramref name="tested"/> may then not be every file the runner
    /// named, and the step isn't shown to have tested the copy, whatever else is. Fewer names never read better.
    /// </param>
    /// <param name="hashOf">
    /// What a file holds (<see cref="OriginPaths.HashOf"/> where not given), asked only of a file the runner named
    /// that no process loaded from where it lies: the one thing here that a disk is asked.
    /// </param>
    public static StepOrigin Decide(int step, BuildManifest build, IReadOnlyList<ProcessLoads> processes, IReadOnlyList<string> tested, int? executed, bool? windows = null, WorkChanged? work = null, bool cut = false, Func<string, string?>? hashOf = null)
    {
        var onWindows = windows ?? OperatingSystem.IsWindows();
        var how = onWindows ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        // Who may have built a file of a name: every project whose assembly's name may be taken for it (in any
        // spelling, without regard to case, on every system). A name is a project's only where it is the one project
        // that may have it and the name is its own to the letter: where more than one may, it is nobody's, before any
        // contents are looked at. Every place that credits a build asks through Sole, so none sees fewer owners than
        // there may be.
        List<BuiltAssembly> Owners(string name) => [.. build.Assemblies.Where(a => OriginNames.Same(a.Name, name))];
        static bool Holds(BuiltAssembly a, string? hash) => hash != null && a.Hashes.Contains(hash, StringComparer.OrdinalIgnoreCase);
        BuiltAssembly? Sole(string name) => Owners(name) is [var one] && how.Equals(one.Name, name) ? one : null;
        BuiltAssembly? Credit(string name, string? hash) => Sole(name) is { } one && Holds(one, hash) ? one : null;
        var exact = build.Assemblies.Select(a => a.Name).ToHashSet(how);
        // Whether what was loaded under a name is other contents than the copy's build goes by the name to the letter,
        // as the file system holds it: that only ever finds more wrong, and credits nothing (Sole does that).
        bool Built(string name, string hash) => build.Assemblies.Any(a => how.Equals(a.Name, name) && Holds(a, hash));
        // The tests themselves: a test project's assembly, and every file the runner said it tested, whatever its
        // project's own file says (a test project whose test packages come from a Directory.Build.props above it has
        // nothing in its file that marks it). None of them is the code under test: the tests' own assembly matching
        // the copy's build says nothing of which application they loaded. That is held by name, and widely: a
        // project whose file only mentions tests, and any project named as a file the runner tested is, are left
        // out of the code under test too, which only asks for more.
        var testNames = build.Assemblies.Where(a => a.Test || a.Mentions).Select(a => a.Name).Concat(tested.Select(OriginPaths.NameOf)).ToHashSet(how);
        // A project is left out of the code under test where its name may be taken for one of those, not only where it is one to the letter.
        bool TestName(string name) => testNames.Contains(name) || testNames.Any(t => OriginNames.Same(t, name));
        var app = build.Assemblies.Where(a => !TestName(a.Name)).ToList();
        var under = (app.Count > 0 ? app : [.. build.Assemblies]).Select(a => a.Name).ToHashSet(how);
        string Short(string? hash) => hash is { Length: >= 12 } ? hash[..12] : hash ?? "unreadable";
        var within = onWindows ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        // The one project a file the runner said it tested is the output of: the file is inside the copy, and what
        // was loaded under its name is the build of one project and no other, by its contents. Where the file lies
        // says nothing (a test project can put its output in an application's folder), and neither does its name
        // (two projects can build one name). Where nothing of that name was seen loaded, or what was loaded could be
        // more than one project's, or more than one build of that name was loaded, it is taken for none's.
        // A build counts for something (a test process, a test project named by the runner, a build made in the copy,
        // an application loaded) only where its project's builds are certain: an uncertain one shows nothing anywhere.
        static bool Evidence(BuiltAssembly a) => a.Uncertain == null;
        bool Certain(string name, string hash) => Credit(name, hash) is { } owner && Evidence(owner);
        // Each file the runner named is bound to what that very file holds, and not only to what it is called: the
        // contents a process loaded from where it lies, or, where none did, the contents of the file itself (a runner may
        // copy it elsewhere first, and the copy is then the same contents). A process has to have loaded those contents
        // under that name; so two files of one name (a project built for two frameworks) each need their own process,
        // and one seen doesn't stand in for the other. Where what a named file holds can't be read, or two named files
        // hold the same, which process ran which isn't told apart, and neither is anyone's.
        bool SamePath(string a, string b) => onWindows ? a.Replace('/', '\\').Equals(b.Replace('/', '\\'), StringComparison.OrdinalIgnoreCase) : a == b;
        // What each named file holds is found out once, here, and everything below goes by this one answer: a file read
        // twice may read differently (it changes, or its reading fails one time and not the next), and two answers
        // could each be the convenient one. Each distinct path inside the copy is resolved once (a reading that failed
        // is kept as that, and never asked again); then, from those, which hold the same as another; then whose build
        // each is. A file whose contents aren't known is nobody's, and never taken to differ from another.
        var files = new List<(string Path, string? Contents)>();
        foreach (var file in tested.Where(file => OriginPaths.Inside(file, build.Folder, windows)))
        {
            if (files.Any(n => SamePath(n.Path, file))) continue;
            var there = processes.SelectMany(p => p.Modules).Where(m => SamePath(m.Path, file)).Select(m => m.Hash).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            files.Add((file, there.Count == 0 ? (hashOf ?? OriginPaths.HashOf)(file) : there is [var one] ? one : null));
        }
        var unreadable = files.Any(n => n.Contents == null);
        BuiltAssembly? Resolve((string Path, string? Contents) file)
        {
            var name = OriginPaths.NameOf(file.Path);
            var loaded = processes.SelectMany(p => p.Modules).Where(m => OriginNames.Same(OriginPaths.NameOf(m.Path), name)).ToList();
            if (loaded.Count == 0 || loaded.Any(m => m.Hash == null)) return null;
            if (file.Contents is not { } contents || !loaded.Any(m => contents.Equals(m.Hash, StringComparison.OrdinalIgnoreCase))) return null;
            // Another files file that holds the same, or one whose contents aren't known and so may: not told apart.
            if (unreadable || files.Count(n => contents.Equals(n.Contents, StringComparison.OrdinalIgnoreCase)) > 1) return null;
            return Credit(name, contents) is { } owner && Evidence(owner) && loaded.All(m => Holds(owner, m.Hash)) ? owner : null;
        }
        var resolved = files.Select(n => (n.Path, Owner: Resolve(n))).ToList();
        BuiltAssembly? RanAs(string file) => resolved.FirstOrDefault(r => SamePath(r.Path, file)).Owner;
        // The projects that are the tests' own and no application's, each on what identifies that very project: its
        // file declares a test project, or the runner tested its output. Only these are ever passed over as owners
        // of what the work changed; a word of testing in a project's file, or a name it shares, passes nobody over.
        var testsOwn = build.Assemblies.Where(a => a.Test).Concat(tested.Select(RanAs).OfType<BuiltAssembly>()).ToList();
        bool TestsOwn(BuiltAssembly a) => testsOwn.Any(t => ReferenceEquals(t, a));
        // A test process is one that loaded a test project's own build: a module whose contents are the build of
        // projects that are all the tests' own (above). A name that suggests tests shows nothing: a project that
        // only mentions tests, or one of a name the runner tested, is loaded by a build tool as readily.
        bool TestBuild(LoadedModule m) => Credit(OriginPaths.NameOf(m.Path), m.Hash) is { } owner && TestsOwn(owner) && Evidence(owner);

        var tests = executed > 0 ? OriginFact.Shown($"{executed} test{(executed == 1 ? "" : "s")} ran.") : OriginFact.NotShown(executed == 0 ? "No test ran." : "Nothing says any test ran.");
        var builtUnder = build.Assemblies.Where(a => under.Contains(a.Name) && a.Hashes.Count > 0 && Evidence(a) && ReferenceEquals(Sole(a.Name), a)).ToList();
        var buildFact = builtUnder.Count > 0
            ? OriginFact.Shown($"{string.Join(", ", builtUnder.Select(a => $"{a.Name} ({Short(a.Hashes[0])}{(a.Hashes.Count > 1 ? $" and {a.Hashes.Count - 1} more" : "")})"))} {(builtUnder.Count == 1 ? "was" : "were")} built in the copy.")
            : OriginFact.NotShown(build.Assemblies.Count == 0 ? "No project was found in the copy." : $"No build of {string.Join(", ", under.Order(StringComparer.Ordinal))} that is known to be its project's own was found in the copy.");

        // What is looked at for anything wrong is every process that loaded a file of a test's name, widely. What
        // counts as loaded by the tests is narrower: only what a test process (above) itself loaded.
        var (seen, counted) = (new List<ModuleSeen>(), new List<ModuleSeen>());
        var looked = processes.Where(p => p.Modules.Any(m => TestName(OriginPaths.NameOf(m.Path)) || m.Path.Contains('%'))).ToList();
        foreach (var p in looked)
        {
            var ranTests = p.Modules.Any(TestBuild);
            foreach (var m in p.Modules)
            {
                var name = OriginPaths.NameOf(m.Path);
                var known = exact.Contains(name);
                if (!known && !TestName(name)) continue;
                var one = new ModuleSeen(name, m.Path, m.Hash, OriginPaths.Inside(m.Path, build.Folder, windows), known && m.Hash != null && Built(name, m.Hash));
                if (!seen.Contains(one)) seen.Add(one);
                if (ranTests && !counted.Contains(one)) counted.Add(one);
            }
        }

        // The projects the work changed, each of which must have been loaded. Nothing here goes by what a file is
        // called, and each step fails towards doubt:
        // - Documentation is nobody's code: outside every project's folder whatever is written for people, inside
        //   one only prose (a text file or a picture there can be a resource the application embeds or reads), and
        //   neither once an item that is built from (any but None) names it or, unread, may.
        // - Any other changed file is the code of every project whose folder is above it (a project builds what
        //   its folder holds, a folder of another project inside it too) and of every project whose own file names
        //   it as an item, wherever it lies.
        // - It is nobody's for certain, and the step not strict, where an item anywhere in the copy couldn't be
        //   read (it may name any file); where a file that isn't one project's own names it (any project may read
        //   that file); and where no project's folder is above it and no project's item that builds it in names it:
        //   for source a Compile item, since one that only carries a file along compiles nothing. A build file any
        //   project may be given (a props, targets or projitems file) is nobody's own wherever it lies.
        // - A file that isn't source is also the concern of every project in a folder below the one it is in: what
        //   lies beside or above a project (settings for the SDK, the compiler, the packages) is read by its build.
        // - An owner is passed over only as the tests' own (above), never for its name or a word in its file.
        var (changedHere, unplaced) = (new List<BuiltAssembly>(), ((string Path, bool Inside, bool Open)?)null);
        if (work?.Paths is { } paths)
        {
            var placed = build.Assemblies.Where(a => a.Folder != null).ToList();
            static bool Carried(Included i) => i.Item.Equals("None", StringComparison.OrdinalIgnoreCase);
            foreach (var path in paths.SelectMany(c => c.From != null ? new[] { c.Path, c.From } : [c.Path]).Distinct(StringComparer.Ordinal))
            {
                // A build file any project may be given is no documentation, whatever folder it is in.
                var shared = SharedBuildFile(path);
                var document = !shared && ProbeChoice.IsDocumentation(path);
                bool Counts(Included i) => !document || !Carried(i);
                var named = build.Assemblies.Where(a => a.Includes?.Any(i => Counts(i) && Names(i, path)) == true).ToList();
                var open = build.Loose?.Any(i => Counts(i) && (i.Pattern == Unread || Names(i, path))) == true
                    || build.Assemblies.Any(a => a.Includes?.Any(i => Counts(i) && i.Pattern == Unread) == true);
                var above = placed.Where(a => a.Folder!.Length == 0 || path.StartsWith(a.Folder + "/", within)).ToList();
                if (document && named.Count == 0 && !open && (above.Count == 0 || ProbeChoice.IsProse(path))) continue;
                var source = Path.GetExtension(path).ToLowerInvariant() is ".cs" or ".fs" or ".vb";
                if (open || shared) unplaced ??= (path, above.Count > 0, true);
                else if (above.Count == 0)
                {
                    var built = source ? named.Any(a => a.Includes!.Any(i => i.Item.Equals("Compile", StringComparison.OrdinalIgnoreCase) && Names(i, path))) : named.Count > 0;
                    if (!built) unplaced ??= (path, false, false);
                }
                var folder = path.LastIndexOf('/') is >= 0 and var slash ? path[..(slash + 1)] : "";
                var below = source ? [] : placed.Where(a => a.Folder!.Length > 0 && (a.Folder + "/").StartsWith(folder, within) && !above.Contains(a));
                foreach (var a in above.Concat(named).Concat(below).Where(a => !TestsOwn(a)))
                    if (!changedHere.Contains(a)) changedHere.Add(a);
            }
        }
        static string Project(BuiltAssembly a) => a.Folder is { Length: > 0 } at ? $"{at} ({a.Name})" : a.Name;
        // Loaded as its own build: a build that may as well be another project's of the same name (one folder for every project's output) shows neither.
        // A project whose builds are uncertain (something in the copy can put another file of its name where its build is expected) is never shown loaded.
        var unloaded = changedHere.Where(a => !Evidence(a) || !counted.Any(m => ReferenceEquals(Credit(m.Name, m.Hash), a))).ToList();
        // What can't be told apart, asked of every module of each process looked at and every file the runner named, as
        // they came and whatever their contents, before anything is left out for what it is called: a path with a "%"
        // in it (what a build would call that file isn't worked out); a name more than one project may have; and a
        // name that may be taken for a project's assembly's and isn't it to the letter. Any of them, and the step
        // isn't strict. (A file under a project's own name with other contents than its build is the wrong code, below.)
        string? Confused(string path)
        {
            if (path.Contains('%')) return $"{path}, which has a \"%\" in its path: what a build would call that file isn't worked out here";
            var (name, owners) = (OriginPaths.NameOf(path), Owners(OriginPaths.NameOf(path)));
            if (owners.Count > 1) return $"{path}, and more than one project in the copy builds an assembly whose name is {name} or may be taken for it ({string.Join(", ", owners.Select(Project))})";
            return owners is [var one] && !how.Equals(one.Name, name) ? $"{path}, a name that may be taken for {one.Name} and isn't it to the letter" : null;
        }
        var confused = processes.SelectMany(p => p.Modules.Select(m => m.Path)).Concat(tested).Select(Confused).FirstOrDefault(c => c != null);
        // What a test process loaded, or the runner named, under the name of a project whose builds are uncertain,
        // whatever the work changed: the code the tests ran on is then not known to be the copy's. Asked of every
        // module of the process and every file named, as they came, before anything is left out for what it is called.
        var doubtful = processes.SelectMany(p => p.Modules.Select(m => m.Path)).Concat(tested)
            .Select(path => (Path: path, Of: build.Assemblies.FirstOrDefault(a => !Evidence(a) && OriginNames.Same(a.Name, OriginPaths.NameOf(path))))).FirstOrDefault(x => x.Of != null);

        // What any other process of the step loaded under a project's own name that isn't that project's build in the
        // copy (or couldn't be read to compare). Such a process is not held to be the tests' (it loaded no file of a
        // test's name), so this isn't called the wrong code; but what part it had isn't known (a program the tests
        // start runs the code they exercise), so the test process's own loads don't settle it either. A process that
        // loaded the copy's build, or nothing of a project's name, is nothing against the step, and credits nothing.
        var apart = processes.Except(looked).SelectMany(p => p.Modules).FirstOrDefault(m => exact.Contains(OriginPaths.NameOf(m.Path)) && (m.Hash == null || !Built(OriginPaths.NameOf(m.Path), m.Hash)));

        OriginFact loaded;
        // Other contents than the build: stale inside the copy, another checkout outside it. A file the runner named
        // that no project here builds is the candidate's only inside the copy.
        var wrong = seen.Where(m => exact.Contains(m.Name) ? !m.Matches && m.Hash != null : !m.InCopy).ToList();
        var unread = seen.Where(m => exact.Contains(m.Name) && m.Hash == null).ToList();
        var good = counted.Where(m => m.Matches && under.Contains(m.Name) && Certain(m.Name, m.Hash!)).ToList();
        if (wrong.Count > 0)
        {
            var w = wrong.FirstOrDefault(m => under.Contains(m.Name)) ?? wrong[0];
            var builtAs = Owners(w.Name).FirstOrDefault(b => b.Hashes.Count > 0) is { } b ? $"the copy's build of it is {Short(b.Hashes[0])}" : "nothing in the copy built it";
            loaded = OriginFact.Contradicted(w.InCopy
                ? $"The test process loaded {w.Path} ({Short(w.Hash)}), which is inside the copy and isn't what was built there ({builtAs}): a build left over, or one brought in."
                : $"The test process loaded {w.Path} ({Short(w.Hash)}), which is outside the copy LlamaTree gave it and isn't what was built there ({builtAs}).");
        }
        // What holds for the whole step, asked once here, before anything is asked of what the work changed and
        // whether or not it changed anything: only the wrong code (above) is said before it.
        else if (cut)
            loaded = OriginFact.NotShown("What the step printed wasn't kept whole, or couldn't be read through, so the files the runner said it tested may not be all of them: a name that would have told where the tests took their code from "
                + "may be among what was left out. Have the step print less (a quieter verbosity, a report file for the tests) and what it prints can be read whole.");
        else if (build.Loose?.Any(i => i.Item.Length == 0 && i.Pattern == Unread) == true)
            loaded = OriginFact.NotShown("Something that says what the copy's builds are made of wasn't read for certain (a build file, a solution, a file or folder a command names, or a name written in a way that isn't worked out): "
                + "a build may then put any file where a project's own build is expected, so nothing that was loaded is held to be what the copy's projects compile to, whatever the work changed.");
        else if (seen.Count == 0)
            loaded = OriginFact.NotShown(processes.Count == 0
                ? tested.Count > 0 && tested.All(t => OriginPaths.Inside(t, build.Folder, windows))
                    ? "The runner names a test file inside the copy, and no process said what it loaded: where a test file is doesn't say which application assembly it used."
                    : "No process said what it loaded."
                : "None of the processes that said what they loaded had loaded a test assembly.");
        else if (unread.Count > 0)
            loaded = OriginFact.NotShown($"The test process loaded {unread[0].Path}, which couldn't be read afterwards to compare with the build.");
        else if (counted.Count == 0)
            loaded = OriginFact.NotShown($"{(processes.Count == 1 ? "One process" : $"{processes.Count} processes")} said what {(processes.Count == 1 ? "it" : "they")} loaded, and none of them had loaded a test project's build as the copy built it "
                + "(a project whose file declares it one, or whose output the runner named and no other project's): which process ran the tests isn't known, so nothing that was loaded is known to be what the tests used."
                + (build.Assemblies.FirstOrDefault(a => !Evidence(a) && (a.Test || tested.Any(t => a.Name.Equals(OriginPaths.NameOf(t), StringComparison.OrdinalIgnoreCase)))) is { } t
                    ? $" No build of {t.Name} is counted as one: {t.Uncertain}, so a build may put that file where the project's own build is expected. Run the tests by their project, and give that file or the assembly another name." : ""));
        else if (apart != null)
            loaded = OriginFact.NotShown($"Another process of the step loaded {apart.Path} ({Short(apart.Hash)}), which isn't what the copy built under that name"
                + (Owners(OriginPaths.NameOf(apart.Path)).FirstOrDefault(b => b.Hashes.Count > 0) is { } built ? $" ({Short(built.Hashes[0])})" : "")
                + ". It loaded no test file, and what part it had in the tests isn't known (a program the tests start runs the code they exercise): what the test process itself loaded doesn't settle which code the tests ran on.");
        else if (unloaded.FirstOrDefault(a => !Evidence(a)) is { } doubted)
            loaded = OriginFact.NotShown($"The work changed {Project(doubted)}, and {doubted.Uncertain}: a build may put that file where the project's own build is expected, "
                + "so nothing loaded under that name is known to be what the project compiles to. Give that file or the assembly another name and the build can be told apart.");
        else if (doubtful.Of is { } unsure)
            loaded = OriginFact.NotShown($"The test process loaded {doubtful.Path}, and {unsure.Uncertain}: a build may put that file where the project's own build is expected, "
                + $"so what the tests ran on under the name {unsure.Name} isn't known to be what the copy's project compiles to. Give that file or the assembly another name and the build can be told apart.");
        // A file the runner said it tested that is outside the copy: whatever was loaded, what it tested isn't the copy's tests.
        else if (tested.FirstOrDefault(file => !OriginPaths.Inside(file, build.Folder, windows)) is { } elsewhere)
            loaded = OriginFact.NotShown($"The runner said it tested {elsewhere}, which is outside the copy LlamaTree gave it: what it tested there isn't this candidate's tests, whatever its processes loaded. "
                + "Change the command so that it tests the folder it runs in.");
        // Every file the runner said it tested has to be seen: loaded, as the build of the one project that builds it and
        // no other (a copy of it elsewhere with the same contents is that build). One that isn't may have run in a
        // process that left nothing to read, on anything: another test file's good loads don't stand in for it.
        else if (tested.FirstOrDefault(file => RanAs(file) == null) is { } unseen)
            loaded = OriginFact.NotShown($"The runner said it tested {unseen}, and no process was seen that loaded it as the build of the one project in the copy that builds it: "
                + "what its tests ran on isn't known, so the step's tests aren't all held to have run on the copy's build.");
        else if (processes.FirstOrDefault(p => p.Partial) is { } partial)
            loaded = OriginFact.NotShown($"What the process that wrote {partial.Process} loaded couldn't be read, or not all of it: a file it loaded that isn't the copy's build may be among what wasn't read.");
        else if (confused != null)
            loaded = OriginFact.NotShown($"A process of the tests loaded, or the runner named, {confused}. Which file the tests used under that name isn't known, so they aren't held to have run on the copy's build.");
        else if (good.Count == 0)
            loaded = OriginFact.NotShown($"The test process loaded none of {string.Join(", ", under.Order(StringComparer.Ordinal))}: its tests ran without the code they are there to test.");
        // The copy's build of something was loaded. That shows the tests used the work only where what was loaded is
        // what the work changed: a helper the tests lean on, loaded as built, says nothing of an application they never loaded.
        else if (work is { Paths: null })
            loaded = OriginFact.NotShown($"The test process loaded {string.Join(", ", good.Select(m => m.Name).Distinct())} as the copy built it, and Git couldn't give what the work changed, so nothing shows that this is the code the work changed.");
        else if (unloaded.Count > 0)
            loaded = OriginFact.NotShown($"The work changed {string.Join(", ", unloaded.Select(Project))}, and the test process loaded {string.Join(", ", good.Select(m => m.Name).Distinct())} and not {string.Join(", ", unloaded.Select(a => a.Name))} as the copy built it: "
                + "its tests ran without the code the work changed.");
        else if (unplaced is { } nobodys)
            loaded = OriginFact.NotShown(nobodys.Inside
                ? $"The work changed {nobodys.Path}, and a file that isn't one project's own, or an item that couldn't be read, may have it built into other projects than the one whose folder it is in, "
                    + "so which assemblies it is built into isn't known, nor whether the test process loaded them."
                : $"The work changed {nobodys.Path}, which is in no project's folder in the copy"
                    + (nobodys.Open ? ", and a file that isn't one project's own, or an item that couldn't be read, may have it built into projects that can't be told" : "")
                    + ", so which assembly it is built into isn't known, nor whether the test process loaded it.");
        else
        {
            var copies = good.Count(m => !m.InCopy);
            loaded = OriginFact.Shown($"The test process loaded {string.Join(", ", good.Select(m => $"{m.Name} ({Short(m.Hash)})").Distinct())}, the same contents as the build in the copy"
                + (copies > 0 ? $"; {(copies == good.Count ? "from" : "some from")} a copy of it elsewhere ({good.First(m => !m.InCopy).Path}), which is the same code." : ".")
                + (work == null ? "" : changedHere.Count > 0 ? $" That is every application project the work changed ({string.Join(", ", changedHere.Select(a => a.Folder is { Length: > 0 } at ? at : a.Name))})."
                    : app.Count > 0 ? " The work changed no file of an application project in the copy, so this shows that its tests ran on the copy's build, and no more." : ""));
        }
        // Every project in the copy is a test project: what was matched to the copy's build is the tests themselves.
        // The code they are there to test may be none of the copy's (a package, another repository's build), and a
        // test assembly doesn't say which application assembly it used: shown as loaded, and never called strict.
        var limit = app.Count == 0 && loaded.State == OriginState.Shown
            ? $"Every project in the copy is a test project ({string.Join(", ", under.Order(StringComparer.Ordinal))}): the tests themselves are the copy's build, and whatever application code they test isn't a project of the copy, so it was matched to no build."
            : null;
        return new StepOrigin(step, "dotnet", false, buildFact, tests, loaded, StepOrigin.NoBehaviour, seen, Limit: limit);
    }

    /// <summary>
    /// Runs <paramref name="step"/> in <paramref name="folder"/> as a check is run, with the loading of assemblies
    /// traced into <paramref name="traceFolder"/> (made here; outside the copy), and gives what it printed and the
    /// step's origin. The traces are removed afterwards.
    /// </summary>
    public static async Task<(ProcessRan Ran, StepOrigin Origin)> ObserveAsync(CheckStep step, int index, string folder, string traceFolder, Func<string, bool>? tracked = null, CancellationToken ct = default, WorkChanged? work = null, IReadOnlyDictionary<string, string>? parent = null, Func<string, string>? real = null)
    {
        Directory.CreateDirectory(traceFolder);
        try
        {
            // What the step runs with, made once: it is started with it, and what reads its builds is given it.
            var all = CheckRunner.StepEnvironment(parent, traceFolder);
            var ran = await KeptProcess.RunWithAsync(step.Executable, step.Arguments, folder, all, step.TimeoutSeconds, ct);
            var executed = ran.Missing || ran.TimedOut ? null : TestReports.Read(step, ran.Output, folder, null, null, ran.Truncated).Executed;
            var build = Manifest(folder, tracked, given: Given(step, environment: all), real: real);
            var (tested, read) = TestReports.Named(ran.Output);
            var loads = Loads(traceFolder, [.. build.Assemblies.Select(a => a.Name), .. tested.Select(OriginPaths.NameOf)]);
            return (ran, Decide(index, build, loads, tested, executed, work: work, cut: ran.Truncated || ran.TimedOut || ran.Missing || !read));
        }
        finally
        {
            try { Directory.Delete(traceFolder, recursive: true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }
}

// ---------------------------------------------------------------- Python and Node: where the application module resolves from (preview)

/// <summary>A command that asks an interpreter where it finds a module.</summary>
/// <param name="Kind">"python" or "node".</param>
internal sealed record ProbeCommand(string Kind, string Executable, IReadOnlyList<string> Arguments);

/// <summary>
/// For Python and Node, a preview: a short script run by the same interpreter as the step, from the same folder, that
/// says where the application's module is found from. It is held against the copy's folder.
/// </summary>
/// <remarks>
/// A preview because it asks a second process what the first would have found, and doesn't watch the tests load it: a
/// test runner that changes the search path itself (a conftest, a loader, a transform) can find the module somewhere
/// else than this says. Its result is marked as a preview wherever it is kept and is never called strict. The script
/// doesn't run the module: Python is asked for the module's place without importing it (packages above it are
/// imported, as Python must), and Node only resolves the name.
/// </remarks>
internal static class ModuleProbe
{
    /// <summary>The line the scripts print their answer on.</summary>
    public const string Marker = "LLAMATREE-ORIGIN ";

    public const string PythonScript =
        "import importlib.util, json, sys\n" +
        "out = {'module': sys.argv[1], 'file': None, 'python': sys.executable, 'error': None}\n" +
        "try:\n" +
        "    spec = importlib.util.find_spec(sys.argv[1])\n" +
        "    out['file'] = spec.origin if spec is not None and spec.has_location else None\n" +
        "    out['error'] = None if spec is not None else 'not found'\n" +
        "except Exception as e:\n" +
        "    out['error'] = type(e).__name__ + ': ' + str(e)\n" +
        "print('" + Marker + "' + json.dumps(out))\n";

    public const string NodeScript =
        "import { createRequire } from 'node:module'; import { pathToFileURL, fileURLToPath } from 'node:url'; import { realpathSync, existsSync } from 'node:fs';" +
        "const spec = process.argv[process.argv.length - 1]; const out = { module: spec, node: process.execPath, cjs: null, esm: null, errors: [] };" +
        "const real = p => { try { return realpathSync(p); } catch { return p; } };" +
        "try { out.cjs = real(createRequire(pathToFileURL(process.cwd() + '/')).resolve(spec)); } catch (e) { out.errors.push('require: ' + (e.code || e.message)); }" +
        // A name that begins with "./" resolves to a place whether or not a file is there: only a file that exists is one found.
        "try { const u = import.meta.resolve(spec); if (!u.startsWith('file:')) out.esm = u; else if (existsSync(fileURLToPath(u))) out.esm = real(fileURLToPath(u)); else out.errors.push('import: no file at ' + fileURLToPath(u)); }" +
        " catch (e) { out.errors.push('import: ' + (e.code || e.message)); }" +
        "console.log('" + Marker + "' + JSON.stringify(out));";

    /// <summary>
    /// The command that asks <paramref name="step"/>'s own interpreter where <paramref name="module"/> is found: the
    /// same program, with the same words before the interpreter where a tool starts it ("uv run"). Null when the
    /// step's interpreter can't be told from its command (a console script such as "pytest" names none).
    /// </summary>
    public static ProbeCommand? For(CheckStep step, string module)
    {
        var program = Path.GetFileNameWithoutExtension(step.Executable).ToLowerInvariant();
        string? Arg(int i) => step.Arguments.Count > i ? step.Arguments[i] : null;
        switch (program)
        {
            case "python" or "python3":
                return new ProbeCommand("python", step.Executable, ["-c", PythonScript, module]);
            case "py":
                // The launcher's own choice of version comes first ("py -3.12 -m pytest").
                return new ProbeCommand("python", step.Executable, [.. step.Arguments.TakeWhile(a => a.Length > 1 && a[0] == '-' && char.IsDigit(a[1])), "-c", PythonScript, module]);
            case "uv" or "poetry" or "pipenv" or "hatch" when Arg(0) == "run":
                return new ProbeCommand("python", step.Executable, ["run", "python", "-c", PythonScript, module]);
            case "node":
                return new ProbeCommand("node", step.Executable, ["--input-type=module", "-e", NodeScript, module]);
            case "npm" or "npx" or "pnpm" or "yarn" or "jest" or "vitest" or "mocha":
                // These start the node that is first on the path, as this does.
                return new ProbeCommand("node", "node", ["--input-type=module", "-e", NodeScript, module]);
            default:
                return null;
        }
    }

    /// <summary>Runs <paramref name="probe"/> in <paramref name="folder"/>, as the step is run, and gives what it printed.</summary>
    public static Task<ProcessRan> RunAsync(ProbeCommand probe, string folder, CancellationToken ct = default) =>
        KeptProcess.RunAsync(probe.Executable, probe.Arguments, folder, null, 60, ct);

    /// <summary>
    /// The origin of a step from what its interpreter's probe printed (<paramref name="output"/>), held against the
    /// copy at <paramref name="folder"/>. Always a preview. Nothing here touches a disk or a process.
    /// </summary>
    public static StepOrigin Decide(int step, string kind, string output, string folder, int? executed, bool? windows = null)
    {
        var tests = executed > 0 ? OriginFact.Shown($"{executed} test{(executed == 1 ? "" : "s")} ran.") : OriginFact.NotShown(executed == 0 ? "No test ran." : "Nothing says any test ran.");
        var build = OriginFact.NotApplicable(kind == "python" ? "Python runs from source: nothing is built." : "Node runs from source: nothing is built here.");
        StepOrigin With(OriginFact loaded, List<ModuleSeen>? modules = null) => new(step, kind, true, build, tests, loaded, StepOrigin.NoBehaviour, modules);

        var line = output.Split('\n').Select(l => l.TrimEnd('\r')).LastOrDefault(l => l.StartsWith(Marker, StringComparison.Ordinal));
        if (line == null) return With(OriginFact.NotShown("The interpreter didn't say where it finds the module."));
        string? module, error = null;
        var places = new List<(string How, string Path)>();
        try
        {
            using var doc = JsonDocument.Parse(line[Marker.Length..]);
            var root = doc.RootElement;
            string? Text(string name) => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            module = Text("module");
            if (kind == "python")
            {
                if (Text("file") is { } file) places.Add(("imports", file));
                error = Text("error");
            }
            else
            {
                if (Text("cjs") is { } cjs) places.Add(("require", cjs));
                if (Text("esm") is { } esm) places.Add(("import", esm));
                if (root.TryGetProperty("errors", out var errors) && errors.ValueKind == JsonValueKind.Array) error = string.Join("; ", errors.EnumerateArray().Select(e => e.ToString()));
            }
        }
        catch (JsonException) { return With(OriginFact.NotShown("What the interpreter said about the module couldn't be read.")); }

        // Only a file can be inside or outside the copy: a module built into the interpreter ("node:fs") is neither.
        var files = places.Where(p => p.Path.StartsWith('/') || p.Path.StartsWith(@"\\", StringComparison.Ordinal) || (p.Path.Length > 2 && char.IsAsciiLetter(p.Path[0]) && p.Path[1] == ':' && p.Path[2] is '\\' or '/')).ToList();
        var seen = files.Select(p => new ModuleSeen(module ?? "", p.Path, null, OriginPaths.Inside(p.Path, folder, windows), false)).Distinct().ToList();
        if (seen.FirstOrDefault(m => !m.InCopy) is { } outside)
            return With(OriginFact.Contradicted($"{module} is found at {outside.Path}, which is outside the copy LlamaTree gave the step: its tests would use that, and not the candidate."), seen);
        if (seen.Count == 0)
            return With(OriginFact.NotShown($"{module} isn't found as a file from the folder the step runs in{(string.IsNullOrEmpty(error) ? "" : $" ({error})")}."));
        return With(OriginFact.Shown($"{module} is found at {string.Join(" and ", seen.Select(m => m.Path).Distinct())}, inside the copy LlamaTree gave the step"
            + (kind == "node" && files.Count < 2 && !string.IsNullOrEmpty(error) ? $" (one way of loading it didn't find it: {error})." : ".")), seen);
    }
}

// ---------------------------------------------------------------- which file to break

/// <summary>How one path differs between the starting commit and the candidate.</summary>
/// <param name="Kind">Git's letter: "A" added, "M" changed, "D" deleted, "R" renamed.</param>
/// <param name="From">For a rename: the name it had.</param>
/// <param name="SameContent">For a rename: whether the contents are the same to the byte.</param>
internal sealed record ChangedPath(string Path, string Kind, string? From = null, bool SameContent = false);

/// <summary>A source file in the candidate, and its size.</summary>
internal sealed record SourceFile(string Path, long Size);

/// <summary>What the work changed, by kind (<see cref="ProbeChoice.Plan"/>).</summary>
internal static class WorkKind
{
    public const string Source = "source", TestOnly = "test-only", DeletionOnly = "deletion-only", RenameOnly = "rename-only", SettingsOnly = "settings-only",
        DocumentationOnly = "documentation-only", DataOnly = "data-only", Nothing = "nothing";
}

/// <summary>Which files to break in a copy, in order, for a change of one kind, and what that kind of change comes to.</summary>
/// <param name="Work">A <see cref="WorkKind"/>.</param>
/// <param name="Files">The files to try, the first first; never more than the bound.</param>
/// <param name="OwnOnly">Whether only the work's own files may be tried: noticing any other file doesn't make up for not noticing these.</param>
/// <param name="Outcome">What is done for this kind of change, and why, as sentences.</param>
internal sealed record ProbePlan(string Work, IReadOnlyList<string> Files, bool OwnOnly, string Outcome);

/// <summary>
/// Chooses the file to break in a copy to see whether a step's tests read it. Decided from the paths the work changed
/// and how, what breaking a file on the starting commit showed, the source files there are, and a bound; nothing here
/// touches a disk.
/// </summary>
internal static class ProbeChoice
{
    /// <summary>The most files tried for one candidate, when the caller gives no other bound: each is a full go at the checks.</summary>
    public const int Bound = 3;

    private static readonly HashSet<string> SourceEndings = new(StringComparer.OrdinalIgnoreCase)
    {
        ".cs", ".fs", ".vb", ".py", ".js", ".jsx", ".ts", ".tsx", ".mjs", ".go", ".rs", ".java", ".kt", ".scala", ".c", ".cc", ".cpp", ".h", ".hpp", ".m", ".swift", ".rb", ".php", ".dart", ".ex", ".exs",
    };

    private static string Name(string path) => path[(path.LastIndexOf('/') + 1)..];
    private static string Ending(string path) => Name(path) is var n && n.LastIndexOf('.') is > 0 and var dot ? n[dot..].ToLowerInvariant() : "";

    /// <summary>
    /// Whether <paramref name="path"/> is a test, by a word of its name or of a folder above it: "test", "tests",
    /// "testing", "spec" or "specs", as a word of its own however the name joins its words ("BookingTests.cs",
    /// "test_booking.py", "booking.spec.ts", "XMLTests.cs", "tests/"), or written together with another as test code
    /// is ("testdata", "conftest.py", "unittests"). Letters inside another word say nothing: "LatestRates.cs",
    /// "Inspector.cs" and "Contest" are no tests. The one place that says so: <see cref="CandidateBuilder"/> asks here.
    /// </summary>
    public static bool IsTest(string path)
    {
        for (var at = 0; at < path.Length;)
        {
            if (!char.IsLetterOrDigit(path[at])) { at++; continue; }
            var end = at + 1;
            while (end < path.Length && char.IsLetterOrDigit(path[end]) && !WordStarts(path, end)) end++;
            if (IsTestWord(path[at..end].ToLowerInvariant())) return true;
            at = end;
        }
        return false;
    }

    // A word starts where a digit meets a letter, and at a capital that follows a small letter or begins a word after capitals ("BookingTests", "XMLTests", "UnitTest1").
    private static bool WordStarts(string path, int at) => char.IsDigit(path[at]) != char.IsDigit(path[at - 1])
        || (char.IsUpper(path[at]) && (char.IsLower(path[at - 1]) || (at + 1 < path.Length && char.IsLower(path[at + 1]))));

    private static readonly string[] BeforeTest = ["unit", "conf", "doc", "py", "vi", "nose", "self", "sub", "smoke", "load", "perf", "func", "integration", "regression", "acceptance", "system", "api", "ui"];
    private static readonly string[] NotTest = ["testimon", "testif", "testam", "testat", "testos", "testic", "testy"];

    private static bool IsTestWord(string word)
    {
        if (word is "test" or "tests" or "testing" or "spec" or "specs") return true;
        // Written together with another word: "test" first ("testdata", "testutils"), unless it only begins another word ("testimonials"); or last, after a word tests are named with ("conftest", "unittests").
        if (word.StartsWith("test", StringComparison.Ordinal)) return !NotTest.Any(n => word.StartsWith(n, StringComparison.Ordinal));
        var stem = word.EndsWith("tests", StringComparison.Ordinal) ? word[..^5] : word.EndsWith("test", StringComparison.Ordinal) ? word[..^4] : null;
        return stem != null && BeforeTest.Contains(stem);
    }

    public static bool IsSource(string path) => SourceEndings.Contains(Ending(path));

    private static readonly string[] DocumentNames = ["README", "LICENSE", "CHANGELOG", "NOTICE"];

    private static bool IsDocumentEnding(string ending) => ending is ".md" or ".markdown" or ".rst" or ".adoc" or ".txt" or ".pdf" or ".png" or ".jpg" or ".jpeg" or ".gif" or ".svg";

    /// <summary>
    /// Whether <paramref name="path"/>'s ending is one a program or its build is written in: the source endings, the
    /// endings <see cref="IsSettings"/> goes by, and the other files a .NET project builds from. A file with one is
    /// never documentation, whatever it is called and wherever it is.
    /// </summary>
    private static bool BuiltFrom(string path) => IsSource(path) || IsSettingsEnding(Ending(path)) || DotNetOrigin.SharedBuildFile(path)
        || Ending(path) is ".proj" or ".resx" or ".xaml" or ".axaml" or ".razor" or ".cshtml" or ".vbhtml" or ".config" or ".snk" or ".ruleset" or ".sql" or ".proto";

    /// <summary>
    /// Whether <paramref name="path"/> is something written for people to read: breaking it shows nothing of any test,
    /// and it is no code of any project. By a documentation ending; by being named exactly README, LICENSE, CHANGELOG
    /// or NOTICE, with no ending or a documentation one; or by being under docs/ or doc/. Never a file a program or
    /// its build is written in (<see cref="BuiltFrom"/>): LicenseValidator.cs is source, and so is docs/samples/Program.cs.
    /// </summary>
    public static bool IsDocumentation(string path)
    {
        if (BuiltFrom(path)) return false;
        var (name, ending) = (Name(path), Ending(path));
        if (IsDocumentEnding(ending)) return true;
        return (ending.Length == 0 && DocumentNames.Contains(name, StringComparer.OrdinalIgnoreCase))
            || path.StartsWith("docs/", StringComparison.OrdinalIgnoreCase) || path.StartsWith("doc/", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Whether <paramref name="path"/> is prose and nothing else: a Markdown-type file (.md, .markdown, .rst, .adoc),
    /// or one named exactly README, LICENSE, CHANGELOG or NOTICE with no ending. The part of
    /// <see cref="IsDocumentation"/> that stays documentation inside a project's folder, where a text file or a
    /// picture can be a resource the application embeds or reads.
    /// </summary>
    public static bool IsProse(string path) => !BuiltFrom(path)
        && (Ending(path) is ".md" or ".markdown" or ".rst" or ".adoc" || (Ending(path).Length == 0 && DocumentNames.Contains(Name(path), StringComparer.OrdinalIgnoreCase)));

    /// <summary>
    /// Whether <paramref name="path"/> says how a project is built or run. Breaking one stops most commands before a
    /// test is reached, which shows that the command read the copy and nothing about where its tests found their
    /// code: never broken as a probe.
    /// </summary>
    public static bool IsSettings(string path)
    {
        var name = Name(path);
        return name.StartsWith('.') || name.Contains("config", StringComparison.OrdinalIgnoreCase) || name.Contains("lock", StringComparison.OrdinalIgnoreCase)
            || name.Equals("Makefile", StringComparison.OrdinalIgnoreCase) || name.Equals("justfile", StringComparison.OrdinalIgnoreCase) || name.StartsWith("Dockerfile", StringComparison.OrdinalIgnoreCase)
            || IsSettingsEnding(Ending(path));
    }

    private static bool IsSettingsEnding(string ending) => ending is ".json" or ".toml" or ".ini" or ".cfg" or ".yml" or ".yaml" or ".xml" or ".props" or ".targets" or ".sln" or ".slnx" or ".gradle" or ".mk" or ".cmake" or ".lock" or ".mod" or ".sum"
        or ".csproj" or ".fsproj" or ".vbproj" or ".cmd" or ".bat" or ".sh" or ".ps1";

    /// <summary>The name a test file and the file it tests would share: "BookingTests.cs", "test_booking.py" and "booking.spec.ts" all give "booking".</summary>
    private static string Stem(string path)
    {
        var n = Name(path);
        n = (n.IndexOf('.') is > 0 and var dot ? n[..dot] : n).ToLowerInvariant();
        foreach (var word in new[] { "tests", "test", "specs", "spec" }) n = n.Replace(word, "");
        return n.Trim('_', '-');
    }

    /// <summary>
    /// The plan for one candidate.
    /// </summary>
    /// <param name="changed">Every path that differs from the starting commit, with how.</param>
    /// <param name="baseline">Each file broken on the starting commit (or an earlier candidate) and whether the step's tests noticed.</param>
    /// <param name="sources">The source files in the candidate that aren't tests.</param>
    /// <param name="bound">The most files to try.</param>
    public static ProbePlan Plan(IReadOnlyList<ChangedPath> changed, IReadOnlyList<ProbeTried> baseline, IReadOnlyList<SourceFile> sources, int bound = Bound)
    {
        bound = Math.Max(1, bound);
        var gone = changed.Where(c => c.Kind == "D").Select(c => c.Path).Concat(changed.Where(c => c.Kind == "R" && c.From != null).Select(c => c.From!)).ToHashSet(StringComparer.Ordinal);
        var there = changed.Where(c => c.Kind != "D").ToList();
        bool Rewritten(ChangedPath c) => c.Kind is "A" or "M" || (c.Kind == "R" && !c.SameContent);

        // Files the work left alone that are likely to matter to the tests, the likeliest first: one whose breaking
        // changed how the tests came out before; one that stopped the command before its tests; a source file named
        // as a changed test is; then the largest. One the tests were seen not to notice isn't tried again.
        List<string> Relevant(int most)
        {
            var present = sources.Select(s => s.Path).ToHashSet(StringComparer.Ordinal);
            bool Can(string f) => !gone.Contains(f) && (present.Count == 0 || present.Contains(f)) && !IsSettings(f);
            var ignored = baseline.Where(b => b.Noticed == false).Select(b => b.File).ToHashSet(StringComparer.Ordinal);
            var stems = there.Where(c => IsTest(c.Path)).Select(c => Stem(c.Path)).Where(s => s.Length >= 3).ToList();
            var order = baseline.Where(b => b.Noticed == true && !b.BeforeTests).Select(b => b.File)
                .Concat(baseline.Where(b => b.Noticed == true && b.BeforeTests).Select(b => b.File))
                .Concat(sources.Where(s => stems.Any(stem => Stem(s.Path) == stem)).OrderBy(s => s.Path, StringComparer.Ordinal).Select(s => s.Path))
                .Concat(sources.OrderByDescending(s => s.Size).ThenBy(s => s.Path, StringComparer.Ordinal).Select(s => s.Path));
            return [.. order.Where(f => Can(f) && !ignored.Contains(f) && !changed.Any(c => c.Path == f)).Distinct().Take(most)];
        }

        if (changed.Count == 0)
            return new ProbePlan(WorkKind.Nothing, Relevant(1), false, "Nothing differs from the starting commit. One file the checks were seen to cover there is tried, to see that they read this copy.");

        // 1. The work changed code: only its own files are tried, as before.
        var own = there.Where(c => Rewritten(c) && IsSource(c.Path) && !IsTest(c.Path)).Select(c => c.Path).Order(StringComparer.Ordinal).ToList();
        if (own.Count > 0)
            return new ProbePlan(WorkKind.Source, [.. own.Take(bound)], true,
                "The work changed source code, so only files it changed are tried. A step that doesn't notice the work's own code isn't shown to test the work by noticing a file the work left alone, so none such is tried to make up for it.");

        // 2. Nothing of the work is left to break.
        if (there.Count == 0)
            return new ProbePlan(WorkKind.DeletionOnly, Relevant(bound), false,
                "The work only deleted files: none of it is left to break. A file the checks were seen to cover is tried instead, to see that they read this copy; that the deleted files are gone from it is Git's to say, and the checks ran without them.");

        // 3. Files moved and nothing in them changed: the moved code is the work's own, under its new name.
        if (there.All(c => c.Kind == "R" && c.SameContent))
        {
            var moved = there.Where(c => IsSource(c.Path) && !IsTest(c.Path)).Select(c => c.Path).Order(StringComparer.Ordinal).Take(bound).ToList();
            return moved.Count > 0
                ? new ProbePlan(WorkKind.RenameOnly, moved, true, "The work only renamed files. A renamed source file is tried under its new name: tests that still find the code under the old name aren't reading this copy.")
                : new ProbePlan(WorkKind.RenameOnly, Relevant(bound), false, "The work only renamed files, none of them source code that isn't a test. A file the checks were seen to cover is tried instead.");
        }

        // 4. Written for people only.
        if (there.All(c => IsDocumentation(c.Path)))
            return new ProbePlan(WorkKind.DocumentationOnly, Relevant(1), false,
                "The work only changed documentation, which no test loads: breaking it would show nothing. One file the checks were seen to cover is tried, to see that they read this copy.");

        // 5. How the project is built or run, and nothing else (documentation beside it aside).
        if (there.All(c => IsSettings(c.Path) || IsDocumentation(c.Path)))
            return new ProbePlan(WorkKind.SettingsOnly, Relevant(bound), false,
                "The work only changed settings. A settings file is never broken: that stops a command before its tests and shows nothing of them. A file the checks were seen to cover is tried instead, "
                + "and the changed settings themselves are flagged for the person to look at where they are a test runner's.");

        // 6. Tests, and nothing they test.
        if (there.Any(c => IsTest(c.Path)) && there.All(c => IsTest(c.Path) || IsSettings(c.Path) || IsDocumentation(c.Path)))
            return new ProbePlan(WorkKind.TestOnly, Relevant(bound), false,
                "The work only changed tests. A file the starting commit showed the tests cover is tried first, then a few that are likely to matter (named as a changed test is, then by size), and each one tried is recorded. "
                + "A file the tests were seen not to notice there isn't taken as a sign of anything here.");

        // 7. Something else the checks may read (data), that isn't code.
        var data = there.Where(c => Rewritten(c) && !IsSettings(c.Path) && !IsDocumentation(c.Path) && !IsTest(c.Path)).Select(c => c.Path).Order(StringComparer.Ordinal).ToList();
        return new ProbePlan(WorkKind.DataOnly, [.. data.Take(1), .. Relevant(Math.Max(1, bound - Math.Min(1, data.Count)))], false,
            "The work changed files that aren't source code, tests, settings or documentation. One of them is tried first (checks read data too), then a file the checks were seen to cover.");
    }

    /// <summary>
    /// The next file of <paramref name="plan"/> to break, given what was <paramref name="tried"/> for the step so far;
    /// null when there is no more to learn: a file's breaking changed how the tests came out, or every file was tried.
    /// </summary>
    public static string? Next(ProbePlan plan, IReadOnlyList<ProbeTried> tried) =>
        tried.Any(t => t.Noticed == true && !t.BeforeTests) ? null : plan.Files.FirstOrDefault(f => tried.All(t => t.File != f));
}

// ---------------------------------------------------------------- a process, run as a check is

/// <summary>What a process came to.</summary>
/// <param name="Missing">The program isn't installed, or isn't on the path.</param>
/// <param name="Truncated">Whether part of what it printed was dropped or shortened for length.</param>
internal sealed record ProcessRan(int ExitCode, string Output, bool TimedOut = false, bool Missing = false, bool Truncated = false, long DurationMs = 0);

/// <summary>
/// Starts a program as <see cref="CheckRunner"/> starts a step: directly with its arguments, without the variables
/// agents' sign-ins live in (<see cref="CheckRunner.Withheld"/>), its two outputs kept together within the same
/// limits, nothing to answer on its input, and stopped with everything it started when its time is up.
/// </summary>
internal static class KeptProcess
{
    public static Task<ProcessRan> RunAsync(string executable, IReadOnlyList<string> arguments, string folder, IReadOnlyDictionary<string, string>? environment, int timeoutSeconds, CancellationToken ct = default)
        => RunWithAsync(executable, arguments, folder, CheckRunner.StepEnvironment(extra: environment), timeoutSeconds, ct);

    /// <summary>The same, with <paramref name="all"/> as everything the program runs with (<see cref="CheckRunner.StepEnvironment"/>).</summary>
    public static async Task<ProcessRan> RunWithAsync(string executable, IReadOnlyList<string> arguments, string folder, IReadOnlyDictionary<string, string> all, int timeoutSeconds, CancellationToken ct = default)
    {
        var psi = new ProcessStartInfo(executable)
        {
            WorkingDirectory = folder, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true,
            UseShellExecute = false, CreateNoWindow = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var a in arguments) psi.ArgumentList.Add(a);
        CheckRunner.Start(psi, all);

        var started = Stopwatch.GetTimestamp();
        long Took() => (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        using var process = new Process { StartInfo = psi };
        var output = new CheckRunner.Kept();
        process.OutputDataReceived += (_, e) => output.Add(e.Data);
        process.ErrorDataReceived += (_, e) => output.Add(e.Data);
        try
        {
            process.Start();
        }
        catch (Win32Exception ex)
        {
            return new ProcessRan(-1, ex.Message + "\n", Missing: true);
        }
        process.StandardInput.Close();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(Math.Max(1, timeoutSeconds)));
        try
        {
            await process.WaitForExitAsync(limit.Token);
            return new ProcessRan(process.ExitCode, output.ToString(), Truncated: output.Dropped || output.Clipped, DurationMs: Took());
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { } catch (Win32Exception) { }
            try { await process.WaitForExitAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10), CancellationToken.None); } catch (TimeoutException) { }
            ct.ThrowIfCancellationRequested();
            return new ProcessRan(-1, output.ToString(), TimedOut: true, Truncated: output.Dropped || output.Clipped, DurationMs: Took());
        }
    }
}

/// <summary>
/// How a text that may name a file is read wherever a name is looked for (a build file's text, an argument of a
/// command line, a name the commit holds, a module a process loaded, a file the runner named): as written, and as
/// MSBuild reads its own escaping ("%2E" is "."), taken off again while it changes anything, each a spelling; and
/// without regard to case. No place looks at one spelling only.
/// </summary>
internal static class OriginNames
{
    /// <summary>The text as written, and each further reading of "%XX" in it (four at most).</summary>
    public static IReadOnlyList<string> Spellings(string text)
    {
        var all = new List<string> { text };
        for (var round = 0; round < 4 && all[^1].Contains('%'); round++)
        {
            var meant = Regex.Replace(all[^1], "%([0-9A-Fa-f]{2})", m => ((char)Convert.ToInt32(m.Groups[1].Value, 16)).ToString(), RegexOptions.CultureInvariant);
            if (meant == all[^1]) break;
            all.Add(meant);
        }
        return all;
    }

    /// <summary>Whether the text has MSBuild's escaping in it at all ("%" and two hexadecimal digits).</summary>
    public static bool Escaped(string text) => text.Contains('%') && Regex.IsMatch(text, "%[0-9A-Fa-f]{2}", RegexOptions.CultureInvariant);

    /// <summary>
    /// Whether taking the escaping off came to an end within the readings <see cref="Spellings"/> makes: where it
    /// didn't, what the text comes to isn't known, and whoever asks leaves everything in doubt. Two settled texts are
    /// the same name exactly when what they come to is, so <see cref="Same"/> among settled texts is one relation.
    /// </summary>
    public static bool Settled(string text) => !text.Contains('%') || !Escaped(Spellings(text)[^1]);

    /// <summary>Whether <paramref name="name"/> is written anywhere in <paramref name="text"/>, in any spelling of the text.</summary>
    public static bool Holds(string text, string name) => (text.Contains('%') ? Spellings(text) : [text]).Any(s => s.Contains(name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Whether two names may be taken for one another: some spelling of one is some spelling of the other, but for case.</summary>
    public static bool Same(string one, string other) => !one.Contains('%') && !other.Contains('%') ? one.Equals(other, StringComparison.OrdinalIgnoreCase)
        : Spellings(one).Any(a => Spellings(other).Any(b => a.Equals(b, StringComparison.OrdinalIgnoreCase)));
}
