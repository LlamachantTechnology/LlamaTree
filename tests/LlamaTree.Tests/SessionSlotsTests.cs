using System.Text.Json;
using LlamaTree.Sessions;

namespace LlamaTree.Tests;

/// <summary>
/// Each session's Ctrl+1…9 is its own for its lifetime: a new one takes the lowest free, closing one frees its number,
/// and you can give a session another or none. Sessions saved before they had one get the keys they had.
/// </summary>
public sealed class SessionSlotsTests
{
    private static SessionInfo S(string id, int? slot = null, string? project = null) =>
        new() { Id = id, Name = id, Directory = "C:\\x", Slot = slot, Project = project };

    [Fact]
    public void A_new_session_takes_the_lowest_free_number()
    {
        List<SessionInfo> list = [S("a", 1), S("b", 3), S("c", 0)];
        Assert.Equal(2, SessionSlots.Free(list));
    }

    [Fact]
    public void Closing_a_session_frees_its_number_and_moves_no_other()
    {
        List<SessionInfo> list = [S("a", 1), S("b", 2), S("c", 3)];
        list.RemoveAt(1);
        Assert.Equal([1, 3], list.Select(s => s.Slot!.Value));
        Assert.Equal(2, SessionSlots.Free(list));
    }

    [Fact]
    public void With_all_nine_taken_a_new_session_has_none()
    {
        var list = Enumerable.Range(1, 9).Select(n => S($"s{n}", n)).ToList();
        Assert.Equal(0, SessionSlots.Free(list));
    }

    [Fact]
    public void Sessions_saved_before_numbers_get_them_in_the_order_they_were_shown()
    {
        // Shown by project (in the projects' order), then their own order, no project last.
        List<SessionInfo> list = [S("loose"), S("b1", project: "B"), S("a1", project: "A"), S("b2", project: "B"), S("a2", project: "A")];
        Assert.True(SessionSlots.Settle(list, ["A", "B"]));
        Assert.Equal(new Dictionary<string, int?> { ["a1"] = 1, ["a2"] = 2, ["b1"] = 3, ["b2"] = 4, ["loose"] = 5 },
            list.ToDictionary(s => s.Id, s => s.Slot));
    }

    [Fact]
    public void Past_nine_saved_sessions_get_none()
    {
        var list = Enumerable.Range(1, 11).Select(n => S($"s{n}")).ToList();
        SessionSlots.Settle(list, []);
        Assert.Equal([1, 2, 3, 4, 5, 6, 7, 8, 9, 0, 0], list.Select(s => s.Slot!.Value));
    }

    [Fact]
    public void Numbers_already_given_are_kept()
    {
        List<SessionInfo> list = [S("a", 4), S("b", 0), S("c", 1)];
        Assert.False(SessionSlots.Settle(list, []));
        Assert.Equal([4, 0, 1], list.Select(s => s.Slot!.Value));
    }

    [Fact]
    public void A_number_out_of_range_or_given_twice_is_replaced()
    {
        List<SessionInfo> list = [S("a", 2), S("b", 2), S("c", 12), S("d", -1)];
        Assert.True(SessionSlots.Settle(list, []));
        Assert.Equal([2, 1, 3, 4], list.Select(s => s.Slot!.Value));
    }

    [Fact]
    public void Taking_another_sessions_number_gives_it_yours()
    {
        SessionInfo a = S("a", 1), b = S("b", 5);
        SessionSlots.Assign([a, b], a, 5);
        Assert.Equal((5, 1), (a.Slot, b.Slot));
    }

    [Fact]
    public void Taking_a_number_from_a_session_without_one_leaves_it_none()
    {
        SessionInfo a = S("a", 0), b = S("b", 2);
        SessionSlots.Assign([a, b], a, 2);
        Assert.Equal((2, 0), (a.Slot, b.Slot));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(10)]
    [InlineData(-3)]
    public void Anything_but_one_to_nine_means_none(int slot)
    {
        SessionInfo a = S("a", 3), b = S("b", 4);
        SessionSlots.Assign([a, b], a, slot);
        Assert.Equal((0, 4), (a.Slot, b.Slot));
    }

    [Fact]
    public void The_number_and_pin_are_saved()
    {
        var back = JsonSerializer.Deserialize<SessionInfo>(JsonSerializer.Serialize(new SessionInfo { Slot = 7, Pinned = true }))!;
        Assert.Equal(7, back.Slot);
        Assert.True(back.Pinned);
    }

    [Fact]
    public void A_session_saved_before_them_has_no_number_yet_and_isnt_pinned()
    {
        var old = JsonSerializer.Deserialize<SessionInfo>("""{"Id":"a","Name":"A","Directory":"C:\\x","Command":"claude"}""")!;
        Assert.Null(old.Slot);
        Assert.False(old.Pinned);
    }
}
