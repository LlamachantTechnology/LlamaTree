using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LlamaTree.Platform;
using LlamaTree.Plugins;
using Photino.NET;

namespace LlamaTree.Hosting;

/// <summary>
/// The macOS and Linux window (it runs on Windows too, for trying it out): the app page in a Photino window, which
/// hosts WKWebView on macOS, WebKitGTK on Linux and WebView2 on Windows. The page and plugins come from
/// <see cref="LocalSite"/>.
/// <para>
/// The message bridge is reachable from every frame in the page, plugins' included, so it trusts a message only when
/// it carries this run's bridge token. The token is written into the app page itself as <see cref="LocalSite"/> serves
/// it, at an address made for this run: only a script running in that page can read it. A plugin's frame is sandboxed
/// on an opaque origin, so it can't read the page, and a page from anywhere else can't fetch it (no CORS); nothing is
/// ever handed the token by asking.
/// </para>
/// </summary>
internal sealed class PhotinoHost : HostLink.IWindow
{
    private readonly PhotinoWindow window;
    private readonly LocalSite site;
    private readonly HostLink link;
    private readonly string bridgeToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    private readonly ConcurrentQueue<Action> queue = new();
    private readonly UiContext context;
    private readonly List<PosixSignalRegistration> signals = [];
    private int pumpQueued;
    private int shutDown;
    private volatile bool created;
    private volatile bool closed;
    /// <summary>Set once the page has sent its first message: the web view is there to take messages (sent before then, Photino crashes).</summary>
    private bool pageUp;

    public static void Run()
    {
        var host = new PhotinoHost();
        host.window.WaitForClose();
        host.ShutDownOnce();
        host.site.Dispose();
    }

    private PhotinoHost()
    {
        context = new UiContext(this);
        site = LocalSite.Start(Path.Combine(AppFiles.Folder, "wwwroot"), bridgeToken);
        window = new PhotinoWindow
        {
            Title = HostLink.WindowTitle,
            UseOsDefaultSize = false,
            Size = new System.Drawing.Size(1600, 1000),
            Centered = true,
            Maximized = true,
            Resizable = true,
            ContextMenuEnabled = false,
            // On, so copying keeps working in WKWebView and WebKitGTK. It's for the whole web view, plugins' frames too:
            // there they rely on the frame's sandbox (an opaque origin) to keep them from the clipboard, and on the
            // Permissions-Policy the local site serves them with (see LocalSite.PluginPermissions).
            JavascriptClipboardAccessEnabled = true,
            // The page sits on its own loopback address; it never needs other browser permissions without asking.
            GrantBrowserPermissions = false,
#if DEBUG
            DevToolsEnabled = true,
#else
            DevToolsEnabled = false,
#endif
            LogVerbosity = 0,
        };
        var icon = Path.Combine(AppFiles.Folder, "app.png");
        if (!OperatingSystem.IsWindows() && File.Exists(icon)) window.IconFile = icon;
        if (OperatingSystem.IsWindows())   // WebView2 keeps its data here, apart from the Windows build's
            window.TemporaryFilesPath = Path.Combine(AppProfile.CustomFolder != null ? Sessions.SessionStore.AppDataFolder : AppProfile.LocalFolder, "Photino");
        window.RegisterWindowCreatedHandler((_, _) =>
        {
            created = true;
            QueuePump();   // anything sessions sent before the window was there
        });
        window.RegisterWebMessageReceivedHandler((_, message) => OnMessage(message));
        window.RegisterWindowClosingHandler((_, _) => OnClosing());
        window.RegisterFocusInHandler((_, _) => OnFocus(true));   // see SetAsking
        window.RegisterFocusOutHandler((_, _) => OnFocus(false));
        link = new HostLink(this);

        // Logging out, shutting down or a kill closes the window without asking; the sessions are the host's, which
        // ends them properly itself when it's told to.
        if (!OperatingSystem.IsWindows())
            foreach (var signal in new[] { PosixSignal.SIGTERM, PosixSignal.SIGHUP })
                signals.Add(PosixSignalRegistration.Create(signal, e =>
                {
                    e.Cancel = true;   // close the window first, then exit as usual
                    try { window.Invoke(CloseNow); }
                    catch (Exception) { ShutDownOnce(); Environment.Exit(0); }
                }));
        AppDomain.CurrentDomain.ProcessExit += (_, _) => ShutDownOnce();   // e.g. Quit from the Dock or menu bar
        window.Load(site.AppPage);
    }

    // ---------------------------------------------------------------- bridge

    private void OnMessage(string message)
    {
        SynchronizationContext.SetSynchronizationContext(context);   // so the app's awaits come back to this thread
        string? token;
        try
        {
            using var doc = JsonDocument.Parse(message);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return;
            token = root.TryGetProperty("bridgeToken", out var b) && b.ValueKind == JsonValueKind.String ? b.GetString() : null;
        }
        catch (JsonException)
        {
            return;
        }
        if (token == null || !CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(token), Encoding.ASCII.GetBytes(bridgeToken))) return;
        pageUp = true;
        link.Receive(message);
    }

    /// <summary>True to keep the window open: the page is asking about running sessions (see <see cref="HostLink.AskToClose"/>).</summary>
    private bool OnClosing()
    {
        if (!closed && !link.AskToClose()) return true;
        ShutDownOnce();
        return false;
    }

    /// <summary>Lets the host know the window has gone, once, whichever way the window ends.</summary>
    private void ShutDownOnce()
    {
        if (Interlocked.Exchange(ref shutDown, 1) != 0) return;
        closed = true;
        link.Detach();
        foreach (var s in signals) s.Dispose();
        askingTimer?.Dispose();
    }

    // ---------------------------------------------------------------- HostLink.IWindow

    public void PostJson(string json)
    {
        if (pageUp && !closed) window.SendWebMessage(json);
    }

    /// <summary>
    /// Queued, and run by one call into the window's thread for everything waiting (Photino's Invoke runs its work
    /// straight away when it's already on that thread, which would make this run inline).
    /// </summary>
    public void RunOnUi(Action action)
    {
        if (closed) return;
        queue.Enqueue(action);
        QueuePump();
    }

    private void QueuePump()
    {
        if (!created || closed || Interlocked.Exchange(ref pumpQueued, 1) == 1) return;
        ThreadPool.UnsafeQueueUserWorkItem(_ =>
        {
            try { window.Invoke(Pump); }
            catch (Exception) { Volatile.Write(ref pumpQueued, 0); }   // the window is going
        }, null);
    }

    private void Pump()
    {
        SynchronizationContext.SetSynchronizationContext(context);
        Volatile.Write(ref pumpQueued, 0);
        // Only what's queued now: more queued by these actions goes in the next round, so the window keeps painting.
        for (var n = queue.Count; n > 0 && !closed && queue.TryDequeue(out var action); n--)
        {
            try { action(); }
            catch (Exception) { /* as an exception in a WinForms BeginInvoke would, it mustn't stop the rest */ }
        }
        if (!queue.IsEmpty) QueuePump();
    }

    public string? PickFolder(string title, string? initial)
    {
        var picked = window.ShowOpenFolder(title, initial, false);
        return picked is { Length: > 0 } ? picked[0] : null;
    }

    public string[] ClipboardFiles() => OperatingSystem.IsWindows() ? [] : Desktop.UnixClipboardFiles();

    /// <summary>WKWebView and WebKitGTK give the page a dropped file's contents but never its path: the page sends those.</summary>
    public string[] DroppedFiles() => [];

    /// <summary>Photino can't bring its window to the front; the window manager decides whether a drop does.</summary>
    public void BringToFront() { }

    public string? ClipboardText() => OperatingSystem.IsWindows() ? null : Desktop.UnixClipboardText();

    /// <summary>The page paints the whole window, and Photino leaves the title bar to the system's light or dark.</summary>
    public void ApplyTheme(bool light, string? background) { }

    private Timer? askingTimer;
    private bool askingLit, asking, active = true;

    /// <summary>
    /// While on and you're in another window, asks for your attention the system's way (see <see cref="Attention"/>)
    /// and swaps the icon every 700 ms: the Dock's on macOS (to app-asking-mac.png, drawn as the bundle's icon is, and
    /// back to the bundle's), the window's elsewhere (app-asking.png and app.png), which the taskbar or dock shows where
    /// the desktop uses the window's icon. Coming back to the window stops both; leaving it again with a session still
    /// asking starts them again.
    /// </summary>
    public void SetAsking(bool on)
    {
        asking = on;
        UpdateFlashing();
    }

    private void OnFocus(bool focused)
    {
        active = focused;
        UpdateFlashing();
    }

    private void UpdateFlashing()
    {
        var flash = asking && !active && !closed;
        if (flash == (askingTimer != null)) return;
        askingTimer?.Dispose();
        askingTimer = flash ? new Timer(_ => RunOnUi(() => { if (askingTimer != null) ShowAskingIcon(!askingLit); }), null, 0, 700) : null;
        if (!flash) ShowAskingIcon(false);
        try { Attention(flash); }
        catch (Exception ex) { AppLog.Error("Couldn't ask for attention: " + AppLog.Describe(ex)); }
    }

    /// <summary>
    /// The system's own call for attention: on macOS the Dock icon bounces (once: NSInformationalRequest); on Linux the
    /// window is marked urgent, which taskbars show (highlighted, or flashing); on Windows the taskbar button flashes
    /// until you come back.
    /// </summary>
    private void Attention(bool on)
    {
        if (OperatingSystem.IsMacOS()) MacDock.RequestAttention(on);
        else if (OperatingSystem.IsLinux()) Gtk.SetUrgent(on);
        else if (OperatingSystem.IsWindows())
            Terminal.Native.FlashWindow(window.WindowHandle, on ? Terminal.Native.FLASHW_TRAY | Terminal.Native.FLASHW_TIMERNOFG : Terminal.Native.FLASHW_STOP);
    }

    /// <summary>GTK's urgency hint, on this process's windows (Photino's is the only one).</summary>
    private static class Gtk
    {
        [DllImport("libgtk-3.so.0")] private static extern IntPtr gtk_window_list_toplevels();
        [DllImport("libgtk-3.so.0")] private static extern void gtk_window_set_urgency_hint(IntPtr window, bool setting);
        [DllImport("libglib-2.0.so.0")] private static extern void g_list_free(IntPtr list);

        public static void SetUrgent(bool on)
        {
            var list = gtk_window_list_toplevels();
            // A GList: data, then next.
            for (var node = list; node != IntPtr.Zero; node = Marshal.ReadIntPtr(node, IntPtr.Size))
                gtk_window_set_urgency_hint(Marshal.ReadIntPtr(node), on);
            g_list_free(list);
        }
    }

    private void ShowAskingIcon(bool lit)
    {
        if (lit == askingLit) return;
        try
        {
            if (OperatingSystem.IsMacOS())
            {
                MacDock.SetIcon(lit ? Path.Combine(AppFiles.Folder, "app-asking-mac.png") : null);
            }
            else
            {
                var icon = Path.Combine(AppFiles.Folder, lit ? "app-asking.png" : "app.png");
                if (File.Exists(icon)) window.IconFile = icon;
            }
            askingLit = lit;
        }
        catch (Exception ex)
        {
            AppLog.Error("Couldn't flash the icon: " + AppLog.Describe(ex));
            askingTimer?.Dispose();
            askingTimer = null;
        }
    }

    /// <summary>The Dock's icon, through AppKit: NSApp.applicationIconImage.</summary>
    private static class MacDock
    {
        private const string ObjC = "/usr/lib/libobjc.A.dylib";

        [DllImport(ObjC)] private static extern IntPtr objc_getClass(string name);
        [DllImport(ObjC)] private static extern IntPtr sel_registerName(string name);
        [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern IntPtr Send(IntPtr receiver, IntPtr selector);
        [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern IntPtr Send(IntPtr receiver, IntPtr selector, IntPtr arg);

        /// <summary>Loaded once, and kept (retained) for the run.</summary>
        private static IntPtr image;

        /// <summary>Shows the PNG at <paramref name="path"/> as the Dock's icon, or with null the app's own again. On the main thread.</summary>
        public static void SetIcon(string? path)
        {
            if (path != null && image == IntPtr.Zero)
            {
                if (!File.Exists(path)) return;
                var utf8 = Marshal.StringToCoTaskMemUTF8(path);
                try
                {
                    var str = Send(objc_getClass("NSString"), sel_registerName("stringWithUTF8String:"), utf8);
                    image = Send(Send(objc_getClass("NSImage"), sel_registerName("alloc")), sel_registerName("initWithContentsOfFile:"), str);
                }
                finally { Marshal.FreeCoTaskMem(utf8); }
                if (image == IntPtr.Zero) return;
            }
            Send(App, sel_registerName("setApplicationIconImage:"), path != null ? image : IntPtr.Zero);
        }

        private static IntPtr App => Send(objc_getClass("NSApplication"), sel_registerName("sharedApplication"));

        /// <summary>The bounce asked for, to cancel; 0 when none.</summary>
        private static IntPtr request;

        /// <summary>Bounces the Dock icon once (NSInformationalRequest), or cancels that. On the main thread.</summary>
        public static void RequestAttention(bool on)
        {
            if (on) request = Send(App, sel_registerName("requestUserAttention:"), 10 /* NSInformationalRequest */);
            else if (request != IntPtr.Zero)
            {
                Send(App, sel_registerName("cancelUserAttentionRequest:"), request);
                request = IntPtr.Zero;
            }
        }
    }

    public void CloseNow()
    {
        ShutDownOnce();
        window.Close();
    }

    /// <summary>The page again, from the top (it gets the bridge token anew).</summary>
    public void ReloadPage()
    {
        pageUp = false;
        window.Load(site.AppPage);
    }

    public Link.PluginAddressing Plugins => new(site.Origin, site.PluginKey);

    public void ServePlugin(string id, string folder) => site.ServePlugin(id, folder);

    public void StopServingPlugin(string id) => site.StopServingPlugin(id);

    /// <summary>Continuations of the app's awaits run back on the window's thread, as they do in WinForms.</summary>
    private sealed class UiContext(PhotinoHost host) : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state)
        {
            // Not dropped while closing, unlike other work: an await in progress finishes (its result just goes nowhere).
            host.queue.Enqueue(() => d(state));
            host.QueuePump();
        }

        public override SynchronizationContext CreateCopy() => this;
    }
}
