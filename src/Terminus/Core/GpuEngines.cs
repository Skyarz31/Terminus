using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Terminus.Core;

/// <summary>
/// Un GPU a plusieurs moteurs (3D, copie, encodage vidéo…), chacun avec son propre 100 %.
/// Ces fonctions regroupent les mesures par moteur, pour qu'un groupe de processus affiche le moteur le plus chargé
/// (et non une somme de maximums pris sur des moteurs différents).
/// </summary>
public static class GpuEngines
{
    /// <summary>« Compute_0 » → « compute », « VideoEncode » → « videoencode » ; les moteurs rares → « other ».</summary>
    public static string Normalize(string raw)
    {
        string t = raw.Trim().ToLowerInvariant();
        int us = t.LastIndexOf('_');
        if (us > 0 && int.TryParse(t.AsSpan(us + 1), out _)) t = t[..us];
        return t switch
        {
            "3d" or "copy" or "videodecode" or "videoencode" or "videoprocessing" or "compute" => t,
            "cuda" => "compute",
            _ => "other",
        };
    }

    /// <summary>Somme par moteur (plafonnée à 100 % chacun) des processus donnés.</summary>
    public static Dictionary<string, double> Combine(IEnumerable<IReadOnlyDictionary<string, double>?> parts)
    {
        var total = new Dictionary<string, double>();
        foreach (var p in parts)
        {
            if (p == null) continue;
            foreach (var (engine, v) in p) total[engine] = total.GetValueOrDefault(engine) + v;
        }
        foreach (string k in total.Keys.ToList()) total[k] = Math.Clamp(total[k], 0, 100);
        return total;
    }

    /// <summary>Le moteur le plus chargé : c'est le pourcentage affiché.</summary>
    public static double Peak(IReadOnlyDictionary<string, double> engines) => engines.Count == 0 ? 0 : engines.Values.Max();

    /// <summary>Texte de l'infobulle (un moteur par ligne), ou null s'il n'y a rien à montrer.</summary>
    public static string? Tip(IReadOnlyDictionary<string, double> engines, Func<string, string> engineName, string note)
    {
        var active = engines.Where(e => e.Value >= 1).OrderByDescending(e => e.Value).ToList();
        if (active.Count == 0) return null;
        var sb = new StringBuilder();
        foreach (var (engine, v) in active) sb.AppendLine($"{engineName(engine)} : {Format.Percent(v)}");
        sb.Append(note);
        return sb.ToString();
    }
}
