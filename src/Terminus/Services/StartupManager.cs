using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Terminus.Services;

public sealed class StartupApp
{
    public string Name { get; set; } = "";
    public string Command { get; init; } = "";
    public string Location { get; init; } = "";
    public bool Enabled { get; set; }
    public bool NeedsAdmin { get; init; }
    internal string ApprovedKeyPath { get; init; } = "";
    internal bool UsesHklm { get; init; }
    /// <summary>Chemin complet d'une tâche planifiée (ex. « \\NordVPN scheduled start ») ; vide pour une clé Run ou un dossier.</summary>
    internal string TaskPath { get; init; } = "";
    /// <summary>« NomDuPaquet_xxx\\IdTâche » pour une application du Store (MSIX) qui se lance à l'ouverture de session.</summary>
    internal string PackageKey { get; init; } = "";
    /// <summary>Nom du service Windows (démarrage automatique) ; vide pour les autres types.</summary>
    public string ServiceName { get; init; } = "";
    /// <summary>Technical place of the entry ("HKCU\\Run", "task", "service"…), the same in every language.</summary>
    public string Kind { get; init; } = "";
    /// <summary>Identifies the entry from one look to the next, whatever its command line becomes after an update.</summary>
    public string Key => Kind + "|" + (TaskPath + PackageKey + ServiceName is { Length: > 0 } id ? id : Name);
    public bool IsTerminus => Name.Equals("Terminus", StringComparison.OrdinalIgnoreCase);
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
        if (Native.TestLock.BlocksSystem("SetLaunchAtLogin")) return;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
            if (key == null) return;
            if (enabled)
            {
                key.SetValue("Terminus", $"\"{Environment.ProcessPath}\" --background");
                // Switched off in the Task Manager before: the entry alone would not be enough.
                using var approved = Registry.CurrentUser.OpenSubKey(ApprovedRun, writable: true);
                approved?.DeleteValue("Terminus", false);
            }
            else key.DeleteValue("Terminus", false);
        }
        catch { }
    }

    public static bool IsLaunchAtLoginEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue("Terminus") != null && IsApproved(Registry.CurrentUser, ApprovedRun, "Terminus");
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
        if (Native.TestLock.BlocksSystem("RepairLaunchAtLogin")) return false;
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

    /// <summary>After an installation: the "Terminus" startup entry follows, if it started the copy that was just installed elsewhere.</summary>
    public static void MoveLaunchAtLogin(string from, string to)
    {
        if (Native.TestLock.BlocksSystem("MoveLaunchAtLogin")) return;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
            if (key?.GetValue("Terminus") is string command && from.Equals(CommandTarget(command), StringComparison.OrdinalIgnoreCase))
                key.SetValue("Terminus", $"\"{to}\" --background");
        }
        catch { }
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

    /// <param name="servicesOff">Services que Terminus a lui-même passés en manuel : on continue de les afficher pour pouvoir les réactiver.</param>
    public static List<StartupApp> GetAll(ICollection<string>? servicesOff = null)
    {
        var list = new List<StartupApp>();
        ReadRun(list, Registry.CurrentUser, RunKey, ApprovedRun, "HKCU\\Run", Loc.T("startup.run"), hklm: false);
        ReadRun(list, Registry.LocalMachine, RunKey, ApprovedRun, "HKLM\\Run", Loc.T("startup.run.all"), hklm: true);
        ReadRun(list, Registry.LocalMachine, RunKey32, ApprovedRun32, "HKLM\\Run32", Loc.T("startup.run.all"), hklm: true);
        ReadFolder(list, Environment.GetFolderPath(Environment.SpecialFolder.Startup), Loc.T("startup.folder"), hklm: false);
        ReadFolder(list, Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), Loc.T("startup.folder.all"), hklm: true);
        ReadTasks(list);
        ReadPackaged(list);
        ReadServices(list, servicesOff);
        return list;
    }

    // ---------- Applications du Store (MSIX) : même liste que le Gestionnaire des tâches ----------

    private const string PackagedRoot = @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\SystemAppData";

    /// <summary>State : 0 désactivée par défaut, 1 désactivée par l'utilisateur, 2 activée, 3 désactivée par stratégie, 4 activée par stratégie.</summary>
    private static void ReadPackaged(List<StartupApp> list)
    {
        try
        {
            using var root = Registry.CurrentUser.OpenSubKey(PackagedRoot);
            if (root == null) return;
            foreach (string pfn in root.GetSubKeyNames())
            {
                try
                {
                    using var pkg = root.OpenSubKey(pfn);
                    if (pkg == null) continue;
                    var tasks = new List<(string Id, int State)>();
                    foreach (string id in pkg.GetSubKeyNames())
                    {
                        using var task = pkg.OpenSubKey(id);
                        if (task?.GetValue("State") is int state) tasks.Add((id, state));
                    }
                    foreach (var (id, state) in tasks)
                        list.Add(new StartupApp
                        {
                            Name = PackageDisplayName(pfn, id, tasks.Count > 1), Command = pfn, Location = Loc.T("startup.package"), Kind = "package",
                            Enabled = state == 2 || state == 4, NeedsAdmin = false, PackageKey = pfn + "\\" + id,
                        });
                }
                catch { /* unreadable entry: the others are still listed */ }
            }
        }
        catch { }
    }

    /// <summary>« Microsoft.WindowsTerminal_8wekyb3d8bbwe » devient « Windows Terminal » ; « – Id » s'ajoute si le paquet a plusieurs tâches.</summary>
    internal static string PackageDisplayName(string packageFamily, string taskId, bool several)
    {
        string name = packageFamily.Contains('_') ? packageFamily[..packageFamily.IndexOf('_')] : packageFamily;
        var parts = name.Split('.', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length > 1)
        {
            // « LocalSend.App » : le dernier mot est trop générique, le précédent est le vrai nom.
            string last = parts[^1];
            bool generic = last is "App" or "Application" or "Desktop" or "Client" or "Windows";
            name = generic ? parts[^2] : last;
        }
        name = Regex.Replace(name, "(?<=[a-z])(?=[A-Z])", " ");
        return several ? $"{name} – {taskId}" : name;
    }

    // ---------- Services Windows en démarrage automatique (hors Windows lui-même) ----------

    private const int ServiceWin32 = 0x30, ServiceUser = 0xC0, StartAuto = 2, StartManual = 3;

    private static void ReadServices(List<StartupApp> list, ICollection<string>? servicesOff)
    {
        try
        {
            using var root = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services");
            if (root == null) return;
            string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            foreach (string name in root.GetSubKeyNames())
            {
                try
                {
                    using var k = root.OpenSubKey(name);
                    if (k == null) continue;
                    if (k.GetValue("Type") is not int type || (type & ServiceWin32) == 0 || (type & ServiceUser) != 0) continue;
                    if (k.GetValue("Start") is not int start) continue;
                    bool remembered = servicesOff?.Contains(name, StringComparer.OrdinalIgnoreCase) == true;
                    if (start != StartAuto && !remembered) continue;
                    string image = k.GetValue("ImagePath")?.ToString() ?? "";
                    if (IsWindowsOwned(image, win)) continue;
                    string display = k.GetValue("DisplayName")?.ToString() ?? name;
                    if (display.StartsWith('@'))
                    {
                        var sb = new System.Text.StringBuilder(512);
                        display = Native.NativeMethods.SHLoadIndirectString(display, sb, (uint)sb.Capacity, IntPtr.Zero) == 0 ? sb.ToString() : name;
                    }
                    list.Add(new StartupApp
                    {
                        Name = display, Command = image, Location = Loc.T("startup.service"), Kind = "service",
                        Enabled = start == StartAuto, NeedsAdmin = true, ServiceName = name,
                    });
                }
                catch { /* unreadable entry: the others are still listed */ }
            }
        }
        catch { }
        // Deux services peuvent porter le même nom affiché (« Gaming Services ») : on ajoute alors leur nom technique.
        var services = list.Where(a => a.ServiceName.Length > 0).ToList();
        foreach (var dup in services.GroupBy(a => a.Name, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).SelectMany(g => g))
            dup.Name = $"{dup.Name} ({dup.ServiceName})";
    }

    /// <summary>Vrai pour les services fournis par Windows (dossier Windows, Windows Defender) : ils n'ont rien à faire dans cette liste.</summary>
    internal static bool IsWindowsOwned(string imagePath, string windowsDir)
    {
        string p = Environment.ExpandEnvironmentVariables(imagePath.Trim().Trim('"')).Replace('/', '\\');
        if (p.StartsWith(@"\SystemRoot\", StringComparison.OrdinalIgnoreCase)) p = windowsDir + p[@"\SystemRoot".Length..];
        if (p.StartsWith(@"\??\")) p = p[4..];
        return p.StartsWith(windowsDir.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)
            || p.Contains(@"\Windows Defender\", StringComparison.OrdinalIgnoreCase);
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
            Name = CleanTaskName((string)task.Name), Command = command, Location = Loc.T("startup.task"), Kind = "task",
            Enabled = (bool)task.Enabled, NeedsAdmin = machine || (int)def.Principal.RunLevel == RunLevelHighest,
            TaskPath = (string)task.Path,
        });
    }

    /// <summary>« OneDrive Startup Task-S-1-5-21-… » devient « OneDrive Startup Task » (le SID de l'utilisateur ne sert à rien à l'écran).</summary>
    internal static string CleanTaskName(string name) => Regex.Replace(name, @"[-_ ]S-1-5-21(-\d+)+$", "").Trim();

    private static void ReadRun(List<StartupApp> list, RegistryKey hive, string path, string approved, string kind, string label, bool hklm)
    {
        try
        {
            using var key = hive.OpenSubKey(path);
            if (key == null) return;
            foreach (string name in key.GetValueNames())
                list.Add(new StartupApp
                {
                    Name = name, Command = key.GetValue(name)?.ToString() ?? "", Location = label, Kind = kind,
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
                    Name = name, Command = file, Location = label, Kind = hklm ? "folder.all" : "folder",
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
        if (Native.TestLock.BlocksSystem("Startup " + app.Name)) return "ACCESS_DENIED";
        if (app.TaskPath.Length > 0) return SetTaskEnabled(app, enabled);
        if (app.PackageKey.Length > 0) return SetPackageEnabled(app, enabled);
        if (app.ServiceName.Length > 0)
        {
            string? err = ServiceCatalog.SetStartType(app.ServiceName, enabled ? StartAuto : StartManual);
            if (err == null) app.Enabled = enabled;
            return err;
        }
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

    private static string? SetPackageEnabled(StartupApp app, bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(PackagedRoot + "\\" + app.PackageKey, writable: true);
            if (key == null) return "ACCESS_DENIED";
            key.SetValue("State", enabled ? 2 : 1, RegistryValueKind.DWord);
            app.Enabled = enabled;
            return null;
        }
        catch (UnauthorizedAccessException) { return "ACCESS_DENIED"; }
        catch (System.Security.SecurityException) { return "ACCESS_DENIED"; }
        catch (Exception ex) { return ex.Message; }
    }
}

/// <summary>Liste de démarrage sans fenêtre, pour vérifier l'exe publié : <c>Terminus.exe --list-startup --out liste.txt</c>.</summary>
internal static class StartupCli
{
    public static int Run(string[] args)
    {
        int o = Array.IndexOf(args, "--out");
        string outFile = o >= 0 && o + 1 < args.Length ? args[o + 1] : Path.Combine(Path.GetTempPath(), "terminus-startup.txt");
        try
        {
            Loc.Load("en");
            var lines = new List<string>();
            foreach (var a in StartupManager.GetAll())
                lines.Add($"{a.Location} | {a.Kind} | {a.Name} | {(a.Enabled ? "on" : "off")} | admin={a.NeedsAdmin} | {a.Command}");
            File.WriteAllLines(outFile, lines);
            return 0;
        }
        catch (Exception ex) { try { File.WriteAllText(outFile, "error: " + ex); } catch { } return 1; }
    }
}
