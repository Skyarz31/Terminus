using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using Terminus.Core;

namespace Terminus.Services;

/// <summary>
/// Rapport de diagnostic : un seul .zip (résumé, journal, erreurs, réglages, historique en CSV) à joindre à une demande d'aide.
/// Il est créé sur demande ou automatiquement, reste sur ce PC et n'est jamais envoyé par Terminus.
/// </summary>
public static class DiagnosticsReport
{
    private const int KeepAuto = 10;
    private static readonly object Gate = new();
    private static DateTime _lastErrorReport = DateTime.MinValue;

    public static string ReportsFolder => Path.Combine(AppSettings.DataFolder, "reports");
    public static string CrashFile => Path.Combine(AppSettings.DataFolder, "crash.txt");

    /// <summary>Crée un rapport. Retourne le chemin du .zip. <paramref name="destination"/> null = dossier des rapports.</summary>
    public static string Create(AppServices s, string reason, string? destination = null)
    {
        lock (Gate)
        {
            if (destination == null)
            {
                Directory.CreateDirectory(ReportsFolder);
                destination = Path.Combine(ReportsFolder, $"terminus-rapport-{DateTime.Now:yyyyMMdd-HHmmss}-{reason}.zip");
            }
            string tmp = destination + ".tmp";
            if (File.Exists(tmp)) File.Delete(tmp);
            using (var zip = ZipFile.Open(tmp, ZipArchiveMode.Create))
            {
                AddText(zip, "resume.txt", Summary(s, reason));
                AddFile(zip, "journal.txt", ActionLog.FilePath);
                AddFile(zip, "journal-ancien.txt", ActionLog.FilePath + ".old");
                AddFile(zip, "erreurs.txt", CrashFile);
                AddFile(zip, "reglages.json", Path.Combine(AppSettings.DataFolder, "settings.json"));
                if (s.History != null)
                {
                    try
                    {
                        // Un seul fichier peut être ouvert à la fois dans un .zip : on prépare le texte puis on l'ajoute.
                        var sysW = new StringWriter(); var procW = new StringWriter();
                        s.History.ExportCsv(sysW, procW);
                        AddText(zip, "historique-systeme.csv", sysW.ToString());
                        AddText(zip, "historique-processus.csv", procW.ToString());
                    }
                    catch (Exception ex) { AddText(zip, "historique-erreur.txt", ex.ToString()); }
                }
            }
            File.Move(tmp, destination, overwrite: true);
            if (destination.StartsWith(ReportsFolder, StringComparison.OrdinalIgnoreCase)) TrimOld();
            return destination;
        }
    }

    /// <summary>Enregistre une erreur inattendue ; si le réglage est actif, crée aussi un rapport (au plus un toutes les 10 minutes).</summary>
    public static void OnUnexpectedError(AppServices? s, Exception? ex, string source)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(AppSettings.DataFolder);
                if (File.Exists(CrashFile) && new FileInfo(CrashFile).Length > 512 * 1024)
                    File.Move(CrashFile, CrashFile + ".old", overwrite: true);
                File.AppendAllText(CrashFile, $"===== {DateTime.Now:yyyy-MM-dd HH:mm:ss} | {source} ====={Environment.NewLine}{ex}{Environment.NewLine}{Environment.NewLine}");
            }
            ActionLog.Write("Erreur interne", "Terminus", Environment.ProcessId, ex?.Message ?? source);
            if (s == null || !s.Settings.AutoReportOnError) return;
            if ((DateTime.Now - _lastErrorReport).TotalMinutes < 10) return;
            _lastErrorReport = DateTime.Now;
            string path = Create(s, "erreur");
            ActionLog.Write("Rapport automatique", "Terminus", Environment.ProcessId, path);
        }
        catch { /* le diagnostic ne doit jamais aggraver un problème */ }
    }

    /// <summary>Crée le rapport quotidien s'il n'y en a pas eu depuis 24 h (appelé au démarrage puis toutes les heures).</summary>
    public static void CreateDailyIfDue(AppServices s)
    {
        try
        {
            if (!s.Settings.AutoReportDaily) return;
            var last = Directory.Exists(ReportsFolder)
                ? Directory.GetFiles(ReportsFolder, "*-jour.zip").Select(File.GetCreationTime).DefaultIfEmpty(DateTime.MinValue).Max()
                : DateTime.MinValue;
            if ((DateTime.Now - last).TotalHours < 24) return;
            string path = Create(s, "jour");
            ActionLog.Write("Rapport automatique", "Terminus", Environment.ProcessId, path);
        }
        catch (Exception ex) { ActionLog.Write("Rapport automatique impossible", "Terminus", Environment.ProcessId, ex.Message); }
    }

    public static void OpenFolder()
    {
        try
        {
            Directory.CreateDirectory(ReportsFolder);
            Process.Start(new ProcessStartInfo(ReportsFolder) { UseShellExecute = true });
        }
        catch { }
    }

    private static void TrimOld()
    {
        try
        {
            // Seuls les rapports automatiques sont limités ; ceux exportés à la main ailleurs ne sont jamais touchés.
            foreach (var f in Directory.GetFiles(ReportsFolder, "terminus-rapport-*.zip")
                         .OrderByDescending(File.GetCreationTime).Skip(KeepAuto))
                File.Delete(f);
        }
        catch { }
    }

    private static string Summary(AppServices s, string reason)
    {
        var sb = new StringBuilder();
        string version = Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "?";
        bool admin = false;
        try { using var id = WindowsIdentity.GetCurrent(); admin = new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator); } catch { }
        sb.AppendLine("Terminus - rapport de diagnostic");
        sb.AppendLine($"Créé le          : {DateTime.Now:yyyy-MM-dd HH:mm:ss} (raison : {reason})");
        sb.AppendLine($"Version          : {version}");
        sb.AppendLine($"Windows          : {RuntimeInformation.OSDescription} ({RuntimeInformation.OSArchitecture})");
        sb.AppendLine($".NET             : {RuntimeInformation.FrameworkDescription}");
        sb.AppendLine($"Langue           : {s.Settings.Language}");
        sb.AppendLine($"Administrateur   : {(admin ? "oui" : "non")}");
        sb.AppendLine($"Démarrage Windows: il y a {Format.Duration(TimeSpan.FromMilliseconds(Environment.TickCount64))}");
        sb.AppendLine($"Clic droit global: {(s.Settings.GlobalRightClickEnabled ? "activé" : "désactivé")}, hook installé : {s.Hook.Installed}");
        sb.AppendLine($"Raccourci global : enregistré : {s.Hotkey.Registered}");
        sb.AppendLine($"Mode expert      : {s.Settings.ExpertMode}");
        if (s.History != null)
            sb.AppendLine($"Historique       : {Format.Bytes(s.History.SizeOnDisk())} sur disque, conservation {s.Settings.HistoryRetentionDays} jours");
        else
            sb.AppendLine("Historique       : indisponible");
        sb.AppendLine();
        sb.AppendLine("Contenu : journal.txt (actions et erreurs), erreurs.txt (détails des plantages), reglages.json,");
        sb.AppendLine("historique-systeme.csv (processeur, mémoire, disque, réseau) et historique-processus.csv (les plus actifs).");
        sb.AppendLine("Les noms de programmes et chemins qui y figurent restent sur ce PC tant que vous ne partagez pas ce fichier.");
        return sb.ToString();
    }

    private static void AddText(ZipArchive zip, string name, string text)
    {
        var e = zip.CreateEntry(name, CompressionLevel.Optimal);
        using var w = new StreamWriter(e.Open(), new UTF8Encoding(false));
        w.Write(text);
    }

    private static void AddFile(ZipArchive zip, string name, string path)
    {
        try
        {
            if (!File.Exists(path)) return;
            var e = zip.CreateEntry(name, CompressionLevel.Optimal);
            using var src = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var dst = e.Open();
            src.CopyTo(dst);
        }
        catch { /* un fichier illisible ne doit pas empêcher le rapport */ }
    }
}
