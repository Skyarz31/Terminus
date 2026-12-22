using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace Terminus.Native;

/// <summary>
/// Hard lock of the Debug builds: a copy started for a test can never close, slow down or reconfigure a program of the user.
/// Every call that touches another process goes through here. In a Debug build it is refused (as "access denied"), except for
/// executables placed under the folder named by TERMINUS_TEST_VICTIMS. No such folder: everything is refused.
/// In a Release build every method is a constant "not blocked": nothing changes.
/// </summary>
internal static class TestLock
{
#if DEBUG
    [DllImport("kernel32.dll")] private static extern uint GetProcessId(IntPtr h);

    /// <summary>Settable by the unit tests; the environment variable otherwise.</summary>
    internal static string? Victims { get; set; } = Environment.GetEnvironmentVariable("TERMINUS_TEST_VICTIMS");

    public const bool Active = true;

    internal static bool IsVictim(string path)
    {
        if (string.IsNullOrWhiteSpace(Victims) || string.IsNullOrEmpty(path)) return false;
        string root = Path.GetFullPath(Victims).TrimEnd('\\') + "\\";
        // A whole drive, or the Windows folder, is a mistake in the variable, never a folder of victims.
        if (root.Count(c => c == '\\') < 3) return false;
        return Path.GetFullPath(path).StartsWith(root, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>True (and "access denied") when this process must not be touched.</summary>
    public static bool Blocks(uint pid, string what)
    {
        string path = "";
        IntPtr q = pid == 0 ? IntPtr.Zero : NativeMethods.OpenProcess(NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (q != IntPtr.Zero)
        {
            try
            {
                var sb = new StringBuilder(1024);
                uint n = (uint)sb.Capacity;
                if (NativeMethods.QueryFullProcessImageName(q, 0, sb, ref n)) path = sb.ToString();
            }
            finally { NativeMethods.CloseHandle(q); }
        }
        if (IsVictim(path)) return false;
        Refuse($"{what} pid {pid}");
        return true;
    }

    public static bool BlocksHandle(IntPtr process, string what) => Blocks(GetProcessId(process), what);

    /// <summary>For what is never allowed in a test, victim or not (services, startup entries, elevation, connections).</summary>
    public static bool BlocksSystem(string what) { Refuse(what); return true; }

    private static void Refuse(string what)
    {
        try
        {
            Directory.CreateDirectory(Core.AppSettings.DataFolder);
            File.AppendAllText(Path.Combine(Core.AppSettings.DataFolder, "test-lock.log"), $"{DateTime.Now:HH:mm:ss.fff} {what}\n");
        }
        catch { }
        Marshal.SetLastPInvokeError(5);
    }
#else
    public const bool Active = false;
    public static bool Blocks(uint pid, string what) => false;
    public static bool BlocksHandle(IntPtr process, string what) => false;
    public static bool BlocksSystem(string what) => false;
#endif
}
