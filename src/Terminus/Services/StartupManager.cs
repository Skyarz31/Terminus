using System;
using System.Collections.Generic;
using System.IO;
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

    // ---------- Liste des applis au démarrage ----------

    public static List<StartupApp> GetAll()
    {
        var list = new List<StartupApp>();
        ReadRun(list, Registry.CurrentUser, RunKey, ApprovedRun, "HKCU\\Run", hklm: false);
        ReadRun(list, Registry.LocalMachine, RunKey, ApprovedRun, "HKLM\\Run", hklm: true);
        ReadRun(list, Registry.LocalMachine, RunKey32, ApprovedRun32, "HKLM\\Run (32 bits)", hklm: true);
        ReadFolder(list, Environment.GetFolderPath(Environment.SpecialFolder.Startup), Loc.T("startup.folder"), hklm: false);
        ReadFolder(list, Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), Loc.T("startup.folder.all"), hklm: true);
        return list;
    }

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
}
