using System;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace Terminus.Services;

/// <summary>
/// The private channel used by Wander (the file explorer, formerly Quai; the words of the protocol keep the old name) (the file explorer) to recognize Terminus and ask it to close a program.
///
/// Nothing is sent over the network: it is a named pipe, open only to the current Windows account
/// (\\.\pipe\Terminus.Bridge.&lt;account SID&gt;). The two programs share a random 256-bit key that Terminus creates on this PC
/// (%LocalAppData%\Terminus\bridge.key, readable by this account only); the key never travels on the pipe.
///
/// 1. Quai  → "HELLO 1 &lt;nonce Q&gt;"
///    Terminus → "TERMINUS 1 &lt;version&gt; &lt;nonce T&gt; &lt;HMAC(key, "terminus-hello|Q|T|version")&gt;"
///    Quai checks the HMAC: only the real Terminus knows the key; the fresh nonce Q makes an old answer useless.
/// 2. Quai  → "CLOSE &lt;pid&gt; &lt;start time&gt; &lt;HMAC(key, "quai-close|T|pid|start time")&gt;"
///    Terminus checks the HMAC (only Quai, holding the key, can ask; nonce T prevents a replay), then closes the program
///    exactly as its own "Close process" does: protected programs are refused, a forced stop is confirmed by the user.
///    Terminus → "RESULT closed|running|notfound|refused"
///
/// What this protects against: another account, the network, a fake Terminus. What it cannot: a program already running under the
/// same account could read the key as Wander does. Two extra checks limit that: the caller must be Wander's (or Quai's) exe,
/// and a Terminus running as administrator refuses every request, so the channel never gives more rights than the caller has.
/// </summary>
public static class QuaiBridge
{
    public const int Protocol = 1;
    private static AppServices? _s;
    private static byte[]? _key;
    private static string _pipe = "";

    public static string KeyPath => Path.Combine(Core.AppSettings.DataFolder, "bridge.key");
    public static string PipeName(string suffix) => "Terminus.Bridge." + WindowsIdentity.GetCurrent().User!.Value + suffix;

    /// <summary>Starts listening (in the background). Called once, by the running instance only.</summary>
    public static void Start(AppServices s, string suffix)
    {
        try
        {
            _s = s;
            _key = LoadOrCreateKey();
            _pipe = PipeName(suffix);
            for (int i = 0; i < 2; i++) _ = Task.Run(ListenLoop);
        }
        catch (Exception ex) { ActionLog.Write("Quai bridge", "Terminus", Environment.ProcessId, "Not started: " + ex.Message); }
    }

    /// <summary>The shared key: 32 random bytes, created once, in a file only this Windows account can read.</summary>
    private static byte[] LoadOrCreateKey()
    {
        string p = KeyPath;
        try
        {
            if (File.Exists(p) && Convert.FromBase64String(File.ReadAllText(p).Trim()) is { Length: 32 } k) return k;
        }
        catch { }
        var key = RandomNumberGenerator.GetBytes(32);
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        var sec = new FileSecurity();
        sec.SetAccessRuleProtection(true, false);   // no inherited access: this account only
        sec.AddAccessRule(new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.FullControl, AccessControlType.Allow));
        using (var fs = new FileInfo(p).Create(FileMode.Create, FileSystemRights.FullControl, FileShare.None, 4096, FileOptions.None, sec))
        {
            var b = Encoding.ASCII.GetBytes(Convert.ToBase64String(key));
            fs.Write(b, 0, b.Length);
        }
        return key;
    }

    private static async Task ListenLoop()
    {
        var sec = new PipeSecurity();
        sec.AddAccessRule(new PipeAccessRule(WindowsIdentity.GetCurrent().User!, PipeAccessRights.FullControl, AccessControlType.Allow));   // FullControl includes CreateNewInstance (one pipe instance per connection)
        while (_s is { Exiting: false })
        {
            NamedPipeServerStream? pipe = null;
            try
            {
                pipe = NamedPipeServerStreamAcl.Create(_pipe, PipeDirection.InOut, 4, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 1024, 1024, sec);
                await pipe.WaitForConnectionAsync();
                var p = pipe; pipe = null;
                _ = Task.Run(() => Serve(p));
            }
            catch (Exception ex)
            {
                pipe?.Dispose();
                LogOnce(ex.Message);
                await Task.Delay(2000);
            }
        }
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, DateTime> _logged = new();

    /// <summary>The same problem is written once per hour: a caller in a loop must not fill the log.</summary>
    private static void LogOnce(string message)
    {
        var now = DateTime.UtcNow;
        if (_logged.TryGetValue(message, out var last) && now - last < TimeSpan.FromHours(1)) return;
        if (_logged.Count > 100) _logged.Clear();
        _logged[message] = now;
        ActionLog.Write("Quai bridge", "Terminus", Environment.ProcessId, message);
    }

    /// <summary>Only the file explorer this channel was made for: Wander.exe, or Quai.exe for the versions before the new name.</summary>
    internal static bool IsKnownCallerName(string path)
    {
        string name = Path.GetFileNameWithoutExtension(path);
        return name.StartsWith("Wander", StringComparison.OrdinalIgnoreCase) || name.StartsWith("Quai", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsKnownCaller(NamedPipeServerStream pipe)
    {
        if (!Native.NativeMethods.GetNamedPipeClientProcessId(pipe.SafePipeHandle.DangerousGetHandle(), out uint pid)) return false;
        string path = "";
        IntPtr h = Native.NativeMethods.OpenProcess(Native.NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (h != IntPtr.Zero)
        {
            try
            {
                var sb = new StringBuilder(1024);
                uint size = (uint)sb.Capacity;
                if (Native.NativeMethods.QueryFullProcessImageName(h, 0, sb, ref size)) path = sb.ToString();
            }
            finally { Native.NativeMethods.CloseHandle(h); }
        }
        if (IsKnownCallerName(path)) return true;
        LogOnce("Refused: unknown caller " + Path.GetFileName(path));
        return false;
    }

    private static async Task Serve(NamedPipeServerStream pipe)
    {
        using (pipe)
        {
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                if (!IsKnownCaller(pipe)) return;
                var reader = new StreamReader(pipe, new UTF8Encoding(false), false, 1024, leaveOpen: true);
                var writer = new StreamWriter(pipe, new UTF8Encoding(false), 1024, leaveOpen: true) { AutoFlush = true, NewLine = "\n" };

                var hello = (await ReadLine(reader, cts.Token))?.Split(' ');
                if (hello is not { Length: 3 } || hello[0] != "HELLO" || hello[1] != Protocol.ToString() || !IsNonce(hello[2])) return;
                string version = typeof(QuaiBridge).Assembly.GetName().Version?.ToString(3) ?? "0";
                string t = Convert.ToBase64String(RandomNumberGenerator.GetBytes(16));
                await writer.WriteLineAsync($"TERMINUS {Protocol} {version} {t} {Mac(_key!, $"terminus-hello|{hello[2]}|{t}|{version}")}");

                var cmd = (await ReadLine(reader, cts.Token))?.Split(' ');
                if (cmd is not { Length: 4 } || cmd[0] != "CLOSE") return;
                if (!int.TryParse(cmd[1], out int pid) || !long.TryParse(cmd[2], out long start)) return;
                if (!Equal(cmd[3], Mac(_key!, $"quai-close|{t}|{pid}|{start}"))) { ActionLog.Write("Quai bridge", "?", pid, "Refused: bad key"); return; }
                if (ElevationHelper.IsElevated) { LogOnce("Refused: Terminus runs as administrator"); await writer.WriteLineAsync("RESULT refused"); return; }
                string result = await CloseAsync(pid, start);
                await writer.WriteLineAsync("RESULT " + result);
            }
            catch { }
        }
    }

    /// <summary>Closes the program exactly as Terminus's own "Close process" (protection, polite close, confirmed forced stop).</summary>
    private static async Task<string> CloseAsync(int pid, long startFileTime)
    {
        if (_s == null) return "refused";
        DateTime start;
        try { start = DateTime.FromFileTimeUtc(startFileTime); } catch { return "notfound"; }
        ProcessSample? sample = null;
        for (int i = 0; i < 20 && sample == null; i++)   // a program started a moment ago may not be in the list yet
        {
            sample = _s.Procs.Last?.Processes.FirstOrDefault(p => p.Pid == pid && Math.Abs((p.StartTimeUtc - start).TotalSeconds) < 1);
            if (sample == null) await Task.Delay(250);
        }
        if (sample == null) return "notfound";
        ActionLog.Write("Quai bridge", sample.Name, pid, "Close requested by Quai");
        await Application.Current.Dispatcher.InvokeAsync(() => _s.Actions.CloseAsync(new[] { sample })).Task.Unwrap();
        return IsRunning(pid, start) ? "running" : "closed";
    }

    private static bool IsRunning(int pid, DateTime start)
    {
        try
        {
            using var p = System.Diagnostics.Process.GetProcessById(pid);
            return !p.HasExited && Math.Abs((p.StartTime.ToUniversalTime() - start).TotalSeconds) < 1;
        }
        catch { return false; }
    }

    private static async Task<string?> ReadLine(StreamReader r, CancellationToken ct)
    {
        var sb = new StringBuilder();
        var buf = new char[1];
        while (sb.Length < 512)
        {
            int n = await r.ReadAsync(buf.AsMemory(), ct);
            if (n == 0) return null;
            if (buf[0] == '\n') return sb.ToString();
            sb.Append(buf[0]);
        }
        return null;
    }

    private static bool IsNonce(string s)
    {
        try { return Convert.FromBase64String(s).Length == 16; } catch { return false; }
    }

    public static string Mac(byte[] key, string message) => Convert.ToBase64String(HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(message)));

    private static bool Equal(string a, string b) =>
        CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(a), Encoding.ASCII.GetBytes(b));
}
