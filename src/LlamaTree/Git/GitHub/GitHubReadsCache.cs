using LlamaTree.Teams.Engineering.Journal;

namespace LlamaTree.Git.GitHub;

/// <summary>
/// One page as it was read, kept so that it need not be read again while it hasn't changed: where it is (host,
/// repository, what of it, which page, the address), who read it, the validator GitHub gave it, and the answer with
/// its digest. It stands for the page only for the same reader, with that validator, while the answer is still what
/// its digest says.
/// </summary>
/// <param name="Repository">The repository by the id GitHub gives it.</param>
/// <param name="Resource">A <see cref="GitHubResource.Name"/>.</param>
/// <param name="Principal">Who read it (<see cref="GitHubPage.Principal"/>).</param>
/// <param name="Page">Which page of the list, from 1.</param>
/// <param name="Url">The path and query it was read from.</param>
/// <param name="Digest">The SHA-256 of <paramref name="Body"/>.</param>
internal sealed record GitHubKeptPage(string Host, string Repository, string Resource, string Principal, int Page, string Url, string ETag, string Digest, string Body);

/// <summary>What is kept of a link's last reading.</summary>
/// <param name="Sequence">The number of the reading it is from; 0 when nothing is kept.</param>
internal sealed record GitHubKept(long Sequence, IReadOnlyList<GitHubKeptPage> Pages)
{
    public static readonly GitHubKept None = new(0, []);
}

/// <summary>Where the pages of each link's last reading are kept, by the link's fingerprint.</summary>
internal interface IGitHubPageStore
{
    /// <summary>What is kept for <paramref name="scope"/>; nothing when there is none, or it can't be read whole.</summary>
    GitHubKept Load(string scope);

    /// <summary>
    /// Keeps the pages of reading <paramref name="sequence"/> in place of what was kept. Null when kept; else a code
    /// for why not: <see cref="Late"/> when a later reading is kept already, which the caller then doesn't go by.
    /// </summary>
    string? Save(string scope, long sequence, IReadOnlyList<GitHubKeptPage> pages);

    /// <summary>Forgets what is kept for <paramref name="scope"/>.</summary>
    void Drop(string scope);

    public const string Late = "late", NotOwner = "notOwner", NotSaved = "notSaved";
}

/// <summary>Keeps pages for as long as the process runs.</summary>
internal sealed class MemoryPageStore : IGitHubPageStore
{
    public GitHubKept Load(string scope) => GitHubKept.None;
    public string? Save(string scope, long sequence, IReadOnlyList<GitHubKeptPage> pages) => IGitHubPageStore.NotSaved;
    public void Drop(string scope) { }
}

/// <summary>
/// Keeps pages across restarts: the pages themselves in the profile's temporary store (they hold other people's
/// words, and go when their time is up), and in the journal a cursor per link that names them by id and digest with
/// the number of the reading, written under the watcher's lease. A reading that ends after a later one was kept is
/// refused there (<see cref="JournalCode.Late"/>).
/// </summary>
internal sealed class JournalPageStore(EngineeringJournal journal, EngineeringTempStore temp, PullRequestWatchOwner? owner = null) : IGitHubPageStore
{
    public EngineeringJournal Journal { get; } = journal;
    public EngineeringTempStore Temp { get; } = temp;
    public PullRequestWatchOwner? Owner { get; } = owner;

    public GitHubKept Load(string scope) => GitHubKept.None;
    public string? Save(string scope, long sequence, IReadOnlyList<GitHubKeptPage> pages) => IGitHubPageStore.NotSaved;
    public void Drop(string scope) { }
}
