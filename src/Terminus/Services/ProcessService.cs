using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Terminus.Core;
using Terminus.Native;

namespace Terminus.Services;

/// <summary>Une photo d'un processus à un instant donné (objet immuable partagé entre threads).</summary>
public sealed class ProcessSample
{
    public int Pid { get; init; }
    public int ParentPid { get; init; }
    public string Name { get; init; } = "";
    public string Path { get; init; } = "";
    public DateTime StartTimeUtc { get; init; }
    public double Cpu { get; init; }
    /// <summary>Utilisation du GPU en % (0 si le processus n'utilise pas la carte graphique ou si Windows ne la mesure pas).</summary>
    public double Gpu { get; init; }
    /// <summary>Utilisation du GPU moteur par moteur (3D, copie, encodage vidéo…). Null si non mesurée.</summary>
    public IReadOnlyDictionary<string, double>? GpuEngines { get; init; }
    public long WorkingSet { get; init; }
    public long PrivateBytes { get; init; }
    public double DiskBps { get; init; }
    public int Handles { get; init; }
    public int Threads { get; init; }
    public int NetConnections { get; init; }
    /// <summary>Windows a refusé l'accès (processus protégé ou lancé en administrateur).</summary>
    public bool AccessDenied { get; init; }
    public bool IsCritical { get; init; }
    public bool HasWindow { get; init; }
    public string WindowTitle { get; init; } = "";
    public bool InWindowsFolder { get; init; }

    public ProcessIdentity Identity => new(Pid, Name, StartTimeUtc);
}

public sealed class SystemSnapshot
{
    public DateTime Time { get; init; }
    public List<ProcessSample> Processes { get; init; } = new();
    public double Cpu { get; init; }
    public long RamUsed { get; init; }
    public long RamTotal { get; init; }
    /// <summary>Carte graphique principale : utilisation, mémoire vidéo (dédiée, ou partagée pour un GPU intégré). HasGpu = false si rien n'est mesurable.</summary>
    public bool HasGpu { get; init; }
    public double GpuUsage { get; init; }
    public long GpuMemUsed { get; init; }
    public long GpuMemTotal { get; init; }
    public double DiskBps { get; init; }
    public double NetBps { get; init; }
    public List<ServiceEntry> Services { get; init; } = new();
}

/// <summary>
/// Collecte la liste des processus sur un thread séparé (jamais sur le thread de l'interface)
/// et publie un SystemSnapshot à chaque cycle.
/// </summary>
public sealed class ProcessService : IDisposable
{
    private sealed class Tracker
    {
        public IntPtr Handle;
        public DateTime Start;
        public string Path = "";
        public bool Critical;
        public bool Denied;
        public long PrevCpu;
        public long PrevTimestamp;
        public ulong PrevIo;
        public bool HasPrev;
    }

    private readonly Dictionary<int, Tracker> _trackers = new();
    private readonly GpuSampler _gpu = new();
    private volatile GpuSampler.Reading _gpuLast = new();
    private int _gpuBusy;

    /// <summary>
    /// Les compteurs GPU de Windows mettent près d'une seconde à s'initialiser : on les lit à part, sans jamais retarder la liste.
    /// Un cycle utilise la dernière mesure disponible (vide tout au début : la colonne GPU se remplit une seconde plus tard).
    /// </summary>
    private void RefreshGpuAsync()
    {
        if (Interlocked.Exchange(ref _gpuBusy, 1) == 1) return;
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try { _gpuLast = _gpu.Read(); }
            catch { /* pas de mesure GPU : on garde la précédente */ }
            finally { Volatile.Write(ref _gpuBusy, 0); }
        });
    }
    private readonly AutoResetEvent _wake = new(false);
    private readonly Thread _thread;
    private volatile bool _stop;
    private volatile bool _refreshNow;
    private readonly string _windowsDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);

    private NativeMethods.FILETIME _prevIdle, _prevKernel, _prevUser;
    private bool _hasPrevSys;
    private Dictionary<int, int> _connCounts = new();
    private DateTime _lastConnRefresh = DateTime.MinValue;
    private List<ServiceEntry> _services = new();
    private DateTime _lastServiceRefresh = DateTime.MinValue;

    /// <summary>Intervalle en ms ; 0 = pause (seul F5 rafraîchit).</summary>
    public volatile int IntervalMs = 1000;
    public SystemSnapshot? Last { get; private set; }
    public event Action<SystemSnapshot>? SnapshotReady;

    public ProcessService()
    {
        _thread = new Thread(Run) { IsBackground = true, Name = "Terminus.Collector", Priority = ThreadPriority.BelowNormal };
    }

    public void Start() => _thread.Start();

    public void RequestRefresh() { _refreshNow = true; Wake(); }

    /// <summary>Appelé quand l'intervalle change pour réveiller la boucle immédiatement.</summary>
    public void Poke() => Wake();

    /// <summary>Un réveil qui arrive après Dispose (fermeture de l'appli) est simplement ignoré.</summary>
    private void Wake()
    {
        if (_stop) return;
        try { _wake.Set(); } catch (ObjectDisposedException) { }
    }

    private void Run()
    {
        while (!_stop)
        {
            int interval = IntervalMs;
            if (interval > 0 || _refreshNow)
            {
                _refreshNow = false;
                try
                {
                    var snap = Collect();
                    Last = snap;
                    SnapshotReady?.Invoke(snap);
                }
                catch { /* un cycle raté ne doit pas arrêter la collecte */ }
            }
            _wake.WaitOne(interval > 0 ? interval : Timeout.Infinite);
        }
    }

    // ------------------------------------------------------------------

    private SystemSnapshot Collect()
    {
        long nowTs = System.Diagnostics.Stopwatch.GetTimestamp();
        var entries = ReadToolhelp();
        var windows = WindowService.GetAppWindows();

        if ((DateTime.UtcNow - _lastConnRefresh).TotalSeconds > 4)
        {
            try { _connCounts = NetworkService.CountByPid(NetworkService.GetConnections()); } catch { }
            _lastConnRefresh = DateTime.UtcNow;
        }
        if ((DateTime.UtcNow - _lastServiceRefresh).TotalSeconds > 8)
        {
            try { _services = ServiceCatalog.GetAll(); } catch { }
            _lastServiceRefresh = DateTime.UtcNow;
        }

        RefreshGpuAsync();
        var gpu = _gpuLast;
        var samples = new List<ProcessSample>(entries.Count);
        var alive = new HashSet<int>();
        double diskTotal = 0;

        foreach (var e in entries)
        {
            int pid = (int)e.th32ProcessID;
            if (pid == 0) continue; // « System Idle Process » n'est pas un vrai processus
            alive.Add(pid);
            var t = GetTracker(pid);
            var s = Build(pid, (int)e.th32ParentProcessID, e.szExeFile, (int)e.cntThreads, t, nowTs, windows, gpu.PerProcess.GetValueOrDefault(pid), gpu.PerProcessEngines.GetValueOrDefault(pid));
            diskTotal += s.DiskBps;
            samples.Add(s);
        }

        // Libère les handles des processus disparus.
        foreach (int dead in _trackers.Keys.Where(k => !alive.Contains(k)).ToList())
        {
            if (_trackers[dead].Handle != IntPtr.Zero) NativeMethods.CloseHandle(_trackers[dead].Handle);
            _trackers.Remove(dead);
        }

        var mem = new NativeMethods.MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<NativeMethods.MEMORYSTATUSEX>() };
        NativeMethods.GlobalMemoryStatusEx(ref mem);

        var card = gpu.Adapters.FirstOrDefault();
        // Carte dédiée : sa mémoire vidéo ; GPU intégré (sans mémoire dédiée) : la part de mémoire système qu'il peut utiliser.
        bool dedicated = card != null && card.DedicatedTotal > 0;
        return new SystemSnapshot
        {
            HasGpu = card != null,
            GpuUsage = card?.Usage ?? 0,
            GpuMemTotal = card == null ? 0 : dedicated ? card.DedicatedTotal : card.SharedTotal,
            GpuMemUsed = card == null ? 0 : dedicated ? card.DedicatedUsed : card.SharedUsed,
            Time = DateTime.Now,
            Processes = samples,
            Cpu = ReadSystemCpu(),
            RamTotal = (long)mem.ullTotalPhys,
            RamUsed = (long)(mem.ullTotalPhys - mem.ullAvailPhys),
            DiskBps = diskTotal,
            NetBps = NetworkService.GetTotalBytesPerSecond(),
            Services = _services,
        };
    }

    private double ReadSystemCpu()
    {
        if (!NativeMethods.GetSystemTimes(out var idle, out var kernel, out var user)) return 0;
        double cpu = 0;
        if (_hasPrevSys)
        {
            long dIdle = idle.ToLong() - _prevIdle.ToLong();
            long dTotal = (kernel.ToLong() - _prevKernel.ToLong()) + (user.ToLong() - _prevUser.ToLong());
            if (dTotal > 0) cpu = Math.Clamp((dTotal - dIdle) * 100.0 / dTotal, 0, 100);
        }
        _prevIdle = idle; _prevKernel = kernel; _prevUser = user; _hasPrevSys = true;
        return cpu;
    }

    private static List<NativeMethods.PROCESSENTRY32W> ReadToolhelp()
    {
        var list = new List<NativeMethods.PROCESSENTRY32W>(400);
        IntPtr snap = NativeMethods.CreateToolhelp32Snapshot(NativeMethods.TH32CS_SNAPPROCESS, 0);
        if (snap == IntPtr.Zero || snap == new IntPtr(-1)) return list;
        try
        {
            var e = new NativeMethods.PROCESSENTRY32W { dwSize = (uint)Marshal.SizeOf<NativeMethods.PROCESSENTRY32W>() };
            if (!NativeMethods.Process32FirstW(snap, ref e)) return list;
            do { list.Add(e); } while (NativeMethods.Process32NextW(snap, ref e));
        }
        finally { NativeMethods.CloseHandle(snap); }
        return list;
    }

    private Tracker GetTracker(int pid)
    {
        if (_trackers.TryGetValue(pid, out var t))
        {
            // Si le processus qu'on suivait est mort, le PID a été réutilisé : on repart de zéro.
            bool dead = t.Handle != IntPtr.Zero && NativeMethods.WaitForSingleObject(t.Handle, 0) == NativeMethods.WAIT_OBJECT_0;
            if (!dead) return t;
            NativeMethods.CloseHandle(t.Handle);
            _trackers.Remove(pid);
        }

        t = new Tracker();
        t.Handle = NativeMethods.OpenProcess(
            NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION | NativeMethods.SYNCHRONIZE, false, (uint)pid);
        if (t.Handle == IntPtr.Zero)
            t.Handle = NativeMethods.OpenProcess(NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION, false, (uint)pid);
        if (t.Handle == IntPtr.Zero) { t.Denied = true; _trackers[pid] = t; return t; }

        if (NativeMethods.GetProcessTimes(t.Handle, out var creation, out _, out _, out _))
            t.Start = creation.ToUtc();
        t.Path = QueryPath(t.Handle);
        NativeMethods.IsProcessCritical(t.Handle, out t.Critical);
        _trackers[pid] = t;
        return t;
    }

    private static string QueryPath(IntPtr handle)
    {
        var sb = new StringBuilder(1024);
        uint size = (uint)sb.Capacity;
        return NativeMethods.QueryFullProcessImageName(handle, 0, sb, ref size) ? sb.ToString() : "";
    }

    private ProcessSample Build(int pid, int ppid, string exe, int threads, Tracker t, long nowTs, Dictionary<int, string> windows, double gpuUse, Dictionary<string, double>? gpuEngines)
    {
        double cpu = 0, disk = 0;
        long ws = 0, priv = 0;
        uint handles = 0;

        if (!t.Denied && t.Handle != IntPtr.Zero)
        {
            if (NativeMethods.GetProcessTimes(t.Handle, out _, out _, out var kernel, out var user))
            {
                long cpuTicks = kernel.ToLong() + user.ToLong();
                if (t.HasPrev)
                {
                    double elapsed100ns = (nowTs - t.PrevTimestamp) * 10_000_000.0 / Stopwatch.Frequency;
                    if (elapsed100ns > 0)
                        cpu = Math.Clamp((cpuTicks - t.PrevCpu) / elapsed100ns / Environment.ProcessorCount * 100.0, 0, 100);
                }
                t.PrevCpu = cpuTicks;
            }
            if (NativeMethods.GetProcessMemoryInfo(t.Handle, out var mc, (uint)Marshal.SizeOf<NativeMethods.PROCESS_MEMORY_COUNTERS_EX>()))
            {
                ws = (long)mc.WorkingSetSize;
                priv = (long)mc.PrivateUsage;
            }
            if (NativeMethods.GetProcessIoCounters(t.Handle, out var io))
            {
                ulong total = io.ReadTransferCount + io.WriteTransferCount;
                if (t.HasPrev)
                {
                    double secs = (nowTs - t.PrevTimestamp) / (double)Stopwatch.Frequency;
                    if (secs > 0 && total >= t.PrevIo) disk = (total - t.PrevIo) / secs;
                }
                t.PrevIo = total;
            }
            NativeMethods.GetProcessHandleCount(t.Handle, out handles);
            t.PrevTimestamp = nowTs;
            t.HasPrev = true;
        }

        string name = pid == 4 ? "System" : exe;
        windows.TryGetValue(pid, out string? title);
        _connCounts.TryGetValue(pid, out int conns);

        return new ProcessSample
        {
            Pid = pid, ParentPid = ppid, Name = name, Path = t.Path, StartTimeUtc = t.Start,
            Cpu = cpu, Gpu = gpuUse, GpuEngines = gpuEngines, WorkingSet = ws, PrivateBytes = priv, DiskBps = disk, Handles = (int)handles, Threads = threads,
            NetConnections = conns, AccessDenied = t.Denied, IsCritical = t.Critical,
            HasWindow = title != null, WindowTitle = title ?? "",
            InWindowsFolder = t.Path.Length > 0 && t.Path.StartsWith(_windowsDir, StringComparison.OrdinalIgnoreCase),
        };
    }

    /// <summary>
    /// Une lecture ponctuelle d'un PID (menu clic droit global quand la collecte est en pause).
    /// Retourne l'échantillon de la dernière collecte s'il est récent, sinon une lecture directe sans CPU.
    /// </summary>
    public ProcessSample? Probe(int pid)
    {
        var last = Last;
        var cached = last?.Processes.FirstOrDefault(p => p.Pid == pid);
        if (cached != null && (DateTime.Now - last!.Time).TotalSeconds < 10) return cached;

        IntPtr h = NativeMethods.OpenProcess(NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION, false, (uint)pid);
        string name = "", path = "";
        DateTime start = default;
        long ws = 0, priv = 0;
        bool critical = false;
        bool denied = h == IntPtr.Zero;

        if (!denied)
        {
            try
            {
                path = QueryPath(h);
                name = System.IO.Path.GetFileName(path);
                if (NativeMethods.GetProcessTimes(h, out var c, out _, out _, out _)) start = c.ToUtc();
                NativeMethods.IsProcessCritical(h, out critical);
                if (NativeMethods.GetProcessMemoryInfo(h, out var mc, (uint)Marshal.SizeOf<NativeMethods.PROCESS_MEMORY_COUNTERS_EX>()))
                { ws = (long)mc.WorkingSetSize; priv = (long)mc.PrivateUsage; }
            }
            finally { NativeMethods.CloseHandle(h); }
        }
        else
        {
            // Accès refusé : on retrouve au moins le nom et le parent via Toolhelp.
            var e = ReadToolhelp().FirstOrDefault(x => (int)x.th32ProcessID == pid);
            if (e.th32ProcessID == 0) return null;
            name = e.szExeFile;
        }
        if (name.Length == 0) return null;

        var windows = WindowService.GetAppWindows();
        windows.TryGetValue(pid, out string? title);
        return new ProcessSample
        {
            Pid = pid, Name = name, Path = path, StartTimeUtc = start, WorkingSet = ws, PrivateBytes = priv,
            AccessDenied = denied, IsCritical = critical, HasWindow = title != null, WindowTitle = title ?? "",
            InWindowsFolder = path.StartsWith(_windowsDir, StringComparison.OrdinalIgnoreCase),
        };
    }

    public void Dispose()
    {
        _stop = true;
        _wake.Set();
        if (_thread.IsAlive) _thread.Join(1500);
        foreach (var t in _trackers.Values)
            if (t.Handle != IntPtr.Zero) NativeMethods.CloseHandle(t.Handle);
        _trackers.Clear();
        _wake.Dispose();
    }
}
