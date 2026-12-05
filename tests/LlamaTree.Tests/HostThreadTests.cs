using System.Collections.Concurrent;
using LlamaTree.Sessions;
using LlamaTree.Terminal;

namespace LlamaTree.Tests;

/// <summary>
/// What a session's start does on the host's app thread mustn't wait there for something that has to come back to that
/// thread. The thread here is the host's (SessionHost.Loop): one thread taking actions off a queue, with a
/// SynchronizationContext that posts onto the same queue.
/// </summary>
[Collection(nameof(AgentHomes))]
public sealed class HostThreadTests : IDisposable
{
    private const string Id = "ses_debbbc904fferl8Q9281hT82X3";
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

    private readonly TempFolder home = new();
    private readonly string homeBefore = OpenCodeConversations.Home;
    private readonly string programBefore = OpenCodeConversations.Program;

    public void Dispose()
    {
        OpenCodeConversations.Home = homeBefore;
        OpenCodeConversations.Program = programBefore;
        home.Dispose();
    }

    /// <summary>The host's app thread, as SessionHost makes it.</summary>
    private sealed class HostThread : IDisposable
    {
        private readonly BlockingCollection<Action> queue = new();

        public HostThread()
        {
            new Thread(() =>
            {
                SynchronizationContext.SetSynchronizationContext(new Context(this));
                foreach (var action in queue.GetConsumingEnumerable()) action();
            }) { IsBackground = true, Name = "test host" }.Start();   // background: one left blocked doesn't keep the run alive
        }

        /// <summary>What <paramref name="f"/> gives when run on the thread; fails if it hasn't by <see cref="Limit"/>.</summary>
        public T Run<T>(Func<T> f)
        {
            var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            queue.Add(() =>
            {
                try { done.SetResult(f()); }
                catch (Exception ex) { done.SetException(ex); }
            });
            Assert.True(done.Task.Wait(Limit), "The host's thread is still blocked: it waited for something that could only finish on it.");
            return done.Task.Result;
        }

        public void Dispose() => queue.CompleteAdding();

        private sealed class Context(HostThread host) : SynchronizationContext
        {
            public override void Post(SendOrPostCallback d, object? state) => host.queue.Add(() => d(state));
            public override SynchronizationContext CreateCopy() => this;
        }
    }

    /// <summary>A stand-in for opencode in the data folder, which prints <paramref name="output"/> whatever it's asked.</summary>
    private void FakeOpenCode(string output)
    {
        File.WriteAllText(home.File("opencode.db"), "x");
        File.WriteAllText(home.File("list.json"), output);
        string program;
        if (OperatingSystem.IsWindows())
        {
            program = home.File("opencode.cmd");
            File.WriteAllText(program, "@type \"%~dp0list.json\"\r\n");
        }
        else
        {
            program = home.File("opencode");
            File.WriteAllText(program, "#!/bin/sh\ncat \"$(dirname \"$0\")/list.json\"\n");
            File.SetUnixFileMode(program, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
        OpenCodeConversations.Home = home.Path;
        OpenCodeConversations.Program = CommandLineResolver.QuotePath(program);
    }

    [Fact]
    public void Asking_whether_OpenCode_saved_a_conversation_doesnt_hang_the_host()
    {
        // No OpenCode is running, so the answer comes from opencode db: what a start with a saved conversation asks.
        FakeOpenCode($$"""[{"id":"{{Id}}","directory":"D:/work","title":"Saved","time_created":1795636344572,"time_updated":1795636348861}]""");
        using var host = new HostThread();
        Assert.True(host.Run(() => OpenCodeConversations.IsSaved(Id)));
        Assert.False(host.Run(() => OpenCodeConversations.IsSaved("ses_debee343cffeBUP0e53Xg6Dt6K")));
    }

    [Fact]
    public void A_headless_command_doesnt_need_the_thread_that_asked_for_it()
    {
        // Nothing should wait like this on the host's thread; if something does, the command still ends.
        var command = OperatingSystem.IsWindows() ? "cmd /c echo hello" : "echo hello";
        using var host = new HostThread();
        var output = host.Run(() => HeadlessAgent.RunCommandAsync(Agents.OpenCode, command, home.Path, "", "say hello", CancellationToken.None).GetAwaiter().GetResult());
        Assert.Equal("hello", output.Trim());
    }
}
