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
    public async Task The_real_lookup_runs_git_outside_any_checkout_with_every_way_of_asking_the_person_turned_off()
    {
        // The lookup as the app makes it, git really started by GitService.RunOutsideRepositoryAsync exactly as the app's own
        // default does. The one thing the test adds is which settings that git reads: a file of the test's own in place of
        // the person's and the machine's, so the credential helper that runs is the test's (it writes down where it was
        // started and with what, and answers a made-up password) and the machine's own helper is never started nor read.
        using var checkout = new TempRepo();
        var scratch = Directory.CreateTempSubdirectory("ct-credential-").FullName;
        try
        {
            string At(string name) => Path.Combine(scratch, name).Replace('\\', '/');
            File.WriteAllText(At("helper.sh"), $"pwd > '{At("cwd")}'\nenv > '{At("env")}'\necho \"$1\" > '{At("action")}'\ncat > '{At("stdin")}'\necho username=someone\necho password={FakeCredentials.Token}\n");
            File.WriteAllText(At("gitconfig"), $"[credential]\n\thelper = \"!sh '{At("helper.sh")}'\"\n");
            var runs = 0;
            var credentials = StoredGitCredentials.OverGit((args, stdin, environment, timeout) =>
            {
                runs++;
                // Even were LlamaTree itself started with GIT_DIR naming a checkout (from a hook, say): asked for here, beside
                // what the lookup asks for, and not set on this process, whose other tests run git at the same time.
                var asked = new Dictionary<string, string?>(environment)
                {
                    ["GIT_CONFIG_GLOBAL"] = At("gitconfig"), ["GIT_CONFIG_NOSYSTEM"] = "1",
                    ["GIT_DIR"] = Path.Combine(checkout.Root, ".git"), ["GIT_WORK_TREE"] = checkout.Root,
                };
                return GitService.RunOutsideRepositoryAsync(args, stdin, asked, timeout);
            });

            Assert.Equal(FakeCredentials.Token, await credentials.FindAsync(GitHub));
            Assert.Equal(FakeCredentials.Token, await credentials.FindAsync(GitHub));   // kept: git is started once
            Assert.Equal(1, runs);

            Assert.Equal("get", File.ReadAllText(At("action")).Trim());
            var given = File.ReadAllLines(At("stdin"));
            Assert.Contains("protocol=https", given);
            Assert.Contains("host=github.com", given);
            Assert.DoesNotContain(given, l => l.StartsWith("path=", StringComparison.Ordinal) || l.StartsWith("password=", StringComparison.Ordinal));
            // Started in a folder of its own that is in no checkout, and that is gone afterwards.
            var cwd = File.ReadAllText(At("cwd")).Trim();
            Assert.StartsWith("llamatree-git-", Path.GetFileName(cwd));
            Assert.DoesNotContain(Path.GetFileName(checkout.Root), cwd, StringComparison.OrdinalIgnoreCase);
            Assert.False(Directory.Exists(Path.Combine(Path.GetTempPath(), Path.GetFileName(cwd))));
            var env = File.ReadAllLines(At("env")).Select(l => l.Split('=', 2)).Where(p => p.Length == 2).GroupBy(p => p[0].ToUpperInvariant()).ToDictionary(g => g.Key, g => g.Last()[1]);
            Assert.Equal(("0", "never"), (env["GIT_TERMINAL_PROMPT"], env["GCM_INTERACTIVE"]));
            // Empty, or not there at all where the system has no empty variables: either way there is no program to ask with.
            Assert.Equal(("", ""), (env.GetValueOrDefault("GIT_ASKPASS", ""), env.GetValueOrDefault("SSH_ASKPASS", "")));
            // But for the two git sets for whatever it starts: where it was started (nowhere), and the settings on its own command line, which are the app's.
            Assert.All(GitService.RepositoryVariables.Where(n => n is not ("GIT_PREFIX" or "GIT_CONFIG_PARAMETERS")), name => Assert.False(env.ContainsKey(name), name));
            Assert.Contains("credential.interactive", env["GIT_CONFIG_PARAMETERS"]);
            Assert.DoesNotContain(Path.GetFileName(checkout.Root), string.Join("\n", File.ReadAllLines(At("env")).Where(l => !l.StartsWith("GIT_CONFIG_GLOBAL=", StringComparison.Ordinal))), StringComparison.OrdinalIgnoreCase);
            Assert.True(env.ContainsKey("GIT_CEILING_DIRECTORIES"));

            // A git that fails, answers nothing, or answers without a password is no credential.
            Assert.Null(await StoredGitCredentials.OverGit((_, _, _, _) => Task.FromResult(new GitResult(128, [], "fatal: could not read Password"))).FindAsync(GitHub));
            Assert.Null(await StoredGitCredentials.OverGit((_, _, _, _) => Task.FromResult(new GitResult(0, System.Text.Encoding.UTF8.GetBytes("username=someone\npassword=\n"), ""))).FindAsync(GitHub));
            Assert.Null(await StoredGitCredentials.OverGit((_, _, _, _) => throw new System.ComponentModel.Win32Exception("git is not installed")).FindAsync(GitHub));
        }
        finally
        {
            Directory.Delete(scratch, true);
        }
    }
}
