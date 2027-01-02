namespace LlamaTree.Teams.Engineering;

/// <summary>
/// How many writers a run has at work at once, as the person chose when it started. It bounds only that: the checks,
/// the reviews, the hand-in and what the result is called are the same in every mode, and nothing that decides those
/// reads it.
/// </summary>
internal static class RunMode
{
    /// <summary>One writer to begin with; more only where the plan's ready tasks change different files, sessions are free and a saving was measured. This LlamaTree measures none, so it is one writer.</summary>
    public const string Auto = "auto";
    /// <summary>One writer at a time, whatever the plan.</summary>
    public const string One = "one";
    /// <summary>As many writers as the limits allow. What a run kept before there were modes is, with the limits it has.</summary>
    public const string Team = "team";

    /// <summary>The mode a run is in: what it keeps, and <see cref="Team"/> for one that keeps none or something this LlamaTree doesn't know.</summary>
    public static string Of(string? kept) => kept is Auto or One ? kept : Team;

    /// <summary>The mode as the start dialog names it.</summary>
    public static string Name(string? mode) => Of(mode) switch { Auto => "Auto", One => "One writer", _ => "Team" };
}

/// <summary>
/// A task of the plan that changes files and isn't done: its name, where it may write (none: anywhere), the tasks it
/// builds on that aren't accepted yet (<paramref name="WaitsFor"/>), and whether someone has it now.
/// </summary>
internal sealed record OpenTask(string Id, string Title, IReadOnlyList<string> WriteScopes, IReadOnlyList<string> WaitsFor, bool UnderWay = false);

/// <summary>The sessions there are to write with, as the limits and the profile stand at one moment.</summary>
/// <param name="WriterPool">How many sessions may write: the roles that write, added up.</param>
/// <param name="AtOnce">How many of the run's sessions may have a task at the same time.</param>
/// <param name="OthersBusy">How many of the run's sessions that don't write have a task now: they count towards <paramref name="AtOnce"/>.</param>
/// <param name="ProfileMax">How many sessions all of this profile's runs share; null when the run's own limit is the only one.</param>
/// <param name="ProfileBusy">How many of those have work now that isn't this run's writing: other runs' sessions, and this run's reviewers.</param>
/// <param name="Reserve">How many of the profile's sessions writers leave free for the run's reviews.</param>
internal sealed record WriterCapacity(int WriterPool, int AtOnce, int OthersBusy = 0, int? ProfileMax = null, int ProfileBusy = 0, int Reserve = 0);

/// <summary>
/// What was measured of earlier work that shows a further writer saves more than it costs to start, to keep in step
/// and to check, in a sentence for the person. Auto adds a writer only with one (<see cref="WriterMode.Choose"/>).
/// Nothing in this LlamaTree makes one yet: it keeps no history of earlier runs, so a run's Auto never has it.
/// </summary>
internal sealed record MeasuredSaving(string Said);

/// <summary>How many writers may work now, and why, in a sentence for the person.</summary>
/// <param name="Reserve">How many of the profile's sessions are kept from the writers for the run's reviews by this choice (Auto alone keeps any).</param>
internal sealed record WriterChoice(string Mode, int Writers, string Reason, int Reserve = 0);

/// <summary>What a run said of how many writers may work, when it last changed (<see cref="EngineeringRun.ModeChoices"/>).</summary>
internal sealed class ModeChoice
{
    public DateTime At { get; set; }
    public int Writers { get; set; }
    public string Reason { get; set; } = "";
    /// <summary>How many of the profile's sessions were kept from the writers for the run's reviews then.</summary>
    public int Reserve { get; set; }
}

/// <summary>
/// The one rule for how many writers a run has at work at once. It reads only what it is given and decides nothing
/// else: <see cref="EngineeringScheduler"/> asks it before it gives a writing task out, and the same limits, claims and
/// kept sessions apply as ever. Auto adds a writer only where three things hold together: tasks that are ready change
/// different files, sessions are free, and a saving was measured (<see cref="MeasuredSaving"/>). This LlamaTree keeps
/// no history of earlier runs, so no run has a measured saving: its Auto stays at one writer, says which of the three
/// is missing, and leaves Team as the way to ask for more.
/// </summary>
internal static class WriterMode
{
    /// <summary>Said with every choice Auto makes without a measured saving, so it is never read as a measurement.</summary>
    public const string NotMeasured = "Chosen from the plan's shape and the sessions that are free, not from measurements: LlamaTree has no earlier runs to measure a saving from.";

    /// <summary>Why Auto keeps to one writer though more could work at once, and what to choose to have more.</summary>
    public const string NoSaving = "nothing was measured that shows another writer saves more than it costs to start, to keep in step and to check. Auto adds a writer only with such a measurement. To have them written at once, start the run as a Team";

    /// <summary>How many sessions of the profile writers leave free for a run's reviews: one when someone reviews and the profile has more than one, else none.</summary>
    public static int ReserveFor(bool reviews, int? profileMax) => reviews && profileMax is > 1 ? 1 : 0;

    /// <summary>
    /// How many writers may work now under <paramref name="mode"/>. One: one. Team: as many as the writer pool, the
    /// run's own limit and the profile's free sessions allow. Auto: one, and more only for tasks that are ready (they
    /// wait for nobody's unfinished work), change different files from each other, and number at least two, up to the
    /// same limits less what is held back for the reviews, and only where <paramref name="measured"/> says a further
    /// writer was measured to save more than it costs. Without one it is one writer, with what could have worked at
    /// once and why it doesn't. Never fewer than one: whether a session is free this moment is the scheduler's to say.
    /// </summary>
    /// <param name="measured">The measured saving more writers rest on in Auto; null when there is none, as for every run of this LlamaTree.</param>
    public static WriterChoice Choose(string? mode, IReadOnlyList<OpenTask> tasks, WriterCapacity capacity, MeasuredSaving? measured = null)
    {
        mode = RunMode.Of(mode);
        if (mode == RunMode.One) return new(mode, 1, "One writer: one writes at a time, whatever the plan, as you chose when the run started.");

        var pool = Math.Max(1, capacity.WriterPool);
        var room = Math.Max(1, capacity.AtOnce - Math.Max(0, capacity.OthersBusy));
        // Held back for the reviews in Auto alone: a team works as it always did, with every session its limits allow.
        var reserve = mode != RunMode.Auto || capacity.ProfileMax == null ? 0 : Math.Max(0, capacity.Reserve);
        var free = capacity.ProfileMax is { } max ? Math.Max(1, max - Math.Max(0, capacity.ProfileBusy) - reserve) : int.MaxValue;
        var ceiling = Math.Min(pool, Math.Min(room, free));
        // Which limit it is that holds the number down, in words: the first of them that is the lowest.
        var held = ceiling == pool ? $"the writer pool is {pool}"
            : ceiling == room ? $"the run may have {capacity.AtOnce} session{(capacity.AtOnce == 1 ? "" : "s")} with a task at once" + (capacity.OthersBusy > 0 ? $", and {capacity.OthersBusy} that {(capacity.OthersBusy == 1 ? "doesn't" : "don't")} write {(capacity.OthersBusy == 1 ? "has" : "have")} one" : "")
            : $"this profile's runs share {capacity.ProfileMax} session{(capacity.ProfileMax == 1 ? "" : "s")}"
                + (capacity.ProfileBusy > 0 ? $", {capacity.ProfileBusy} of them {(capacity.ProfileBusy == 1 ? "has" : "have")} other work" : "")
                + (reserve > 0 ? $", and {reserve} {(reserve == 1 ? "is" : "are")} held back for this run's reviews" : "");

        if (mode == RunMode.Team)
            return new(mode, ceiling, $"Team: up to {Writers(ceiling)} at once, as the limits allow ({held}).{(capacity.Reserve > 0 ? " Nothing is held back for the reviews in this mode." : "")}");

        // Auto. The tasks someone could write now: those that wait for nobody's unfinished work. Of them, as many as
        // change different files from each other, those under way first and then in the plan's order.
        var ready = tasks.Where(t => t.WaitsFor.Count == 0).OrderByDescending(t => t.UnderWay).ToList();
        var apart = new List<OpenTask>();
        foreach (var t in ready)
            if (apart.All(o => !PlanValidator.Overlap(t.WriteScopes, o.WriteScopes))) apart.Add(t);
        string because;
        int writers;
        if (ready.Count == 0) (writers, because) = (1, "one writer now, because nothing in the plan is ready to be written" + (tasks.Count > 0 ? ": what is left waits for work that isn't finished" : ""));
        else if (ready.Count == 1) (writers, because) = (1, $"one writer now, because only \"{ready[0].Title}\" is ready, so the work is in one place");
        else if (apart.Count == 1)
        {
            // Which two may meet, by name: the first that is kept out, and the one it may change the same files as.
            var second = ready.First(t => !apart.Contains(t));
            var anywhere = new[] { apart[0], second }.FirstOrDefault(t => t.WriteScopes.Count == 0);
            (writers, because) = (1, "one writer now, because the tasks that are ready may change the same files ("
                + (anywhere != null ? $"\"{anywhere.Title}\" may write anywhere" : $"\"{apart[0].Title}\" and \"{second.Title}\"") + ")");
        }
        else if (apart.Count > ceiling)
            (writers, because) = (ceiling, $"{Writers(ceiling)} now, though {apart.Count} tasks that are ready change different files, because {held}");
        else
            (writers, because) = (apart.Count, $"{Writers(apart.Count)} now, because {apart.Count} tasks that are ready change different files and none waits for another's work ({string.Join(", ", apart.Select(t => $"\"{t.Title}\""))})");
        // Different files and free sessions are two of the three things a further writer needs. The third is a
        // measured saving, and without one it is one writer: said with what could have worked at once.
        if (writers > 1 && measured == null)
            (writers, because) = (1, $"one writer now, though {apart.Count} tasks that are ready change different files ({string.Join(", ", apart.Select(t => $"\"{t.Title}\""))}) and sessions are free for {Writers(writers)}, because {NoSaving}");
        // What is held back is said every time something is, also when another limit is the one that holds the number down.
        var kept = reserve > 0 && !because.Contains("held back", StringComparison.Ordinal) ? $" {reserve} of this profile's {capacity.ProfileMax} sessions {(reserve == 1 ? "is" : "are")} held back for this run's reviews." : "";
        return new(mode, writers, $"Auto: {because}.{kept} {measured?.Said ?? NotMeasured}", reserve);

        static string Writers(int n) => n == 1 ? "one writer" : n + " writers";
    }

    /// <summary>
    /// The same for <paramref name="run"/> as it stands: its tasks that change files and aren't done, and its limits.
    /// No measured saving is given: there is none to give, so a run's Auto is one writer.
    /// </summary>
    /// <param name="shared">How many sessions the profile's other runs have at work, and how many all of them share; null when the run's own limit is the only one.</param>
    public static WriterChoice Of(EngineeringRun run, (int Busy, int Max)? shared = null) => Choose(run.Limits.Mode, Open(run), Capacity(run, shared));

    /// <summary>The run's tasks that change files and aren't done, those under way first, then in the order they'd be given out.</summary>
    public static List<OpenTask> Open(EngineeringRun run) =>
        [.. run.Tasks.Where(t => !TaskKind.Reads(t.Kind) && !TaskKind.ByHost(t.Kind) && t.Status is not (WorkStatus.Accepted or WorkStatus.Cancelled or WorkStatus.Failed))
            .OrderByDescending(t => t.Priority).ThenBy(t => t.ReadyAt ?? DateTime.MaxValue).ThenBy(t => t.Order)
            .Select(t => new OpenTask(t.Id, t.Title, t.WriteScopes,
                [.. t.DependsOn.Where(d => run.TaskOf(d)?.Status != WorkStatus.Accepted)], WorkStatus.Held(t.Status) || t.Status == WorkStatus.Interrupted))];

    /// <summary>The sessions <paramref name="run"/> has to write with now.</summary>
    public static WriterCapacity Capacity(EngineeringRun run, (int Busy, int Max)? shared = null)
    {
        bool Writes(EngineeringWorker w) => run.Role(w.RoleId)?.Writes == true;
        var others = run.Phase == RunPhase.Cancelled ? [] : run.Workers.Where(w => !Writes(w)).ToList();
        return new WriterCapacity(EngineeringBoard.Concurrency(run).WriterPool, run.Limits.MaxActive,
            others.Count(w => run.Attempts.Any(a => a.WorkerId == w.Id && (AttemptStatus.Active(a.Status) || (a.Status == AttemptStatus.Interrupted && run.TaskOf(a.TaskId) is { Status: WorkStatus.Interrupted } t && t.CurrentAttemptId == a.AttemptId)))),
            shared?.Max, (shared?.Busy ?? 0) + others.Count(w => run.Attempts.Any(a => a.WorkerId == w.Id && AttemptStatus.Active(a.Status))),
            // Held back for the run's reviews and final checks where the profile's sessions are the limit: taken off in Auto, and said (not taken off) for a team.
            ReserveFor(run.Roles.Any(r => r.Reviews), shared?.Max));
    }

    /// <summary>
    /// How many of the profile's shared sessions <paramref name="run"/> keeps from its writers for its reviews, as its
    /// mode has it: one in Auto when the run has someone who reviews and the profile has more than one session; none
    /// for a team (which is as it was before there were modes) and none for one writer, who leaves the rest free anyway.
    /// </summary>
    public static int Reserve(EngineeringRun run, int? profileMax) => RunMode.Of(run.Limits.Mode) == RunMode.Auto ? ReserveFor(run.Roles.Any(r => r.Reviews), profileMax) : 0;

    /// <summary>How many of <paramref name="run"/>'s writers have a task now, one interrupted and not yet looked into among them.</summary>
    public static int WritersBusy(EngineeringRun run) => run.Workers.Count(w => run.Role(w.RoleId)?.Writes == true && run.Attempts.Any(a => a.WorkerId == w.Id &&
        (AttemptStatus.Active(a.Status) || (a.Status == AttemptStatus.Interrupted && run.TaskOf(a.TaskId) is { Status: WorkStatus.Interrupted } t && t.CurrentAttemptId == a.AttemptId))));
}
