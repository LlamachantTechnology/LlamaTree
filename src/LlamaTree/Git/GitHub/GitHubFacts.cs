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
    /// <summary>304 to a question asked unless changed: what was read before still stands. Only <see cref="GitHubClient.ReadAsync"/> ends so.</summary>
    public const string NotModified = "notModified";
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

    /// <summary>
    /// A login as GitHub names whoever a branch is of: an <see cref="Owner"/>, or an app's ("dependabot[bot]"). An app
    /// owns no repository, so this is never put into an address: it is only shown.
    /// </summary>
    public static bool Login(string? text) => Owner(text) || text != null && text.EndsWith("[bot]", StringComparison.Ordinal) && Owner(text[..^5]);

    /// <summary>An id GitHub gives ("R_kgDO…", "PR_kwDO…", or the older base64 kind): letters, digits and the marks those use, nothing unseen, at most 200 long.</summary>
    public static bool NodeId(string? text) => text is { Length: > 0 and <= 200 } && text.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '=' or '+' or '/' or ':' or '.');

    /// <summary>A repository's name: letters, digits, ".", "-" and "_", at most 100 long, and not "." or "..".</summary>
    public static bool Repo(string? text) => text is { Length: > 0 and <= 100 } and not ("." or "..") && text.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_');

    /// <summary>Whether two names are one to GitHub, which doesn't tell upper case from lower in them.</summary>
    public static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Reads GitHub's answers into the records above. Anything required that is missing, of the wrong sort, out of range
/// or not a name GitHub gives is <see cref="FormatException"/>, which the client turns into
/// <see cref="GitHubStatus.Invalid"/>. Nothing else is ever thrown, whatever shape the answer is: every value is looked
/// at through <see cref="Prop"/>, which asks an element what it is before asking anything of it.
/// </summary>
internal static class GitHubJson
{
    /// <summary>The longest title that is kept.</summary>
    public const int MaxTitle = 300;

    public static GitHubRepository Repository(JsonElement o) => new(RepoRef(Whole(o)), Bool(o, "private"), Bool(o, "fork"), OptionalRepo(o, "parent"), OptionalRepo(o, "source"));

    public static GitHubPull Pull(JsonElement o)
    {
        Whole(o);
        var number = Prop(o, "number") is { ValueKind: JsonValueKind.Number } n && n.TryGetInt32(out var i) && i > 0 ? i : throw Left("number");
        bool? merged = Prop(o, "merged").ValueKind switch { JsonValueKind.Undefined => null, JsonValueKind.True => true, JsonValueKind.False => false, _ => throw Left("merged") };
        var node = Text(o, "node_id");
        if (!GitHubNames.NodeId(node)) throw Left("node_id");
        // "open" or "closed" today. Whatever it is, it is a word: it is shown beside a pull request that isn't open.
        var state = Text(o, "state");
        if (state.Length > 20 || !state.All(c => char.IsAsciiLetter(c) || c == '_')) throw Left("state");
        return new(number, node, state, merged, Bool(o, "draft"), Shown(Text(o, "title", allowEmpty: true)), Text(o, "html_url"), Side(o, "head"), Side(o, "base"));
    }

    public static GitHubPullList Pulls(JsonElement list) =>
        list.ValueKind == JsonValueKind.Array ? new([.. list.EnumerateArray().Select(Pull)]) : throw new FormatException("GitHub's answer is not a list.");

    /// <summary>The property, or an element that is nothing (<see cref="JsonValueKind.Undefined"/>) when <paramref name="o"/> is not an object or has none of that name. Never throws.</summary>
    private static JsonElement Prop(JsonElement o, string name) => o.ValueKind == JsonValueKind.Object && o.TryGetProperty(name, out var value) ? value : default;

    private static JsonElement Whole(JsonElement o) => o.ValueKind == JsonValueKind.Object ? o : throw new FormatException("GitHub's answer is not an object.");

    private static GitHubPullSide Side(JsonElement pull, string name)
    {
        var side = Prop(pull, name) is { ValueKind: JsonValueKind.Object } s ? s : throw Left(name);
        // Whose it is, when said, is a login: it is shown, so it is held to what a login can be.
        var owner = Prop(side, "user") switch
        {
            { ValueKind: JsonValueKind.Undefined or JsonValueKind.Null } => null,
            { ValueKind: JsonValueKind.Object } user when Prop(user, "login") is { ValueKind: JsonValueKind.String } l && GitHubNames.Login(l.GetString()) => l.GetString(),
            _ => throw Left(name + ".user.login"),
        };
        return new(Text(side, "ref"), Text(side, "sha"), owner, OptionalRepo(side, "repo"));
    }

    private static GitHubRepoRef? OptionalRepo(JsonElement o, string name) => Prop(o, name) switch
    {
        { ValueKind: JsonValueKind.Undefined or JsonValueKind.Null } => null,
        { ValueKind: JsonValueKind.Object } r => RepoRef(r),
        _ => throw Left(name),
    };

    private static GitHubRepoRef RepoRef(JsonElement o)
    {
        var id = Prop(o, "id") is { ValueKind: JsonValueKind.Number } n && n.TryGetInt64(out var i) && i > 0 ? i : throw Left("id");
        string node = Text(o, "node_id"), owner = Text(Prop(o, "owner") is { ValueKind: JsonValueKind.Object } w ? w : throw Left("owner"), "login"), name = Text(o, "name");
        // A repository's names go into addresses and onto the screen: only what GitHub gives a repository and its owner is taken.
        if (!GitHubNames.NodeId(node)) throw Left("node_id");
        if (!GitHubNames.Owner(owner)) throw Left("owner.login");
        if (!GitHubNames.Repo(name)) throw Left("name");
        return new(id, node, owner, name);
    }

    private static string Text(JsonElement o, string name, bool allowEmpty = false) =>
        Prop(o, name) is { ValueKind: JsonValueKind.String } v && v.GetString() is { } text && (allowEmpty || text.Length > 0) ? text : throw Left(name);

    private static bool Bool(JsonElement o, string name) => Prop(o, name).ValueKind switch { JsonValueKind.True => true, JsonValueKind.False => false, _ => throw Left(name) };

    private static FormatException Left(string name) => new($"GitHub's answer leaves out \"{name}\", or gives it as something that can't be taken.");

    /// <summary>
    /// Text to show that someone else wrote, or that has such text in it: the one way anything GitHub sent reaches
    /// the screen. On one line; nothing that isn't seen (control characters, the marks that turn the direction of
    /// writing round, every other character that only formats, in whichever plane, half a surrogate pair, and the
    /// letters and marks that are known to show as nothing: <see cref="Filler"/>); every kind of space and every end
    /// of a line is a plain space; no longer than <paramref name="max"/>. What isn't seen is taken out, never made a
    /// space: a word split by it ("to", U+200B, "ken") is one word again here, so whoever looks for something in what
    /// is shown looks at what a reader sees. The two joiners that scripts and emoji are written with (U+200C, U+200D)
    /// are kept, since Persian and joined emoji are not written without them, and so is the mark that makes an emoji
    /// of a character; so a word split by a joiner is still split here, and a detector that must not be fooled by
    /// that takes them out for itself. For a name use <see cref="ShownName"/>, which keeps neither. A character made
    /// to look like another (a Cyrillic "а") is not told apart here: what is shown is checked by its ids, not by how
    /// names read.
    /// The credential is not looked for here: the client takes it out of an answer as it reads it
    /// (<see cref="CredentialScrub"/>), which is the only place that knows it.
    /// </summary>
    /// <summary>
    /// A letter, a symbol or a mark that Unicode doesn't class as formatting and that still shows as nothing: the
    /// Hangul fillers (U+115F, U+1160, U+3164, U+FFA0), the blank Braille pattern (U+2800), the Khmer inherent vowels
    /// (U+17B4, U+17B5), the combining grapheme joiner (U+034F), the Mongolian variation selectors and vowel separator
    /// (U+180B to U+180F), and the variation selectors but the two that choose between text and emoji (U+FE00 to
    /// U+FE0D, U+E0100 to U+E01EF). A list, so not every such character there is or will be.
    /// </summary>
    private static bool Filler(int c) => c is 0x034F or 0x115F or 0x1160 or 0x17B4 or 0x17B5 or (>= 0x180B and <= 0x180F) or 0x2800 or 0x3164 or 0xFFA0
        or (>= 0xFE00 and <= 0xFE0D) or (>= 0xE0100 and <= 0xE01EF);

    internal static string Shown(string? text, int max = MaxTitle) => Seen(text, max, joiners: true);

    /// <summary>
    /// A name GitHub sent, to show and to match (a check, a workflow, a login, a branch): as <see cref="Shown"/>, and
    /// without the two joiners (U+200C, U+200D) too, which show as nothing between Latin letters and would make
    /// another name of the same letters. A name written in a script that needs them, or with a joined emoji, shows
    /// without the joining: its letters and its emoji are all there, side by side.
    /// </summary>
    internal static string ShownName(string? text, int max = MaxTitle) => Seen(text, max, joiners: false);

    private static string Seen(string? text, int max, bool joiners)
    {
        static bool Unseen(System.Text.Rune r) => Filler(r.Value) || System.Text.Rune.GetUnicodeCategory(r) is System.Globalization.UnicodeCategory.Control or System.Globalization.UnicodeCategory.Format
            or System.Globalization.UnicodeCategory.LineSeparator or System.Globalization.UnicodeCategory.ParagraphSeparator or System.Globalization.UnicodeCategory.PrivateUse
            or System.Globalization.UnicodeCategory.Surrogate or System.Globalization.UnicodeCategory.OtherNotAssigned or System.Globalization.UnicodeCategory.SpaceSeparator;
        var kept = new System.Text.StringBuilder();
        // By whole characters: half a pair reads as U+FFFD here, which is shown as what it is.
        foreach (var rune in (text ?? "").EnumerateRunes())
        {
            if (rune.Value is 0x200C or 0x200D) { if (joiners) kept.Append(rune.ToString()); }
            else if (System.Text.Rune.IsWhiteSpace(rune)) kept.Append(' ');   // a space of any kind, a tab, an end of a line
            else if (!Unseen(rune)) kept.Append(rune.ToString());
        }
        var clean = kept.ToString().Trim();
        return clean.Length <= max ? clean : clean[..(char.IsHighSurrogate(clean[max - 1]) ? max - 1 : max)].TrimEnd() + "…";
    }
}
