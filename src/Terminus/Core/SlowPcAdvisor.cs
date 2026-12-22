using System;
using System.Collections.Generic;
using System.Linq;

namespace Terminus.Core;

public enum SlowCause { Nothing, Memory, Processor, OneCore, Disk, DiskSpace, Graphics }

/// <summary>One program (with everything it started) during the measurement. Cpu is in cores: 1 = one core fully busy.</summary>
public sealed record ProgramLoad(string Name, double Cores, long Memory, double IoBps, double Gpu);

/// <summary>The PC during the measurement, averaged over a few seconds. DiskBusy is null when Windows does not measure it.</summary>
public sealed record PcLoad(double CpuPercent, double MemoryPercent, double? DiskBusy, double GpuPercent, long SystemFree, long SystemTotal,
    int Cores, IReadOnlyList<ProgramLoad> Programs);

/// <summary>The one thing to say. Culprit: index in <see cref="PcLoad.Programs"/>, or -1 when no program stands out.</summary>
public sealed record SlowVerdict(SlowCause Cause, int Culprit);

/// <summary>"Why is my PC slow?": picks the single most likely cause. Pure logic, no Windows access.</summary>
public static class SlowPcAdvisor
{
    public static SlowVerdict Judge(PcLoad pc)
    {
        // A full memory comes first: it slows everything down (Windows moves data to the disk), whatever the other numbers say.
        if (pc.MemoryPercent >= 88) return new(SlowCause.Memory, Top(pc, p => p.Memory, 300L * 1024 * 1024));
        if (pc.CpuPercent >= 80) return new(SlowCause.Processor, Top(pc, p => p.Cores, pc.Cores * 0.10));
        if (pc.DiskBusy >= 80) return new(SlowCause.Disk, Top(pc, p => p.IoBps, 1024 * 1024));
        // Many programs work on one core only: the PC looks idle (6 % of 16 cores) while that program crawls.
        int one = Top(pc, p => p.Cores, 0.85);
        if (one >= 0) return new(SlowCause.OneCore, one);
        if (pc.GpuPercent >= 92) return new(SlowCause.Graphics, Top(pc, p => p.Gpu, 20));
        if (pc.SystemTotal > 0 && (pc.SystemFree < 5L << 30 || pc.SystemFree < pc.SystemTotal * 0.03)) return new(SlowCause.DiskSpace, -1);
        return new(SlowCause.Nothing, -1);
    }

    private static int Top(PcLoad pc, Func<ProgramLoad, double> value, double atLeast)
    {
        int best = -1;
        for (int i = 0; i < pc.Programs.Count; i++)
            if (value(pc.Programs[i]) >= atLeast && (best < 0 || value(pc.Programs[i]) > value(pc.Programs[best]))) best = i;
        return best;
    }
}
