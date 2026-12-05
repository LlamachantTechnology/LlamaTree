using LlamaTree.Hosting;

namespace LlamaTree.Tests;

/// <summary>"Let my other computers connect": what's taken for a public key, and what's put in the scripts that run elevated.</summary>
public sealed class RemoteAccessTests
{
    private const string Ed25519 = "ssh-ed25519 AAAAC3NzaC1lZDI1NTE5AAAAIKGw/qgcEgh1GFOX3uspytroBzfMG/gBHaPkRpnfRdf7";

    [Fact]
    public void A_public_key_is_taken_with_its_comment_and_fingerprint()
    {
        if (!OperatingSystem.IsWindows()) return;
        var key = RemoteAccess.ParseKey("  " + Ed25519 + " dave@laptop\r\n");
        Assert.NotNull(key);
        Assert.Equal(Ed25519 + " dave@laptop", key.Line);
        Assert.Equal("dave@laptop", key.Comment);
        Assert.Equal("SHA256:vsux70fgKRvlzR+lG3896oBIl2Zh/CkhWVas82KMKOk", key.Fingerprint);   // as ssh-keygen -lf says
    }

    [Theory]
    [InlineData("")]
    [InlineData("not a key")]
    [InlineData("-----BEGIN OPENSSH PRIVATE KEY-----")]   // the wrong half
    [InlineData("command=\"rm -rf /\" " + Ed25519)]   // options in front
    [InlineData("ssh-rsa AAAAC3NzaC1lZDI1NTE5AAAAIKGw/qgcEgh1GFOX3uspytroBzfMG/gBHaPkRpnfRdf7")]   // its data is an ed25519 key's
    [InlineData("ssh-ed25519 not-base64!")]
    [InlineData(Ed25519 + "\n" + Ed25519)]   // one key at a time
    public void Anything_else_isnt_taken_for_a_key(string text)
    {
        if (!OperatingSystem.IsWindows()) return;
        Assert.Null(RemoteAccess.ParseKey(text));
    }

    [Theory]
    [InlineData("it's mine")]
    [InlineData("a\"b")]
    [InlineData("`$(whoami)`")]
    [InlineData("caf\u00e9")]
    public void A_comment_that_isnt_plain_text_is_left_off(string comment)
    {
        if (!OperatingSystem.IsWindows()) return;
        var key = RemoteAccess.ParseKey(Ed25519 + " " + comment);
        Assert.NotNull(key);
        Assert.Equal(Ed25519, key.Line);
        Assert.Equal("", key.Comment);
    }

    [Fact]
    public void Text_in_an_elevated_script_is_a_literal()
    {
        if (!OperatingSystem.IsWindows()) return;
        Assert.Equal("'C:\\Users\\O''Brien\\AppData'", RemoteAccess.Quote("C:\\Users\\O'Brien\\AppData"));
    }

    [Fact]
    public void The_login_name_drops_this_computer_s_own_name()
    {
        if (!OperatingSystem.IsWindows()) return;
        Assert.Equal("dave", RemoteAccess.LoginName(Environment.MachineName + "\\dave"));
        Assert.Equal("CORP\\dave", RemoteAccess.LoginName("CORP\\dave"));
    }

    [Theory]
    [InlineData("# comment\n#PasswordAuthentication yes\nPort 22\n", true)]   // sshd's default
    [InlineData("PasswordAuthentication no\nPort 22\n", false)]
    [InlineData("  passwordauthentication   NO  \n", false)]
    [InlineData("PasswordAuthentication yes\nPasswordAuthentication no\n", true)]   // the first counts
    [InlineData("Match Group administrators\n  PasswordAuthentication no\n", true)]   // only for some
    public void Password_sign_in_is_read_as_sshd_reads_it(string config, bool on)
    {
        if (!OperatingSystem.IsWindows()) return;
        Assert.Equal(on, RemoteAccess.PasswordSignIn(config));
    }

    [Theory]
    [InlineData(6, "22", null, null, true)]                    // a rule of your own for SSH
    [InlineData(6, "80, 22,443", "", "", true)]                // in a list
    [InlineData(6, "20-30", null, null, true)]                 // in a range
    [InlineData(6, "22", @"C:\Windows\System32\OpenSSH\sshd.exe", null, true)]
    [InlineData(6, "22", null, "sshd", true)]
    [InlineData(6, "22", null, "*", true)]
    [InlineData(17, "22", null, null, false)]                  // UDP
    [InlineData(6, "2222", null, null, false)]
    [InlineData(6, "23-30", null, null, false)]
    [InlineData(6, "*", null, null, false)]                    // every port: nearly always one app's own
    [InlineData(6, null, null, null, false)]
    [InlineData(6, "22", @"C:\Program Files\Other\other.exe", null, false)]   // kept to another program
    [InlineData(6, "22", null, "TermService", false)]          // or another service
    public void A_rule_lets_ssh_in_when_it_names_port_22_for_tcp(int protocol, string? ports, string? application, string? service, bool lets)
    {
        if (!OperatingSystem.IsWindows()) return;
        Assert.Equal(lets, RemoteAccess.LetsSshIn(protocol, ports, application, service));
    }

    [Fact]
    public void The_firewall_s_rules_can_be_read_without_administrator_rights()
    {
        if (!OperatingSystem.IsWindows()) return;
        var rules = RemoteAccess.OtherSshRules();   // null when reading them failed (the COM call, or a property's type)
        Assert.NotNull(rules);
        Assert.DoesNotContain(RemoteAccess.OwnRule, rules);
    }

    [Fact]
    public void Turn_on_makes_the_firewall_rule_by_the_name_the_other_rules_are_told_from() =>
        Assert.Contains("-DisplayName " + RemoteAccess.Quote(RemoteAccess.OwnRule), RemoteAccess.EnableScript(keysOnly: true, publicNetworks: false));

    [WindowsFact]
    public void Turning_off_password_sign_in_leaves_the_firewall_alone()
    {
        // It used to run Turn on's script with public networks left out, which closed SSH on a PC that's only on one.
        var script = RemoteAccess.PasswordsOffScript;
        Assert.Contains("PasswordAuthentication no", script);
        Assert.Contains("Restart-Service sshd", script);
        Assert.DoesNotContain("Firewall", script, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("-Profile", script, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Set-Service", script, StringComparison.OrdinalIgnoreCase);
    }

    [WindowsFact]
    public void Turn_on_sets_the_networks_you_chose_and_checks_before_leaving_public_ones_out()
    {
        var all = RemoteAccess.EnableScript(keysOnly: false, publicNetworks: true);
        Assert.Contains("-Enabled True -Profile Domain,Private,Public", all);
        Assert.DoesNotContain("Get-NetConnectionProfile", all);   // nothing is narrowed, so nothing to check
        Assert.DoesNotContain("PasswordAuthentication", all);

        var privateOnly = RemoteAccess.EnableScript(keysOnly: true, publicNetworks: false);
        Assert.Contains("-Enabled True -Profile Domain,Private\n", privateOnly.ReplaceLineEndings("\n"));
        Assert.Contains(RemoteAccess.PasswordsOffScript, privateOnly);
        // The check comes first: it stops the script before anything is installed, started or changed.
        var check = privateOnly.IndexOf(RemoteAccess.NarrowingGuard, StringComparison.Ordinal);
        Assert.True(check >= 0);
        foreach (var change in new[] { "Add-WindowsCapability", "Set-Service", "Start-Service", "New-NetFirewallRule", "Set-NetFirewallRule", "Set-Content", "Restart-Service" })
            Assert.True(check < privateOnly.IndexOf(change, StringComparison.Ordinal), change);
    }

    /// <summary>
    /// The check itself, run in Windows PowerShell as it is when elevated, with the firewall rule, the service and this
    /// PC's networks stood in for (reading the real ones would test this PC, and change nothing either way).
    /// </summary>
    [WindowsTheory]
    [InlineData("Running", "True", "Any", "Public", true)]                      // a cloud VM, SSH working: it would be cut off
    [InlineData("Running", "True", "Domain, Private, Public", "Public,Public", true)]
    [InlineData("Running", "True", "Public", "Public", true)]
    [InlineData("Running", "True", "Any", "Public,Private", false)]             // a private network too: still reachable there
    [InlineData("Running", "True", "Any", "DomainAuthenticated", false)]
    [InlineData("Running", "True", "Domain, Private", "Public", false)]         // not open on public networks now: nothing to lose
    [InlineData("Running", "False", "Any", "Public", false)]                    // the rule is off
    [InlineData("Stopped", "True", "Any", "Public", false)]                     // nothing answering
    [InlineData("Running", "True", "Any", "", false)]                           // no network at all
    [InlineData("", "", "", "Public", false)]                                   // OpenSSH Server not installed yet
    public void Leaving_public_networks_out_is_refused_only_when_it_would_cut_ssh_off(string sshd, string enabled, string profile, string networks, bool refused)
    {
        var stubs = $$"""
            function Get-NetFirewallRule { {{(profile.Length > 0 ? $"[pscustomobject]@{{ Enabled = '{enabled}'; Profile = '{profile}' }}" : "")}} }
            function Get-Service { {{(sshd.Length > 0 ? $"[pscustomobject]@{{ Status = '{sshd}' }}" : "")}} }
            function Get-NetConnectionProfile { {{string.Join("; ", networks.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(n => $"[pscustomobject]@{{ NetworkCategory = '{n}' }}"))}} }
            $ErrorActionPreference = 'Stop'
            try {
            {{RemoteAccess.NarrowingGuard}}
                'ALLOWED'
            } catch { 'REFUSED: ' + $_.Exception.Message }
            """;
        var psi = new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"))
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            Arguments = "-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand " + Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(stubs)),
        };
        using var p = System.Diagnostics.Process.Start(psi)!;
        var errors = p.StandardError.ReadToEndAsync();
        var said = p.StandardOutput.ReadToEnd().Trim();
        p.WaitForExit();

        if (refused)
        {
            Assert.StartsWith("REFUSED: This PC is only on a network Windows calls public", said);
            Assert.Contains("nothing was changed", said);
        }
        else Assert.True(said == "ALLOWED", said + errors.Result);
    }
}
