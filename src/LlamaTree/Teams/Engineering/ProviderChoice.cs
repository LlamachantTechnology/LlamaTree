using System.Text.Json.Nodes;

namespace LlamaTree.Teams.Engineering;

/// <summary>What a role needs of the AI that fills it.</summary>
internal static class RoleNeed
{
    /// <summary>Someone who writes: a session that can change files.</summary>
    public const string Edit = "edit";
    /// <summary>Someone who reviews: a session held to reading by the way it is started, not only told to.</summary>
    public const string ReadOnly = "readOnly";

    public static string Words(string need) => need == ReadOnly ? "a session started so that it can't change files" : "a session that can change files";
}

/// <summary>
/// What a go at a task was started with, kept on its attempt: what its role required, which of the run's AIs was
/// used and with what command, what was asked of it on its command line to hold it to that, what the launch gave, and,
/// where another AI was used than the role's own, which and why. Written when the session is started and never
/// worked out afterwards. Null on an attempt of a run kept before this was noted. (Format 4.)
/// </summary>
internal sealed class LaunchRecord
{
    /// <summary>What the role needed: <see cref="RoleNeed.Edit"/> or <see cref="RoleNeed.ReadOnly"/>.</summary>
    public string Required { get; set; } = "";
    /// <summary>The AI that was started, by its name, and its command as the run has it.</summary>
    public string Provider { get; set; } = "";
    public string Command { get; set; } = "";
    /// <summary>What was added to that command to hold the session to reading (the agent's own options). Null: nothing was.</summary>
    public string? Asked { get; set; }
    /// <summary>What the launch gave, in words: how the session is kept from changing files. Null: nothing keeps it.</summary>
    public string? Given { get; set; }
    /// <summary>
    /// Whether what the role required wasn't had: no AI of the run could give it, the session wasn't started with what
    /// was asked, or it isn't known to have been (not seen yet, or what it was started with couldn't be read). What
    /// isn't known to have been given is not given.
    /// </summary>
    public bool Missing { get; set; }
    public string? MissingWhy { get; set; }
    /// <summary>What the launch gives when the session is seen to have been started with <see cref="Asked"/>, in words: <see cref="Given"/> once it is, and not before. Null: nothing was asked, or a run kept before this was noted.</summary>
    public string? Offers { get; set; }
    /// <summary>
    /// Whether the session was seen, after it was started, to have been started with <see cref="Asked"/>: false from
    /// the moment something is asked until it is seen, and for good when it is seen otherwise or can't be read. Null:
    /// nothing was asked, or a run kept before this was noted, whose launch counts as it did.
    /// </summary>
    public bool? Confirmed { get; set; }
    /// <summary>The command the session was seen to have been started with. Null: not seen (yet, or it couldn't be read).</summary>
    public string? Ran { get; set; }
    /// <summary>Whether the brief the session was sent said it was started so that it can't change files: sent before the launch could be seen, so said whether or not it turned out true.</summary>
    public bool ToldGuarded { get; set; }

    /// <summary>Why a guard that was asked for isn't counted before the launch has been seen.</summary>
    public static string NotSeenYet(string provider, string asked) => $"{provider} was to be started with `{asked}`, and LlamaTree hasn't yet seen what its session was started with: until it has, the guard isn't counted as given.";
    /// <summary>Why it isn't counted when what the session was started with couldn't be read.</summary>
    public static string NotRead(string provider, string asked) => $"{provider} was to be started with `{asked}`, and the command its session was started with couldn't be read afterwards, so LlamaTree doesn't know that it was: what isn't known to have been given isn't counted as given.";
    /// <summary>For a go given to another AI than its role's own: the role's own, the one used, and why.</summary>
    public string? FallbackFrom { get; set; }
    public string? FallbackTo { get; set; }
    public string? FallbackWhy { get; set; }

    /// <summary>The fallback in a sentence; null when the role's own AI was used.</summary>
    public string? FallbackText => FallbackTo == null ? null : $"{FallbackTo} was started in place of {FallbackFrom}: {FallbackWhy}";

    /// <summary>
    /// Whether a guard was asked for, written down as given, and never seen: a launch kept before LlamaTree looked at
    /// what a session was started with (<see cref="Confirmed"/> null), also where reading the command had run out of
    /// time. Nothing shows the session had it, and what isn't known to have been given isn't counted as given.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool NeverSeen => Required == RoleNeed.ReadOnly && !Missing && Asked != null && Confirmed != true;

    /// <summary>
    /// Whether the guard a reviewing role requires isn't counted for this launch: it is missing, or it was never seen
    /// (<see cref="NeverSeen"/>). The one place that says so: a review by such a session that found nothing is not a
    /// clean one, for the run's result and for what would land alike.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Unguarded => Required == RoleNeed.ReadOnly && (Missing || NeverSeen);

    /// <summary>Why it isn't counted where the launch was kept as given and never seen.</summary>
    public static string NotNoted(string provider, string asked) => $"{provider} was to be started with `{asked}`, and nothing kept with this run says its session was seen to have been (it was kept before LlamaTree looked at what a session was started with), so LlamaTree doesn't know that it was: what isn't known to have been given isn't counted as given.";

    /// <summary>Why the guard isn't counted, in words; null when it is, or nothing was required.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? UnguardedWhy => MissingWhy ?? (NeverSeen ? NotNoted(Provider, Asked!) : null);

    /// <summary>
    /// A command line as its program and arguments: split at spaces, with "double" or 'single' quotes keeping a part
    /// together (a quoted part is one argument, whatever it holds).
    /// </summary>
    public static List<string> Arguments(string command)
    {
        var (parts, part, quote, any) = (new List<string>(), new System.Text.StringBuilder(), '\0', false);
        foreach (var c in command)
        {
            if (quote != '\0') { if (c == quote) quote = '\0'; else part.Append(c); }
            else if (c is '"' or '\'') (quote, any) = (c, true);
            else if (char.IsWhiteSpace(c)) { if (any) parts.Add(part.ToString()); part.Clear(); any = false; }
            else { part.Append(c); any = true; }
        }
        if (any) parts.Add(part.ToString());
        return parts;
    }

    /// <summary>
    /// Whether <paramref name="command"/>, the command a session was started with, carries <paramref name="asked"/>
    /// as arguments: each of its parts an argument of its own, to the letter, one after the other, after the program's
    /// name and before anything that ends the options ("--"). The same text inside another argument, or in quoted
    /// text, is not that. And an option given a second time is not what was asked: the later one may undo it.
    /// </summary>
    public static bool Carries(string? command, string asked)
    {
        if (command == null) return false;
        var (had, want) = (Arguments(command), Arguments(asked));
        if (want.Count == 0 || had.Count <= want.Count) return false;
        var end = had.IndexOf("--") is >= 0 and var at ? at : had.Count;
        var found = Enumerable.Range(1, Math.Max(0, end - want.Count)).Where(i => want.Select((w, j) => had[i + j] == w).All(same => same)).ToList();
        if (found.Count != 1) return false;
        // An option of the same name anywhere else (as "--name value" or "--name=value") is a second saying of it.
        return !want[0].StartsWith('-') || had.Skip(1).Take(end - 1).Count(a => a == want[0] || a.StartsWith(want[0] + "=", StringComparison.Ordinal)) == 1;
    }

    /// <summary>That the required guard is missing or was never seen, in a sentence; null when it is counted.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? MissingText => !Missing && !NeverSeen ? null : Required == RoleNeed.ReadOnly
        ? $"The guard its role requires is missing: {UnguardedWhy} It was told to change no files, and nothing {((Confirmed == false || NeverSeen) && Ran == null ? "LlamaTree has seen " : "")}in how it was started keeps it from doing so."
            // What it was sent said more than that, before the launch could be seen: said here, since it can't be unsaid there.
            + (ToldGuarded ? Ran != null ? " The brief it was sent said its session was started so that it can't change files: that was not true for this go." : " The brief it was sent said its session was started so that it can't change files: LlamaTree hasn't seen that to be true for this go." : "")
        : $"What its role requires is missing: {MissingWhy}";

    /// <summary>As the window, the lead's tool and the record all carry it.</summary>
    public JsonObject ToJson() => new()
    {
        ["required"] = Required, ["requiredText"] = RoleNeed.Words(Required), ["provider"] = Provider, ["command"] = Command, ["asked"] = Asked, ["given"] = Given,
        // Missing, or asked for and never seen: either way not counted, and said as that.
        ["missing"] = Missing || NeverSeen, ["missingWhy"] = UnguardedWhy, ["missingText"] = MissingText, ["neverSeen"] = NeverSeen, ["confirmed"] = Confirmed, ["startedAs"] = Ran, ["briefSaidGuarded"] = ToldGuarded,
        ["fallback"] = FallbackTo == null ? null : new JsonObject { ["from"] = FallbackFrom, ["to"] = FallbackTo, ["why"] = FallbackWhy, ["text"] = FallbackText },
    };
}

/// <summary>What <see cref="ProviderChoice.Pick"/> came to: the command to start, and what is kept of the choice.</summary>
internal sealed record ProviderPick(string Launch, LaunchRecord Record);

/// <summary>
/// Which of a run's AIs fills a role for one go, by what the role needs. The AIs are the ones the person chose for
/// the run (its roles' commands) and no other: none is added and none is taken away. A reviewer needs one that can be
/// held to reading for the very command it is started with (<see cref="LlamaTree.Sessions.AgentProfile.ReadOnlyCommand"/>:
/// Claude with its file tools off, Codex in its read-only sandbox, neither for every command); someone who writes
/// needs one whose command doesn't itself keep it from changing files. The role's own is used when it can. When it
/// can't, or isn't there to be started, and another of the run's can, that one is used and the fallback is kept. When
/// none can, the role's own is started all the same and the requirement is kept as missing: never as met, and never
/// left out.
/// </summary>
internal static class ProviderChoice
{
    /// <param name="reads">Whether the go only reads (a review): it needs <see cref="RoleNeed.ReadOnly"/>; else <see cref="RoleNeed.Edit"/>.</param>
    /// <param name="available">Whether a command's AI can be started here now.</param>
    /// <returns>Null when none of the run's AIs can be started at all.</returns>
    public static ProviderPick? Pick(EngineeringRun run, EngineeringRole role, bool reads, Func<string, bool> available)
    {
        var need = reads ? RoleNeed.ReadOnly : RoleNeed.Edit;
        // The role's own first; then the others of its kind (who review, for a review), then the rest: each command once.
        var commands = new[] { role.Command }.Concat(run.Roles.Where(r => r != role && r.Reviews == reads).Select(r => r.Command))
            .Concat(run.Roles.Where(r => r != role && r.Reviews != reads).Select(r => r.Command)).Where(c => !string.IsNullOrWhiteSpace(c)).Distinct(StringComparer.Ordinal).ToList();
        var tried = commands.Select(c => Try(c, reads, available)).ToList();
        var own = tried[0];
        if (own is { There: true, WhyNot: null }) return new(own.Launch, Kept(own, need));
        if (tried.Skip(1).FirstOrDefault(t => t is { There: true, WhyNot: null }) is { } other)
        {
            var kept = Kept(other, need);
            (kept.FallbackFrom, kept.FallbackTo, kept.FallbackWhy) = (own.Name, other.Name, Why(own));
            return new(other.Launch, kept);
        }
        // None of them can give what the role needs. The role's own is started as it is when it is there; else the first that is.
        if (tried.FirstOrDefault(t => t.There) is not { } least) return null;
        var missing = Kept(least, need);
        (missing.Asked, missing.Given, missing.Missing) = (null, null, true);
        missing.MissingWhy = string.Join(" ", tried.Select(t => $"{t.Name} (`{t.Command}`): {Why(t)}")) + (tried.Count == 1 ? " No other AI was chosen for this run." : "");
        if (least != own) (missing.FallbackFrom, missing.FallbackTo, missing.FallbackWhy) = (own.Name, least.Name, Why(own));
        return new(least.Command, missing);

        static string Why(Tried t) => !t.There ? "it can't be started here now." : (t.WhyNot ?? "it can.").TrimEnd('.') + ".";
    }

    /// <summary>One of the run's commands, tried for a need: whether its AI is there, the command to start it with, and why it can't give what is needed (null: it can).</summary>
    private sealed record Tried(string Command, string Name, bool There, string Launch, string? Asked, string? Given, string? WhyNot);

    private static Tried Try(string command, bool reads, Func<string, bool> available)
    {
        var agent = LlamaTree.Sessions.Agents.For(command);
        var name = agent?.Name ?? command;
        var there = agent != null && available(command);
        if (agent == null) return new(command, name, false, command, null, null, "LlamaTree doesn't know this AI");
        if (!reads) return new(command, name, there, command, null, null, agent.CannotEditWhy(command));
        if (agent.ReadOnlyCommand(command) is not { } readOnly) return new(command, name, there, command, null, null, agent.ReadOnlyWhyNot(command) ?? "it can't be held to reading");
        // What was added to the command, as it was added: what the launch is then seen to carry or not.
        var asked = readOnly.StartsWith(command.Trim(), StringComparison.Ordinal) ? readOnly[command.Trim().Length..].Trim() : readOnly;
        return new(command, name, there, readOnly, asked, agent.ReadOnlyWords, null);
    }

    private static LaunchRecord Kept(Tried t, string need) => new() { Required = need, Provider = t.Name, Command = t.Command, Asked = t.Asked, Given = t.Given };

    /// <summary>
    /// Whether <paramref name="t"/> is a review that is in, with nothing found, made by a session that didn't have the
    /// guard its role requires: not a pass and not a finding, and the person's to accept as it is, with a reason.
    /// </summary>
    public static bool Unguarded(EngineeringRun run, EngineeringTask t) =>
        t is { Kind: TaskKind.Review, Status: WorkStatus.Accepted, Exception: null } && run.Attempt(t.CurrentAttemptId) is { Verdict: EngineeringScheduler.Clean, Launch: { Unguarded: true } };

    /// <summary>
    /// The record of a launch as it is kept before the session is started (<paramref name="picked"/>, from
    /// <see cref="Pick"/>): where something was asked of the command to hold the session to reading, the guard is not
    /// credited yet. It is kept as missing, with why, until the session is seen to have been started with what was
    /// asked (<see cref="StartedWithout"/> tells the run what was seen). The brief is sent before that, and says the
    /// session can't change files: that it said so is kept too.
    /// </summary>
    public static LaunchRecord BeforeLaunch(LaunchRecord picked)
    {
        if (picked.Asked is not { } asked) return picked;
        (picked.Offers, picked.Given, picked.Confirmed, picked.Missing, picked.ToldGuarded) = (picked.Given, null, false, true, picked.Given != null);
        picked.MissingWhy = LaunchRecord.NotSeenYet(picked.Provider, asked);
        return picked;
    }
}
