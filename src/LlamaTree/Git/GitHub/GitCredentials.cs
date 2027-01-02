namespace LlamaTree.Git.GitHub;

/// <summary>Where the credential for a host comes from. Never asks the person anything: there is one stored, or there is none.</summary>
/// <remarks>
/// What it hands out goes into an Authorization header and nowhere else: not into an address, a message, a log, a
/// record, the page, or the environment of anything that is started.
/// </remarks>
internal interface IGitCredentials
{
    /// <summary>The stored credential for <paramref name="host"/>, or null when there is none.</summary>
    Task<string?> FindAsync(RepoHost host, CancellationToken ct = default);

    /// <summary>The host turned the credential down (signed out, expired, revoked): the next lookup asks the store again.</summary>
    void Forget(RepoHost host);
}

/// <summary>
/// The credential Git Credential Manager has stored for a host, asked for without any sign-in prompt (it fails
/// instead), and never stored or rejected from here. This runs without the person doing anything, so git runs outside
/// the repository (<see cref="GitService.RunOutsideRepositoryAsync"/>) and reads only their own config: a repository's
/// credential.helper can name any command.
/// </summary>
/// <remarks>
/// Kept for a while (each fill starts Git Credential Manager, a few hundred milliseconds), as the task, so lookups
/// that ask at once (In flight's, one per branch) share one fill. No credential is kept for less long, so signing in
/// is noticed soon; a token the API turns down is dropped (<see cref="Forget"/>).
/// </remarks>
/// <param name="fill">What answers credential fill's input with the password, or null; git itself when not given. Tests give their own, so that nothing of the machine's is read.</param>
internal sealed class StoredGitCredentials(Func<string, Task<string?>>? fill = null, TimeProvider? time = null) : IGitCredentials
{
    /// <summary>How git is run outside any repository: its arguments, what it is given to read, its extra environment and how long it may take.</summary>
    internal delegate Task<GitResult> GitRunner(IEnumerable<string> args, string stdin, IReadOnlyDictionary<string, string?> environment, TimeSpan timeout);

    /// <summary>
    /// The real lookup with only the starting of git given by the caller: what is asked, what git is given to read, the
    /// environment that turns every prompt off, the time limit and the reading of git's answer are all the app's own.
    /// A test looks at what git would be started with and runs nothing of the machine's.
    /// </summary>
    internal static StoredGitCredentials OverGit(GitRunner run, TimeProvider? time = null) => new(input => FillAsync(input, run), time);

    /// <summary>The one every lookup in the app shares, so that they share its fills.</summary>
    public static StoredGitCredentials Shared { get; } = new();

    private static readonly TimeSpan TokenFor = TimeSpan.FromMinutes(10), NoTokenFor = TimeSpan.FromMinutes(2);

    private readonly Func<string, Task<string?>> fill = fill ?? new Func<string, Task<string?>>(input => FillAsync(input, (args, stdin, environment, timeout) => GitService.RunOutsideRepositoryAsync(args, stdin, environment, timeout)));
    private readonly TimeProvider time = time ?? TimeProvider.System;

    /// <summary>credential fill's input → the fill's answer, and until when it's used.</summary>
    private readonly Dictionary<string, (Task<string?> Task, DateTimeOffset Until)> tokens = [];

    public async Task<string?> FindAsync(RepoHost host, CancellationToken ct = default)
    {
        if (PullRequestService.CredentialInput(host) is not { } input) return null;
        var now = time.GetUtcNow();
        Task<string?> task;
        lock (tokens)
        {
            if (!tokens.TryGetValue(input, out var hit) || now >= hit.Until)
            {
                hit = (QuietlyAsync(input), now + TokenFor);
                tokens[input] = hit;
            }
            task = hit.Task;
        }
        // The fill is everyone's who asked at once: one caller giving up stops its own wait, not the fill.
        var token = await task.WaitAsync(ct);
        if (token == null)
            lock (tokens)
                if (tokens.TryGetValue(input, out var hit) && hit.Task == task && hit.Until > time.GetUtcNow() + NoTokenFor)
                    tokens[input] = (task, time.GetUtcNow() + NoTokenFor);
        return token;
    }

    public void Forget(RepoHost host)
    {
        if (PullRequestService.CredentialInput(host) is { } input) lock (tokens) tokens.Remove(input);
    }

    private async Task<string?> QuietlyAsync(string input)
    {
        try { return await fill(input) is { Length: > 0 } token ? token : null; }
        catch (Exception) { return null; }   // kept as no credential, not as a failure every lookup would rethrow
    }

    private static async Task<string?> FillAsync(string input, GitRunner run)
    {
        var result = await run(PullRequestService.CredentialFillArgs, input, PullRequestService.CredentialEnvironment, TimeSpan.FromSeconds(20));
        if (!result.Ok) return null;
        foreach (var line in result.Text.Split('\n'))
            if (line.StartsWith("password=", StringComparison.Ordinal))
                return line[9..].Trim() is { Length: > 0 } token ? token : null;
        return null;
    }
}
