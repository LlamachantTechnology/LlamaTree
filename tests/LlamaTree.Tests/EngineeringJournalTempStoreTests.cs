using System.Text;
using LlamaTree.Teams.Engineering.Facts;
using LlamaTree.Teams.Engineering.Journal;
using static LlamaTree.Tests.Journals;

namespace LlamaTree.Tests;

/// <summary>
/// The protected temporary store (<see cref="EngineeringTempStore"/>): what is allowed to be kept for a short while
/// and belongs neither in a run nor in the journal (the words of a reply waiting to be confirmed, a cut of a log).
/// Each thing is kept under an id the store makes, with when it ends written beside it; past that it is gone, and is
/// deleted. It is under the profile's folder and never inside a checkout, and no id leads out of it.
/// </summary>
public class EngineeringJournalTempStoreTests
{
    private static byte[] Words(string text) => Encoding.UTF8.GetBytes(text);

    [Fact]
    public void What_is_put_in_comes_back_until_its_time_is_up_and_then_is_gone()
    {
        using var temp = new TempFolder();
        var clock = new JournalClock(T0);
        var store = new EngineeringTempStore(temp.Path, clock);

        var entry = store.Put("reply-draft", Words("Fixed in 5e4d3c2: the overlap is refused now."), TimeSpan.FromMinutes(10));
        Assert.Matches("^[a-f0-9]{32}$", entry.Id);
        Assert.Equal(("reply-draft", T0, T0.AddMinutes(10), 45L), (entry.Purpose, entry.CreatedAt, entry.ExpiresAt, entry.Bytes));
        Assert.True(Canonical.IsDigest(entry.Digest));
        Assert.Equal(Path.Combine(temp.Path, EngineeringTempStore.FolderName), store.Folder);
        Assert.Single(Directory.GetFiles(store.Folder));

        // Another window reads it by its id, with when it ends as it was written down.
        var other = new EngineeringTempStore(temp.Path, clock);
        Assert.Equal("Fixed in 5e4d3c2: the overlap is refused now.", Encoding.UTF8.GetString(other.Read(entry.Id)!));
        Assert.Equal(entry, other.Find(entry.Id));

        clock.Pass(TimeSpan.FromMinutes(10) - TimeSpan.FromSeconds(1));
        Assert.NotNull(other.Read(entry.Id));
        clock.Pass(TimeSpan.FromSeconds(1));
        Assert.Null(other.Read(entry.Id));
        Assert.Null(store.Find(entry.Id));
        Assert.Empty(Directory.GetFiles(store.Folder));   // found past its time, it was deleted, not only withheld
    }

    [Fact]
    public void Clearing_out_deletes_what_is_past_its_time_and_what_was_left_half_written()
    {
        using var temp = new TempFolder();
        var clock = new JournalClock(T0);
        var store = new EngineeringTempStore(temp.Path, clock);
        var (soon, later) = (store.Put("log-cut", Words("one"), TimeSpan.FromMinutes(1)), store.Put("log-cut", Words("two"), TimeSpan.FromHours(1)));
        // A put that was cut off before its file had its name.
        Assert.Throws<Crash>(() => new EngineeringTempStore(temp.Path, clock, new FaultyFiles(new FaultPlan { CrashAt = 1 })).Put("log-cut", Words("three"), TimeSpan.FromHours(1)));
        Assert.Equal(3, Directory.GetFiles(store.Folder).Length);
        Assert.Equal(0, store.Sweep());   // nothing is past its time yet, and the half-written file may be someone's who is still writing

        clock.Pass(TimeSpan.FromMinutes(1));
        Assert.Equal(1, store.Sweep());
        Assert.Null(store.Read(soon.Id));
        Assert.Equal("two", Encoding.UTF8.GetString(store.Read(later.Id)!));

        // Longer than anything may be kept, whatever is left is nobody's.
        clock.Pass(EngineeringTempStore.MaxLifetime);
        Assert.Equal(2, store.Sweep());
        Assert.Empty(Directory.GetFiles(store.Folder));
        Assert.True(store.Remove(store.Put("log-cut", Words("four"), TimeSpan.FromMinutes(1)).Id));   // and what is done with can be deleted at once
        Assert.Empty(Directory.GetFiles(store.Folder));
    }

    [Fact]
    public void A_clock_set_backwards_or_forwards_never_keeps_anything_past_its_time()
    {
        using var temp = new TempFolder();
        var clock = new JournalClock(T0);
        var store = new EngineeringTempStore(temp.Path, clock);

        // Set forwards: it is past its time by the time of day, and not handed out. (Since the second review it is not
        // destroyed on that alone: no time has passed, and the clock may be put right.)
        var first = store.Put("reply-draft", Words("first"), TimeSpan.FromMinutes(10));
        clock.Set(T0.AddDays(1));
        Assert.Null(store.Read(first.Id));
        Assert.Single(Directory.GetFiles(store.Folder));
        Assert.True(store.Remove(first.Id));

        // Set backwards, to before it was made: by the time of day it would now last a day and ten minutes.
        var second = store.Put("reply-draft", Words("second"), TimeSpan.FromMinutes(10));
        clock.Set(T0);
        clock.Pass(TimeSpan.FromMinutes(9));
        Assert.NotNull(store.Read(second.Id));   // the store that put it there counts the time that passed
        clock.Pass(TimeSpan.FromMinutes(1));
        Assert.Null(store.Read(second.Id));

        // Another window can't count from when it was made. A time of day well before that is a clock that was moved: it is withheld,
        // and (since the review) left where it is for when the clock is right again, when it ends at the time written in it and not later.
        var third = store.Put("reply-draft", Words("third"), TimeSpan.FromMinutes(10));
        var other = new EngineeringTempStore(temp.Path, clock);
        clock.Set(third.CreatedAt.AddHours(-1));
        Assert.Null(other.Read(third.Id));
        Assert.Single(Directory.GetFiles(store.Folder));
        clock.Set(third.CreatedAt);
        clock.Pass(TimeSpan.FromMinutes(10));
        Assert.Null(other.Read(third.Id));
        Assert.Empty(Directory.GetFiles(store.Folder));
    }

    [Fact]
    public void Only_what_is_short_small_and_named_for_a_purpose_is_taken()
    {
        using var temp = new TempFolder();
        var store = new EngineeringTempStore(temp.Path, new JournalClock(T0));

        Assert.Throws<ArgumentException>(() => store.Put("reply-draft", Words("x"), TimeSpan.Zero));
        Assert.Throws<ArgumentException>(() => store.Put("reply-draft", Words("x"), EngineeringTempStore.MaxLifetime + TimeSpan.FromSeconds(1)));
        Assert.Throws<ArgumentException>(() => store.Put("reply-draft", new byte[EngineeringTempStore.MaxEntry + 1], TimeSpan.FromMinutes(1)));
        Assert.Throws<ArgumentException>(() => store.Put("a purpose with spaces", Words("x"), TimeSpan.FromMinutes(1)));
        Assert.Throws<ArgumentException>(() => store.Put("../escape", Words("x"), TimeSpan.FromMinutes(1)));
        Assert.False(Directory.Exists(store.Folder) && Directory.GetFiles(store.Folder).Length > 0);

        // And only so many things at once: it is a place for what is in hand, not an archive.
        for (var i = 0; i < EngineeringTempStore.MaxEntries; i++) store.Put("log-cut", [1], TimeSpan.FromMinutes(1));
        Assert.Contains("500", Assert.Throws<InvalidOperationException>(() => store.Put("log-cut", [1], TimeSpan.FromMinutes(1))).Message);
    }

    [Fact]
    public void No_id_leads_out_of_the_store()
    {
        using var temp = new TempFolder();
        var store = new EngineeringTempStore(temp.Path, new JournalClock(T0));
        var entry = store.Put("reply-draft", Words("inside"), TimeSpan.FromMinutes(10));
        var outside = Path.Combine(temp.Path, "outside.entry");
        File.WriteAllBytes(outside, File.ReadAllBytes(Directory.GetFiles(store.Folder).Single()));   // a whole entry, one folder up

        foreach (var id in new[] { "../outside", @"..\outside", outside, Path.ChangeExtension(outside, null), "outside", entry.Id + "/../../outside", entry.Id.ToUpperInvariant(), entry.Id + ".entry", "", " " })
        {
            Assert.Null(store.Read(id));
            Assert.Null(store.Find(id));
            Assert.False(store.Remove(id));
        }
        Assert.True(File.Exists(outside));
        Assert.Equal("inside", Encoding.UTF8.GetString(store.Read(entry.Id)!));

        // An entry whose contents aren't what its digest says is not handed out as what was put in.
        var file = Directory.GetFiles(store.Folder).Single();
        var bytes = File.ReadAllBytes(file);
        bytes[^1] ^= 0x20;
        File.WriteAllBytes(file, bytes);
        Assert.Null(store.Read(entry.Id));
    }

    [Fact]
    public void The_store_is_never_inside_a_folder_the_work_is_done_in()
    {
        using var temp = new TempFolder();
        var checkout = Path.Combine(temp.Path, "repo");
        Directory.CreateDirectory(checkout);
        // A profile whose data folder was put inside the repository: what is kept for a moment would be among the files the work can change, and commit.
        var inside = new EngineeringTempStore(Path.Combine(checkout, ".llamatree"), new JournalClock(T0));
        var refused = Assert.Throws<InvalidOperationException>(() => inside.Put("reply-draft", Words("x"), TimeSpan.FromMinutes(1), [checkout]));
        Assert.Contains("inside", refused.Message);
        Assert.False(Directory.Exists(inside.Folder));
        // The same folder named another way is the same folder.
        Assert.Throws<InvalidOperationException>(() => inside.Put("reply-draft", Words("x"), TimeSpan.FromMinutes(1), [Path.Combine(checkout, "src", "..") + Path.DirectorySeparatorChar]));

        var apart = new EngineeringTempStore(Path.Combine(temp.Path, "profile"), new JournalClock(T0));
        Assert.NotNull(apart.Put("reply-draft", Words("x"), TimeSpan.FromMinutes(1), [checkout]));
        if (!OperatingSystem.IsWindows())
        {
            // For this account only: the folder, and each file in it.
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(apart.Folder));
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(Directory.GetFiles(apart.Folder).Single()));
        }
    }

    [Fact]
    public void A_put_cut_off_on_either_side_of_its_file_leaves_a_whole_entry_or_none()
    {
        var points = new FaultPlan();
        using (var counted = new TempFolder()) new EngineeringTempStore(counted.Path, new JournalClock(T0), new FaultyFiles(points)).Put("reply-draft", Words("x"), TimeSpan.FromMinutes(1));
        Assert.Equal(4, points.Points.Count);   // before and after the file is written, before and after it is given its name

        for (var at = 0; at < points.Points.Count; at++)
        {
            using var temp = new TempFolder();
            var clock = new JournalClock(T0);
            Assert.Throws<Crash>(() => new EngineeringTempStore(temp.Path, clock, new FaultyFiles(new FaultPlan { CrashAt = at })).Put("reply-draft", Words("whole"), TimeSpan.FromMinutes(1)));

            var store = new EngineeringTempStore(temp.Path, clock);
            var entries = Directory.Exists(store.Folder) ? Directory.GetFiles(store.Folder, "*.entry") : [];
            // Either nothing can be read, or all of it can: nothing is ever half there under an id.
            if (at == points.Points.Count - 1) Assert.Equal("whole", Encoding.UTF8.GetString(store.Read(Path.GetFileNameWithoutExtension(Assert.Single(entries)))!));
            else Assert.Empty(entries);
        }
    }
}
