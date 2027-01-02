using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace LlamaTree.Teams.Engineering.ApplicationTests;

// A desktop is a separate window namespace, not an account or a security sandbox.
// Never switch the input desktop. The app host never attaches a thread to this one.
internal sealed class AppPrivateDesktop : IDisposable
{
    public const string Lease = "desktop-session";
    private const uint ReadObjects = 1, Access = 0x01ff;
    public string Name { get; }
    private nint handle;
    private AppPrivateDesktop(string name, nint owned) => (Name, handle) = (name, owned);

    private static string? ObjectName(nint handle)
    {
        var value = new StringBuilder(256);
        return handle != 0 && GetUserObjectInformationW(handle, 2, value, value.Capacity * 2, out _) ? value.ToString() : null;
    }

    public static bool Interactive()
    {
        if (!OperatingSystem.IsWindows() || !Environment.UserInteractive ||
            !string.Equals(ObjectName(GetProcessWindowStation()), "WinSta0", StringComparison.OrdinalIgnoreCase)) return false;
        using var current = Process.GetCurrentProcess();
        if (current.SessionId == 0 || !WTSQuerySessionInformationW(0, current.SessionId, 8, out var state, out int bytes)) return false;
        try { if (bytes != sizeof(int) || Marshal.ReadInt32(state) != 0) return false; } // WTSActive
        finally { WTSFreeMemory(state); }

        // A secure desktop (including lock and UAC) or one we cannot identify is unavailable.
        var input = OpenInputDesktop(0, false, ReadObjects);
        if (input == 0) return false;
        try { return string.Equals(ObjectName(input), "Default", StringComparison.OrdinalIgnoreCase); }
        finally { CloseDesktop(input); }
    }

    public static AppPrivateDesktop? Create()
    {
        if (!Interactive()) return null;
        var name = "LT-" + Guid.NewGuid().ToString("N");
        var owned = CreateDesktopW(name, 0, 0, 0, Access, 0);
        if (owned == 0) return null;
        if (ObjectName(owned) == name) return new(name, owned);
        CloseDesktop(owned);
        return null;
    }

    internal static AppPrivateDesktop? Open(string name)
    {
        if (!DesktopRequest.PrivateName(name) || !Interactive()) return null;
        var desktop = OpenDesktopW(name, 0, false, Access);
        if (desktop == 0) return null;
        if (ObjectName(desktop) == name) return new(name, desktop);
        CloseDesktop(desktop);
        return null;
    }

    // For a fresh worker thread in the separate UI Automation helper only.
    internal static bool Attach(string name)
    {
        using var desktop = Open(name);
        if (desktop == null || !SetThreadDesktop(desktop.handle)) return false;
        // Windows retains the handle until this one-shot helper exits.
        desktop.handle = 0;
        return On(name);
    }

    internal static bool On(string name) => DesktopRequest.PrivateName(name) &&
        ObjectName(GetThreadDesktop(GetCurrentThreadId())) == name && Interactive();

    public bool Close()
    {
        var owned = Interlocked.Exchange(ref handle, 0);
        return owned == 0 || CloseDesktop(owned);
    }

    public void Dispose() => Close();

    [DllImport("user32.dll")] private static extern nint GetProcessWindowStation();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetUserObjectInformationW(nint handle, int index, StringBuilder name, int bytes, out int needed);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint CreateDesktopW(string name, nint device, nint mode, uint flags, uint access, nint attributes);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint OpenDesktopW(string name, uint flags, bool inherit, uint access);
    [DllImport("user32.dll")] private static extern nint OpenInputDesktop(uint flags, bool inherit, uint access);
    [DllImport("user32.dll")] private static extern bool CloseDesktop(nint desktop);
    [DllImport("user32.dll")] private static extern bool SetThreadDesktop(nint desktop);
    [DllImport("user32.dll")] private static extern nint GetThreadDesktop(uint thread);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("wtsapi32.dll")] private static extern bool WTSQuerySessionInformationW(nint server, int session, int info, out nint value, out int length);
    [DllImport("wtsapi32.dll")] private static extern void WTSFreeMemory(nint value);
}
