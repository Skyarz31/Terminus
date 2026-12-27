using System;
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
        if (Same(exe, installed) || Same(exe, declined) || Same(exe, Path.Combine(DefaultFolder, Updater.AssetName))) return false;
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
        string target = Path.Combine(folder, Updater.AssetName);
        if (Same(Path.GetFullPath(sourceExe), target)) return target;

        Directory.CreateDirectory(folder);
        // Complete copy first, then the final name: an interrupted copy never leaves a broken Terminus.exe.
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

    /// <summary>Starts the installed copy, which waits for this process to end before taking the single-instance lock.</summary>
    public static void Start(string exe) =>
        Process.Start(new ProcessStartInfo(exe, $"--wait-pid {Environment.ProcessId} --show") { UseShellExecute = false });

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
