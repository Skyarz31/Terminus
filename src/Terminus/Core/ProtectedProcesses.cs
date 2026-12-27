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
        "terminus", "terminustaskmanager",
    };

    /// <summary>Systèmes d'exploitation connus. Terminus tourne sur Windows ; les listes Linux et macOS sont là
    /// pour que la même règle s'applique si on le porte (ou si on lui présente de tels noms), avec la même logique.</summary>
    public enum Platform { Windows, Linux, MacOS }

    public static Platform CurrentPlatform =>
        OperatingSystem.IsLinux() ? Platform.Linux : OperatingSystem.IsMacOS() ? Platform.MacOS : Platform.Windows;

    private static readonly HashSet<string> LinuxNever = new(StringComparer.Ordinal)
    {
        "init", "systemd", "kthreadd", "systemd-journald", "systemd-logind", "systemd-udevd", "dbus-daemon", "dbus-broker",
    };

    private static readonly HashSet<string> MacNever = new(StringComparer.Ordinal)
    {
        "launchd", "kernel_task", "windowserver", "loginwindow", "configd", "opendirectoryd",
    };

    // Dossiers où vivent VRAIMENT ces programmes. Un fichier du même nom ailleurs (/tmp, /home, Téléchargements…) est un imposteur.
    private static readonly string[] LinuxDirs = { "/usr/lib/systemd/", "/lib/systemd/", "/sbin/", "/usr/sbin/", "/bin/", "/usr/bin/", "/usr/lib/", "/lib/" };
    private static readonly string[] MacDirs = { "/sbin/", "/usr/sbin/", "/usr/libexec/", "/usr/lib/", "/system/" };

    /// <summary>Retourne un état de confiance pour un chemin (signature numérique). Fourni par l'application ; absent dans les tests.</summary>
    public static Func<string, Trust>? TrustResolver { get; set; }

    /// <summary>Vrai si le processus ne doit JAMAIS être arrêté.</summary>
    /// <remarks>
    /// Règle : on ne protège que ce qui est vraiment indispensable (liste courte) ET vraiment authentique.
    /// Un virus qui prend le nom d'un fichier système pour échapper à la fermeture est démasqué et redevient
    /// fermable (avec confirmation) dès que l'une de ces preuves manque : emplacement officiel, signature valide.
    /// Exception : si Windows lui-même marque le processus comme critique, on protège toujours — l'arrêter
    /// provoquerait un écran bleu, quelle que soit son origine.
    /// </remarks>
    /// <param name="isCriticalFlag">Résultat de IsProcessCritical : Windows plante si ce processus s'arrête.</param>
    /// <param name="selfPid">PID de Terminus (injectable pour les tests).</param>
    /// <param name="path">Chemin de l'exécutable s'il est connu. Chemin inconnu = on protège par prudence.</param>
    /// <param name="windowsDir">Dossier Windows (injectable pour les tests).</param>
    /// <param name="selfPath">Exe de Terminus (injectable pour les tests).</param>
    /// <param name="trustOf">Évaluation de la signature d'un chemin (injectable pour les tests).</param>
    public static bool IsProtected(string name, int pid, bool isCriticalFlag = false, int? selfPid = null,
        string? path = null, string? windowsDir = null, Platform? platform = null, Func<string, Trust>? trustOf = null, string? selfPath = null)
    {
        var os = platform ?? CurrentPlatform;
        if (os == Platform.Windows ? pid <= 4 : pid <= 2) return true; // Idle/System ; init/kthreadd
        if (pid == (selfPid ?? Environment.ProcessId)) return true;
        if (isCriticalFlag) return true;

        string n = os == Platform.Windows ? ProcessIdentity.NormalizeName(name) : name.Trim();
        var list = os switch { Platform.Linux => LinuxNever, Platform.MacOS => MacNever, _ => Never };
        if (os == Platform.MacOS) n = n.ToLowerInvariant();
        if (!list.Contains(n)) return false;
        // Another program that only calls itself Terminus.exe is not protected: the name alone is no proof.
        if (os == Platform.Windows && n.StartsWith("terminus", StringComparison.OrdinalIgnoreCase))
            return string.IsNullOrEmpty(path) || string.Equals(path, selfPath ?? Environment.ProcessPath, StringComparison.OrdinalIgnoreCase);

        // Sans chemin connu, on protège par prudence. Avec un chemin, il doit être le bon.
        if (string.IsNullOrEmpty(path)) return true;
        if (!IsGenuineLocation(path, os, windowsDir ?? DefaultWindowsDir)) return false;

        // Au bon endroit, mais un fichier système authentique est toujours signé : signature absente ou cassée = faux.
        var resolver = trustOf ?? TrustResolver;
        if (resolver != null && os == Platform.Windows && resolver(path) is Trust.Unsigned or Trust.Invalid) return false;
        return true;
    }

    /// <summary>Vrai si le chemin est l'emplacement officiel de ce type de fichier système.</summary>
    public static bool IsGenuineLocation(string path, Platform os, string? windowsDir = null)
    {
        if (os == Platform.Windows)
        {
            string win = (windowsDir ?? DefaultWindowsDir).TrimEnd('\\');
            string p = path.Replace('/', '\\');
            // Les processus de la liste vivent tous dans System32 : pas ailleurs dans C:\Windows (Temp, Tasks…).
            return p.StartsWith(win + @"\System32\", StringComparison.OrdinalIgnoreCase)
                || p.StartsWith(win + @"\SysNative\", StringComparison.OrdinalIgnoreCase);
        }
        string u = path.Replace('\\', '/');
        if (os == Platform.MacOS) u = u.ToLowerInvariant();
        foreach (var dir in os == Platform.Linux ? LinuxDirs : MacDirs)
            if (u.StartsWith(dir, StringComparison.Ordinal)) return true;
        return false;
    }

    private static readonly string DefaultWindowsDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);

    /// <summary>explorer.exe : on peut le fermer ; la barre des tâches disparaît quelques secondes, puis Windows le relance.</summary>
    public static bool IsExplorer(string name) =>
        string.Equals(ProcessIdentity.NormalizeName(name), "explorer", StringComparison.OrdinalIgnoreCase);
}
