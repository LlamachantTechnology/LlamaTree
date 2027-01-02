using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Windows.Automation;
using LlamaTree.Teams.Engineering.ApplicationTests;

namespace LlamaTree.Desktop;

internal sealed class DesktopStop(string reason) : Exception
{
    public string Reason => reason;
}

// Restrict enumeration to this thread's disposable desktop. No title matching,
// foreground changes, global UIA root searches or input simulation.
internal sealed class OwnedWindow : IDisposable
{
    private readonly DesktopTarget target;
    private readonly Process process;
    private readonly nint window;
    private readonly uint thread;
    public AutomationElement Root { get; }

    public OwnedWindow(DesktopTarget target, Func<bool> expired)
    {
        this.target = target;
        process = Process.GetProcessById(target.Pid);
        try
        {
            if (!SameProcess() || !NormalToken(process.Handle)) throw new DesktopStop("wrongWindow");
            using var file = File.OpenRead(target.Image);
            if (target.Digest != "sha256:" + Convert.ToHexStringLower(SHA256.HashData(file))) throw new DesktopStop("wrongWindow");
            while (true)
            {
                CheckDesktop();
                if (expired()) throw new DesktopStop("timeout");
                window = SingleWindow();
                if (window != 0 && IsWindowEnabled(window))
                {
                    thread = GetWindowThreadProcessId(window, out var pid);
                    if (thread == 0 || pid != target.Pid) throw new DesktopStop("wrongWindow");
                    if (Focused()) break;
                }
                if (process.WaitForExit(40)) throw new DesktopStop("wrongWindow");
            }
            Root = AutomationElement.FromHandle(window);
            Check();
        }
        catch { process.Dispose(); throw; }
    }

    private bool SameProcess() => !process.HasExited && process.StartTime.ToUniversalTime().Ticks == target.Start &&
        string.Equals(process.MainModule?.FileName, target.Image, StringComparison.OrdinalIgnoreCase);

    private static bool NormalToken(nint process)
    {
        if (!OpenProcessToken(process, 8, out var token)) return false;
        try { return GetTokenInformation(token, 20, out var elevation, sizeof(int), out _) && elevation == 0; }
        finally { CloseHandle(token); }
    }

    private void CheckDesktop()
    {
        if (!AppPrivateDesktop.On(target.Desktop)) throw new DesktopStop("locked");
        if (!SameProcess()) throw new DesktopStop("wrongWindow");
    }

    private nint SingleWindow()
    {
        var visible = new List<nint>();
        if (!EnumDesktopWindows(GetThreadDesktop(GetCurrentThreadId()), (hwnd, _) =>
        {
            GetWindowThreadProcessId(hwnd, out var pid);
            if (pid == target.Pid && IsWindowVisible(hwnd))
            {
                // Windows creates these two input-language indicators on a new desktop.
                // They are never targets. Still require the active window and focus to
                // belong to our form, a non-elevated token and the ordinary input desktop.
                var kind = new System.Text.StringBuilder(256);
                if (GetClassNameW(hwnd, kind, kind.Capacity) == 0 ||
                    kind.ToString() is not ("UAC_InputIndicatorOverlayWnd" or "UAC Input Indicator"))
                    visible.Add(hwnd);
            }
            return true;
        }, 0)) throw new DesktopStop("unavailable");
        if (visible.Count > 1) throw new DesktopStop("dialog");
        return visible.SingleOrDefault();
    }

    private bool Focused()
    {
        var state = new GuiInfo { Size = Marshal.SizeOf<GuiInfo>() };
        return GetGUIThreadInfo(thread, ref state) && state.Active == window &&
            (state.Focus == window || state.Focus != 0 && IsChild(window, state.Focus)) &&
            state.MenuOwner == 0 && state.MoveSize == 0;
    }

    public void Check(AutomationElement? child = null)
    {
        CheckDesktop();
        if (SingleWindow() != window || !IsWindowEnabled(window) || IsIconic(window) ||
            GetWindowThreadProcessId(window, out var pid) != thread || pid != target.Pid ||
            Root.Current.ProcessId != target.Pid || Root.Current.NativeWindowHandle != (int)window)
            throw new DesktopStop("wrongWindow");
        if (!Focused()) throw new DesktopStop("focus");
        if (child == null) return;
        // Providers may return a detached element or an embedded foreign subtree.
        for (var e = child; e != null; e = TreeWalker.RawViewWalker.GetParent(e))
        {
            if (e.Current.ProcessId != target.Pid) throw new DesktopStop("wrongWindow");
            if (Automation.Compare(e, Root)) return;
        }
        throw new DesktopStop("detached");
    }

    // A WinForms label can have a fixed AccessibleName while its displayed caption changes.
    // Read only a UIA-selected static child of this window. No input or clipboard is involved.
    public string? StaticCaption(AutomationElement element)
    {
        var handle = (nint)element.Current.NativeWindowHandle;
        if (handle == 0) return null;
        void CheckChild()
        {
            Check(element);
            if (element.Current.NativeWindowHandle != (int)handle || element.Current.IsPassword ||
                !IsChild(window, handle) || !IsWindowVisible(handle) ||
                GetWindowThreadProcessId(handle, out var pid) != thread || pid != target.Pid)
                throw new DesktopStop("wrongWindow");
        }
        CheckChild();
        var kind = new System.Text.StringBuilder(256);
        if (GetClassNameW(handle, kind, kind.Capacity) == 0) throw new DesktopStop("detached");
        var name = kind.ToString();
        if (!name.Equals("Static", StringComparison.OrdinalIgnoreCase) &&
            !name.StartsWith("WindowsForms10.STATIC.", StringComparison.OrdinalIgnoreCase)) return null;

        const uint getText = 0x000D, block = 1, abortIfHung = 2, errorOnExit = 0x20;
        var caption = new System.Text.StringBuilder(1002); // room for one excess character and the terminator
        if (SendMessageTimeoutW(handle, getText, (nuint)caption.Capacity, caption,
            block | abortIfHung | errorOnExit, 1000, out var length) == 0) throw new DesktopStop("timeout");
        CheckChild();
        if (length > 1000 || (int)length != caption.Length) throw new DesktopStop("unsupported");
        return caption.ToString();
    }

    public void Dispose() => process.Dispose();

    [StructLayout(LayoutKind.Sequential)]
    private struct GuiInfo
    {
        public int Size, Flags;
        public nint Active, Focus, Capture, MenuOwner, MoveSize, Caret;
        public int Left, Top, Right, Bottom;
    }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint SendMessageTimeoutW(nint window, uint message, nuint capacity,
        [Out] System.Text.StringBuilder text, uint flags, uint timeout, out nuint length);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassNameW(nint window, System.Text.StringBuilder name, int count);
    private delegate bool Each(nint window, nint data);
    [DllImport("user32.dll")] private static extern bool EnumDesktopWindows(nint desktop, Each callback, nint data);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out int process);
    [DllImport("user32.dll")] private static extern bool GetGUIThreadInfo(uint thread, ref GuiInfo info);
    [DllImport("user32.dll")] private static extern bool IsChild(nint parent, nint child);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] private static extern bool IsWindowEnabled(nint window);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint window);
    [DllImport("user32.dll")] private static extern nint GetThreadDesktop(uint thread);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("advapi32.dll")] private static extern bool OpenProcessToken(nint process, int access, out nint handle);
    [DllImport("advapi32.dll")] private static extern bool GetTokenInformation(nint token, int info, out int elevation, int size, out int length);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint handle);
}
