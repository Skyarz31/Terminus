using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Terminus.Services;

public sealed class StartupApp
{
    public string Name { get; init; } = "";
    public string Command { get; init; } = "";
    public string Location { get; init; } = "";
    public bool Enabled { get; set; }
    public bool NeedsAdmin { get; init; }
    internal string ApprovedKeyPath { get; init; } = "";
    internal bool UsesHklm { get; init; }
    /// <summary>Chemin complet d'une tâche planifiée (ex. « \\NordVPN scheduled start ») ; vide pour une clé Run ou un dossier.</summary>
    internal string TaskPath { get; init; } = "";
}

/// <summary>
/// Applications au démarrage : mêmes emplacements et même mécanisme (StartupApproved) que le Gestionnaire
/// des tâches de Windows, pour rester compatible avec lui. Gère aussi le lancement de Terminus au démarrage.
/// </summary>
public static class StartupManager
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunKey32 = @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run";
    private const string ApprovedRun = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    private const string ApprovedRun32 = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run32";
    private const string ApprovedFolder = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\StartupFolder";

    // ---------- Terminus lui-même ----------

    public static void SetLaunchAtLogin(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
            if (key == null) return;
            if (enabled) key.SetValue("Terminus", $"\"{Environment.ProcessPath}\" --background");
            else key.DeleteValue("Terminus", false);
        }
        catch { }
    }

    public static bool IsLaunchAtLoginEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue("Terminus") != null;
        }
        catch { return false; }
    }

    /// <summary>
    /// Si l'entrée « Terminus » du démarrage Windows pointe vers un fichier qui n'existe plus (dossier déplacé,
    /// version supprimée), la repointe vers l'exe en cours. Une entrée valide, même vers une autre copie, n'est jamais touchée.
    /// Retourne true si elle a été réparée.
    /// </summary>
    public static bool RepairLaunchAtLogin()
    {
        try
        {
            string? current = Environment.ProcessPath;
            if (string.IsNullOrEmpty(current)) return false;
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
            if (key?.GetValue("Terminus") is not string command) return false;
            string? target = CommandTarget(command);
            if (target == null || File.Exists(target)) return false;
            key.SetValue("Terminus", $"\"{current}\" --background");
            ActionLog.Write("Démarrage réparé", "Terminus", Environment.ProcessId, $"{target} -> {current}");
            return true;
        }
        catch { return false; }
    }

    /// <summary>Chemin du programme dans une ligne de commande de démarrage (avec ou sans guillemets).</summary>
    internal static string? CommandTarget(string command)
    {
        string c = Environment.ExpandEnvironmentVariables(command.Trim());
        if (c.Length == 0) return null;
        if (c[0] == '"') { int end = c.IndexOf('"', 1); return end > 1 ? c[1..end] : null; }
        if (File.Exists(c)) return c;
        // Sans guillemets : on prend le plus long début qui est un fichier existant (chemin avec espaces), sinon le premier mot.
        int cut = c.Length;
        while ((cut = c.LastIndexOf(' ', cut - 1 < 0 ? 0 : cut - 1)) > 0)
            if (File.Exists(c[..cut])) return c[..cut];
        int sp = c.IndexOf(' ');
        return sp > 0 ? c[..sp] : c;
    }

    // ---------- Liste des applis au démarrage ----------

    public static List<StartupApp> GetAll()
    {
        var list = new List<StartupApp>();
        ReadRun(list, Registry.CurrentUser, RunKey, ApprovedRun, "HKCU\\Run", hklm: false);
        ReadRun(list, Registry.LocalMachine, RunKey, ApprovedRun, "HKLM\\Run", hklm: true);
        ReadRun(list, Registry.LocalMachine, RunKey32, ApprovedRun32, "HKLM\\Run (32 bits)", hklm: true);
        ReadFolder(list, Environment.GetFolderPath(Environment.SpecialFolder.Startup), Loc.T("startup.folder"), hklm: false);
        ReadFolder(list, Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), Loc.T("startup.folder.all"), hklm: true);
        ReadTasks(list);
        return list;
    }

    // ---------- Tâches planifiées « à l'ouverture de session » (NordVPN, OneDrive, etc.) ----------

    private const int TriggerBoot = 8, TriggerLogon = 9, ActionExec = 0, RunLevelHighest = 1;

    /// <summary>
    /// Beaucoup d'applications (NordVPN, OneDrive...) ne passent pas par les clés Run mais par une tâche planifiée
    /// déclenchée à l'ouverture de session. Les tâches de Windows lui-même (dossier \Microsoft) sont ignorées.
    /// </summary>
    private static void ReadTasks(List<StartupApp> list)
    {
        object? service = null;
        try
        {
            var type = Type.GetTypeFromProgID("Schedule.Service");
            if (type == null) return;
            service = Activator.CreateInstance(type);
            if (service == null) return;
            dynamic svc = service;
            svc.Connect();
            dynamic root = svc.GetFolder("\\");
            WalkTasks(list, root);
        }
        catch { }
        finally { if (service != null) try { Marshal.ReleaseComObject(service); } catch { } }
    }

    private static void WalkTasks(List<StartupApp> list, dynamic folder)
    {
        try
        {
            foreach (dynamic task in folder.GetTasks(1))   // 1 = TASK_ENUM_HIDDEN
            {
                try { AddTask(list, task); } catch { }
            }
            foreach (dynamic sub in folder.GetFolders(0))
            {
                string path = sub.Path;
                if (path.Equals("\\Microsoft", StringComparison.OrdinalIgnoreCase)) continue;
                try { WalkTasks(list, sub); } catch { }
            }
        }
        catch { }
    }

    private static void AddTask(List<StartupApp> list, dynamic task)
    {
        dynamic def = task.Definition;
        bool atLogon = false;
        foreach (dynamic trigger in def.Triggers)
        {
            int kind = trigger.Type;
            if (kind == TriggerLogon || kind == TriggerBoot) { atLogon = true; break; }
        }
        if (!atLogon) return;

        string command = "";
        foreach (dynamic action in def.Actions)
        {
            if ((int)action.Type != ActionExec) continue;
            string args = action.Arguments ?? "";
            command = ((string)action.Path + " " + args).Trim();
            break;
        }
        if (command.Length == 0) return;

        string user = def.Principal.UserId ?? "";
        bool machine = user.Contains("SYSTEM", StringComparison.OrdinalIgnoreCase) || user.Contains("SERVICE", StringComparison.OrdinalIgnoreCase);
        list.Add(new StartupApp
        {
            Name = CleanTaskName((string)task.Name), Command = command, Location = Loc.T("startup.task"),
            Enabled = (bool)task.Enabled, NeedsAdmin = machine || (int)def.Principal.RunLevel == RunLevelHighest,
            TaskPath = (string)task.Path,
        });
    }

    /// <summary>« OneDrive Startup Task-S-1-5-21-… » devient « OneDrive Startup Task » (le SID de l'utilisateur ne sert à rien à l'écran).</summary>
    internal static string CleanTaskName(string name) => Regex.Replace(name, @"[-_ ]S-1-5-21(-\d+)+$", "").Trim();

    private static void ReadRun(List<StartupApp> list, RegistryKey hive, string path, string approved, string label, bool hklm)
    {
        try
        {
            using var key = hive.OpenSubKey(path);
            if (key == null) return;
            foreach (string name in key.GetValueNames())
                list.Add(new StartupApp
                {
                    Name = name, Command = key.GetValue(name)?.ToString() ?? "", Location = label,
                    Enabled = IsApproved(hive, approved, name), NeedsAdmin = hklm, ApprovedKeyPath = approved, UsesHklm = hklm,
                });
        }
        catch { }
    }

    private static void ReadFolder(List<StartupApp> list, string folder, string label, bool hklm)
    {
        try
        {
            if (!Directory.Exists(folder)) return;
            foreach (string file in Directory.GetFiles(folder))
            {
                if (Path.GetFileName(file).Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
                string name = Path.GetFileName(file);
                list.Add(new StartupApp
                {
                    Name = name, Command = file, Location = label,
                    Enabled = IsApproved(hklm ? Registry.LocalMachine : Registry.CurrentUser, ApprovedFolder, name),
                    NeedsAdmin = hklm, ApprovedKeyPath = ApprovedFolder, UsesHklm = hklm,
                });
            }
        }
        catch { }
    }

    /// <summary>Premier octet de StartupApproved : pair (02, 06) = activé, impair (03) = désactivé. Absent = activé.</summary>
    private static bool IsApproved(RegistryKey hive, string approvedPath, string name)
    {
        try
        {
            using var key = hive.OpenSubKey(approvedPath);
            if (key?.GetValue(name) is byte[] data && data.Length > 0) return (data[0] & 1) == 0;
        }
        catch { }
        return true;
    }

    /// <summary>Active ou désactive une appli au démarrage. Retourne null si OK, "ACCESS_DENIED" ou un message d'erreur.</summary>
    public static string? SetEnabled(StartupApp app, bool enabled)
    {
        if (app.TaskPath.Length > 0) return SetTaskEnabled(app, enabled);
        try
        {
            var hive = app.UsesHklm ? Registry.LocalMachine : Registry.CurrentUser;
            using var key = hive.CreateSubKey(app.ApprovedKeyPath, writable: true);
            if (key == null) return "ACCESS_DENIED";
            var data = new byte[12];
            if (enabled) data[0] = 0x02;
            else
            {
                data[0] = 0x03;
                BitConverter.GetBytes(DateTime.UtcNow.ToFileTimeUtc()).CopyTo(data, 4);
            }
            key.SetValue(app.Name, data, RegistryValueKind.Binary);
            app.Enabled = enabled;
            return null;
        }
        catch (UnauthorizedAccessException) { return "ACCESS_DENIED"; }
        catch (System.Security.SecurityException) { return "ACCESS_DENIED"; }
        catch (Exception ex) { return ex.Message; }
    }

    private static string? SetTaskEnabled(StartupApp app, bool enabled)
    {
        object? service = null;
        try
        {
            var type = Type.GetTypeFromProgID("Schedule.Service");
            if (type == null) return "Task Scheduler unavailable";
            service = Activator.CreateInstance(type);
            dynamic svc = service!;
            svc.Connect();
            dynamic task = svc.GetFolder("\\").GetTask(app.TaskPath);
            task.Enabled = enabled;
            app.Enabled = enabled;
            return null;
        }
        catch (UnauthorizedAccessException) { return "ACCESS_DENIED"; }
        catch (COMException ex) when (ex.HResult == unchecked((int)0x80070005)) { return "ACCESS_DENIED"; }
        catch (Exception ex) { return ex.Message; }
        finally { if (service != null) try { Marshal.ReleaseComObject(service); } catch { } }
    }
}
