using System;
using System.Collections.Generic;

namespace Terminus.Core;

/// <summary>
/// Liste des processus que Terminus refuse de fermer, quoi que demande l'utilisateur.
/// Fermer l'un d'eux provoque un écran bleu, une déconnexion forcée ou rend le système instable.
/// </summary>
public static class ProtectedProcesses
{
    // Noms sans l'extension .exe, en minuscules.
    private static readonly HashSet<string> Never = new(StringComparer.OrdinalIgnoreCase)
    {
        "system", "system idle process", "idle", "registry", "memory compression", "memcompression",
        "secure system", "smss", "csrss", "wininit", "winlogon", "services", "lsass", "lsaiso",
        "dwm", "fontdrvhost",
        // Tous les svchost sont protégés : certains hébergent des services critiques.
        // Pour un service précis, on utilise la page « Services ».
        "svchost",
        // Terminus ne se ferme jamais lui-même via ses propres menus (utiliser « Quitter »).
        "terminus",
    };

    /// <summary>Vrai si le processus ne doit JAMAIS être arrêté.</summary>
    /// <param name="isCriticalFlag">Résultat de IsProcessCritical : Windows plante si ce processus s'arrête.</param>
    /// <param name="selfPid">PID de Terminus (injectable pour les tests).</param>
    /// <param name="path">Chemin de l'exécutable s'il est connu. Un faux « svchost.exe » lancé hors du dossier Windows
    /// n'est pas le vrai : la protection par nom ne s'applique pas, on peut donc le fermer (avec confirmation).
    /// Chemin inconnu = on protège par prudence.</param>
    /// <param name="windowsDir">Dossier Windows (injectable pour les tests).</param>
    public static bool IsProtected(string name, int pid, bool isCriticalFlag = false, int? selfPid = null,
        string? path = null, string? windowsDir = null)
    {
        if (pid <= 4) return true; // Idle (0) et System (4)
        if (pid == (selfPid ?? Environment.ProcessId)) return true;
        if (isCriticalFlag) return true;

        string n = ProcessIdentity.NormalizeName(name);
        if (!Never.Contains(n)) return false;
        if (n.Equals("terminus", StringComparison.OrdinalIgnoreCase)) return true;
        if (!string.IsNullOrEmpty(path) && !IsUnderWindows(path, windowsDir ?? DefaultWindowsDir)) return false;
        return true;
    }

    private static readonly string DefaultWindowsDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);

    private static bool IsUnderWindows(string path, string windowsDir) =>
        path.Replace('/', '\\').StartsWith(windowsDir.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);

    /// <summary>explorer.exe : on peut le fermer, mais la barre des tâches disparaît.</summary>
    public static bool IsExplorer(string name) =>
        string.Equals(ProcessIdentity.NormalizeName(name), "explorer", StringComparison.OrdinalIgnoreCase);
}
