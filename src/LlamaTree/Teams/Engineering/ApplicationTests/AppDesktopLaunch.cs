using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using LlamaTree.Terminal;

namespace LlamaTree.Teams.Engineering.ApplicationTests;

internal sealed partial class AppSessionProcess
{
    // Process.Start has no way to specify the child's desktop. Assign the kill-on-close
    // job before the first instruction. A GUI target inherits no pipes or other handles.
    private static AppSessionProcess LaunchWindow(AppPrivateDesktop desktop, ProcessStartInfo start,
        string program, IReadOnlyList<string> arguments, int head, int tail)
    {
        if (!OperatingSystem.IsWindows() || !AppPrivateDesktop.Interactive() || !DesktopRequest.PrivateName(desktop.Name))
            throw new IOException("An unlocked Windows session with a private desktop is required.");
        var startup = new Native.STARTUPINFOEX();
        startup.StartupInfo.cb = Marshal.SizeOf<Native.STARTUPINFO>();
        startup.StartupInfo.lpDesktop = @"WinSta0\" + desktop.Name;
        var block = string.Concat(start.Environment.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase)
            .Select(k => k.Key + "=" + k.Value + "\0")) + "\0";
        var command = string.Join(' ', arguments.Prepend(start.FileName).Select(CommandLineResolver.QuoteWindowsArgument));
        var env = Marshal.StringToHGlobalUni(block);
        Native.PROCESS_INFORMATION info = default;
        nint job = 0;
        Process? child = null;
        var owned = false;
        try
        {
            job = AppSessionNative.NewJob();
            if (job == 0 || !Native.CreateProcessW(start.FileName, command, 0, 0, false,
                Native.CREATE_SUSPENDED | Native.CREATE_UNICODE_ENVIRONMENT | 0x08000000, env,
                start.WorkingDirectory, ref startup, out info)) throw new Win32Exception();
            if (!Native.AssignProcessToJobObject(job, info.hProcess)) throw new Win32Exception();
            child = Process.GetProcessById(info.dwProcessId);
            _ = child.Handle;
            if (Native.ResumeThread(info.hThread) != 1) throw new Win32Exception();
            var running = new AppSessionProcess(child, job, program, arguments, AppProcessGroup.Job, head, tail, redirected: false);
            owned = true;
            return running;
        }
        finally
        {
            if (!owned)
            {
                if (info.hProcess != 0) TerminateProcess(info.hProcess, 1);
                child?.Dispose();
                if (job != 0) Native.CloseHandle(job);
            }
            if (info.hThread != 0) Native.CloseHandle(info.hThread);
            if (info.hProcess != 0) Native.CloseHandle(info.hProcess);
            Marshal.FreeHGlobal(env);
        }
    }

    [DllImport("kernel32.dll")] private static extern bool TerminateProcess(nint process, uint exitCode);
}
