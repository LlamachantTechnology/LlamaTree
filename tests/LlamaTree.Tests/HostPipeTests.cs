using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using LlamaTree.Hosting.Link;

namespace LlamaTree.Tests;

/// <summary>
/// The session host's pipe on Windows is one user's: its name carries the user's SID, only that user may open it, and
/// whoever connects uses it only if that user owns it.
/// </summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
public class HostPipeTests
{
    private static string NewName() => HostEndpoint.PipeName("LlamaTree.Tests." + Guid.NewGuid().ToString("N")[..8], HostEndpoint.CurrentUser().Value);

    [Fact]
    public void The_pipe_s_name_ends_with_the_user_s_sid()
    {
        Assert.Equal("LlamaTree.Host.S-1-5-21-1-2-3-1001", HostEndpoint.PipeName("LlamaTree.Host", "S-1-5-21-1-2-3-1001"));
        // A separate profile's suffix comes before it, so two profiles' hosts, and two users', never share a name.
        Assert.Equal("LlamaTree.Host.1a2b3c4d.S-1-5-21-1-2-3-1001", HostEndpoint.PipeName("LlamaTree.Host.1a2b3c4d", "S-1-5-21-1-2-3-1001"));
    }

    [WindowsFact]
    public void The_host_and_whoever_connects_agree_on_a_name_with_this_user_s_sid()
    {
        using var me = WindowsIdentity.GetCurrent();
        Assert.Equal(me.User, HostEndpoint.CurrentUser());
        Assert.StartsWith("LlamaTree.Host", HostEndpoint.Name);
        Assert.EndsWith("." + me.User!.Value, HostEndpoint.Name);
    }

    [WindowsFact]
    public void The_pipe_s_security_lets_in_the_user_and_no_one_else()
    {
        var user = new SecurityIdentifier("S-1-5-21-1-2-3-1001");
        var security = HostEndpoint.OnlyFor(user);

        Assert.Equal(user, security.GetOwner(typeof(SecurityIdentifier)));
        Assert.True(security.AreAccessRulesProtected);   // nothing inherited
        var rule = Assert.Single(security.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<PipeAccessRule>());
        Assert.Equal(user, rule.IdentityReference);
        Assert.Equal(AccessControlType.Allow, rule.AccessControlType);
        Assert.Equal(PipeAccessRights.FullControl, rule.PipeAccessRights & PipeAccessRights.FullControl);
        // As Windows writes it: protected, one entry, a pipe's full control (0x1f019f) for that SID.
        Assert.Equal("O:S-1-5-21-1-2-3-1001D:P(A;;0x1f019f;;;S-1-5-21-1-2-3-1001)", security.GetSecurityDescriptorSddlForm(AccessControlSections.Owner | AccessControlSections.Access));
    }

    [WindowsFact]
    public void The_pipe_as_made_is_owned_by_this_user_and_open_to_no_one_else()
    {
        var user = HostEndpoint.CurrentUser();
        using var server = HostEndpoint.Listen(NewName());

        var security = server.GetAccessControl();
        Assert.Equal(user, security.GetOwner(typeof(SecurityIdentifier)));   // the user, also when this runs elevated
        Assert.True(security.AreAccessRulesProtected);
        var rule = Assert.Single(security.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<PipeAccessRule>());
        Assert.Equal(user, rule.IdentityReference);
        Assert.Equal(AccessControlType.Allow, rule.AccessControlType);

        Assert.True(HostEndpoint.OwnedBy(server, user));
        Assert.False(HostEndpoint.OwnedBy(server, new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null)));
        Assert.False(HostEndpoint.OwnedBy(server, new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null)));
    }

    [WindowsFact]
    public async Task A_window_connects_to_its_own_user_s_host_and_more_than_one_can()
    {
        var name = NewName();
        var user = HostEndpoint.CurrentUser();
        using var first = HostEndpoint.Listen(name);
        var accepting = first.WaitForConnectionAsync();
        await using var window = await HostEndpoint.ConnectAsync(name, TimeSpan.FromSeconds(5), user);
        Assert.NotNull(window);
        await accepting;

        // A server's bridge while the window is attached: another end of the same pipe, under the same rules.
        using var next = HostEndpoint.Listen(name);
        Assert.True(HostEndpoint.OwnedBy(next, user));
        accepting = next.WaitForConnectionAsync();
        await using var bridge = await HostEndpoint.ConnectAsync(name, TimeSpan.FromSeconds(5), user);
        Assert.NotNull(bridge);
        await accepting;

        // The pipe has no buffer of its own, so a write ends once it's been read.
        var read = new byte[1];
        var reading = first.ReadAsync(read).AsTask();
        await window.WriteAsync(new byte[] { 42 }).AsTask().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(1, await reading.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(42, read[0]);
    }

    [WindowsFact]
    public async Task A_pipe_that_isnt_the_user_s_own_is_not_used()
    {
        // The pipe is this user's; to someone else (as this user is to a pipe another account made under the same name)
        // it's a stranger's, and dropped.
        var name = NewName();
        using var server = HostEndpoint.Listen(name);
        var accepting = server.WaitForConnectionAsync();
        var other = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);

        Assert.Null(await HostEndpoint.ConnectAsync(name, TimeSpan.FromSeconds(5), other));

        // Dropped at once: the server sees the end of it, having been sent nothing.
        await accepting;
        Assert.Equal(0, await server.ReadAsync(new byte[1]).AsTask().WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [WindowsFact]
    public async Task A_pipe_made_the_old_way_under_a_name_without_the_sid_is_not_looked_for()
    {
        // An elevated host used to make "LlamaTree.Host" for the Administrators group. Nothing connects to a name
        // without the SID now, whoever made it.
        var bare = "LlamaTree.Tests." + Guid.NewGuid().ToString("N")[..8];
        using var old = new NamedPipeServerStream(bare, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        var user = HostEndpoint.CurrentUser();
        Assert.Null(await HostEndpoint.ConnectAsync(HostEndpoint.PipeName(bare, user.Value), TimeSpan.FromMilliseconds(200), user));
    }

    [WindowsFact]
    public void Nothing_listens_where_there_is_no_host() =>
        Assert.Null(HostEndpoint.ConnectAsync(NewName(), TimeSpan.FromMilliseconds(100), HostEndpoint.CurrentUser()).GetAwaiter().GetResult());
}
