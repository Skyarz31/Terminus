using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Terminus.Core;
using Terminus.ViewModels;

namespace Terminus.Services;

/// <summary>What "Why is my PC slow?" found: the sentence, and the program to close if one stands out and may be closed.</summary>
public sealed record SlowReport(SlowCause Cause, string Text, string CulpritName, IReadOnlyList<ProcessSample> CloseTargets);

/// <summary>Measures the PC for a few seconds, then lets <see cref="SlowPcAdvisor"/> decide what to say.</summary>
public static class SlowPcProbe
{
    public static async Task<SlowReport> RunAsync(ProcessService procs)
    {
        var snaps = new List<SystemSnapshot>();
        void Keep(SystemSnapshot s) { lock (snaps) snaps.Add(s); }
        var diskBefore = Task.Run(ReadIdle);
        procs.SnapshotReady += Keep;
        try
        {
            for (int i = 0; i < 4; i++)
            {
                if (procs.IntervalMs is 0 or > 1200) procs.RequestRefresh();   // paused or slow list: measure anyway
                await Task.Delay(900);
            }
        }
        finally { procs.SnapshotReady -= Keep; }
        var before = await diskBefore;
        var after = await Task.Run(ReadIdle);
        List<SystemSnapshot> list;
        lock (snaps) list = snaps.ToList();
        if (list.Count == 0 && procs.Last is { } last) list.Add(last);
        if (list.Count == 0) return new SlowReport(SlowCause.Nothing, Loc.T("perf.loading"), "", Array.Empty<ProcessSample>());
        return await Task.Run(() => Build(list, Busy(before, after)));
    }

    private static SlowReport Build(List<SystemSnapshot> snaps, double? diskBusy)
    {
        var now = snaps[^1];
        var cpu = new Dictionary<(int, long), double>();
        var io = new Dictionary<(int, long), double>();
        foreach (var p in snaps.SelectMany(s => s.Processes))
        {
            var k = (p.Pid, p.StartTimeUtc.Ticks);
            cpu[k] = cpu.GetValueOrDefault(k) + p.Cpu / snaps.Count;
            io[k] = io.GetValueOrDefault(k) + p.DiskBps / snaps.Count;
        }
        var groups = MainViewModel.AppGroups(now);
        int cores = Environment.ProcessorCount;
        var loads = groups.Select(g => new ProgramLoad(ActionCoordinator.DisplayName(g.Root),
            g.Members.Sum(m => cpu.GetValueOrDefault((m.Pid, m.StartTimeUtc.Ticks))) * cores / 100.0,
            g.Members.Sum(m => m.WorkingSet), g.Members.Sum(m => io.GetValueOrDefault((m.Pid, m.StartTimeUtc.Ticks))),
            GpuEngines.Peak(GpuEngines.Combine(g.Members.Select(m => m.GpuEngines))))).ToList();

        long free = 0, total = 0;
        try
        {
            var d = new DriveInfo(Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows))!);
            free = d.AvailableFreeSpace; total = d.TotalSize;
        }
        catch { }

        var pc = new PcLoad(snaps.Average(s => s.Cpu), now.RamTotal > 0 ? now.RamUsed * 100.0 / now.RamTotal : 0, diskBusy,
            now.HasGpu ? snaps.Average(s => s.GpuUsage) : 0, free, total, cores, loads);
        var verdict = SlowPcAdvisor.Judge(pc);
        var culprit = verdict.Culprit >= 0 ? loads[verdict.Culprit] : null;

        // The figure that made this program the answer.
        string amount = culprit == null ? "" : verdict.Cause switch
        {
            SlowCause.Memory => Format.Bytes(culprit.Memory),
            SlowCause.Processor or SlowCause.OneCore => Loc.T("slow.cores", Format.Cores(culprit.Cores), cores),
            SlowCause.Disk => Format.Rate(culprit.IoBps),
            _ => Format.Percent(culprit.Gpu),
        };
        string who = culprit == null ? Loc.T("slow.notop") : Loc.T("slow.top", culprit.Name, amount);
        string text = verdict.Cause switch
        {
            SlowCause.Memory => Loc.T("slow.memory", Format.Percent(pc.MemoryPercent)) + " " + who,
            SlowCause.Processor => Loc.T("slow.cpu", Format.Percent(pc.CpuPercent)) + " " + who,
            SlowCause.OneCore => Loc.T("slow.onecore", culprit!.Name, amount),
            SlowCause.Disk => Loc.T("slow.disk", Format.Percent(diskBusy ?? 0)) + " " + who,
            SlowCause.Graphics => Loc.T("slow.gpu", Format.Percent(pc.GpuPercent)) + " " + who,
            SlowCause.DiskSpace => Loc.T("slow.space", Format.Bytes(free)),
            _ => Loc.T("slow.nothing", Format.Percent(pc.CpuPercent), Format.Percent(pc.MemoryPercent)),
        };
        ActionLog.Write("PC lent ?", culprit?.Name ?? "-", 0, verdict.Cause + " " + amount);

        // Only what may be closed: never a program Windows needs, nor the File Explorer.
        IReadOnlyList<ProcessSample> targets = Array.Empty<ProcessSample>();
        if (verdict.Culprit >= 0)
        {
            var (root, members) = groups[verdict.Culprit];
            if (!ProtectedProcesses.IsProtected(root.Name, root.Pid, root.IsCritical, path: root.Path) && !ProtectedProcesses.IsExplorer(root.Name)
                && !root.InWindowsFolder) targets = members;
        }
        return new SlowReport(verdict.Cause, text, culprit?.Name ?? "", targets);
    }

    // ---------- Disk: how long it was busy (what Task Manager calls "active time") ----------

    private static Dictionary<string, CounterSample>? ReadIdle()
    {
        try
        {
            var data = new PerformanceCounterCategory("PhysicalDisk").ReadCategory();
            var idle = data["% Idle Time"];
            var result = new Dictionary<string, CounterSample>();
            foreach (string inst in idle.Keys) if (inst != "_Total") result[inst] = idle[inst].Sample;
            return result;
        }
        catch { return null; }
    }

    private static double? Busy(Dictionary<string, CounterSample>? before, Dictionary<string, CounterSample>? after)
    {
        if (before == null || after == null) return null;
        double? worst = null;
        foreach (var (inst, now) in after)
            if (before.TryGetValue(inst, out var then))
            {
                double busy = Math.Clamp(100 - CounterSample.Calculate(then, now), 0, 100);
                if (worst == null || busy > worst) worst = busy;
            }
        return worst;
    }
}
