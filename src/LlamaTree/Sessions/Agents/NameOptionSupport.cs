using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using LlamaTree.Terminal;

namespace LlamaTree.Sessions;

/// <summary>
/// Whether the agent a command starts takes the option that names a new conversation (claude --name): a version from
/// before it would refuse to start. Its help is asked once for each program file (again when the file changes, as an
/// update makes it), off the window's thread (<see cref="EnsureAsync"/>), and a start then reads the answer
/// (<see cref="Known"/>). Until it's known, or when the help can't be had, the option isn't used.
/// </summary>
internal static class NameOptionSupport
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);
    private static readonly ConcurrentDictionary<string, Task<bool?>> Asked = new(StringComparer.Ordinal);

    /// <summary>Reads a program's help ("claude --help"); tests give their own.</summary>
    internal static Func<AgentProfile, string, CancellationToken, Task<string>> Help { get; set; } = (agent, program, ct) =>
        HeadlessAgent.RunCommandAsync(agent, program + " --help", Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "", "say what options it takes", ct);

    /// <summary>Finds out, if it isn't known yet, whether <paramref name="command"/>'s program takes the agent's name option.</summary>
    public static Task EnsureAsync(AgentProfile? agent, string command) =>
        agent == null || agent.Command.NameOptions.Count == 0 ? Task.CompletedTask
        : Task.Run(() => Key(agent, command, SessionEnvironment.Build()) is { } key ? Ask(agent, command, key) : Task.CompletedTask);

    /// <summary>Whether it does: null while that isn't known (not asked yet, still being asked, or its help couldn't be had).</summary>
    /// <param name="env">The session's environment, whose PATH the program is found on.</param>
    public static bool? Known(AgentProfile agent, string command, IReadOnlyDictionary<string, string> env) =>
        Key(agent, command, env) is { } key && Asked.TryGetValue(key, out var asked) && asked.IsCompletedSuccessfully ? asked.Result : null;

    private static Task<bool?> Ask(AgentProfile agent, string command, string key)
    {
        // Help that couldn't be had (not installed yet, or too slow that once) is asked for again.
        if (Asked.TryGetValue(key, out var before) && before.IsCompletedSuccessfully && before.Result == null)
            Asked.TryRemove(new KeyValuePair<string, Task<bool?>>(key, before));
        return Asked.GetOrAdd(key, _ => Task.Run(async () =>
        {
            try
            {
                using var timer = new CancellationTokenSource(Timeout);
                return (bool?)Lists(await Help(agent, Program(command), timer.Token), agent.Command.NameOptions[0]);
            }
            catch (Exception ex) when (ex is InvalidOperationException or OperationCanceledException or IOException or System.ComponentModel.Win32Exception)
            {
                return null;
            }
        }));
    }

    /// <summary>Whether <paramref name="help"/> lists <paramref name="option"/> as a whole word ("--name", not "--name-prefix").</summary>
    internal static bool Lists(string help, string option) =>
        Regex.IsMatch(help, @"(?<![\w-])" + Regex.Escape(option) + @"(?![\w-])");

    private static string Program(string command) => ParsedCommand.Split(command)[0];

    /// <summary>
    /// What an answer is kept under: the agent, and the program's file with the time it was last written, so an updated
    /// program is asked again. Null for an agent with no such option. A program that isn't found is kept by its name.
    /// </summary>
    private static string? Key(AgentProfile agent, string command, IReadOnlyDictionary<string, string> env)
    {
        if (agent.Command.NameOptions.Count == 0 || string.IsNullOrWhiteSpace(command)) return null;
        var program = Program(command);
        var path = env.GetValueOrDefault("PATH") ?? "";
        var file = OperatingSystem.IsWindows()
            ? CommandLineResolver.FindProgram(program, path, env.GetValueOrDefault("PATHEXT") is { } ext && !string.IsNullOrWhiteSpace(ext) ? ext : ".COM;.EXE;.BAT;.CMD")
            : CommandLineResolver.FindUnixProgram(program, path);
        var stamp = "";
        try { if (file != null) stamp = File.GetLastWriteTimeUtc(file).Ticks.ToString(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return agent.Id + "|" + (file ?? program) + "|" + stamp;
    }

    /// <summary>Forgets every answer (tests).</summary>
    internal static void Reset() => Asked.Clear();
}
