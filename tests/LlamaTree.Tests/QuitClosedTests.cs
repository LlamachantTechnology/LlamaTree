namespace LlamaTree.Tests;

/// <summary>
/// A session closed because its program quit stays saved for a while (signing out ends the programs too, and those
/// sessions must come back): where it was in the list.
/// </summary>
public sealed class QuitClosedTests
{
    [Fact]
    public void Closed_sessions_are_saved_where_they_were()
    {
        // a b c d e, then b (1) and d (3, counted before b went) closed: a c e kept.
        var saved = AppHost.WithClosed(["a", "c", "e"], [("d", 3), ("b", 1)]);
        Assert.Equal(["a", "b", "c", "d", "e"], saved);
    }

    [Fact]
    public void A_place_past_the_end_puts_it_last()
    {
        Assert.Equal(["a", "x"], AppHost.WithClosed(["a"], [("x", 5)]));
        Assert.Equal(["x"], AppHost.WithClosed([], [("x", 0)]));
    }

    [Fact]
    public void With_none_closed_the_list_is_as_it_was() =>
        Assert.Equal(["a", "b"], AppHost.WithClosed(["a", "b"], []));
}
