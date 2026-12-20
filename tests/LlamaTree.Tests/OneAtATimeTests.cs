using LlamaTree.Sessions;

namespace LlamaTree.Tests;

/// <summary>Folder moves run one at a time (OneAtATime): a second is refused while the first is still under way.</summary>
public sealed class OneAtATimeTests
{
    [Fact]
    public async Task A_second_move_is_refused_while_the_first_runs_and_allowed_once_it_ends()
    {
        var gate = new OneAtATime("busy");
        var first = new TaskCompletionSource();
        var running = gate.RunAsync(() => first.Task);   // still rewriting conversations
        Assert.True(gate.Running);
        var refused = await Assert.ThrowsAsync<InvalidOperationException>(() => gate.RunAsync(() => Task.CompletedTask));
        Assert.Equal("busy", refused.Message);
        first.SetResult();
        await running;
        Assert.False(gate.Running);
        var ran = false;
        await gate.RunAsync(() => { ran = true; return Task.CompletedTask; });
        Assert.True(ran);
    }

    [Fact]
    public async Task A_move_that_fails_lets_the_next_one_run()
    {
        var gate = new OneAtATime("busy");
        await Assert.ThrowsAsync<IOException>(() => gate.RunAsync(() => throw new IOException("disk")));
        Assert.False(gate.Running);
        await gate.RunAsync(() => Task.CompletedTask);
    }

    [Fact]
    public async Task A_refused_move_doesnt_end_the_one_under_way()
    {
        var gate = new OneAtATime("busy");
        var first = new TaskCompletionSource();
        var running = gate.RunAsync(() => first.Task);
        await Assert.ThrowsAsync<InvalidOperationException>(() => gate.RunAsync(() => Task.CompletedTask));
        Assert.True(gate.Running);   // the refusal mustn't give the first one's turn away
        first.SetResult();
        await running;
    }
}
