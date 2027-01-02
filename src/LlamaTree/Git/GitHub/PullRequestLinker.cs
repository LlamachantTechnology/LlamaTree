using System.Globalization;
using LlamaTree.Teams.Engineering.Facts;
using LlamaTree.Teams.Engineering.PullRequests;

namespace LlamaTree.Git.GitHub;

/// <summary>
/// Finds the pull request a run is to be linked to, and checks it, without linking anything: the result is offered
/// to the person, and a run is linked only by their own <see cref="Teams.Engineering.LinkPullRequest"/>.
/// <para>
/// The repository comes from the checkout's own git configuration, and only once the person trusts that
/// (<see cref="RepoTrust"/>). The pull request comes from an address the person pastes (<see cref="FromUrlAsync"/>),
/// from the ones GitHub lists for a branch (<see cref="DiscoverAsync"/>), or from one of those the person chose
/// (<see cref="ChooseAsync"/>). Whichever way, it is then read from GitHub by its number and everything a link stands
/// on is checked: that the repository answering is the one asked and the one the pull request is into, by the ids
/// GitHub gives and never by name; that its page is on the host that was asked; both refs in full, both commits by
/// their full ids; whose the branch is and whether its repository is a fork or gone; that it is open; and that the
/// checkout is of a repository it belongs to. More than one that fits is never narrowed to the first: they are listed.
/// </para>
/// <para>Everything here reads. Nothing is fetched into the checkout, written to it, or changed on GitHub.</para>
/// </summary>
internal sealed class PullRequestLinker(GitHubClient client, PullRequestLinker.GitRead? git = null)
{
    /// <summary>How git is asked something of a checkout. The app's own is <see cref="GitService.RunAsync"/>, which refuses while the checkout's settings are not trusted; a test gives one that fails where it says.</summary>
    internal delegate Task<GitResult> GitRead(string root, string[] args, CancellationToken ct);

    /// <summary>
    /// How many repositories on GitHub.com a checkout's remotes may name between them for all of them to be looked
    /// through. With more, a branch is not said to have no pull request, and a repository is looked for among the
    /// first of them only.
    /// </summary>
    public const int MaxRemotes = 4;

    private static readonly GitRead Git = (root, args, ct) => GitService.RunAsync(root, args, ct: ct);

    private readonly GitRead git = git ?? Git;

    private static readonly string[] Tabs = ["files", "commits", "checks", "changes"];

    // ---------------------------------------------------------------- the address a person pastes

    /// <summary>
    /// The pull request a page's address names: <c>https://{host}/{owner}/{repo}/pull/{number}</c>, with one of the
    /// page's own tabs, a query or a fragment after it. Null for anything else: another scheme, a name or password
    /// or a port in it, a path that goes anywhere by "..", an escaped character, another kind of page. Whether the
    /// host is one that is asked is not decided here (<see cref="GitHubClient.Allows"/>).
    /// </summary>
    public static PrAddress? ParseUrl(string? text)
    {
        var t = text?.Trim();
        if (t is not { Length: > 0 and <= 2000 } || t.Any(c => char.IsControl(c) || char.IsWhiteSpace(c) || c is '\\' or '%')) return null;
        if (!t.StartsWith("https://", StringComparison.Ordinal)) return null;
        var rest = t["https://".Length..];
        var cut = rest.IndexOfAny(['?', '#']);
        var parts = (cut < 0 ? rest : rest[..cut]).Split('/');
        if (parts.Length < 5) return null;
        var host = parts[0].ToLowerInvariant();
        if (!FactRules.Host(host) || !GitHubNames.Owner(parts[1]) || !GitHubNames.Repo(parts[2]) || parts[3] != "pull") return null;
        if (parts[4] is not { Length: > 0 and <= 10 } digits || digits[0] == '0' || !digits.All(char.IsAsciiDigit)
            || !int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var number) || number <= 0) return null;
        var after = parts[5..];
        if (after is [.., ""]) after = after[..^1];
        if (after.Length > 2 || after.Length > 0 && !Tabs.Contains(after[0]) || after.Skip(1).Any(p => p.Length is 0 or > 100 || !p.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.') || p is "." or "..")) return null;
        return new PrAddress(host, parts[1], parts[2], number);
    }

    // ---------------------------------------------------------------- the repository here

    /// <summary>
    /// Which repositories on GitHub a checkout's branch belongs to, read from the checkout's git configuration: the
    /// one it is fetched from (<see cref="LocalRemote.Host"/>: its remote's, else origin's) and the one it is pushed
    /// to (<see cref="LocalRemote.Push"/>), which is where a pull request from it has its head. Not read at all while
    /// the repository's own settings are not trusted: the answer then is <see cref="PrReason.Untrusted"/>, and when
    /// its settings change after that it is asked about again. Nothing is sent anywhere by this.
    /// <para>
    /// Where it is pushed is said only when it is known for a fact, by two things together. A setting names the
    /// remote: <c>branch.&lt;name&gt;.pushRemote</c>, else <c>remote.pushDefault</c>, else the remote of the branch's
    /// upstream. (Not origin for want of any of these: that is where git would push, not where anything was pushed.)
    /// And git has its own record of the branch on that remote (<c>refs/remotes/&lt;remote&gt;/&lt;name&gt;</c>, which
    /// a push or a fetch leaves), under the name <c>push.default</c> settles: the branch's own for current and
    /// matching, and for simple (git's default) unless its upstream is on that same remote under another name, which
    /// git then doesn't push by itself; its upstream's name for upstream. The repository is the one at that remote's
    /// push address (pushurl, pushInsteadOf and insteadOf included).
    /// </para>
    /// <para>
    /// Otherwise nothing is guessed and <see cref="LocalRemote.PushReason"/> says why: no upstream and no push remote
    /// (also an upstream that is a branch here), no record of the branch on the remote, a push refspec on the remote,
    /// push.default = nothing, an upstream of another name under simple, several push addresses, a remote that isn't
    /// there or isn't on GitHub.com, or a setting that couldn't be read (<see cref="PrReason.SettingsUnread"/>: git
    /// failing is not the setting being unset). A branch someone pushed by hand somewhere else than these say is not
    /// known of here; <see cref="DiscoverAsync"/> looks in the checkout's other remotes for that.
    /// </para>
    /// </summary>
    public static Task<LocalRemote> RemoteAsync(string root, string? branch, CancellationToken ct = default) => RemoteAsync(root, branch, Git, true, ct);

    /// <summary>The same, asked of git through <paramref name="git"/>.</summary>
    internal static Task<LocalRemote> RemoteAsync(string root, string? branch, GitRead git, CancellationToken ct = default) => RemoteAsync(root, branch, git, true, ct);

    /// <param name="pushed">Whether where the branch is pushed is asked for too. Only looking for a branch's pull request goes by that; what is read of a link that is there does not.</param>
    private static async Task<LocalRemote> RemoteAsync(string root, string? branch, GitRead git, bool pushed, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        try
        {
            // One gate for everything read below; each git call is also refused by GitService itself while trust is withheld.
            if (await RepoTrust.RefusalAsync(root, "link a pull request") is { } refusal) return new(PrOutcome.Incomplete, PrReason.Untrusted, refusal);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            return new(PrOutcome.Incomplete, PrReason.NoRemote, "Git couldn't be started here, so which repository this is isn't known.");
        }

        var remote = "";
        if (branch != null)
        {
            if (!FactRules.Ref("refs/heads/" + branch)) return new(PrOutcome.Incomplete, PrReason.NoBranch, "That is not a branch's name.");
            if (await SettingAsync(git, root, $"branch.{branch}.remote", ct) is not { } set)
                return new(PrOutcome.Incomplete, PrReason.SettingsUnread, "Git couldn't read this checkout's settings, so which repository this branch belongs to isn't known.");
            remote = set;
        }
        if (remote == ".") remote = "";   // its upstream is a branch here: it has no remote of its own
        var fetched = remote.Length == 0 ? "origin" : remote;
        var url = await git(root, ["remote", "get-url", "--end-of-options", fetched], ct);
        ct.ThrowIfCancellationRequested();
        if (!url.Ok || url.Text.Trim().Length == 0)
            return new(PrOutcome.Incomplete, PrReason.NoRemote, "This checkout has no remote, so there is no repository on GitHub to look for a pull request in.");
        switch (PullRequestService.ParseRemote(url.Text))
        {
            case { IsGitHub: true } host when !Named(host):
                return new(PrOutcome.Incomplete, PrReason.NameRefused, Unnamed("This checkout's remote"));
            case { IsGitHub: true } host:
                var found = new LocalRemote(PrOutcome.Found, PrReason.Verified, $"This checkout's remote is {host.Owner}/{host.Repo} on {host.Host}.", host);
                if (branch == null || !pushed) return found;
                var (push, under, reason, why) = await PushedAsync(git, root, branch, remote, host, ct);
                return found with { Push = push, PushBranch = under, PushReason = reason, PushMessage = why };
            case { }:
                return new(PrOutcome.Unsupported, PrReason.AzureDevOps, "This checkout's remote is on Azure DevOps. Its pull request can be opened from the branch as before; linking one to a run is for GitHub.com.");
            default:
                return new(PrOutcome.Unsupported, PrReason.UnknownHost, "This checkout's remote is not on GitHub.com. LlamaTree asks no other host about pull requests (GitHub Enterprise included).");
        }
    }

    /// <summary>
    /// A setting's value; "" when it isn't set, which git says by ending with 1 and nothing written; null when git
    /// couldn't say (any other ending, a refusal for want of trust, a time limit): that is not the setting being unset,
    /// and nothing is decided as though it were.
    /// </summary>
    private static async Task<string?> SettingAsync(GitRead git, string root, string name, CancellationToken ct, bool all = false)
    {
        var read = await git(root, ["config", all ? "--get-all" : "--get", name], ct);
        ct.ThrowIfCancellationRequested();
        if (read.NeedsTrust || read.TimedOut || read.Truncated) return null;
        return read.ExitCode == 0 ? read.Text.Trim() : read.ExitCode == 1 && read.Text.Trim().Length == 0 ? "" : null;
    }

    private static bool Named(RepoHost host) => GitHubNames.Owner(host.Owner) && GitHubNames.Repo(host.Repo);

    private static bool Same(RepoHost a, RepoHost b) => a.Host == b.Host && GitHubNames.Same(a.Owner, b.Owner) && GitHubNames.Same(a.Repo, b.Repo);

    private static string Unnamed(string what) =>
        what + " names an owner or a repository on GitHub.com that LlamaTree doesn't put into an address (it takes letters, digits, \"-\", \"_\" and, in a repository's name, \".\"). Nothing was asked.";

    /// <summary>Where <paramref name="branch"/> is pushed and under which name, when that is known for a fact; or why it isn't.</summary>
    /// <param name="remote">branch.&lt;name&gt;.remote, empty when it has none (or one that is this checkout itself).</param>
    private static async Task<(RepoHost? Push, string? Branch, string? Reason, string? Message)> PushedAsync(GitRead git, string root, string branch, string remote, RepoHost fetched, CancellationToken ct)
    {
        const string Paste = " Paste the pull request's address instead.";
        (RepoHost?, string?, string?, string?) Unread() => (null, null, PrReason.SettingsUnread, "Git couldn't read this checkout's settings, so where this branch is pushed isn't known." + Paste);
        (RepoHost?, string?, string?, string?) Open(string why) => (null, null, PrReason.PushMapping, why + Paste);

        if (await SettingAsync(git, root, $"branch.{branch}.pushRemote", ct) is not { } name) return Unread();
        if (name.Length == 0)
        {
            if (await SettingAsync(git, root, "remote.pushDefault", ct) is not { } everywhere) return Unread();
            name = everywhere.Length > 0 ? everywhere : remote;
        }
        // Nothing names a remote for it. Origin is where git would push it were it pushed, not somewhere it is known to be.
        if (name.Length == 0)
            return Open("This branch has no upstream and no remote set to push it to, so where it was pushed, if it was, isn't known.");
        if (name.Length > 200 || name.Any(c => char.IsControl(c) || char.IsWhiteSpace(c)))
            return (null, null, PrReason.NoRemote, "The remote this branch is pushed to can't be read from the checkout's settings." + Paste);

        var urls = await git(root, ["remote", "get-url", "--push", "--all", "--end-of-options", name], ct);
        ct.ThrowIfCancellationRequested();
        var addresses = urls.Ok ? urls.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) : [];
        if (addresses.Length == 0)
            return (null, null, PrReason.NoRemote, "The remote this branch's settings say it is pushed to isn't there, so which repository a pull request from it would be from isn't known." + Paste);
        if (addresses.Length > 1) return Open("This branch is pushed to more than one address, so which repository a pull request from it would be from isn't known.");
        RepoHost push;
        switch (PullRequestService.ParseRemote(addresses[0]))
        {
            case { IsGitHub: true } host when !Named(host): return (null, null, PrReason.NameRefused, Unnamed("The remote this branch is pushed to"));
            case { IsGitHub: true } host when host.Host == fetched.Host: push = host; break;
            case { IsGitHub: true }: return (null, null, PrReason.UnknownHost, "This branch is pushed to another host than it is fetched from." + Paste);
            case { }: return (null, null, PrReason.AzureDevOps, "This branch is pushed to Azure DevOps. Its pull request can be opened from the branch as before; linking one to a run is for GitHub.com.");
            default: return (null, null, PrReason.UnknownHost, "This branch is pushed to a remote that is not on GitHub.com. LlamaTree asks no other host about pull requests (GitHub Enterprise included).");
        }

        // A push refspec on the remote can send the branch under any name. It is not worked out here.
        if (await SettingAsync(git, root, $"remote.{name}.push", ct, all: true) is not { } mapped) return Unread();
        if (mapped.Length > 0) return Open("The remote this branch is pushed to has a push refspec in its settings, so under which name the branch is there isn't known.");
        if (await SettingAsync(git, root, $"branch.{branch}.merge", ct) is not { } merge) return Unread();
        if (await SettingAsync(git, root, "push.default", ct) is not { } mode) return Unread();

        // Its upstream on the very remote it is pushed to, when it has one there.
        var upstream = remote == name && merge.Length > 0 ? merge : null;
        var own = "refs/heads/" + branch;
        string under;
        switch (mode.ToLowerInvariant())
        {
            case "current" or "matching":
            case "" or "simple" when upstream == null || upstream == own:
                under = branch;
                break;
            case "" or "simple":
                return Open("This branch's upstream has another name than the branch, and git doesn't push it by itself then (push.default is simple), so under which name it was pushed isn't known.");
            case "upstream" or "tracking" when upstream != null && upstream.StartsWith("refs/heads/", StringComparison.Ordinal) && FactRules.Ref(upstream):
                under = upstream["refs/heads/".Length..];
                break;
            default:
                return Open("This checkout's push.default doesn't say under which name the branch is pushed, so that isn't known.");
        }

        // The settings say where it would go. That it is there is git's own record of it, which a push or a fetch leaves.
        var recorded = await git(root, ["show-ref", "--verify", "--quiet", $"refs/remotes/{name}/{under}"], ct);
        ct.ThrowIfCancellationRequested();
        return recorded.Ok ? (push, under, null, null)
            : Open("Git has no record in this checkout of this branch on the remote its settings name (it was not pushed there from here, or not fetched since), so whether it is there isn't known.");
    }

    /// <summary>
    /// Every repository on GitHub.com the checkout has a remote for, by its fetch address and its push addresses as
    /// git gives them (insteadOf and pushInsteadOf applied), each once. <c>Unread</c>: git couldn't list them.
    /// <c>Unnamed</c>: one is on GitHub.com under a name that isn't put into an address, so it can't be asked about.
    /// </summary>
    private static async Task<(List<RepoHost> Repositories, bool Unread, bool Unnamed)> RemotesAsync(GitRead git, string root, string host, CancellationToken ct)
    {
        var listed = await git(root, ["remote", "-v"], ct);
        ct.ThrowIfCancellationRequested();
        var repositories = new List<RepoHost>();
        if (!listed.Ok) return (repositories, true, false);
        var unnamed = false;
        foreach (var line in listed.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            // "name<tab>address (fetch)" or "(push)".
            var tab = line.IndexOf('\t');
            var end = line.LastIndexOf(" (", StringComparison.Ordinal);
            if (tab < 0 || end <= tab) continue;
            if (PullRequestService.ParseRemote(line[(tab + 1)..end]) is not { IsGitHub: true } at || at.Host != host) continue;
            if (!Named(at)) unnamed = true;
            else if (!repositories.Any(r => Same(r, at))) repositories.Add(at);
        }
        return (repositories, false, unnamed);
    }

    private static PrResolution Not(string outcome, string reason, string message, IReadOnlyList<PrCandidate>? candidates = null) => PrResolution.Not(outcome, reason, message, candidates);

    /// <summary>The checkout's repository on GitHub, or why nothing is asked.</summary>
    private async Task<(LocalRemote? Remote, PrResolution? Stop)> HereAsync(PrLocal local, bool pushed, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!FactRules.Id(local.LocalRepository) || local.RunId != null && !FactRules.Id(local.RunId))
            return (null, Not(PrOutcome.Incomplete, PrReason.LocalIdentity, "The repository here and the run are named by an id (not a path, and with no spaces): a link keeps them."));
        var remote = await RemoteAsync(local.Root, local.Branch, git, pushed, ct);
        return remote.Host != null ? (remote, null) : (null, Not(remote.Outcome, remote.Reason, remote.Message));
    }

    /// <summary>What was read in the course of one question, so that nothing is read twice for it.</summary>
    private sealed class Asked
    {
        public Dictionary<string, GitHubRepository> Repositories { get; } = [];
        public (List<RepoHost> Repositories, bool Unread, bool Unnamed)? Remotes { get; set; }
    }

    private async Task<(List<RepoHost> Repositories, bool Unread, bool Unnamed)> RemotesAsync(Asked asked, PrLocal local, string host, CancellationToken ct) =>
        asked.Remotes ??= await RemotesAsync(git, local.Root, host, ct);

    /// <summary>A repository read once in the course of one question, and that it answered under the name it was asked by.</summary>
    private async Task<(GitHubRepository? Repository, PrResolution? Stop)> RepoAsync(Asked asked, string host, string owner, string repo, string what, CancellationToken ct)
    {
        var key = $"{host}/{owner}/{repo}".ToLowerInvariant();
        if (asked.Repositories.TryGetValue(key, out var known)) return (known, null);
        var answer = await client.RepositoryAsync(host, owner, repo, ct);
        if (!answer.Ok) return (null, Failed(answer, what));
        if (Renamed(answer.Value!.Ref, owner, repo)) return (null, Moved());
        return (asked.Repositories[key] = answer.Value, null);
    }

    /// <summary>
    /// Finds the repository with GitHub's id <paramref name="nodeId"/> from the checkout: among the repositories its
    /// remotes name and what those are forks of. The remote of the branch first, and when that is it (or its parent,
    /// or its source) nothing else is read; else the checkout's other GitHub remotes, at most <see cref="MaxRemotes"/>
    /// in all. Where the branch is pushed plays no part. This one rule decides both which pull requests are found and
    /// what a link is later validated against, so what was found can be validated for as long as the checkout keeps
    /// the remote it was found through.
    /// </summary>
    /// <returns>
    /// The repository as it is named now, and every repository of the checkout's that was read on the way. With no
    /// repository: <c>Stop</c> when that can't be told (a remote that couldn't be read, more remotes than are looked
    /// through), and neither when the checkout has no such repository.
    /// </returns>
    private async Task<(GitHubRepoRef? Into, List<GitHubRepository> Homes, PrResolution? Stop)> ReachAsync(Asked asked, PrLocal local, LocalRemote remote, string nodeId, CancellationToken ct)
    {
        var homes = new List<GitHubRepository>();
        PrResolution? failed = null;
        var over = false;
        async Task<GitHubRepoRef?> TryAsync(RepoHost at)
        {
            var (repository, stop) = await RepoAsync(asked, at.Host, at.Owner, at.Repo, "such repository as this checkout's remote", ct);
            if (repository == null)
            {
                failed ??= stop;
                // Asked too often, turned down, or no answer: the next would end the same, so it isn't sent.
                over = stop!.Outcome is PrOutcome.RateLimited or PrOutcome.Offline || stop.Reason == PrReason.CredentialRejected;
                return null;
            }
            if (homes.All(h => h.Ref.NodeId != repository.Ref.NodeId)) homes.Add(repository);
            return new[] { repository.Ref, repository.Parent, repository.Source }.FirstOrDefault(r => r?.NodeId == nodeId);
        }

        if (await TryAsync(remote.Host!) is { } first) return (first, homes, null);
        if (over) return (null, homes, failed);
        var (remotes, unread, _) = await RemotesAsync(asked, local, remote.Host!.Host, ct);
        var others = remotes.Where(r => !Same(r, remote.Host)).ToList();
        foreach (var other in others.Take(MaxRemotes - 1))
        {
            if (await TryAsync(other) is { } found) return (found, homes, null);
            if (over) break;
        }
        if (failed != null) return (null, homes, failed);
        if (unread) return (null, homes, Not(PrOutcome.Incomplete, PrReason.SettingsUnread, "Git couldn't list this checkout's remotes, so whether one of them is the pull request's repository isn't known."));
        if (others.Count > MaxRemotes - 1)
            return (null, homes, Not(PrOutcome.Incomplete, PrReason.Truncated, $"This checkout has remotes for more than {MaxRemotes} repositories on GitHub, and the pull request's is not among the first of them. The rest were not looked through."));
        return (null, homes, null);
    }

    /// <summary>GitHub calls it a fork and doesn't say of what: what it could be linked to can't all be known.</summary>
    private static bool Orphan(GitHubRepository r) => r.Fork && r.Parent == null && r.Source == null;

    // ---------------------------------------------------------------- finding one

    /// <summary>The pull request whose page the person pasted the address of, read and checked.</summary>
    public async Task<PrResolution> FromUrlAsync(PrLocal local, string url, CancellationToken ct = default)
    {
        var (remote, stop) = await HereAsync(local, false, ct);
        if (stop != null) return stop;
        return ParseUrl(url) is { } address ? await BindAsync(local, remote!, address, new Asked(), null, ct)
            : Not(PrOutcome.Unsupported, PrReason.NotPullRequestUrl, "That is not the address of a pull request's page (https://github.com/owner/repository/pull/number).");
    }

    /// <summary>The pull request the person chose from the ones listed (<see cref="PrCandidate.Address"/>), read again by its number and checked.</summary>
    public async Task<PrResolution> ChooseAsync(PrLocal local, PrAddress address, CancellationToken ct = default)
    {
        var (remote, stop) = await HereAsync(local, false, ct);
        if (stop != null) return stop;
        return FactRules.Host(address.Host) && GitHubNames.Owner(address.Owner) && GitHubNames.Repo(address.Repo) && address.Number > 0 ? await BindAsync(local, remote!, address, new Asked(), null, ct)
            : Not(PrOutcome.Unsupported, PrReason.NotPullRequestUrl, "That is not a pull request's address.");
    }

    /// <summary>
    /// The open pull requests from the branch <see cref="PrLocal.Branch"/>. Nothing is said of it unless where it is
    /// pushed is known for a fact (<see cref="RemoteAsync(string, string?, CancellationToken)"/>): otherwise the
    /// outcome is <see cref="PrOutcome.Incomplete"/> (or unsupported, for another service), never absent.
    /// <para>
    /// Asked for: the branch as it is pushed, and, as a branch pushed by hand leaves no setting, a branch of its
    /// name in every other repository on GitHub.com the checkout has a remote for (at most <see cref="MaxRemotes"/>
    /// repositories in all; with more, incomplete). Each into every one of those repositories and into what each is a
    /// fork of. A pull request counts only when GitHub says its branch is in the very repository asked for, by id:
    /// another fork's branch of the same name is another pull request, whatever a list filtered by names returns.
    /// </para>
    /// <para>
    /// None is <see cref="PrOutcome.Absent"/> only when every one of those lists was read whole, and the answer says
    /// which they were (<see cref="PrResolution.LookedFor"/>, <see cref="PrResolution.LookedIn"/>). One is found only
    /// when every list was read too: with a list unread or cut short, or a fork that doesn't say what it is a fork of,
    /// what was seen is listed as found so far and none is taken for the one. More than one are listed, and none is chosen.
    /// </para>
    /// </summary>
    public async Task<PrResolution> DiscoverAsync(PrLocal local, CancellationToken ct = default)
    {
        var (remote, stop) = await HereAsync(local, true, ct);
        if (stop != null) return stop;
        if (local.Branch is not { Length: > 0 } || local.Branch.StartsWith('(') || !FactRules.Ref("refs/heads/" + local.Branch))
            return Not(PrOutcome.Incomplete, PrReason.NoBranch, "There is no branch to look for a pull request from (HEAD is detached). Paste the pull request's address instead.");
        if (remote!.Push is not { } pushed || remote.PushBranch is not { } branch)
            return Not(remote.PushReason is PrReason.AzureDevOps or PrReason.UnknownHost ? PrOutcome.Unsupported : PrOutcome.Incomplete, remote.PushReason ?? PrReason.PushMapping,
                remote.PushMessage ?? "Where this branch is pushed isn't known. Paste the pull request's address instead.");

        var asked = new Asked();
        var (remotes, unread, unnamed) = await RemotesAsync(asked, local, pushed.Host, ct);
        if (unread) return Not(PrOutcome.Incomplete, PrReason.SettingsUnread, "Git couldn't list this checkout's remotes, so not every repository the branch may be in was looked in. Paste the pull request's address instead.");
        if (unnamed) return Not(PrOutcome.Incomplete, PrReason.NameRefused, Unnamed("One of this checkout's remotes"));
        // Where it is pushed first, then where it is fetched from, then the rest.
        var places = new List<RepoHost> { pushed };
        foreach (var other in remotes.Prepend(remote.Host!))
            if (!places.Any(p => Same(p, other))) places.Add(other);
        if (places.Count > MaxRemotes)
            return Not(PrOutcome.Incomplete, PrReason.Truncated, $"This checkout has remotes for more than {MaxRemotes} repositories on GitHub, so not every one the branch may be in was looked in. Paste the pull request's address instead.");

        var homes = new List<GitHubRepository>();
        foreach (var place in places)
        {
            var (repository, lost) = await RepoAsync(asked, place.Host, place.Owner, place.Repo, "such repository as this checkout's remote", ct);
            if (lost != null) return lost;
            if (homes.All(h => h.Ref.NodeId != repository!.Ref.NodeId)) homes.Add(repository!);
        }
        // The branch as it is pushed, and a branch of its name in each other remote.
        var heads = new List<(GitHubRepoRef From, string Branch)> { (homes[0].Ref, branch) };
        foreach (var home in homes.Skip(1))
            foreach (var name in new[] { branch, local.Branch }.Distinct())
                heads.Add((home.Ref, name));
        var into = new List<GitHubRepoRef>();
        foreach (var target in homes.SelectMany(h => new[] { h.Ref, h.Parent, h.Source }))
            if (target != null && into.All(r => r.NodeId != target.NodeId)) into.Add(target);

        var candidates = new List<PrCandidate>();
        var more = false;
        foreach (var (from, name) in heads)
            foreach (var target in into)
            {
                var list = await client.OpenPullRequestsAsync(pushed.Host, target.Owner, target.Name, from.Owner, name, ct);
                // One list that can't be read leaves what is in it unknown: neither none nor only one can be said.
                if (!list.Ok) return Failed(list, $"list of pull requests of {target.FullName}", candidates);
                more |= list.More;
                foreach (var pull in list.Value!.Items)
                {
                    if (pull.State != "open" || pull.Head.Ref != name || pull.Head.Repo?.NodeId != from.NodeId || pull.Base.Repo?.NodeId != target.NodeId) continue;
                    if (Candidate(pushed.Host, pull) is not { } candidate)
                        return Not(PrOutcome.Incomplete, PrReason.Unread, $"GitHub's list of pull requests of {target.FullName} has one in it that can't be read whole.", candidates);
                    if (candidates.All(c => c.BaseRepositoryId != candidate.BaseRepositoryId || c.Number != candidate.Number)) candidates.Add(candidate);
                }
            }
        var soFar = candidates.Count switch { 0 => "", 1 => " One was found so far; it is not known to be the only one.", _ => $" {candidates.Count} were found so far." };
        if (more) return Not(PrOutcome.Incomplete, PrReason.Truncated, "GitHub has more pull requests for this branch than were read, so which one it is can't be said." + soFar + " Paste the pull request's address instead.", candidates);
        // A fork's pull requests are mostly into what it is a fork of. Not told what that is, that list was not read.
        if (homes.FirstOrDefault(Orphan) is { } orphan)
            return Not(PrOutcome.Incomplete, PrReason.Unread, $"GitHub says {orphan.Ref.FullName} is a fork and doesn't say of what, so the repository a pull request from it would be into was not looked in." + soFar + " Paste the pull request's address instead.", candidates);
        return candidates.Count switch
        {
            0 => PrResolution.NoneOpen([.. heads.Select(h => $"{h.From.Owner}:{h.Branch}")], [.. into.Select(r => r.FullName)]),
            1 => await BindAsync(local, remote, candidates[0].Address, asked, null, ct),
            _ => Not(PrOutcome.Ambiguous, PrReason.SeveralOpen, $"{candidates.Count} open pull requests are from this branch ({string.Join(", ", heads.Select(h => $"{h.From.Owner}:{h.Branch}"))}). Choose one: none is chosen for you.", candidates),
        };
    }

    // ---------------------------------------------------------------- a link that is there already

    /// <summary>
    /// Checks a link a run already has against GitHub as it is now. Found, with that very link, when everything it
    /// names is still so. It goes by what the link binds and nothing else: the repository it is into is looked for by
    /// the id the link names, from the checkout's remotes (<see cref="ReachAsync"/>, the rule a pull request is found
    /// by), and where the branch is pushed today plays no part. So whatever was found can be validated, a repository
    /// renamed or moved is still found, and one of the same name with another id (or a pull request of the same number
    /// with another id, another branch or another repository behind it) is not the one linked:
    /// <see cref="PrReason.RepositoryChanged"/> or <see cref="PrReason.PullRequestChanged"/>, to be linked again by the person.
    /// </summary>
    public async Task<PrResolution> ValidateAsync(PrLocal local, PrLink link, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (link.Problem is { } problem) return Not(PrOutcome.Incomplete, PrReason.Unread, problem);
        if (link.State != PrLinkState.Confirmed) return Not(PrOutcome.Incomplete, PrReason.Unread, "That link has no pull request yet: it is confirmed first, once its draft is made.");
        return await AgainAsync(local, link, link.Number!.Value, ct);
    }

    /// <summary>
    /// Puts the pull request that was made in place of the pending link a draft was prepared under: read back by its
    /// number, it has to be into the repository and branch, and from the repository and branch, the pending link
    /// names. Then the link is <see cref="PrLink.Confirm"/>ed with the number and the pull request's own id as read.
    /// </summary>
    public async Task<PrResolution> ConfirmAsync(PrLocal local, PrLink pending, int number, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (pending.Problem is { } problem) return Not(PrOutcome.Incomplete, PrReason.Unread, problem);
        if (pending.State != PrLinkState.Pending) return Not(PrOutcome.Incomplete, PrReason.NotPending, "That link has its pull request already.");
        if (number <= 0) return Not(PrOutcome.Unsupported, PrReason.NotPullRequestUrl, "That is not a pull request's number.");
        return await AgainAsync(local, pending, number, ct);
    }

    private async Task<PrResolution> AgainAsync(PrLocal local, PrLink expected, int number, CancellationToken ct)
    {
        if (expected.LocalRepository != local.LocalRepository || expected.RunId != local.RunId)
            return Not(PrOutcome.Incomplete, PrReason.LocalIdentity, "That link is of another checkout or another run than this one.");
        if (!client.Allows(expected.Host)) return Not(PrOutcome.Unsupported, PrReason.HostNotAllowed, "That link is on a host LlamaTree doesn't ask.");
        var (remote, stop) = await HereAsync(local, false, ct);
        if (stop != null) return stop;
        if (remote!.Host!.Host != expected.Host) return Not(PrOutcome.Incomplete, PrReason.RepositoryChanged, "This checkout's remote is on another host than the link.");
        var asked = new Asked();
        // By id, never by name, and by the same rule a pull request is found by (BindAsync).
        var (into, _, lost) = await ReachAsync(asked, local, remote, expected.BaseRepositoryId, ct);
        if (lost != null) return lost;
        if (into == null)
            return Not(PrOutcome.Incomplete, PrReason.RepositoryChanged, "None of the repositories this checkout's remotes name now is the one the link was made for, by GitHub's id for it, nor a fork of it. Link the pull request again.");
        var bound = await BindAsync(local, remote, new PrAddress(expected.Host, into.Owner, into.Name, number), asked, expected.PendingOperation, ct);
        if (bound.Binding is not { } now) return bound;
        var want = expected.State == PrLinkState.Confirmed ? expected : expected.Confirm(number, now.Link.NodeId!);
        if (now.Link == want) return bound;
        PrCandidate[] seen = [Candidate(now)];
        return now.Link.BaseRepositoryId != want.BaseRepositoryId
            ? Not(PrOutcome.Incomplete, PrReason.RepositoryChanged, "The pull request of that number is into another repository than the link names. Link the pull request again.", seen)
            : Not(PrOutcome.Incomplete, PrReason.PullRequestChanged, "The pull request of that number is not the one the link names: its own id, its branch, the branch it is into or the repository it is from differs. Link the pull request again.", seen);
    }

    // ---------------------------------------------------------------- reading and checking one

    private static bool Renamed(GitHubRepoRef answered, string owner, string repo) => !GitHubNames.Same(answered.Owner, owner) || !GitHubNames.Same(answered.Name, repo);

    private static PrResolution Moved() => Not(PrOutcome.Incomplete, PrReason.RepositoryChanged, "GitHub answered for a repository of another name than was asked: it was renamed or moved. It has to be looked up again under the name it has now.");

    /// <param name="repositories">The repositories read already in the course of this question.</param>
    /// <param name="pendingOperation">The operation the link was pending under, which a link keeps.</param>
    private async Task<PrResolution> BindAsync(PrLocal local, LocalRemote remote, PrAddress address, Asked repositories, string? pendingOperation, CancellationToken ct)
    {
        if (!client.Allows(address.Host))
            return Not(PrOutcome.Unsupported, PrReason.HostNotAllowed, "That pull request is on a host LlamaTree doesn't ask. It asks GitHub.com only (GitHub Enterprise is not on its list).");
        if (address.Host != remote.Host!.Host) return Other();

        var (repository, gone) = await RepoAsync(repositories, address.Host, address.Owner, address.Repo, "such repository", ct);
        if (gone != null) return gone;

        var read = await client.PullRequestAsync(address.Host, address.Owner, address.Repo, address.Number, ct);
        if (read.Status == GitHubStatus.NotFound)
        {
            // The repository shows. Whether its pull requests do is another question, asked by itself.
            // Absent, of that number only: it says nothing of whether the branch has a pull request (KnownAbsent stays false).
            var listed = await client.CanListPullRequestsAsync(address.Host, address.Owner, address.Repo, ct);
            return listed.Ok ? Not(PrOutcome.Absent, PrReason.NoSuchNumber, $"{repository!.Ref.FullName} has no pull request #{address.Number}.") : Failed(listed, "such pull request");
        }
        if (!read.Ok) return Failed(read, "such pull request");
        var pull = read.Value!;

        PrResolution Unread(string what) => Not(PrOutcome.Incomplete, PrReason.Unread, $"GitHub's answer about pull request #{address.Number} can't be relied on: {what}.");
        if (pull.Number != address.Number) return Unread("it is of another number");
        if (pull.Base.Repo is not { } into) return Unread("it doesn't say which repository it is into");
        if (into.NodeId != repository!.Ref.NodeId || into.Id != repository.Ref.Id)
            return Not(PrOutcome.Incomplete, PrReason.RepositoryChanged, $"Pull request #{address.Number} is into another repository than {repository.Ref.FullName} is now, by GitHub's ids. A repository is never taken for another by its name: look the pull request up again.");
        if (ParseUrl(pull.HtmlUrl) is not { } page || page.Host != address.Host || page.Number != pull.Number || Renamed(repository.Ref, page.Owner, page.Repo) || !string.Equals(page.Url, pull.HtmlUrl, StringComparison.OrdinalIgnoreCase))
            return Unread("its page is not this pull request's page on the host that was asked");
        if (!GitIds.Full(pull.Head.Sha) || !GitIds.Full(pull.Base.Sha)) return Unread("a commit is not given by its full id");
        if (pull.Merged == null) return Unread("it doesn't say whether it was merged");
        if ((pull.Head.Repo?.Owner ?? pull.Head.Owner) is not { Length: > 0 } headOwner) return Unread("it doesn't say whose branch it is from");
        if (Candidate(address.Host, pull) is not { } candidate) return Unread("a branch's name is not one a ref can have");

        // What is taken is what can be found again from the checkout by GitHub's ids (AgainAsync looks the same way):
        // a pull request into a repository one of the checkout's remotes names, or into what one of those is a fork
        // of. One from this repository into a repository GitHub doesn't name from here (a fork of this one) is not: a
        // link to it could never be validated.
        var (reached, homes, lost) = await ReachAsync(repositories, local, remote, into.NodeId, ct);
        if (lost != null) return lost;
        if (reached == null)
            return homes.Any(Orphan) ? Unread("GitHub says this checkout's repository is a fork and doesn't say of what, so whether the pull request belongs to it can't be told") : Other();
        var relation = homes.Any(h => h.Ref.NodeId == into.NodeId) ? PrRelation.Base
            : homes.Any(h => h.Ref.NodeId == pull.Head.Repo?.NodeId) ? PrRelation.Head
            : PrRelation.Fork;

        if (pull.State != "open" || pull.Merged == true)
            return Not(PrOutcome.Unsupported, PrReason.NotOpen, $"Pull request #{pull.Number} is {(pull.Merged == true ? "merged" : pull.State == "open" ? "not open" : "closed")}. Only an open pull request is linked.", [candidate]);

        var link = new PrLink(address.Host, into.NodeId, pull.Head.Repo?.NodeId, candidate.BaseRef, candidate.HeadRef, local.LocalRepository, local.RunId, pull.Number, pull.NodeId, pendingOperation);
        return PrResolution.Found(new PrBinding(link, new PrAddress(address.Host, repository.Ref.Owner, repository.Ref.Name, pull.Number), pull.Title.Length > 0 ? pull.Title : "(no title)", pull.Head.Sha, pull.Base.Sha,
            repository.Ref.FullName, pull.Head.Repo?.FullName, headOwner, pull.Draft, pull.Head.Repo?.NodeId != into.NodeId, relation, client.Time.GetUtcNow()));
    }

    private static PrResolution Other() => Not(PrOutcome.Unsupported, PrReason.OtherRepository,
        "That pull request belongs to another repository than this checkout's: its remote is neither the repository the pull request is into, nor the fork it is from, nor another fork of that repository.");

    /// <summary>A pull request as one to show and choose by; null when a branch's name is not one a ref can have, or its repository isn't said.</summary>
    private static PrCandidate? Candidate(string host, GitHubPull pull)
    {
        if (pull.Base.Repo is not { } into) return null;
        string baseRef = "refs/heads/" + pull.Base.Ref, headRef = "refs/heads/" + pull.Head.Ref;
        if (!FactRules.Ref(baseRef) || !FactRules.Ref(headRef) || !FactRules.Id(into.NodeId) || pull.Head.Repo is { } from && !FactRules.Id(from.NodeId)) return null;
        return new(new PrAddress(host, into.Owner, into.Name, pull.Number), pull.Title, into.FullName, into.NodeId, baseRef, pull.Head.Repo?.FullName, pull.Head.Repo?.NodeId, pull.Head.Repo?.Owner ?? pull.Head.Owner, headRef, pull.Draft,
            pull.Merged == true ? "merged" : pull.State);
    }

    private static PrCandidate Candidate(PrBinding b) =>
        new(b.Address, b.Title, b.BaseRepository, b.Link.BaseRepositoryId, b.Link.BaseRef, b.HeadRepository, b.Link.HeadRepositoryId, b.HeadOwner, b.Link.HeadRef, b.Draft, "open");

    /// <summary>What a request that got no usable answer makes of the whole: never that there is none.</summary>
    private static PrResolution Failed<T>(GitHubAnswer<T> answer, string what, IReadOnlyList<PrCandidate>? candidates = null) where T : class
    {
        var (outcome, reason, message, state) = answer.Status switch
        {
            GitHubStatus.NotFound => (PrOutcome.AccessUnknown, PrReason.NotVisible, $"GitHub says there is no {what}. It says the same of one that is private and that the stored credential may not see{(answer.Authenticated ? "" : " (and no credential is stored)")}, so this doesn't show there is none.", CapabilityState.Unknown),
            GitHubStatus.Unauthorized => (PrOutcome.AccessUnknown, PrReason.CredentialRejected, answer.Message + " Sign in to GitHub again and look again: nothing is known of the pull request until then.", CapabilityState.Denied),
            // Refused, and not said to be for want of permission: a 403 without a limit's headers is also what asking too fast gets.
            GitHubStatus.Forbidden => (PrOutcome.AccessUnknown, PrReason.Refused, answer.Message + " Whether there is a pull request isn't known.", CapabilityState.Denied),
            // A name that isn't put into an address: nothing was asked, and nothing is said of the host or of the pull request.
            GitHubStatus.NameRefused => (PrOutcome.Incomplete, PrReason.NameRefused, answer.Message, CapabilityState.Unknown),
            GitHubStatus.RateLimited => (PrOutcome.RateLimited, PrReason.RateLimit, answer.Message, CapabilityState.Unknown),
            GitHubStatus.Offline => (PrOutcome.Offline, PrReason.NoAnswer, answer.Message + " Nothing is known of the pull request until it can.", CapabilityState.Unknown),
            GitHubStatus.TimedOut => (PrOutcome.Offline, PrReason.TimedOut, answer.Message, CapabilityState.Unknown),
            GitHubStatus.ServerError => (PrOutcome.Offline, PrReason.ServerError, answer.Message, CapabilityState.Unknown),
            GitHubStatus.Redirected => (PrOutcome.Incomplete, PrReason.Redirected, answer.Message, CapabilityState.Unknown),
            GitHubStatus.NotAllowed => (PrOutcome.Unsupported, PrReason.HostNotAllowed, answer.Message, CapabilityState.Unknown),
            _ => (PrOutcome.Incomplete, PrReason.Unread, answer.Message, CapabilityState.Unknown),
        };
        return PrResolution.Not(outcome, reason, message, candidates, answer.ResetAt, new CapabilityFact(GitHubCapability.MetadataRead, state, answer.Status, answer.Message));
    }

    // ---------------------------------------------------------------- what may be done

    /// <summary>
    /// What can be read of a pull request that was found, each thing tried by itself and in turn: the pull request,
    /// the checks and Actions runs of its head commit, and its reviews. Every request is a GET. What would change
    /// something (a comment, a pull request, a retry, a push) is never tried here and is reported as not known,
    /// whatever could be read.
    /// <para>
    /// Asked only for the checkout the binding was made for, only while that checkout's settings are trusted, and only
    /// while one of its remotes still reaches the repository the pull request is into, by GitHub's id for it (read
    /// first; that repository's name as it is now is the one asked by). Otherwise nothing more is sent, and every
    /// capability is not known, with the reason (<see cref="PrReason.Untrusted"/>, <see cref="PrReason.LocalIdentity"/>,
    /// <see cref="PrReason.RepositoryChanged"/>…).
    /// </para>
    /// <para>
    /// At the first answer that GitHub was asked too often or turned the credential down, nothing further is sent:
    /// what was not tried is not known, for that reason.
    /// </para>
    /// </summary>
    public async Task<IReadOnlyList<CapabilityFact>> ProbeAsync(PrLocal local, PrBinding binding, CancellationToken ct = default)
    {
        static IReadOnlyList<CapabilityFact> NotAsked(string reason, string message) => [.. GitHubCapability.All.Select(c => new CapabilityFact(c, CapabilityState.Unknown, reason, "Not tried. " + message))];
        ct.ThrowIfCancellationRequested();
        if (binding.Link.LocalRepository != local.LocalRepository || binding.Link.RunId != local.RunId)
            return NotAsked(PrReason.LocalIdentity, "That pull request was found for another checkout or another run than this one.");
        var remote = await RemoteAsync(local.Root, local.Branch, git, false, ct);
        if (remote.Host == null) return NotAsked(remote.Reason, remote.Message);
        if (remote.Host.Host != binding.Link.Host || binding.Address.Host != binding.Link.Host || !client.Allows(binding.Link.Host))
            return NotAsked(PrReason.RepositoryChanged, "This checkout's remote is on another host than the pull request.");
        var (into, _, lost) = await ReachAsync(new Asked(), local, remote, binding.Link.BaseRepositoryId, ct);
        if (lost != null) return NotAsked(lost.Reason, lost.Message);
        if (into == null)
            return NotAsked(PrReason.RepositoryChanged, "None of the repositories this checkout's remotes name now is the one the pull request is into, by GitHub's id for it, nor a fork of it.");

        var (host, number) = (binding.Link.Host, binding.Address.Number);
        // In turn. Once GitHub says it was asked too often, or turns the credential down, the rest would end the same
        // (and each would have the stored credential looked up again): they are not sent.
        (string Status, string Message)? halt = null;
        async Task<(string Status, string Message, bool Tried)> AskAsync<T>(Func<Task<GitHubAnswer<T>>> ask) where T : class
        {
            if (halt is { } over) return (over.Status, over.Message, false);
            var answer = await ask();
            if (answer.Status is GitHubStatus.RateLimited or GitHubStatus.Unauthorized) halt = (answer.Status, answer.Message);
            return (answer.Status, answer.Message, true);
        }
        var pull = await AskAsync(() => client.PullRequestAsync(host, into.Owner, into.Name, number, ct));
        var checks = await AskAsync(() => client.CanReadChecksAsync(host, into.Owner, into.Name, binding.Head, ct));
        var actions = await AskAsync(() => client.CanReadActionsAsync(host, into.Owner, into.Name, binding.Head, ct));
        var reviews = await AskAsync(() => client.CanReadReviewsAsync(host, into.Owner, into.Name, number, ct));

        static string State((string Status, string Message, bool Tried) a) =>
            !a.Tried ? CapabilityState.Unknown : a.Status switch { GitHubStatus.Ok => CapabilityState.Available, GitHubStatus.Unauthorized or GitHubStatus.Forbidden => CapabilityState.Denied, _ => CapabilityState.Unknown };
        static CapabilityFact One(string capability, (string Status, string Message, bool Tried) a, string what) =>
            new(capability, State(a), a.Status, !a.Tried ? $"Not tried: {what} not read after GitHub's last answer. {a.Message}" : a.Status == GitHubStatus.Ok ? $"{what} read just now." : $"{what} not read. {a.Message}");
        // One capability, two things to read: it is there when both are, and says which wasn't. A refusal says more than a not-known.
        var (worse, which) = State(checks) == CapabilityState.Denied ? (checks, "Checks were") : State(actions) == CapabilityState.Denied ? (actions, "Actions runs were")
            : checks.Status != GitHubStatus.Ok ? (checks, "Checks were") : (actions, actions.Status == GitHubStatus.Ok ? "Checks and Actions runs were" : "Actions runs were");
        return
        [
            .. GitHubCapability.All.Select(capability => capability switch
            {
                GitHubCapability.MetadataRead => One(capability, pull, "The pull request was"),
                GitHubCapability.ChecksRead => One(capability, worse, which),
                GitHubCapability.ReviewRead => One(capability, reviews, "Reviews were"),
                _ => CapabilityFact.Unprobed(capability),
            }),
        ];
    }
}
