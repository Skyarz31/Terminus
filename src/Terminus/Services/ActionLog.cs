using System;
using System.Diagnostics;
using System.IO;
using Terminus.Core;

namespace Terminus.Services;

/// <summary>Journal local des actions : %LocalAppData%\Terminus\log.txt (date, nom, PID, résultat).</summary>
public static class ActionLog
{
    private static readonly object Gate = new();
    private const long MaxBytes = 2 * 1024 * 1024;

    public static string FilePath => Path.Combine(AppSettings.DataFolder, "log.txt");

    public static void Write(string action, string processName, int pid, string result)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(AppSettings.DataFolder);
                // Rotation simple : on repart d'un fichier vide quand il devient trop gros.
                if (File.Exists(FilePath) && new FileInfo(FilePath).Length > MaxBytes)
                    File.Move(FilePath, FilePath + ".old", overwrite: true);
                File.AppendAllText(FilePath,
                    $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} | {action} | {processName} | PID {pid} | {result}{Environment.NewLine}");
            }
        }
        catch { /* le journal ne doit jamais empêcher une action */ }
    }

    public static void Open()
    {
        try
        {
            Directory.CreateDirectory(AppSettings.DataFolder);
            if (!File.Exists(FilePath)) File.WriteAllText(FilePath, "");
            Process.Start(new ProcessStartInfo(FilePath) { UseShellExecute = true });
        }
        catch { }
    }

    public static void Clear()
    {
        try { lock (Gate) File.WriteAllText(FilePath, ""); } catch { }
    }
}
