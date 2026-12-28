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
    /// <summary>Which start of the session <see cref="Ran"/> was read of (<see cref="SessionStart.Stamp"/>). Null: its layer doesn't say, or a run kept before this was noted.</summary>
    public string? Started { get; set; }
    /// <summary>
    /// Whether the guard was counted and then lost when the work was handed in: the process that handed it in wasn't
    /// started with it (the session had been started again with another command), or what it was started with
    /// couldn't be read then. For good: nothing seen of an earlier process of the session gives it back.
    /// </summary>
    public bool LostAtHandIn { get; set; }
    /// <summary>
    /// Whether a process of the session was started without the guard before the work was handed in, as LlamaTree saw
    /// when it started it: the session then ran without its guard, whatever it was started with before or after. For
    /// good, as <see cref="LostAtHandIn"/> is: a later start with the guard doesn't give it back.
    /// </summary>
    public bool LostAtRestart { get; set; }
    /// <summary>Whether the brief the session was sent said it was started so that it can't change files: sent before the launch could be seen, so said whether or not it turned out true.</summary>
    public bool ToldGuarded { get; set; }

    /// <summary>Why a guard that was counted isn't any more: the session that handed the work in had been started again without it (<paramref name="again"/>: its layer says it is another start), or its command read otherwise then.</summary>
    public static string NotCarriedAtHandIn(string provider, string asked, string command, bool again, string why) =>
        $"{provider} was to be started with `{asked}`, and its session was first seen to have been. When its review was handed in, {(again ? $"its session was restarted as `{command}`" : $"its session's command read `{command}`")}, which LlamaTree doesn't count as started with it: {why}. The guard is counted only for the process that hands the review in.";
    /// <summary>The same, where what the session was started with couldn't be read at the hand-in.</summary>
    public static string NotReadAtHandIn(string provider, string asked) =>
        $"{provider} was to be started with `{asked}`, and its session was first seen to have been. The command its session was started with couldn't be read when its review was handed in, so LlamaTree doesn't know that the process that handed it in was: what isn't known to have been given isn't counted as given.";
    /// <summary>Why a guard isn't counted, and won't be: a process of the session was started without it before the work was handed in.</summary>
    public static string NotCarriedAtRestart(string provider, string asked, string command, string why) =>
        $"{provider} was to be started with `{asked}`. Before its review was handed in, its session was started as `{command}`, which LlamaTree doesn't count as started with it: {why}. A session that ran without its guard at any time before it handed in has had the chance to change files, so the guard isn't counted for its review, whatever it was started with before or afterwards.";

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
    /// Whether the guard is counted: it was asked for, the session was seen to have been started with it, the command
    /// it was seen to have been started with is kept, and that command carries what was asked as it is read now
    /// (<see cref="Carries"/>). Each of them: a guard written down as given with no command kept beside it is a claim
    /// with nothing to hold it against.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Seen => Required == RoleNeed.ReadOnly && !Missing && Asked != null && Confirmed == true && Ran != null && Carries(Ran, Asked, Command);

    /// <summary>
    /// Whether a guard was required, written down as given (or as nothing at all), and isn't <see cref="Seen"/>: a
    /// launch kept before LlamaTree looked at what a session was started with (<see cref="Confirmed"/> null), also
    /// where reading the command had run out of time; one kept as seen without the command that was seen; and one
    /// whose command doesn't carry the guard as it is read now. Nothing shows the session had it, and what isn't known
    /// to have been given isn't counted as given.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool NeverSeen => Required == RoleNeed.ReadOnly && !Missing && !Seen;

    /// <summary>
    /// Whether a go that reviews isn't counted as held to reading: nothing was kept of its launch at all (a run kept
    /// before launches were noted: what its role required and what its session had aren't known), or its launch is
    /// <see cref="Unguarded"/>. A launch whose role required no guard is asked for none.
    /// </summary>
    public static bool Uncounted(LaunchRecord? launch) => launch == null || launch.Unguarded;

    /// <summary>
    /// The same for a go as it stands on its task, for the places that show every task: a go with a launch kept by what
    /// that says (missing, or never seen, whatever the task), and a review that is in with nothing kept of its launch.
    /// A go that hasn't been given a session yet has nothing to say of one.
    /// </summary>
    public static bool UncountedGo(EngineeringTask t, EngineeringAttempt? a) =>
        a != null && (a.Launch != null ? a.Launch.Missing || a.Launch.NeverSeen : t.Kind is TaskKind.Review or TaskKind.CombinedReview && a.Verdict != null);

    /// <summary>Why, in a sentence, as <see cref="MissingText"/> has it; null when it is counted.</summary>
    public static string? UncountedText(LaunchRecord? launch) => launch == null ? NoRecord : launch.MissingText;

    /// <summary>For a review kept with nothing of its launch.</summary>
    public const string NoRecord = "The guard its role requires is missing: nothing kept with this run says what its session was started with (it was kept before LlamaTree noted that), so LlamaTree doesn't know that anything kept it from changing files: what isn't known to have been given isn't counted as given. It was told to change no files, and nothing LlamaTree has seen in how it was started keeps it from doing so.";

    /// <summary>
    /// Whether the guard a reviewing role requires isn't counted for this launch: it is missing, or it was never seen
    /// (<see cref="NeverSeen"/>). The one place that says so: a review by such a session that found nothing is not a
    /// clean one, for the run's result and for what would land alike.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Unguarded => Required == RoleNeed.ReadOnly && (Missing || NeverSeen);

    /// <summary>Why it isn't counted where the launch was kept as given and never seen.</summary>
    public static string NotNoted(string provider, string asked) => $"{provider} was to be started with `{asked}`, and nothing kept with this run says its session was seen to have been (it was kept before LlamaTree looked at what a session was started with), so LlamaTree doesn't know that it was: what isn't known to have been given isn't counted as given.";

    /// <summary>Why it isn't counted where the command its session was started with doesn't carry what was asked (<paramref name="why"/>, from <see cref="WhyNotCarried"/>).</summary>
    public static string NotCarried(string provider, string asked, string command, string why) => $"{provider} was to be started with `{asked}`, and its session was started as `{command}`, which LlamaTree doesn't count as started with it: {why}.";

    /// <summary>Why the guard isn't counted, in words; null when it is, or nothing was required.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? UnguardedWhy => MissingWhy ?? (!NeverSeen ? null
        : Asked == null ? $"nothing kept with this run says what {Provider} was started with to hold it to reading, so LlamaTree doesn't know that anything did: what isn't known to have been given isn't counted as given."
        : Confirmed != true ? NotNoted(Provider, Asked)
        : Ran == null ? $"{Provider} was to be started with `{Asked}`, and the command its session was seen to have been started with isn't kept with this run, so nothing shows that it was: what isn't known to have been given isn't counted as given."
        : NotCarried(Provider, Asked, Ran, WhyNotCarried(Ran, Asked, Command) ?? "it isn't read as that"));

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
    /// Whether <paramref name="command"/>, the command a session was started with, carries <paramref name="asked"/>,
    /// the guard of the AI that <paramref name="own"/> (the run's command for it) starts: see <see cref="WhyNotCarried"/>.
    /// </summary>
    public static bool Carries(string? command, string asked, string own) => command != null && WhyNotCarried(command, asked, own) == null;

    /// <summary>
    /// Why <paramref name="command"/> doesn't carry <paramref name="asked"/>, in words that finish "…doesn't count as
    /// started with it: "; null when it does. It carries it when all of this holds, and anything not known is not
    /// carried:
    /// the program is that AI's own, as LlamaTree knows its commands (<see cref="LlamaTree.Sessions.Agents.For"/>), so the
    /// same words given to any other program are nothing;
    /// every option before "--" is one LlamaTree knows of that AI (<see cref="LlamaTree.Sessions.GuardOptions"/>), each
    /// read with the values it takes, so the guard is an option of its own and never the value of another, and an
    /// option that isn't known (which may take what follows, or undo the guard) leaves it uncounted;
    /// the guard's option is there once, under the name that was asked, followed by exactly the value that was asked
    /// and no more, and under no other of its names;
    /// nothing sets the same thing another way (a profile, a bypass, another list of tools, a setting);
    /// and the command runs the AI's interactive interface, not a subcommand.
    /// </summary>
    public static string? WhyNotCarried(string command, string asked, string own)
    {
        var agent = LlamaTree.Sessions.Agents.For(own);
        if (agent?.Guard is not { } options) return "LlamaTree knows no guard of the AI this run's command starts";
        if (Arguments(asked) is not [var name, var value] || !options.Names.Contains(name)) return "what was asked isn't that AI's guard";
        if (Exactly(command) is not { Count: > 0 } had) return "its quotes can't be read for certain";
        if (!agent.Programs.Contains(had[0], StringComparer.OrdinalIgnoreCase)) return $"its program isn't {agent.Name}'s own";
        var words = agent.Command.Subcommands.Concat(agent.Command.OwnConversationSubcommands).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var found = false;
        for (var i = 1; i < had.Count && had[i] != "--"; i++)
        {
            var part = had[i];
            if (!part.StartsWith('-'))
            {
                if (words.Contains(part)) return $"`{part}` runs something other than {agent.Name}'s interactive interface";
                continue;   // a prompt
            }
            var cut = part.IndexOf('=');
            var (option, inline) = cut > 0 ? (part[..cut], part[(cut + 1)..]) : (part, null);
            // The argument after it, where it is there and isn't itself an option.
            string? Next() => i + 1 < had.Count && !had[i + 1].StartsWith('-') ? had[i + 1] : null;
            if (options.Names.Contains(option))
            {
                if (found) return $"`{option}` is given a second time, and the later one may undo it";
                if (option != name || inline != null || Next() != value) return $"`{option}` isn't followed by exactly `{value}`, as `{name} {value}` was asked";
                (found, i) = (true, i + 1);
                if (options.GuardTakesSeveral && Next() is { } more) return $"`{option}` is given `{more}` besides what was asked";
            }
            else if (options.Undo.Contains(option)) return $"`{option}` sets the same thing another way";
            else if (options.Flags.Contains(option))
            {
                if (inline != null) return $"`{part}` gives a value to an option that takes none";
            }
            else if (options.Valued.Contains(option) || options.Several.Contains(option))
            {
                // Its value is whatever comes next: an option there is its value or a mistake, and isn't told apart.
                if (inline == null && Next() == null) return $"`{option}` takes what follows it as its value";
                if (options.UndoneBy?.Invoke(option, inline ?? Next()!) == true) return $"`{option} {inline ?? Next()}` sets the same thing another way";
                if (inline == null) i++;
                while (options.Several.Contains(option) && Next() != null) i++;
            }
            else if (options.Optional.Contains(option))
            {
                if (inline == null && Next() != null) i++;
            }
            else return $"`{option}` is an option LlamaTree doesn't know of {agent.Name}: it may take what follows as its value, or undo what was asked";
        }
        return found ? null : $"`{name}` isn't among its options";
    }

    /// <summary>
    /// <see cref="Arguments"/>, where the command can be read one way only: null when a quote doesn't close, or a
    /// backslash stands before a quote (which some programs read as the quote itself and some as its end).
    /// </summary>
    private static List<string>? Exactly(string command)
    {
        var quote = '\0';
        for (var i = 0; i < command.Length; i++)
        {
            var c = command[i];
            if (c is '"' or '\'' && i > 0 && command[i - 1] == '\\') return null;
            if (quote != '\0') { if (c == quote) quote = '\0'; }
            else if (c is '"' or '\'') quote = c;
        }
        return quote != '\0' ? null : Arguments(command);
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
        t is { Kind: TaskKind.Review, Status: WorkStatus.Accepted, Exception: null } && run.Attempt(t.CurrentAttemptId) is { Verdict: EngineeringScheduler.Clean } a && LaunchRecord.Uncounted(a.Launch);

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
