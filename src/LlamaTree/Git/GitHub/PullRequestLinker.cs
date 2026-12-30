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
    /// <summary>How git is asked something of a checkout.</summary>
    internal delegate Task<GitResult> GitRead(string root, string[] args, CancellationToken ct);

    /// <summary>Not there yet (second review of G1).</summary>
    public const int MaxRemotes = 4;

    /// <summary>Not there yet (second review of G1).</summary>
    internal static Task<LocalRemote> RemoteAsync(string root, string? branch, GitRead git, CancellationToken ct = default) => RemoteAsync(root, branch, ct);

    private readonly GitRead? unused = git;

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
    /// Where it is pushed is found as git finds it: <c>branch.&lt;name&gt;.pushRemote</c>, else
    /// <c>remote.pushDefault</c>, else the branch's remote, else origin; at that remote's push address (pushurl and
    /// pushInsteadOf included). Under which name is by <c>push.default</c>: its own name for current and matching, and
    /// for simple (git's default) unless the branch's upstream is on that same remote under another name, which git
    /// then doesn't push by itself; its upstream's name for upstream. Where that doesn't settle it, nothing is guessed:
    /// <see cref="LocalRemote.PushReason"/> says why (a push refspec on the remote, push.default = nothing, an
    /// upstream of another name under simple, several push addresses, a remote that isn't there or isn't on
    /// GitHub.com). A branch someone pushed by hand somewhere else than its settings say is not known of here.
    /// </para>
    /// </summary>
    public static async Task<LocalRemote> RemoteAsync(string root, string? branch, CancellationToken ct = default)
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
        async Task<string> Setting(string name) => (await GitService.RunAsync(root, ["config", "--get", name], ct: ct)).Text.Trim();

        var remote = "";
        if (branch != null)
        {
            if (!FactRules.Ref("refs/heads/" + branch)) return new(PrOutcome.Incomplete, PrReason.NoBranch, "That is not a branch's name.");
            remote = await Setting($"branch.{branch}.remote");
        }
        if (remote == ".") remote = "";   // its upstream is a branch here: it has no remote of its own
        var fetched = remote.Length == 0 ? "origin" : remote;
        var url = await GitService.RunAsync(root, ["remote", "get-url", "--end-of-options", fetched], ct: ct);
        ct.ThrowIfCancellationRequested();
        if (!url.Ok || url.Text.Trim().Length == 0)
            return new(PrOutcome.Incomplete, PrReason.NoRemote, "This checkout has no remote, so there is no repository on GitHub to look for a pull request in.");
        switch (PullRequestService.ParseRemote(url.Text))
        {
            case { IsGitHub: true } host when !Named(host):
                return new(PrOutcome.Incomplete, PrReason.NameRefused, Unnamed("This checkout's remote"));
            case { IsGitHub: true } host:
                var found = new LocalRemote(PrOutcome.Found, PrReason.Verified, $"This checkout's remote is {host.Owner}/{host.Repo} on {host.Host}.", host);
                if (branch == null) return found with { Push = host };
                var (push, under, reason, why) = await PushedAsync(root, branch, remote, host, Setting, ct);
                return found with { Push = push, PushBranch = under, PushReason = reason, PushMessage = why };
            case { }:
                return new(PrOutcome.Unsupported, PrReason.AzureDevOps, "This checkout's remote is on Azure DevOps. Its pull request can be opened from the branch as before; linking one to a run is for GitHub.com.");
            default:
                return new(PrOutcome.Unsupported, PrReason.UnknownHost, "This checkout's remote is not on GitHub.com. LlamaTree asks no other host about pull requests (GitHub Enterprise included).");
        }
    }

    private static bool Named(RepoHost host) => GitHubNames.Owner(host.Owner) && GitHubNames.Repo(host.Repo);

    private static string Unnamed(string what) =>
        what + " names an owner or a repository on GitHub.com that LlamaTree doesn't put into an address (it takes letters, digits, \"-\", \"_\" and, in a repository's name, \".\"). Nothing was asked.";

    /// <summary>Where <paramref name="branch"/> is pushed and under which name, or why that isn't known.</summary>
    /// <param name="remote">branch.&lt;name&gt;.remote, empty when it has none.</param>
    private static async Task<(RepoHost? Push, string? Branch, string? Reason, string? Message)> PushedAsync(string root, string branch, string remote, RepoHost fetched, Func<string, Task<string>> setting, CancellationToken ct)
    {
        const string Paste = " Paste the pull request's address instead.";
        var name = await setting($"branch.{branch}.pushRemote");
        if (name.Length == 0) name = await setting("remote.pushDefault");
        if (name.Length == 0) name = remote.Length > 0 ? remote : "origin";
        if (name.Length > 200 || name.Any(c => char.IsControl(c) || char.IsWhiteSpace(c)))
            return (null, null, PrReason.NoRemote, "The remote this branch is pushed to can't be read from the checkout's settings." + Paste);

        var urls = await GitService.RunAsync(root, ["remote", "get-url", "--push", "--all", "--end-of-options", name], ct: ct);
        ct.ThrowIfCancellationRequested();
        var addresses = urls.Ok ? urls.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) : [];
        if (addresses.Length == 0)
            return (null, null, PrReason.NoRemote, "The remote this branch's settings say it is pushed to isn't there, so which repository a pull request from it would be from isn't known." + Paste);
        if (addresses.Length > 1)
            return (null, null, PrReason.PushMapping, "This branch is pushed to more than one address, so which repository a pull request from it would be from isn't known." + Paste);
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
        var mapped = await GitService.RunAsync(root, ["config", "--get-all", $"remote.{name}.push"], ct: ct);
        if (mapped.Text.Trim().Length > 0)
            return (null, null, PrReason.PushMapping, "The remote this branch is pushed to has a push refspec in its settings, so under which name the branch is there isn't known." + Paste);

        var merge = await setting($"branch.{branch}.merge");
        // Its upstream on the very remote it is pushed to, when it has one there.
        var upstream = remote == name && merge.Length > 0 ? merge : null;
        var own = "refs/heads/" + branch;
        switch ((await setting("push.default")).ToLowerInvariant())
        {
            case "current" or "matching":
                return (push, branch, null, null);
            case "" or "simple" when upstream == null || upstream == own:
                return (push, branch, null, null);
            case "" or "simple":
                return (null, null, PrReason.PushMapping, "This branch's upstream has another name than the branch, and git doesn't push it by itself then (push.default is simple), so under which name it was pushed isn't known." + Paste);
            case "upstream" or "tracking" when upstream != null && upstream.StartsWith("refs/heads/", StringComparison.Ordinal) && FactRules.Ref(upstream):
                return (push, upstream["refs/heads/".Length..], null, null);
            default:
                return (null, null, PrReason.PushMapping, "This checkout's push.default doesn't say under which name the branch is pushed, so that isn't known." + Paste);
        }
    }

    private static PrResolution Not(string outcome, string reason, string message, IReadOnlyList<PrCandidate>? candidates = null) => PrResolution.Not(outcome, reason, message, candidates);

    /// <summary>The checkout's repositories on GitHub, or why nothing is asked.</summary>
    private static async Task<(LocalRemote? Remote, PrResolution? Stop)> HereAsync(PrLocal local, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!FactRules.Id(local.LocalRepository) || local.RunId != null && !FactRules.Id(local.RunId))
            return (null, Not(PrOutcome.Incomplete, PrReason.LocalIdentity, "The repository here and the run are named by an id (not a path, and with no spaces): a link keeps them."));
        var remote = await RemoteAsync(local.Root, local.Branch, ct);
        return remote.Host != null ? (remote, null) : (null, Not(remote.Outcome, remote.Reason, remote.Message));
    }

    /// <summary>A repository read once in the course of one question, and that it answered under the name it was asked by.</summary>
    private async Task<(GitHubRepository? Repository, PrResolution? Stop)> RepoAsync(Dictionary<string, GitHubRepository> read, string host, string owner, string repo, string what, CancellationToken ct)
    {
        var key = $"{host}/{owner}/{repo}".ToLowerInvariant();
        if (read.TryGetValue(key, out var known)) return (known, null);
        var asked = await client.RepositoryAsync(host, owner, repo, ct);
        if (!asked.Ok) return (null, Failed(asked, what));
        if (Renamed(asked.Value!.Ref, owner, repo)) return (null, Moved());
        return (read[key] = asked.Value, null);
    }

    /// <summary>
    /// The checkout's own repositories as GitHub has them: the one its branch is fetched from and, when that is known
    /// and another, the one it is pushed to. A pull request belongs here when the repository it is into is one of
    /// these or what one of these is a fork of (<see cref="Reachable"/>): that one rule decides both what is found
    /// and what a link is later validated against.
    /// </summary>
    private async Task<(List<GitHubRepository>? Homes, PrResolution? Stop)> HomesAsync(Dictionary<string, GitHubRepository> read, LocalRemote remote, CancellationToken ct)
    {
        var homes = new List<GitHubRepository>();
        foreach (var at in new[] { remote.Host, remote.Push })
        {
            if (at == null) continue;
            var (repository, stop) = await RepoAsync(read, at.Host, at.Owner, at.Repo, "such repository as this checkout's remote", ct);
            if (stop != null) return (null, stop);
            if (homes.All(h => h.Ref.NodeId != repository!.Ref.NodeId)) homes.Add(repository!);
        }
        return (homes, null);
    }

    /// <summary>Every repository a pull request this checkout can be linked to may be into, by what GitHub says of the checkout's own.</summary>
    private static IEnumerable<GitHubRepoRef> Reachable(IEnumerable<GitHubRepository> homes) => homes.SelectMany(h => new[] { h.Ref, h.Parent, h.Source }).OfType<GitHubRepoRef>();

    /// <summary>GitHub calls it a fork and doesn't say of what: what it could be linked to can't all be known.</summary>
    private static bool Orphan(GitHubRepository r) => r.Fork && r.Parent == null && r.Source == null;

    // ---------------------------------------------------------------- finding one

    /// <summary>The pull request whose page the person pasted the address of, read and checked.</summary>
    public async Task<PrResolution> FromUrlAsync(PrLocal local, string url, CancellationToken ct = default)
    {
        var (remote, stop) = await HereAsync(local, ct);
        if (stop != null) return stop;
        return ParseUrl(url) is { } address ? await BindAsync(local, remote!, address, [], null, ct)
            : Not(PrOutcome.Unsupported, PrReason.NotPullRequestUrl, "That is not the address of a pull request's page (https://github.com/owner/repository/pull/number).");
    }

    /// <summary>The pull request the person chose from the ones listed (<see cref="PrCandidate.Address"/>), read again by its number and checked.</summary>
    public async Task<PrResolution> ChooseAsync(PrLocal local, PrAddress address, CancellationToken ct = default)
    {
        var (remote, stop) = await HereAsync(local, ct);
        if (stop != null) return stop;
        return FactRules.Host(address.Host) && GitHubNames.Owner(address.Owner) && GitHubNames.Repo(address.Repo) && address.Number > 0 ? await BindAsync(local, remote!, address, [], null, ct)
            : Not(PrOutcome.Unsupported, PrReason.NotPullRequestUrl, "That is not a pull request's address.");
    }

    /// <summary>
    /// The open pull requests from the branch <see cref="PrLocal.Branch"/> as it is where it is pushed
    /// (<see cref="LocalRemote.Push"/>, under <see cref="LocalRemote.PushBranch"/>): into that repository, into what
    /// it is a fork of, and into the repository the branch is fetched from. A pull request counts only when GitHub
    /// says its branch is in that very repository, by id: another fork's branch of the same name is another pull
    /// request, whatever a list filtered by names returns. None is <see cref="PrOutcome.Absent"/> only when every one
    /// of those lists was read whole and GitHub said of a fork what it is a fork of; one is read by its number and
    /// checked; more than one are listed, and none is chosen. Where the branch is pushed not being known is
    /// <see cref="PrOutcome.Incomplete"/> (or unsupported, for another service), never absent.
    /// </summary>
    public async Task<PrResolution> DiscoverAsync(PrLocal local, CancellationToken ct = default)
    {
        var (remote, stop) = await HereAsync(local, ct);
        if (stop != null) return stop;
        if (local.Branch is not { Length: > 0 } || local.Branch.StartsWith('(') || !FactRules.Ref("refs/heads/" + local.Branch))
            return Not(PrOutcome.Incomplete, PrReason.NoBranch, "There is no branch to look for a pull request from (HEAD is detached). Paste the pull request's address instead.");
        if (remote!.Push is not { } pushed || remote.PushBranch is not { } branch)
            return Not(remote.PushReason is PrReason.AzureDevOps or PrReason.UnknownHost ? PrOutcome.Unsupported : PrOutcome.Incomplete, remote.PushReason ?? PrReason.NoRemote,
                remote.PushMessage ?? "Where this branch is pushed isn't known. Paste the pull request's address instead.");

        var read = new Dictionary<string, GitHubRepository>();
        var (from, stopped) = await RepoAsync(read, pushed.Host, pushed.Owner, pushed.Repo, "such repository", ct);
        if (stopped != null) return stopped;
        var (homes, lost) = await HomesAsync(read, remote, ct);
        if (lost != null) return lost;

        // Into the repository the branch is in, what that is a fork of, and the repository the branch is fetched from.
        var into = new List<GitHubRepoRef>();
        foreach (var other in new[] { from!.Ref, from.Parent, from.Source }.Concat(homes!.Select(h => h.Ref)))
            if (other != null && into.All(r => r.NodeId != other.NodeId)) into.Add(other);
        var candidates = new List<PrCandidate>();
        var more = false;
        foreach (var target in into)
        {
            var list = await client.OpenPullRequestsAsync(pushed.Host, target.Owner, target.Name, from.Ref.Owner, branch, ct);
            // One list that can't be read leaves what is in it unknown: neither none nor only one can be said.
            if (!list.Ok) return Failed(list, $"list of pull requests of {target.FullName}", candidates);
            more |= list.More;
            foreach (var pull in list.Value!.Items)
            {
                if (pull.State != "open" || pull.Head.Ref != branch || pull.Head.Repo?.NodeId != from.Ref.NodeId || pull.Base.Repo?.NodeId != target.NodeId) continue;
                if (Candidate(pushed.Host, pull) is not { } candidate)
                    return Not(PrOutcome.Incomplete, PrReason.Unread, $"GitHub's list of pull requests of {target.FullName} has one in it that can't be read whole.", candidates);
                if (candidates.All(c => c.BaseRepositoryId != candidate.BaseRepositoryId || c.Number != candidate.Number)) candidates.Add(candidate);
            }
        }
        if (more) return Not(PrOutcome.Incomplete, PrReason.Truncated, "GitHub has more pull requests for this branch than were read, so which one it is can't be said. Paste the pull request's address instead.", candidates);
        return candidates.Count switch
        {
            // A fork's pull requests are mostly into what it is a fork of. Not told what that is, its list was not read.
            0 when Orphan(from) => Not(PrOutcome.Incomplete, PrReason.Unread, $"GitHub says {from.Ref.FullName} is a fork and doesn't say of what, so the repository a pull request from it would be into was not looked in. Paste the pull request's address instead."),
            0 => Not(PrOutcome.Absent, PrReason.NoneOpen, $"GitHub lists no open pull request from {from.Ref.FullName}'s branch {branch}."),
            1 => await BindAsync(local, remote, candidates[0].Address, read, null, ct),
            _ => Not(PrOutcome.Ambiguous, PrReason.SeveralOpen, $"{candidates.Count} open pull requests are from {from.Ref.FullName}'s branch {branch}. Choose one: none is chosen for you.", candidates),
        };
    }

    // ---------------------------------------------------------------- a link that is there already

    /// <summary>
    /// Checks a link a run already has against GitHub as it is now. Found, with that very link, when everything it
    /// names is still so. The repository is looked for by the id the link names, among exactly the repositories a
    /// pull request is found into (the checkout's own, fetched from and pushed to, and what those are forks of): so
    /// whatever was found can be validated, a repository renamed or moved is still found, and one of the same name
    /// with another id (or a pull request of the same number with another id, another branch or another repository
    /// behind it) is not the one linked: <see cref="PrReason.RepositoryChanged"/> or <see cref="PrReason.PullRequestChanged"/>, to be linked again by the person.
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
        var (remote, stop) = await HereAsync(local, ct);
        if (stop != null) return stop;
        if (remote!.Host!.Host != expected.Host) return Not(PrOutcome.Incomplete, PrReason.RepositoryChanged, "This checkout's remote is on another host than the link.");
        var read = new Dictionary<string, GitHubRepository>();
        var (homes, stopped) = await HomesAsync(read, remote, ct);
        if (stopped != null) return stopped;
        // By id, never by name, and among the same repositories a pull request is found into (BindAsync).
        var into = Reachable(homes!).FirstOrDefault(r => r.NodeId == expected.BaseRepositoryId);
        if (into == null)
            return Not(PrOutcome.Incomplete, PrReason.RepositoryChanged, "The repository this checkout's remote names now is not the one the link was made for, by GitHub's id for it, nor a fork of it. Link the pull request again.");
        var bound = await BindAsync(local, remote, new PrAddress(expected.Host, into.Owner, into.Name, number), read, expected.PendingOperation, ct);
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
    private async Task<PrResolution> BindAsync(PrLocal local, LocalRemote remote, PrAddress address, Dictionary<string, GitHubRepository> repositories, string? pendingOperation, CancellationToken ct)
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

        var (homes, lost) = await HomesAsync(repositories, remote, ct);
        if (lost != null) return lost;
        // What is taken is what can be found again from the checkout by GitHub's ids (AgainAsync looks among the same):
        // a pull request into one of the checkout's own repositories, or into what one of them is a fork of. One from
        // this repository into a repository GitHub doesn't name from here (a fork of this one) is not: a link to it
        // could never be validated.
        if (Reachable(homes!).All(r => r.NodeId != into.NodeId))
            return homes!.Any(Orphan) ? Unread("GitHub says this checkout's repository is a fork and doesn't say of what, so whether the pull request belongs to it can't be told") : Other();
        var relation = homes!.Any(h => h.Ref.NodeId == into.NodeId) ? PrRelation.Base
            : homes!.Any(h => h.Ref.NodeId == pull.Head.Repo?.NodeId) ? PrRelation.Head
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
    /// What can be read of a pull request that was found, each thing tried by itself: the pull request, the checks
    /// and Actions runs of its head commit, and its reviews. Every request is a GET. What would change something
    /// (a comment, a pull request, a retry, a push) is never tried here and is reported as not known, whatever could be read.
    /// <para>
    /// Asked only for the checkout the binding was made for, and only while that checkout's settings are trusted and
    /// its remote is still on the binding's host: otherwise nothing is sent, and every capability is not known, with
    /// the reason (<see cref="PrReason.Untrusted"/>, <see cref="PrReason.LocalIdentity"/>…).
    /// </para>
    /// </summary>
    public async Task<IReadOnlyList<CapabilityFact>> ProbeAsync(PrLocal local, PrBinding binding, CancellationToken ct = default)
    {
        static IReadOnlyList<CapabilityFact> NotAsked(string reason, string message) => [.. GitHubCapability.All.Select(c => new CapabilityFact(c, CapabilityState.Unknown, reason, "Not tried. " + message))];
        ct.ThrowIfCancellationRequested();
        if (binding.Link.LocalRepository != local.LocalRepository || binding.Link.RunId != local.RunId)
            return NotAsked(PrReason.LocalIdentity, "That pull request was found for another checkout or another run than this one.");
        var remote = await RemoteAsync(local.Root, local.Branch, ct);
        if (remote.Host == null) return NotAsked(remote.Reason, remote.Message);
        if (remote.Host.Host != binding.Address.Host || !client.Allows(binding.Address.Host))
            return NotAsked(PrReason.RepositoryChanged, "This checkout's remote is on another host than the pull request.");

        var a = binding.Address;
        var pull = await client.PullRequestAsync(a.Host, a.Owner, a.Repo, a.Number, ct);
        var checks = await client.CanReadChecksAsync(a.Host, a.Owner, a.Repo, binding.Head, ct);
        var actions = await client.CanReadActionsAsync(a.Host, a.Owner, a.Repo, binding.Head, ct);
        var reviews = await client.CanReadReviewsAsync(a.Host, a.Owner, a.Repo, a.Number, ct);

        static string State(string status) => status switch { GitHubStatus.Ok => CapabilityState.Available, GitHubStatus.Unauthorized or GitHubStatus.Forbidden => CapabilityState.Denied, _ => CapabilityState.Unknown };
        static CapabilityFact One(string capability, string status, string message, string what) =>
            new(capability, State(status), status, status == GitHubStatus.Ok ? $"{what} read just now." : $"{what} not read. {message}");
        // One capability, two things to read: it is there when both are, and says which wasn't. A refusal says more than a not-known.
        var (worse, which) = State(checks.Status) == CapabilityState.Denied ? (checks, "Checks were") : State(actions.Status) == CapabilityState.Denied ? (actions, "Actions runs were")
            : !checks.Ok ? (checks, "Checks were") : (actions, actions.Ok ? "Checks and Actions runs were" : "Actions runs were");
        return
        [
            .. GitHubCapability.All.Select(capability => capability switch
            {
                GitHubCapability.MetadataRead => One(capability, pull.Status, pull.Message, "The pull request was"),
                GitHubCapability.ChecksRead => One(capability, worse.Status, worse.Message, which),
                GitHubCapability.ReviewRead => One(capability, reviews.Status, reviews.Message, "Reviews were"),
                _ => CapabilityFact.Unprobed(capability),
            }),
        ];
    }
}
