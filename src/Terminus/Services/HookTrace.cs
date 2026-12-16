using System;
using System.IO;
using Terminus.Core;

namespace Terminus.Services;

/// <summary>
/// Petite trace locale du raccourci global (%LocalAppData%\Terminus\hook-trace.txt) : où le clic est tombé, ce qui a été reconnu, en combien de temps.
/// Sert à comprendre pourquoi un clic n'a rien donné. Rien ne quitte l'ordinateur ; le fichier est tronqué au-delà de 100 Ko.
/// </summary>
public static class HookTrace
{
    private static readonly object Gate = new();
    private const long MaxBytes = 100 * 1024;

    public static string FilePath => Path.Combine(AppSettings.DataFolder, "hook-trace.txt");

    public static void Write(string line)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(AppSettings.DataFolder);
                if (File.Exists(FilePath) && new FileInfo(FilePath).Length > MaxBytes) File.Delete(FilePath);
                File.AppendAllText(FilePath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} | {line}{Environment.NewLine}");
            }
        }
        catch { /* une trace ne doit jamais gêner le raccourci */ }
    }
}
