using System;

namespace Terminus.Core;

/// <summary>
/// Décide si un processus fait « réellement » partie du système Windows (section « Système » de la liste).
/// La règle est volontairement stricte : un programme ne s'y glisse jamais par son nom, ni par un dossier trop large.
/// </summary>
public static class SystemProcesses
{
    /// <summary>
    /// Vrai seulement si le processus est authentique : dans System32/SysWOW64, signature valide de Microsoft
    /// (ou pas encore vérifiée), jamais Terminus lui-même. Un processus sans chemin lisible n'est accepté que s'il est
    /// protégé par Windows (System, Registry, services…) ET que Windows nous refuse l'accès : un faux lancé par l'utilisateur,
    /// lui, a toujours un chemin lisible.
    /// </summary>
    public static bool IsGenuine(string name, int pid, bool isCritical, string path, bool accessDenied,
        Trust trust, string company, int? selfPid = null, string? windowsDir = null)
    {
        if (pid == (selfPid ?? Environment.ProcessId)) return false;
        if (string.IsNullOrEmpty(path))
            return accessDenied && ProtectedProcesses.IsProtected(name, pid, isCritical, selfPid, path: null);

        string win = (windowsDir ?? Environment.GetFolderPath(Environment.SpecialFolder.Windows)).TrimEnd('\\');
        string p = path.Replace('/', '\\');
        bool place = p.StartsWith(win + @"\System32\", StringComparison.OrdinalIgnoreCase)
                  || p.StartsWith(win + @"\SysNative\", StringComparison.OrdinalIgnoreCase)
                  || p.StartsWith(win + @"\SysWOW64\", StringComparison.OrdinalIgnoreCase);
        if (!place) return false;
        if (trust is Trust.Invalid or Trust.Unsigned) return false;
        // Signature valide mais éditeur tiers : un pilote ou un outil installé dans System32, pas un programme Windows.
        if (trust == Trust.Valid && company.Length > 0 && !company.Contains("microsoft", StringComparison.OrdinalIgnoreCase)) return false;
        return true; // Unknown = vérification en cours : on ne cache pas le processus le temps de la faire
    }
}
