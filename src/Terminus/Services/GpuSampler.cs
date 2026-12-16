using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Microsoft.Win32;

namespace Terminus.Services;

/// <summary>
/// Lit l'activité GPU avec les mêmes compteurs Windows que le Gestionnaire des tâches :
/// utilisation de chaque carte, mémoire vidéo, et utilisation de chaque processus.
/// Un échantillon n'est repris qu'une fois par seconde, car ces compteurs ne bougent pas plus vite.
/// </summary>
public sealed class GpuSampler
{
    public sealed class Reading
    {
        public List<GpuStats> Adapters { get; } = new();
        /// <summary>Utilisation (0-100 %) de chaque processus : le moteur le plus sollicité, comme dans le Gestionnaire des tâches.</summary>
        public Dictionary<int, double> PerProcess { get; } = new();
        /// <summary>Utilisation de chaque processus, moteur par moteur (clés de <see cref="Terminus.Core.GpuEngines.Normalize"/>).</summary>
        public Dictionary<int, Dictionary<string, double>> PerProcessEngines { get; } = new();
    }

    private readonly Dictionary<string, (string Name, long Vram, long Shared, string Driver)> _info = new();
    private readonly Dictionary<string, CounterSample> _prev = new();
    private bool _infoLoaded;
    private long _lastTick;
    private Reading _last = new();

    private void LoadInfo()
    {
        if (_infoLoaded) return;
        _infoLoaded = true;
        try
        {
            using var dx = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\DirectX");
            if (dx == null) return;
            foreach (string sub in dx.GetSubKeyNames())
            {
                using var k = dx.OpenSubKey(sub);
                if (k?.GetValue("AdapterLuid") is not long luid || k.GetValue("Description") is not string desc) continue;
                string key = $"0x{(uint)(luid >> 32):X8}_0x{(uint)luid:X8}";
                long vram = k.GetValue("DedicatedVideoMemory") is long v ? v : 0;
                long shared = k.GetValue("SharedSystemMemory") is long sh ? sh : 0;
                string drv = k.GetValue("DriverVersion") is long dv && dv > 0
                    ? $"{(dv >> 48) & 0xFFFF}.{(dv >> 32) & 0xFFFF}.{(dv >> 16) & 0xFFFF}.{dv & 0xFFFF}" : "";
                _info[key.ToUpperInvariant()] = (desc, vram, shared, drv);
            }
        }
        catch { /* pas d'information sur les cartes : on garde les mesures seules */ }
    }

    public Reading Read()
    {
        long now = Environment.TickCount64;
        if (now - _lastTick < 900 && _lastTick != 0) return _last;
        _lastTick = now;
        var r = new Reading();
        try
        {
            LoadInfo();
            if (PerformanceCounterCategory.Exists("GPU Engine")) Fill(r);
        }
        catch { /* compteurs indisponibles sur ce PC : aucune donnée GPU */ }
        _last = r;
        return r;
    }

    private void Fill(Reading r)
    {
        var engines = new PerformanceCounterCategory("GPU Engine").ReadCategory();
        var perLuid = new Dictionary<string, Dictionary<string, double>>();
        var perPid = new Dictionary<int, Dictionary<string, double>>();
        var perPidEngines = new Dictionary<int, Dictionary<string, double>>();
        var seen = new HashSet<string>();
        if (engines.Contains("Utilization Percentage"))
        {
            foreach (System.Collections.DictionaryEntry e in engines["Utilization Percentage"])
            {
                string inst = (string)e.Key;
                seen.Add(inst);
                var cur = ((InstanceData)e.Value!).Sample;
                double v = _prev.TryGetValue(inst, out var prev) ? CounterSample.Calculate(prev, cur) : 0;
                _prev[inst] = cur;
                int pidI = inst.IndexOf("pid_", StringComparison.Ordinal);
                int li = inst.IndexOf("luid_", StringComparison.Ordinal), pi = inst.IndexOf("_phys_", StringComparison.Ordinal), ti = inst.IndexOf("engtype_", StringComparison.Ordinal);
                if (li < 0 || pi < 0 || ti < 0) continue;
                string luid = inst.Substring(li + 5, pi - li - 5).ToUpperInvariant(), type = inst[(ti + 8)..];
                if (!perLuid.TryGetValue(luid, out var types)) perLuid[luid] = types = new();
                types[type] = types.GetValueOrDefault(type) + v;
                if (pidI >= 0 && int.TryParse(inst.AsSpan(pidI + 4, Math.Max(0, inst.IndexOf('_', pidI + 4) - pidI - 4)), out int pid))
                {
                    if (!perPid.TryGetValue(pid, out var pt)) perPid[pid] = pt = new();
                    pt[type] = pt.GetValueOrDefault(type) + v;
                    if (!perPidEngines.TryGetValue(pid, out var pe)) perPidEngines[pid] = pe = new();
                    string eng = Terminus.Core.GpuEngines.Normalize(type);
                    pe[eng] = pe.GetValueOrDefault(eng) + v;
                }
            }
        }
        // Les instances disparues (processus terminés) ne doivent pas s'accumuler.
        foreach (string gone in _prev.Keys.Where(k => !seen.Contains(k)).ToList()) _prev.Remove(gone);
        foreach (var (pid, types) in perPid) r.PerProcess[pid] = Math.Clamp(types.Values.Max(), 0, 100);
        foreach (var (pid, byEngine) in perPidEngines)
            r.PerProcessEngines[pid] = byEngine.ToDictionary(e => e.Key, e => Math.Clamp(e.Value, 0, 100));

        var mem = new Dictionary<string, (long Ded, long Sh)>();
        if (PerformanceCounterCategory.Exists("GPU Adapter Memory"))
        {
            var am = new PerformanceCounterCategory("GPU Adapter Memory").ReadCategory();
            foreach (string inst in am.Contains("Dedicated Usage") ? am["Dedicated Usage"].Keys.Cast<string>() : Array.Empty<string>())
            {
                int li = inst.IndexOf("luid_", StringComparison.Ordinal), pi = inst.IndexOf("_phys_", StringComparison.Ordinal);
                if (li < 0 || pi < 0) continue;
                string luid = inst.Substring(li + 5, pi - li - 5).ToUpperInvariant();
                long ded = am["Dedicated Usage"][inst].RawValue;
                long sh = am.Contains("Shared Usage") && am["Shared Usage"].Contains(inst) ? am["Shared Usage"][inst].RawValue : 0;
                mem[luid] = (ded, sh);
            }
        }
        foreach (string luid in perLuid.Keys.Union(mem.Keys))
        {
            var g = new GpuStats { Luid = luid, Valid = true };
            if (_info.TryGetValue(luid, out var info)) { g.Name = info.Name; g.DedicatedTotal = info.Vram; g.SharedTotal = info.Shared; g.Driver = info.Driver; }
            if (g.Name.Length == 0 || g.Name.StartsWith("Microsoft Basic", StringComparison.OrdinalIgnoreCase)) continue; // adaptateur sans description (ex. pilote d'affichage de base) : on l'ignore
            if (perLuid.TryGetValue(luid, out var t) && t.Count > 0) g.Usage = Math.Clamp(t.Values.Max(), 0, 100);
            if (mem.TryGetValue(luid, out var mm)) { g.DedicatedUsed = mm.Ded; g.SharedUsed = mm.Sh; }
            r.Adapters.Add(g);
        }
        r.Adapters.Sort((a, b) => b.DedicatedTotal.CompareTo(a.DedicatedTotal));
    }
}
