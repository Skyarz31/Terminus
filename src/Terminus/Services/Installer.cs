using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Terminus.Core;

namespace Terminus.Services;

/// <summary>
/// First launch from a download: Terminus offers to copy itself into a lasting folder, so that emptying Downloads does not delete it.
/// The folder belongs to the user: no administrator rights. Nothing is copied without a click, and the downloaded file is left alone.
/// </summary>
public static class Installer
{
    /// <summary>Name of the installed exe. Not "Terminus.exe": in a folder named Terminus, Discord takes it for the game "Terminus: Zombie Survivors" (terminus/terminus.exe in its list).
    /// The published file keeps <see cref="Updater.AssetName"/>, the name every older version looks for.</summary>
    public const string InstalledName = "TerminusTaskManager.exe";

    /// <summary>C:\Users\(you)\AppData\Local\Programs\Terminus: where Windows expects the programs of one user.</summary>
    public static string DefaultFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Terminus");

    /// <summary>True when the running exe should offer to install itself.</summary>
    public static bool ShouldOffer(AppSettings s)
    {
        string? exe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe)) return false;
        // A developer build is an exe with its .dll files next to it: copying the exe alone would not work.
        if (File.Exists(Path.ChangeExtension(exe, ".dll"))) return false;
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return ShouldOffer(exe, s.InstalledExe, s.InstallDeclinedFor, !s.FirstRunDone, new[] { Path.Combine(profile, "Downloads"), Path.GetTempPath() });
    }

    /// <summary>On the first run, and whenever the exe sits in a folder that gets emptied; never again for a place the user chose to keep.</summary>
    internal static bool ShouldOffer(string exe, string installed, string declined, bool firstRun, string[] volatileFolders)
    {
        if (Same(exe, installed) || Same(exe, declined) || Same(exe, Path.Combine(DefaultFolder, InstalledName))) return false;
        if (firstRun) return true;
        foreach (string folder in volatileFolders)
            if (exe.StartsWith(Path.TrimEndingDirectorySeparator(folder) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    private static bool Same(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);

    /// <summary>Copies the exe into <paramref name="folder"/> (created if needed) and returns the new path. Throws when it cannot.</summary>
    public static string CopyTo(string sourceExe, string folder)
    {
        folder = Environment.ExpandEnvironmentVariables(folder.Trim().Trim('"'));
        if (!Path.IsPathFullyQualified(folder)) throw new DirectoryNotFoundException(folder);
        folder = Path.GetFullPath(folder);
        string target = Path.Combine(folder, InstalledName);
        if (Same(Path.GetFullPath(sourceExe), target)) return target;

        Directory.CreateDirectory(folder);
        // Complete copy first, then the final name: an interrupted copy never leaves a broken exe.
        string tmp = target + ".download";
        try
        {
            using (var src = new FileStream(sourceExe, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var dst = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
                src.CopyTo(dst);
            File.Move(tmp, target, overwrite: true);
        }
        catch { try { File.Delete(tmp); } catch { } throw; }
        return target;
    }

    /// <summary>Copy, Start menu shortcut, startup entry. The caller then starts the returned exe.</summary>
    public static string Install(string folder)
    {
        string source = Environment.ProcessPath!;
        string target = CopyTo(source, folder);
        CreateShortcut(target);
        StartupManager.MoveLaunchAtLogin(source, target);
        ActionLog.Write("Installation", "Terminus", Environment.ProcessId, target);
        return target;
    }

    /// <summary>True for a copy installed by 0.9.4 under the old name. A portable exe keeps the name its user gave it.</summary>
    internal static bool HasOldName(string exe, string installed) =>
        Path.GetFileName(exe).Equals(Updater.AssetName, StringComparison.OrdinalIgnoreCase)
        && (Same(exe, installed) || Same(exe, Path.Combine(DefaultFolder, Updater.AssetName)));

    /// <summary>
    /// Gives an installed copy its new name: copy, shortcut and startup entry, then the new exe starts with the same arguments.
    /// True when it was started: this process must then stop. On failure nothing is lost, the old name keeps working.
    /// </summary>
    public static bool Rename(AppSettings s, string[] args)
    {
        string? exe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe) || File.Exists(Path.ChangeExtension(exe, ".dll")) || !HasOldName(exe, s.InstalledExe)) return false;
        string before = s.InstalledExe;
        string? target = null;
        try
        {
            target = Install(Path.GetDirectoryName(exe)!);
            s.InstalledExe = target;
            s.ReplacedExe = exe;
            s.Save();
            Start(target, args);
            return true;
        }
        catch (Exception ex)
        {
            ActionLog.Write("Installation", "Terminus", Environment.ProcessId, ex.Message);
            if (target != null)
            {
                s.InstalledExe = before;
                s.ReplacedExe = "";
                s.Save();
                CreateShortcut(exe);
                StartupManager.MoveLaunchAtLogin(target, exe);
            }
            return false;
        }
    }

    /// <summary>Deletes the exe left under the old name, once the new one runs. Tried again at the next start if it is still in use.</summary>
    public static void CleanupReplaced(AppSettings s)
    {
        if (s.ReplacedExe.Length == 0 || Same(s.ReplacedExe, Environment.ProcessPath ?? "")) return;
        Updater.CleanupOld(s.ReplacedExe);
        try { File.Delete(s.ReplacedExe); }
        catch (DirectoryNotFoundException) { }
        catch { return; }
        s.ReplacedExe = "";
        s.Save();
    }

    /// <summary>Starts the installed copy, which waits for this process to end before taking the single-instance lock.</summary>
    public static void Start(string exe, params string[] args)
    {
        var info = new ProcessStartInfo(exe) { UseShellExecute = false };
        info.ArgumentList.Add("--wait-pid");
        info.ArgumentList.Add(Environment.ProcessId.ToString());
        foreach (string a in ForwardedArguments(args)) info.ArgumentList.Add(a);
        Process.Start(info);
    }

    /// <summary>The arguments without the "--wait-pid" of this process.</summary>
    internal static List<string> ForwardedArguments(string[] args)
    {
        var list = new List<string>();
        for (int i = 0; i < args.Length; i++)
            if (args[i] == "--wait-pid") i++; else list.Add(args[i]);
        return list;
    }

    /// <summary>Start menu shortcut. Without it Terminus still works: a failure is only logged.</summary>
    private static void CreateShortcut(string exe)
    {
        object? shell = null;
        try
        {
            var type = Type.GetTypeFromProgID("WScript.Shell");
            shell = type == null ? null : Activator.CreateInstance(type);
            if (shell == null) return;
            dynamic link = ((dynamic)shell).CreateShortcut(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Terminus.lnk"));
            link.TargetPath = exe;
            link.WorkingDirectory = Path.GetDirectoryName(exe);
            link.Save();
        }
        catch (Exception ex) { ActionLog.Write("Raccourci du menu Démarrer", "Terminus", Environment.ProcessId, ex.Message); }
        finally { if (shell != null) try { Marshal.ReleaseComObject(shell); } catch { } }
    }
}
