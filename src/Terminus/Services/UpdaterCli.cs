using System;
using System.IO;
using System.Linq;
using System.Threading;

namespace Terminus.Services;

/// <summary>Installation sans fenêtre, pour scripts et tests : <c>Terminus.exe --install-version 1.7.0 [--no-restart] [--out resultat.txt]</c>.</summary>
internal static class UpdaterCli
{
    public static int Run(string wanted, string[] args)
    {
        string? outFile = null;
        int o = Array.IndexOf(args, "--out"); if (o >= 0 && o + 1 < args.Length) outFile = args[o + 1];
        bool restart = Array.IndexOf(args, "--no-restart") < 0;
        string result;
        int code = 0;
        try
        {
            string exe = Environment.ProcessPath!;
            var updater = new Updater();
            var releases = updater.ListReleasesAsync().GetAwaiter().GetResult();
            var r = releases.FirstOrDefault(x => x.Version.ToString() == wanted.TrimStart('v'))
                ?? throw new InvalidOperationException($"version {wanted} not found");
            if (!Updater.CanWriteNextTo(exe)) throw new InvalidOperationException("cannot write next to the exe");
            string file = updater.DownloadAsync(r, exe, null, CancellationToken.None).GetAwaiter().GetResult();
            Updater.Install(file, exe);
            result = $"installed {r.Version} ({r.AssetSize} bytes)";
            if (restart) Updater.Relaunch(exe);
        }
        catch (Exception ex) { result = "error: " + ex.Message; code = 1; }
        try { if (outFile != null) File.WriteAllText(outFile, result); } catch { }
        return code;
    }
}
