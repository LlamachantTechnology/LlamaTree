using LlamaTree.Git;
using LlamaTree.Git.GitHub;

namespace LlamaTree.Tests;

/// <summary>
/// The stored credential for a host, as pull request lookups have always got it: asked of the person's own credential
/// store without ever prompting, kept for a while so that lookups made together share one question, and dropped the
/// moment the host turns it down. Here the store is a function the test gives: nothing of the machine's is read.
/// </summary>
public class EngineeringGitHubCredentialTests
{
    private static readonly RepoHost GitHub = new("github", "github.com", "up", "", "repo"), Azure = new("azure", "dev.azure.com", "org", "project", "repo");

    private sealed class Store(string? password)
    {
        public List<string> Asked { get; } = [];
        public string? Password { get; set; } = password;
        public TaskCompletionSource? Hold { get; set; }

        public async Task<string?> Fill(string input)
        {
            lock (Asked) Asked.Add(input);
            if (Hold is { } hold) await hold.Task;
            return Password;
        }
    }

    [Fact]
    public async Task The_store_is_asked_for_the_host_only_and_for_an_Azure_repository_by_its_path()
    {
        var store = new Store(FakeCredentials.Token);
        var credentials = new StoredGitCredentials(store.Fill);

        Assert.Equal(FakeCredentials.Token, await credentials.FindAsync(GitHub));
        Assert.Equal(FakeCredentials.Token, await credentials.FindAsync(Azure));

        Assert.Equal(["protocol=https\nhost=github.com\n\n", "protocol=https\nhost=dev.azure.com\npath=org/project/_git/repo\n\n"], store.Asked);
    }

    [Fact]
    public async Task Lookups_made_together_share_one_question_whichever_repository_on_the_host_they_are_for()
    {
        var store = new Store(FakeCredentials.Token) { Hold = new TaskCompletionSource() };
        var credentials = new StoredGitCredentials(store.Fill);

        var first = credentials.FindAsync(GitHub);
        var second = credentials.FindAsync(GitHub with { Owner = "alice" });
        store.Hold.SetResult();

        Assert.Equal((FakeCredentials.Token, FakeCredentials.Token), (await first, await second));
        Assert.Single(store.Asked);
    }

    [Fact]
    public async Task A_credential_is_kept_ten_minutes_and_the_lack_of_one_two()
    {
        var clock = new JournalClock(new DateTime(2030, 1, 15, 9, 0, 0, DateTimeKind.Utc));
        var store = new Store(FakeCredentials.Token);
        var credentials = new StoredGitCredentials(store.Fill, clock);

        await credentials.FindAsync(GitHub);
        clock.Pass(TimeSpan.FromMinutes(9));
        await credentials.FindAsync(GitHub);
        Assert.Single(store.Asked);
        clock.Pass(TimeSpan.FromMinutes(2));
        await credentials.FindAsync(GitHub);
        Assert.Equal(2, store.Asked.Count);

        // Signed out: there is none, and signing in is noticed within two minutes.
        var none = new Store(null);
        var signedOut = new StoredGitCredentials(none.Fill, clock);
        Assert.Null(await signedOut.FindAsync(GitHub));
        clock.Pass(TimeSpan.FromSeconds(100));
        Assert.Null(await signedOut.FindAsync(GitHub));
        Assert.Single(none.Asked);
        none.Password = FakeCredentials.Token;
        clock.Pass(TimeSpan.FromSeconds(30));
        Assert.Equal(FakeCredentials.Token, await signedOut.FindAsync(GitHub));
        Assert.Equal(2, none.Asked.Count);
    }

    [Fact]
    public async Task A_credential_the_host_turned_down_is_asked_for_again_at_the_next_lookup()
    {
        var store = new Store("old");
        var credentials = new StoredGitCredentials(store.Fill);
        Assert.Equal("old", await credentials.FindAsync(GitHub));

        store.Password = "new";
        credentials.Forget(GitHub);

        Assert.Equal("new", await credentials.FindAsync(GitHub));
        Assert.Equal(2, store.Asked.Count);
        credentials.Forget(Azure);   // one that was never looked up: nothing to forget, and nothing asked
        Assert.Equal(2, store.Asked.Count);
    }

    [Fact]
    public async Task A_store_that_fails_is_no_credential_and_a_name_that_would_break_a_line_is_never_asked_about()
    {
        var failing = new StoredGitCredentials(_ => throw new InvalidOperationException("git isn't installed"));
        Assert.Null(await failing.FindAsync(GitHub));

        var store = new Store(FakeCredentials.Token);
        var credentials = new StoredGitCredentials(store.Fill);
        Assert.Null(await credentials.FindAsync(new RepoHost("azure", "dev.azure.com", "org", "proj\nhost=evil.example", "repo")));
        Assert.Null(await credentials.FindAsync(new RepoHost("github", "github.com\nhost=evil.example", "up", "", "repo")));
        credentials.Forget(new RepoHost("github", "github.com\nhost=evil.example", "up", "", "repo"));
        Assert.Empty(store.Asked);
    }

    [Fact]
    public async Task A_lookup_the_caller_stops_is_stopped_without_spoiling_the_answer_for_the_others()
    {
        var store = new Store(FakeCredentials.Token) { Hold = new TaskCompletionSource() };
        var credentials = new StoredGitCredentials(store.Fill);
        using var stop = new CancellationTokenSource();

        var stopped = credentials.FindAsync(GitHub, stop.Token);
        var waiting = credentials.FindAsync(GitHub);
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => stopped);
        store.Hold.SetResult();

        Assert.Equal(FakeCredentials.Token, await waiting);
        Assert.Single(store.Asked);
    }

    [Fact]
    public void The_real_question_never_prompts_and_is_asked_outside_any_checkout()
    {
        // What the shared store runs: credential fill with every way of asking the person turned off (GitConfigSafetyTests shows that no repository's settings reach it).
        Assert.Equal(["-c", "credential.interactive=false", "credential", "fill"], PullRequestService.CredentialFillArgs);
        Assert.Equal(("never", "0", "", ""), (PullRequestService.CredentialEnvironment["GCM_INTERACTIVE"], PullRequestService.CredentialEnvironment["GIT_TERMINAL_PROMPT"],
            PullRequestService.CredentialEnvironment["GIT_ASKPASS"], PullRequestService.CredentialEnvironment["SSH_ASKPASS"]));
        Assert.Same(StoredGitCredentials.Shared, StoredGitCredentials.Shared);
    }
}
