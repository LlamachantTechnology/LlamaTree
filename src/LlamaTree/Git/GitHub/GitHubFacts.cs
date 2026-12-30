using System.Text.Json;

namespace LlamaTree.Git.GitHub;

// What GitHub's REST API says of a repository and of a pull request, as far as linking one needs it: read strictly
// from the answer, with nothing filled in. A value the link stands on that the answer leaves out makes the whole
// answer unread (GitHubStatus.Invalid), never a default.

/// <summary>How one request to GitHub ended. Never null and never an exception: what could not be asked or read is one of these.</summary>
internal static class GitHubStatus
{
    /// <summary>Answered with 200 and read whole.</summary>
    public const string Ok = "ok";
    /// <summary>404 or 410. Not proof of absence: GitHub answers so for what the credential may not see.</summary>
    public const string NotFound = "notFound";
    /// <summary>401: the credential was turned down, and has been forgotten.</summary>
    public const string Unauthorized = "unauthorized";
    /// <summary>403 that is not a rate limit: the credential may not do this.</summary>
    public const string Forbidden = "forbidden";
    /// <summary>403 or 429 with GitHub's rate limit headers: asked too often.</summary>
    public const string RateLimited = "rateLimited";
    /// <summary>No answer: the connection failed.</summary>
    public const string Offline = "offline";
    /// <summary>No answer, or not all of one, within the time allowed.</summary>
    public const string TimedOut = "timedOut";
    /// <summary>GitHub answered that it failed (5xx).</summary>
    public const string ServerError = "serverError";
    /// <summary>GitHub answered with a redirect, which is never followed.</summary>
    public const string Redirected = "redirected";
    /// <summary>The answer is larger than is read.</summary>
    public const string TooLarge = "tooLarge";
    /// <summary>The answer is not what was asked for: not JSON, another status, or with something the link stands on left out.</summary>
    public const string Invalid = "invalid";
    /// <summary>Nothing was sent: the host is not one requests go to.</summary>
    public const string NotAllowed = "notAllowed";
    /// <summary>Nothing was sent: a name, a number or a commit is not one LlamaTree puts into an address. That says nothing of the host.</summary>
    public const string NameRefused = "nameRefused";
}

/// <summary>What one request came to.</summary>
/// <param name="Status">A <see cref="GitHubStatus"/>.</param>
/// <param name="Value">What was read; there exactly when the status is <see cref="GitHubStatus.Ok"/>.</param>
/// <param name="Message">For a person, in LlamaTree's own words: nothing GitHub sent is in it.</param>
/// <param name="ResetAt">When GitHub says to ask again, for <see cref="GitHubStatus.RateLimited"/> when its headers say.</param>
/// <param name="More">GitHub has more of the list than this page.</param>
/// <param name="Authenticated">Whether a credential was sent with the request.</param>
internal sealed record GitHubAnswer<T>(string Status, T? Value, string Message, DateTimeOffset? ResetAt = null, bool More = false, bool Authenticated = false) where T : class
{
    public bool Ok => Status == GitHubStatus.Ok && Value != null;
}

/// <summary>A repository as another answer names it: by the ids GitHub gives it, which stay when it is renamed or moved, and by its name now.</summary>
/// <param name="Id">GitHub's number for it.</param>
/// <param name="NodeId">GitHub's own id for it ("R_…"): what a <see cref="Teams.Engineering.PullRequests.PrLink"/> names a repository by.</param>
/// <param name="Owner">The login of who owns it now.</param>
/// <param name="Name">Its name now, without the owner.</param>
internal sealed record GitHubRepoRef(long Id, string NodeId, string Owner, string Name)
{
    /// <summary>"owner/name", to show and to ask by. Never an identity.</summary>
    public string FullName => Owner + "/" + Name;
}

/// <summary>A repository, from <c>GET /repos/{owner}/{repo}</c>.</summary>
/// <param name="Private">Whether only some may see it.</param>
/// <param name="Fork">Whether it is a fork.</param>
/// <param name="Parent">For a fork, the repository it was forked from.</param>
/// <param name="Source">For a fork, the repository the whole network of forks began from.</param>
internal sealed record GitHubRepository(GitHubRepoRef Ref, bool Private, bool Fork, GitHubRepoRef? Parent, GitHubRepoRef? Source);

/// <summary>One side of a pull request: the branch, the commit it is at, and the repository it is in.</summary>
/// <param name="Ref">The branch's name as GitHub gives it (short, "fix").</param>
/// <param name="Sha">The commit, in full.</param>
/// <param name="Owner">The login GitHub names for this side; for a head whose repository is gone, all that is left of whose it was.</param>
/// <param name="Repo">The repository; null when it is gone (a fork that was deleted).</param>
internal sealed record GitHubPullSide(string Ref, string Sha, string? Owner, GitHubRepoRef? Repo);

/// <summary>A pull request, from <c>GET /repos/{owner}/{repo}/pulls/{number}</c> or one entry of the list.</summary>
/// <param name="NodeId">GitHub's own id for it ("PR_…").</param>
/// <param name="State">"open" or "closed", as GitHub says.</param>
/// <param name="Merged">Whether it was merged; null where the answer doesn't say (the list doesn't).</param>
/// <param name="Title">Its title: text someone else wrote, cut to a length and with nothing in it that isn't to be seen. To be shown as text only.</param>
/// <param name="HtmlUrl">Its page, as GitHub gives it.</param>
internal sealed record GitHubPull(int Number, string NodeId, string State, bool? Merged, bool Draft, string Title, string HtmlUrl, GitHubPullSide Head, GitHubPullSide Base);

/// <summary>A page of pull requests.</summary>
internal sealed record GitHubPullList(IReadOnlyList<GitHubPull> Items);

/// <summary>Something was read, and nothing of it is kept: what a probe of whether it can be read comes to.</summary>
internal sealed record GitHubRead
{
    public static readonly GitHubRead Done = new();
}

/// <summary>The names GitHub gives, as far as one is put into an address.</summary>
internal static class GitHubNames
{
    /// <summary>A user's or organization's login: letters, digits, "-" and "_", beginning with a letter or digit, at most 39 long.</summary>
    public static bool Owner(string? text) => text is { Length: > 0 and <= 39 } && char.IsAsciiLetterOrDigit(text[0]) && text.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    /// <summary>Not there yet (review of G1).</summary>
    public static bool Login(string? text) => Owner(text);

    /// <summary>A repository's name: letters, digits, ".", "-" and "_", at most 100 long, and not "." or "..".</summary>
    public static bool Repo(string? text) => text is { Length: > 0 and <= 100 } and not ("." or "..") && text.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_');

    /// <summary>Whether two names are one to GitHub, which doesn't tell upper case from lower in them.</summary>
    public static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}

/// <summary>Reads GitHub's answers into the records above. Anything required that is missing or of the wrong sort is <see cref="FormatException"/>, which the client turns into <see cref="GitHubStatus.Invalid"/>.</summary>
internal static class GitHubJson
{
    /// <summary>The longest title that is kept.</summary>
    public const int MaxTitle = 300;

    public static GitHubRepository Repository(JsonElement o) => new(RepoRef(o), Bool(o, "private"), Bool(o, "fork"), OptionalRepo(o, "parent"), OptionalRepo(o, "source"));

    public static GitHubPull Pull(JsonElement o)
    {
        var number = o.TryGetProperty("number", out var n) && n.ValueKind == JsonValueKind.Number && n.TryGetInt32(out var i) && i > 0 ? i : throw Left("number");
        bool? merged = Object(o).TryGetProperty("merged", out var m) ? m.ValueKind switch { JsonValueKind.True => true, JsonValueKind.False => false, _ => throw Left("merged") } : null;
        return new(number, Text(o, "node_id"), Text(o, "state"), merged, Bool(o, "draft"), Shown(Text(o, "title", allowEmpty: true)), Text(o, "html_url"), Side(o, "head"), Side(o, "base"));
    }

    public static GitHubPullList Pulls(JsonElement list) =>
        list.ValueKind == JsonValueKind.Array ? new([.. list.EnumerateArray().Select(Pull)]) : throw new FormatException("GitHub's answer is not a list.");

    private static GitHubPullSide Side(JsonElement pull, string name)
    {
        var side = pull.TryGetProperty(name, out var s) && s.ValueKind == JsonValueKind.Object ? s : throw Left(name);
        var owner = side.TryGetProperty("user", out var u) && u.ValueKind == JsonValueKind.Object && u.TryGetProperty("login", out var l) && l.ValueKind == JsonValueKind.String ? l.GetString() : null;
        return new(Text(side, "ref"), Text(side, "sha"), owner, OptionalRepo(side, "repo"));
    }

    private static GitHubRepoRef? OptionalRepo(JsonElement o, string name) =>
        !o.TryGetProperty(name, out var r) || r.ValueKind == JsonValueKind.Null ? null : r.ValueKind == JsonValueKind.Object ? RepoRef(r) : throw Left(name);

    private static GitHubRepoRef RepoRef(JsonElement o)
    {
        var id = Object(o).TryGetProperty("id", out var n) && n.ValueKind == JsonValueKind.Number && n.TryGetInt64(out var i) && i > 0 ? i : throw Left("id");
        var owner = o.TryGetProperty("owner", out var w) && w.ValueKind == JsonValueKind.Object ? Text(w, "login") : throw Left("owner");
        return new(id, Text(o, "node_id"), owner, Text(o, "name"));
    }

    private static JsonElement Object(JsonElement o) => o.ValueKind == JsonValueKind.Object ? o : throw new FormatException("GitHub's answer is not an object.");

    private static string Text(JsonElement o, string name, bool allowEmpty = false) =>
        Object(o).TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { } text && (allowEmpty || text.Length > 0) ? text : throw Left(name);

    private static bool Bool(JsonElement o, string name) =>
        Object(o).TryGetProperty(name, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : throw Left(name);

    private static FormatException Left(string name) => new($"GitHub's answer leaves out \"{name}\", or gives it as something else.");

    /// <summary>Text someone else wrote, to show: on one line, nothing that isn't to be seen, and no longer than <see cref="MaxTitle"/>.</summary>
    internal static string Shown(string text)
    {
        var clean = new string([.. text.Select(c => char.IsControl(c) || c is '\u2028' or '\u2029' or (>= '\u202a' and <= '\u202e') or (>= '\u2066' and <= '\u2069') ? ' ' : c)]).Trim();
        return clean.Length <= MaxTitle ? clean : clean[..(char.IsHighSurrogate(clean[MaxTitle - 1]) ? MaxTitle - 1 : MaxTitle)] + "…";
    }
}
