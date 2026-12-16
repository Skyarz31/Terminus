using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Management;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Terminus.Native;

namespace Terminus.Services;

public sealed class CpuStats
{
    public double Usage, SpeedGHz; public int Processes, Threads;
    public TimeSpan Uptime; public long Handles;
}
public sealed class MemStats
{
    public long Total, Available, CommitUsed, CommitLimit, Cached, PagedPool, NonPagedPool;
    public long Used => Total - Available;
    public double Usage => Total > 0 ? Used * 100.0 / Total : 0;
}
public sealed class DiskStats
{
    public string Id = "", Letters = "", Model = "", Kind = "";
    public int Index;
    public double Active, ReadBps, WriteBps, ResponseMs;
    public long Capacity, Free;
}
public sealed class NetStats
{
    public string Id = "", Name = "", Description = "", Kind = "", IPv4 = "", IPv6 = "", Mac = "", Gateway = "";
    public double SendBps, RecvBps; public long LinkBps;
}
public sealed class GpuStats
{
    public string Luid = "", Name = "", Driver = ""; public double Usage;
    public long DedicatedUsed, DedicatedTotal, SharedUsed, SharedTotal; public bool Valid;
}
public sealed class PerfSample
{
    public CpuStats Cpu = new(); public MemStats Mem = new();
    public List<DiskStats> Disks = new(); public List<NetStats> Nets = new(); public List<GpuStats> Gpus = new();
}

/// <summary>
/// Mesures « Performances » comme dans le Gestionnaire des tâches : compteurs Windows, lus seulement quand la page est affichée.
/// Chaque mesure est indépendante : si l'une n'est pas disponible sur ce PC, les autres continuent.
/// </summary>
public sealed class PerformanceService : IDisposable
{
    // ---- Informations fixes (lues une seule fois) ----
    public string CpuName = "", CpuCache = "", MemSpeed = "", MemSlots = "";
    public int CpuCores, CpuLogical; public double CpuBaseGHz;
    private readonly Dictionary<int, (string Model, string Kind)> _diskModels = new();
    private readonly GpuSampler _gpu = new();

    private PerformanceCounter? _cpu, _perf, _procs, _threads, _commit, _commitLimit, _cache, _paged, _nonPaged;
    private readonly Dictionary<string, CounterSample> _prevDisk = new();
    private readonly Dictionary<string, (long Sent, long Recv)> _prevNet = new();
    private DateTime _prevNetTime = DateTime.MinValue;
    private bool _staticLoaded;

    public void LoadStatic()
    {
        if (_staticLoaded) return;
        _staticLoaded = true;
        CpuLogical = Environment.ProcessorCount;
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            CpuName = (k?.GetValue("ProcessorNameString") as string)?.Trim() ?? "";
            if (k?.GetValue("~MHz") is int mhz) CpuBaseGHz = mhz / 1000.0;
        }
        catch { }
        Try(() =>
        {
            using var s = new ManagementObjectSearcher("SELECT NumberOfCores, L3CacheSize, MaxClockSpeed FROM Win32_Processor");
            foreach (ManagementObject o in s.Get())
            {
                CpuCores += Convert.ToInt32(o["NumberOfCores"] ?? 0);
                if (Convert.ToInt64(o["L3CacheSize"] ?? 0) is > 0 and var l3) CpuCache = (l3 / 1024.0).ToString("0.#", CultureInfo.CurrentCulture) + " Mo";
                if (o["MaxClockSpeed"] != null) CpuBaseGHz = Math.Max(CpuBaseGHz, Convert.ToInt32(o["MaxClockSpeed"]) / 1000.0);
            }
        });
        Try(() =>
        {
            int n = 0; int speed = 0;
            using var s = new ManagementObjectSearcher("SELECT Speed, ConfiguredClockSpeed FROM Win32_PhysicalMemory");
            foreach (ManagementObject o in s.Get())
            {
                n++;
                speed = Math.Max(speed, Convert.ToInt32(o["ConfiguredClockSpeed"] ?? o["Speed"] ?? 0));
            }
            if (n > 0) { MemSlots = n.ToString(CultureInfo.CurrentCulture); if (speed > 0) MemSpeed = speed + " MT/s"; }
        });
        Try(() =>
        {
            using var s = new ManagementObjectSearcher(@"root\Microsoft\Windows\Storage", "SELECT DeviceId, FriendlyName, MediaType FROM MSFT_PhysicalDisk");
            foreach (ManagementObject o in s.Get())
            {
                if (!int.TryParse(o["DeviceId"]?.ToString(), out int id)) continue;
                string kind = Convert.ToInt32(o["MediaType"] ?? 0) switch { 3 => "HDD", 4 => "SSD", 5 => "SCM", _ => "" };
                _diskModels[id] = ((o["FriendlyName"]?.ToString() ?? "").Trim(), kind);
            }
        });
    }

    private static void Try(Action a) { try { a(); } catch { } }
    private static PerformanceCounter? Counter(string cat, string name, string inst = "")
    {
        try { var c = inst.Length > 0 ? new PerformanceCounter(cat, name, inst, true) : new PerformanceCounter(cat, name, true); c.NextValue(); return c; }
        catch { return null; }
    }
    private static double Next(PerformanceCounter? c) { try { return c?.NextValue() ?? 0; } catch { return 0; } }

    private void EnsureCounters()
    {
        if (_cpu != null || _procs != null) return;
        _cpu = Counter("Processor Information", "% Processor Utility", "_Total") ?? Counter("Processor", "% Processor Time", "_Total");
        _perf = Counter("Processor Information", "% Processor Performance", "_Total");
        _procs = Counter("System", "Processes");
        _threads = Counter("System", "Threads");
        _commit = Counter("Memory", "Committed Bytes");
        _commitLimit = Counter("Memory", "Commit Limit");
        _cache = Counter("Memory", "Cache Bytes");
        _paged = Counter("Memory", "Pool Paged Bytes");
        _nonPaged = Counter("Memory", "Pool Nonpaged Bytes");
    }

    public PerfSample Sample(bool expert)
    {
        LoadStatic();
        EnsureCounters();
        var s = new PerfSample();

        // Processeur
        s.Cpu.Usage = Math.Clamp(Next(_cpu), 0, 100);
        s.Cpu.SpeedGHz = CpuBaseGHz > 0 && _perf != null ? CpuBaseGHz * Next(_perf) / 100.0 : CpuBaseGHz;
        s.Cpu.Processes = (int)Next(_procs);
        s.Cpu.Threads = (int)Next(_threads);
        s.Cpu.Uptime = TimeSpan.FromMilliseconds(Environment.TickCount64);

        // Mémoire
        var m = new NativeMethods.MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<NativeMethods.MEMORYSTATUSEX>() };
        if (NativeMethods.GlobalMemoryStatusEx(ref m))
        {
            s.Mem.Total = (long)m.ullTotalPhys; s.Mem.Available = (long)m.ullAvailPhys;
        }
        s.Mem.CommitUsed = (long)Next(_commit); s.Mem.CommitLimit = (long)Next(_commitLimit);
        s.Mem.Cached = (long)Next(_cache); s.Mem.PagedPool = (long)Next(_paged); s.Mem.NonPagedPool = (long)Next(_nonPaged);

        Try(() => ReadDisks(s));
        Try(() => ReadNetworks(s, expert));
        Try(() => ReadGpus(s));
        return s;
    }

    // ---------- Disques ----------
    private void ReadDisks(PerfSample s)
    {
        var cat = new PerformanceCounterCategory("PhysicalDisk");
        var data = cat.ReadCategory();
        if (!data.Contains("% Disk Time")) return;
        var drives = DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady).ToList();
        foreach (string inst in data["% Disk Time"].Keys.Cast<string>())
        {
            if (inst == "_Total") continue;
            int sp = inst.IndexOf(' ');
            if (!int.TryParse(sp > 0 ? inst[..sp] : inst, out int index)) continue;
            string letters = sp > 0 ? inst[(sp + 1)..] : "";
            double Rate(string counter)
            {
                if (!data.Contains(counter) || !data[counter].Contains(inst)) return 0;
                var cur = data[counter][inst].Sample;
                string k = counter + "|" + inst;
                double v = _prevDisk.TryGetValue(k, out var prev) ? CounterSample.Calculate(prev, cur) : 0;
                _prevDisk[k] = cur;
                return v;
            }
            var d = new DiskStats { Id = inst, Index = index, Letters = letters.Replace(" ", ", ") };
            d.Active = Math.Clamp(Rate("% Disk Time"), 0, 100);
            d.ReadBps = Rate("Disk Read Bytes/sec"); d.WriteBps = Rate("Disk Write Bytes/sec");
            d.ResponseMs = Rate("Avg. Disk sec/Transfer") * 1000.0;
            if (_diskModels.TryGetValue(index, out var info)) { d.Model = info.Model; d.Kind = info.Kind; }
            foreach (string letter in letters.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                var dr = drives.FirstOrDefault(x => x.Name.StartsWith(letter, StringComparison.OrdinalIgnoreCase));
                if (dr != null) { d.Capacity += dr.TotalSize; d.Free += dr.AvailableFreeSpace; }
            }
            s.Disks.Add(d);
        }
        s.Disks.Sort((a, b) => a.Index.CompareTo(b.Index));
    }

    // ---------- Réseau ----------
    private void ReadNetworks(PerfSample s, bool expert)
    {
        var now = DateTime.UtcNow;
        double dt = _prevNetTime == DateTime.MinValue ? 0 : (now - _prevNetTime).TotalSeconds;
        _prevNetTime = now;
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up) continue;
            if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
            if (nic.NetworkInterfaceType is not (NetworkInterfaceType.Ethernet or NetworkInterfaceType.Wireless80211 or NetworkInterfaceType.GigabitEthernet or NetworkInterfaceType.FastEthernetT)) continue;
            string desc = nic.Description;
            bool virt = desc.Contains("Virtual", StringComparison.OrdinalIgnoreCase) || desc.Contains("VMware", StringComparison.OrdinalIgnoreCase)
                        || desc.Contains("Hyper-V", StringComparison.OrdinalIgnoreCase) || desc.Contains("VPN", StringComparison.OrdinalIgnoreCase)
                        || desc.Contains("Pseudo", StringComparison.OrdinalIgnoreCase);
            if (virt && !expert) continue;
            var st = nic.GetIPStatistics();
            var n = new NetStats
            {
                Id = nic.Id, Name = nic.Name, Description = desc, LinkBps = nic.Speed > 0 ? nic.Speed / 8 : 0,
                Kind = nic.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ? "Wi-Fi" : "Ethernet",
                Mac = string.Join("-", nic.GetPhysicalAddress().GetAddressBytes().Select(b => b.ToString("X2"))),
            };
            var props = nic.GetIPProperties();
            n.IPv4 = props.UnicastAddresses.FirstOrDefault(a => a.Address.AddressFamily == AddressFamily.InterNetwork)?.Address.ToString() ?? "";
            n.IPv6 = props.UnicastAddresses.FirstOrDefault(a => a.Address.AddressFamily == AddressFamily.InterNetworkV6 && !a.Address.IsIPv6LinkLocal)?.Address.ToString() ?? "";
            n.Gateway = props.GatewayAddresses.FirstOrDefault(g => g.Address.AddressFamily == AddressFamily.InterNetwork)?.Address.ToString() ?? "";
            if (_prevNet.TryGetValue(nic.Id, out var prev) && dt > 0)
            {
                n.SendBps = Math.Max(0, (st.BytesSent - prev.Sent) / dt);
                n.RecvBps = Math.Max(0, (st.BytesReceived - prev.Recv) / dt);
            }
            _prevNet[nic.Id] = (st.BytesSent, st.BytesReceived);
            s.Nets.Add(n);
        }
        // Les cartes sans adresse IP ne sont pas « actives » pour l'utilisateur, sauf si c'est la seule.
        if (s.Nets.Any(x => x.IPv4.Length > 0)) s.Nets.RemoveAll(x => x.IPv4.Length == 0 && x.IPv6.Length == 0);
    }

    // ---------- GPU ----------
    private void ReadGpus(PerfSample s) => s.Gpus.AddRange(_gpu.Read().Adapters);

    public void Dispose()
    {
        foreach (var c in new[] { _cpu, _perf, _procs, _threads, _commit, _commitLimit, _cache, _paged, _nonPaged }) c?.Dispose();
        _cpu = _perf = _procs = _threads = _commit = _commitLimit = _cache = _paged = _nonPaged = null;
    }
}
