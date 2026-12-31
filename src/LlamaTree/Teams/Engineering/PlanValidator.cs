using System.Text.RegularExpressions;

namespace LlamaTree.Teams.Engineering;

/// <summary>One task as a lead proposes it. Its <see cref="Key"/> is the plan's own label, which the others' <see cref="DependsOn"/> use.</summary>
internal sealed class PlannedTask
{
    public string? Key { get; set; }
    public string? Kind { get; set; }
    public string? Title { get; set; }
    public List<string>? AllowedRoleIds { get; set; }
    public List<string>? DependsOn { get; set; }
    public List<string>? WriteScopes { get; set; }
    public List<string>? Acceptance { get; set; }
    public int Priority { get; set; }
}

/// <summary>A plan as a lead proposes it: tasks only. Who may take part, the limits and the checks are the person's, and aren't in it.</summary>
internal sealed class PlanProposal
{
    public List<PlannedTask>? Tasks { get; set; }
}

/// <summary>
/// Checks a proposed plan against what the person agreed to, before anything is started, and turns it into the run's
/// tasks: in an order that puts what a task depends on before it, with ids of the app's own, and with the tasks the app
/// adds whatever the plan says (combining the pieces, running the checks, a review for each reviewer). Everything wrong
/// is reported at once, in words the lead can act on. Nothing here reads a file or starts anything.
/// </summary>
internal static partial class PlanValidator
{
    public const int MaxKey = 40, MaxTitle = 200, MaxAcceptance = 10, MaxCriterion = 500, MaxScopes = 20, MaxScope = 260, MaxPriority = 100;

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9_-]*$")]
    private static partial Regex KeyPattern();

    /// <summary>The run's tasks for <paramref name="plan"/> and the id each label was given, or everything wrong with it.</summary>
    /// <param name="newId">Makes an id nothing else in the run has.</param>
    public static (List<EngineeringTask> Tasks, Dictionary<string, string> Ids, List<string> Errors) Validate(EngineeringRun run, PlanProposal? plan, Func<string> newId)
    {
        var errors = new List<string>();
        var proposed = plan?.Tasks?.Where(t => t != null).ToList() ?? [];
        if (proposed.Count == 0) errors.Add("The plan has no tasks: give at least one.");
        if (proposed.Count > run.Limits.MaxTasks) errors.Add($"The plan has {proposed.Count} tasks, and this run allows {run.Limits.MaxTasks}: put some together, or ask the person for a higher limit.");

        var byKey = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var scopes = new List<List<string>>();
        for (var i = 0; i < proposed.Count; i++)
        {
            var t = proposed[i];
            var key = (t.Key ?? "").Trim();
            var name = key.Length > 0 ? $"Task \"{key}\"" : $"Task {i + 1}";
            if (key.Length == 0) errors.Add($"{name} has no key: give each task a short label of its own.");
            else if (key.Length > MaxKey || !KeyPattern().IsMatch(key)) errors.Add($"{name}: a key is up to {MaxKey} letters, digits, - and _.");
            else if (!byKey.TryAdd(key, i)) errors.Add($"Two tasks have the key \"{key}\".");

            if ((t.Kind ?? TaskKind.Implementation) != TaskKind.Implementation)
                errors.Add($"{name} is of the kind \"{t.Kind}\". A plan holds only \"{TaskKind.Implementation}\" tasks: LlamaTree adds the combining, the checks and the reviews itself.");
            if (Text(t.Title, MaxTitle) is not { Length: > 0 }) errors.Add($"{name} needs a title, in plain text up to {MaxTitle} characters.");
            if (Math.Abs(t.Priority) > MaxPriority) errors.Add($"{name}: a priority is between -{MaxPriority} and {MaxPriority}.");

            // What must be true for it to be done: without it nobody can say that it is.
            var acceptance = t.Acceptance ?? [];
            if (acceptance.Count == 0 || acceptance.Any(a => Text(a, MaxCriterion) is not { Length: > 0 }))
                errors.Add($"{name} needs what it's accepted by (acceptance): one or more statements in plain text, each up to {MaxCriterion} characters.");
            else if (acceptance.Count > MaxAcceptance) errors.Add($"{name} has {acceptance.Count} acceptance statements; a task has up to {MaxAcceptance}.");

            var roles = (t.AllowedRoleIds ?? []).Select(r => (r ?? "").Trim()).Distinct().ToList();
            if (roles.Count == 0) errors.Add($"{name} names nobody who may take it (allowedRoleIds). The roles: {RoleNames(run)}.");
            foreach (var r in roles)
                if (run.Role(r) is not { } role) errors.Add($"{name} names the role \"{r}\", which isn't in this run. The roles: {RoleNames(run)}.");
                else if (!role.Writes) errors.Add($"{name} changes files, and the role \"{r}\" ({role.Title}) may not: give it to a role that writes.");

            var own = new List<string>();
            foreach (var raw in t.WriteScopes ?? [])
                if (Scope(raw, out var why) is { } scope) own.Add(scope);
                else errors.Add($"{name}: the write scope \"{Shown(raw)}\" {why}.");
            if (own.Count > MaxScopes) errors.Add($"{name} has {own.Count} write scopes; a task has up to {MaxScopes}.");
            // Kept as written, each once: what a task may change is said by exact Git paths, and src/ is not Src/.
            if (run.Repair is { } repair && (own.Count == 0 || own.Any(path => !repair.Intent.Scope.Contains(path))))
                errors.Add($"{name} must name only the exact files approved for this repair.");
            scopes.Add(own.Distinct(StringComparer.Ordinal).ToList());
        }

        // What each depends on, by place in the plan; then an order with every task after what it needs.
        var needs = new List<List<int>>();
        for (var i = 0; i < proposed.Count; i++)
        {
            var mine = new List<int>();
            var key = (proposed[i].Key ?? "").Trim();
            foreach (var d in (proposed[i].DependsOn ?? []).Select(d => (d ?? "").Trim()).Distinct(StringComparer.OrdinalIgnoreCase))
                if (string.Equals(d, key, StringComparison.OrdinalIgnoreCase)) errors.Add($"Task \"{key}\" depends on itself.");
                else if (!byKey.TryGetValue(d, out var at)) errors.Add($"Task \"{key}\" depends on \"{Shown(d)}\", which isn't a task in the plan.");
                else mine.Add(at);
            needs.Add(mine);
        }
        var order = Order(needs);
        if (order.Count < proposed.Count && errors.Count == 0)
            errors.Add("These tasks depend on each other in a circle, so none of them could start: " +
                       string.Join(", ", Enumerable.Range(0, proposed.Count).Except(order).Select(i => $"\"{proposed[i].Key!.Trim()}\"")) + ".");
        if (errors.Count > 0) return ([], [], errors);

        var ids = new Dictionary<string, string>();
        var tasks = new List<EngineeringTask>();
        var idAt = new string[proposed.Count];
        foreach (var i in order)
        {
            var t = proposed[i];
            var key = t.Key!.Trim();
            ids[key] = idAt[i] = newId();
            tasks.Add(new EngineeringTask
            {
                Id = idAt[i], Key = key, Title = Text(t.Title, MaxTitle)!, Kind = TaskKind.Implementation, Priority = t.Priority, Order = tasks.Count,
                DependsOn = [.. needs[i].Select(d => idAt[d])],
                Acceptance = [.. t.Acceptance!.Select(a => Text(a, MaxCriterion)!)],
                AllowedRoleIds = [.. t.AllowedRoleIds!.Select(r => r.Trim()).Distinct()],
                WriteScopes = scopes[i],
            });
        }

        // The app's own tasks, whatever the plan says: every piece nothing else builds on goes into one combined result,
        // which is checked, and reviewed by each reviewer on its own.
        var depended = tasks.SelectMany(t => t.DependsOn).ToHashSet();
        var combine = Gate(TaskKind.Integration, "Combine the pieces into one candidate", [.. tasks.Where(t => !depended.Contains(t.Id)).Select(t => t.Id)]);
        Gate(TaskKind.Verification, "Run the agreed checks on the candidate", [combine.Id]);
        foreach (var reviewer in run.Roles.Where(r => r.Reviews))
            Gate(TaskKind.Review, $"Review of the candidate by {reviewer.Title}", [combine.Id]).AllowedRoleIds = [reviewer.Id];
        return (tasks, ids, errors);

        EngineeringTask Gate(string kind, string title, List<string> after)
        {
            var gate = new EngineeringTask { Id = newId(), Key = "", Title = title, Kind = kind, DependsOn = after, Order = tasks.Count };
            tasks.Add(gate);
            return gate;
        }
    }

    private static string RoleNames(EngineeringRun run) => run.Roles.Count == 0 ? "none" : string.Join(", ", run.Roles.Select(r => $"\"{r.Id}\" ({r.Title})"));

    /// <summary>
    /// The places in an order where each comes after everything it needs, ties settled by place in the plan so the same
    /// plan always gives the same order. Those in a circle (or behind one) are left out.
    /// </summary>
    private static List<int> Order(List<List<int>> needs)
    {
        var done = new List<int>();
        var placed = new bool[needs.Count];
        for (var progress = true; progress;)
        {
            progress = false;
            for (var i = 0; i < needs.Count; i++)
                if (!placed[i] && needs[i].All(d => placed[d]))
                {
                    placed[i] = progress = true;
                    done.Add(i);
                    break;   // from the top again: the earliest that can go, goes next
                }
        }
        return done;
    }

    /// <summary>Plain text of one line within <paramref name="max"/>, or null when it isn't (empty, too long, or holding control characters).</summary>
    private static string? Text(string? s, int max)
    {
        s = (s ?? "").Trim();
        return s.Length == 0 || s.Length > max || s.Any(char.IsControl) ? null : s;
    }

    private static string Shown(string? s) => new string((s ?? "").Where(c => !char.IsControl(c)).Take(80).ToArray());

    /// <summary>
    /// A write scope as the run keeps it: a path from the repository's top with "/" between its parts, a folder ending
    /// in "/". Null, with <paramref name="why"/>, for one that could lead outside the repository or into Git's own
    /// files: an absolute path, a drive, "..", a part Windows would read differently from how it's written.
    /// </summary>
    internal static string? Scope(string? raw, out string why)
    {
        why = "";
        var s = (raw ?? "").Trim().Replace('\\', '/');
        if (s.Length == 0) { why = "is empty"; return null; }
        if (s.Length > MaxScope) { why = $"is longer than {MaxScope} characters"; return null; }
        if (s.Any(char.IsControl)) { why = "holds control characters"; return null; }
        if (s[0] is '/' or '~' || s.Contains(':')) { why = "isn't a path from the repository's top (no leading /, drive or ~)"; return null; }
        var folder = s.EndsWith('/');
        var parts = s.TrimEnd('/').Split('/');
        foreach (var part in parts)
        {
            if (part.Length == 0) { why = "has an empty part (\"//\")"; return null; }
            if (part is "." or "..") { why = "steps through \".\" or \"..\": name the folder itself"; return null; }
            if (part[^1] is '.' or ' ' || part[0] == ' ') { why = "has a part that starts or ends with a space or ends with a dot, which Windows reads as another name"; return null; }
            if (part.Equals(".git", StringComparison.OrdinalIgnoreCase)) { why = "is inside Git's own folder"; return null; }
            if (part.IndexOfAny(['*', '?', '<', '>', '|', '"']) >= 0) { why = "holds a character a file name can't (* ? < > | \")"; return null; }
        }
        return string.Join('/', parts) + (folder ? "/" : "");
    }

    /// <summary>
    /// Whether two tasks could change the same file. No scopes means anywhere, which overlaps everything. Names are
    /// compared without case, whatever the file system: two that differ only in case are treated as one, the safe way
    /// round. This settles only which tasks run at the same time. What a task may change is another question, answered
    /// by exact paths (<see cref="CandidateBuilder.CheckOutputAsync"/>): never read this as leave to write.
    /// </summary>
    public static bool Overlap(IReadOnlyList<string> a, IReadOnlyList<string> b)
    {
        if (a.Count == 0 || b.Count == 0) return true;
        foreach (var x in a)
            foreach (var y in b)
            {
                // One holds the other when it's the same path or its first parts: "src/" holds "src/app.cs", "src" too.
                var (p, q) = (x.TrimEnd('/') + "/", y.TrimEnd('/') + "/");
                if (p.StartsWith(q, StringComparison.OrdinalIgnoreCase) || q.StartsWith(p, StringComparison.OrdinalIgnoreCase)) return true;
            }
        return false;
    }
}
