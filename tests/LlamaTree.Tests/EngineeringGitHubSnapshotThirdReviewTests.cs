using System.Text;
using LlamaTree.Git;
using LlamaTree.Git.GitHub;
using LlamaTree.Teams.Engineering.Journal;
using LlamaTree.Teams.Engineering.PullRequests;
using static LlamaTree.Tests.GitHubSamples;
using static LlamaTree.Tests.PrScene;

namespace LlamaTree.Tests;

/// <summary>
/// Kept pages and the journal, in the order that leaves nothing behind: the journal takes the cursor first, and only
/// then are the pages put where they are kept; pages no cursor names are removed by the window that keeps pages.
/// </summary>
public partial class EngineeringGitHubSnapshotTests
{
    /// <summary>Journal files that look, each time the journal is about to be changed, at how many things the temporary store holds.</summary>
    private sealed class LookingFiles(string tempFolder) : JournalFiles
    {
        public int Most { get; private set; }

        public override IDisposable? Lock(string path)
        {
            if (Directory.Exists(tempFolder)) Most = Math.Max(Most, Directory.GetFiles(tempFolder, "*.entry").Length);
            return base.Lock(path);
        }
    }

    /// <summary>Files that can't be written.</summary>
    private sealed class NoWriting : JournalFiles
    {
        public override void Write(string path, byte[] bytes) => throw new IOException("The disk is full.");
    }

    [Fact]
    public async Task Pages_are_put_in_the_temporary_store_only_once_the_journal_took_their_cursor()
    {
        using var temp = new TempFolder();
        var clock = new JournalClock(T0);
        var store = new EngineeringTempStore(temp.Path, clock);
        var files = new LookingFiles(store.Folder);
        var journal = Journals.Open(temp, clock, files);
        Assert.True(journal.Watch(Link, WatchState.Watching, PrPolicy.Observe).Ok);
        var owner = new PullRequestWatchOwner(journal, "window-1");
        Assert.Null(owner.Take());

        Read(await Reads(new PrScene(), new JournalPageStore(owner, store), time: clock).ReadAsync(Request(1)));

        // Whenever the journal was changed, the temporary store held nothing yet: a window that ends between the two leaves a cursor that names nothing, never pages nothing names.
        Assert.Equal(0, files.Most);
        Assert.Single(Directory.GetFiles(store.Folder, "*.entry"));
        Assert.NotEmpty(new JournalPageStore(owner, store).Load(Link.Fingerprint).Pages);
    }

    [Fact]
    public async Task A_cursor_whose_pages_never_reached_the_temporary_store_is_read_as_no_pages()
    {
        using var temp = new TempFolder();
        var scene = new PrScene();
        var clock = new JournalClock(T0);
        var owner = Watched(temp, clock);

        // The window ended (here: the disk was full) after the journal took the cursor and before the pages were put away.
        var first = Read(await Reads(scene, new JournalPageStore(owner, new EngineeringTempStore(temp.Path, clock, new NoWriting())), time: clock).ReadAsync(Request(1)));
        var store = new EngineeringTempStore(temp.Path, clock);
        Assert.False(Directory.Exists(store.Folder) && Directory.GetFiles(store.Folder).Length > 0);
        var kept = new JournalPageStore(owner, store).Load(Link.Fingerprint);
        Assert.Equal((1L, 0), (kept.Sequence, kept.Pages.Count));

        // The next reading asks for everything in full, and keeps it.
        scene.Conditional.Clear();
        var second = Read(await Reads(scene, new JournalPageStore(owner, store), time: clock).ReadAsync(Request(2)));
        Assert.All(scene.Conditional, asked => Assert.Equal($"{R}/pulls/7", asked));   // only the look at the pull request itself that ends a reading, by what this reading got
        Assert.Equal(first.Fingerprint, second.Fingerprint);
        Assert.NotEmpty(new JournalPageStore(owner, store).Load(Link.Fingerprint).Pages);
    }

    [Fact]
    public async Task Pages_of_a_pull_request_that_its_cursor_does_not_name_are_removed_when_its_pages_are_next_kept_and_nothing_else_is()
    {
        using var temp = new TempFolder();
        var clock = new JournalClock(T0);
        var owner = Watched(temp, clock);
        var store = new EngineeringTempStore(temp.Path, clock);
        // Left by a window that ended after putting this pull request's new pages away and before removing the ones before; pages of
        // another pull request (another project's, it may be: the store is the profile's); and something else of the profile's.
        var left = store.Put(JournalPageStore.Purpose, Encoding.UTF8.GetBytes(new System.Text.Json.Nodes.JsonObject { ["schema"] = 1, ["scope"] = Link.Fingerprint, ["pages"] = new System.Text.Json.Nodes.JsonArray() }.ToJsonString()), JournalPageStore.Lifetime);
        var another = store.Put(JournalPageStore.Purpose, Encoding.UTF8.GetBytes("""{"schema":1,"scope":"another","pages":[]}"""), JournalPageStore.Lifetime);
        var others = store.Put("something-else", Encoding.UTF8.GetBytes("not pages"), JournalPageStore.Lifetime);

        Read(await Reads(new PrScene(), new JournalPageStore(owner, store), time: clock).ReadAsync(Request(1)));

        Assert.Null(store.Find(left.Id));
        Assert.NotNull(store.Find(another.Id));
        Assert.NotNull(store.Find(others.Id));
        Assert.Equal(3, Directory.GetFiles(store.Folder, "*.entry").Length);
    }
}
