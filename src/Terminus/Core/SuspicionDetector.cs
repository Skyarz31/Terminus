using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Terminus.Core;

/// <summary>État de la signature numérique d'un exécutable (indépendant de la couche Windows).</summary>
public enum Trust { Unknown, Valid, Invalid, Unsigned }

public enum SuspicionReason
{
    Impersonates,      // porte le nom d'un processus Windows mais n'est pas dans le dossier Windows
    Lookalike,         // nom presque identique à celui d'un processus Windows (svch0st, lsasss…)
    BadSignature,      // signature présente mais invalide
    UnsignedTemp,      // non signé, lancé depuis un dossier temporaire ou public
    UnsignedDownloads, // non signé, lancé depuis Téléchargements
    HiddenNetwork,     // non signé, sans fenêtre, connecté au réseau, depuis un dossier utilisateur
    DoubleExtension,   // « facture.pdf.exe »
    Anomaly,           // handles ou processus enfants qui ne cessent d'augmenter
}

/// <summary>Ce que l'on sait d'un processus pour juger s'il est « chelou ».</summary>
public sealed record SuspicionInput(
    string Name, string Path, Trust Trust, bool HasWindow, int NetConnections, bool Anomalous);

public sealed record SuspicionFinding(SuspicionReason Reason, string? Detail);

/// <summary>Résultat : un score et les raisons. À partir de 2 points, Terminus met le processus en évidence.</summary>
public sealed record Suspicion(int Score, IReadOnlyList<SuspicionFinding> Findings)
{
    public const int Threshold = 2;
    public static readonly Suspicion None = new(0, Array.Empty<SuspicionFinding>());
    public bool IsSuspect => Score >= Threshold;
}

/// <summary>
/// Repère les processus « bizarres » à partir d'indices simples et lisibles. Ce n'est PAS un antivirus :
/// un signalement veut dire « à vérifier », jamais « malveillant », et rien n'est fermé automatiquement.
/// </summary>
public static class SuspicionDetector
{
    /// <summary>Processus Windows souvent imités par les malwares.</summary>
    private static readonly string[] SystemNames =
    {
        "svchost", "lsass", "csrss", "smss", "winlogon", "wininit", "services", "explorer", "spoolsv", "conhost",
        "taskhostw", "dllhost", "rundll32", "runtimebroker", "searchindexer", "audiodg", "dwm", "fontdrvhost", "sihost", "ctfmon",
    };

    private static readonly Regex DocExtension = new(@"\.(pdf|docx?|xlsx?|pptx?|jpe?g|png|gif|txt|zip|rar|mp3|mp4)$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly string[] TempFolders =
        { @"\appdata\local\temp\", @"\windows\temp\", @"\users\public\", @"\$recycle.bin\" };

    public static Suspicion Evaluate(SuspicionInput p, string windowsDir)
    {
        string stem = Stem(p.Name);
        string path = p.Path.Replace('/', '\\');
        bool hasPath = path.Length > 0;
        string win = windowsDir.TrimEnd('\\');
        bool inWindows = hasPath && path.StartsWith(win + "\\", StringComparison.OrdinalIgnoreCase);
        bool inSystemDir = inWindows && (path.StartsWith(win + @"\System32\", StringComparison.OrdinalIgnoreCase)
                                         || path.StartsWith(win + @"\SysWOW64\", StringComparison.OrdinalIgnoreCase));
        bool unsigned = p.Trust is Trust.Unsigned or Trust.Invalid;
        string lowerPath = path.ToLowerInvariant();
        bool inUserFolder = lowerPath.Contains(@"\users\");

        var found = new List<(SuspicionReason, string?, int)>();

        // 1. Nom de processus Windows, mais pas au bon endroit.
        bool exactSystemName = SystemNames.Contains(stem);
        if (exactSystemName && hasPath)
        {
            // explorer.exe vit à la racine de Windows ; les autres dans System32 / SysWOW64.
            bool legit = stem == "explorer"
                ? path.Equals(win + @"\explorer.exe", StringComparison.OrdinalIgnoreCase)
                : inSystemDir;
            if (!legit) found.Add((SuspicionReason.Impersonates, stem, 3));
        }

        // 2. Nom qui ressemble à un processus Windows (une lettre de différence).
        if (!exactSystemName && stem.Length >= 5 && unsigned)
        {
            string? twin = SystemNames.FirstOrDefault(n => n.Length >= 5 && AlmostEqual(stem, n));
            if (twin != null) found.Add((SuspicionReason.Lookalike, twin, 3));
        }

        // 3. Signature cassée.
        if (p.Trust == Trust.Invalid) found.Add((SuspicionReason.BadSignature, null, 2));

        // 4. Non signé, depuis un endroit où rien de sérieux ne s'installe.
        if (p.Trust == Trust.Unsigned && hasPath)
        {
            if (TempFolders.Any(f => lowerPath.Contains(f))) found.Add((SuspicionReason.UnsignedTemp, null, 2));
            else if (lowerPath.Contains(@"\downloads\")) found.Add((SuspicionReason.UnsignedDownloads, null, 1));
        }

        // 5. Discret : pas de fenêtre, parle au réseau, non signé, dans un dossier utilisateur.
        if (p.Trust == Trust.Unsigned && !p.HasWindow && p.NetConnections > 0 && inUserFolder)
            found.Add((SuspicionReason.HiddenNetwork, null, 1));

        // 6. Faux document.
        if (DocExtension.IsMatch(stem)) found.Add((SuspicionReason.DoubleExtension, null, 3));

        // 7. Comportement inhabituel mesuré par Terminus.
        if (p.Anomalous) found.Add((SuspicionReason.Anomaly, null, 2));

        if (found.Count == 0) return Suspicion.None;
        return new Suspicion(found.Sum(f => f.Item3), found.Select(f => new SuspicionFinding(f.Item1, f.Item2)).ToList());
    }

    private static string Stem(string name)
    {
        string s = name.Trim().ToLowerInvariant();
        return s.EndsWith(".exe") ? s[..^4] : s;
    }

    /// <summary>Vrai si les deux mots diffèrent d'exactement une lettre (remplacement, ajout, retrait ou inversion).</summary>
    internal static bool AlmostEqual(string a, string b)
    {
        if (a == b) return false;
        if (Math.Abs(a.Length - b.Length) > 1) return false;

        if (a.Length == b.Length)
        {
            int first = -1, diffs = 0;
            for (int i = 0; i < a.Length; i++)
                if (a[i] != b[i]) { if (first < 0) first = i; diffs++; }
            if (diffs == 1) return true;
            // inversion de deux lettres voisines (scvhost)
            return diffs == 2 && first + 1 < a.Length && a[first] == b[first + 1] && a[first + 1] == b[first];
        }

        string longer = a.Length > b.Length ? a : b, shorter = a.Length > b.Length ? b : a;
        int i1 = 0, j = 0, skipped = 0;
        while (i1 < longer.Length && j < shorter.Length)
        {
            if (longer[i1] == shorter[j]) { i1++; j++; }
            else { if (++skipped > 1) return false; i1++; }
        }
        return true;
    }
}
