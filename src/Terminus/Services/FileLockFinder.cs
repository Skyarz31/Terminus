using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace Terminus.Services;

public sealed record LockingProcess(int Pid, string AppName, string ServiceName, bool IsService);

/// <summary>« Qui utilise ce fichier ? » avec l'API Windows Restart Manager.</summary>
public static class FileLockFinder
{
    [StructLayout(LayoutKind.Sequential)]
    private struct RM_UNIQUE_PROCESS
    {
        public int dwProcessId;
        public System.Runtime.InteropServices.ComTypes.FILETIME ProcessStartTime;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct RM_PROCESS_INFO
    {
        public RM_UNIQUE_PROCESS Process;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string strAppName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string strServiceShortName;
        public int ApplicationType;
        public uint AppStatus;
        public uint TSSessionId;
        [MarshalAs(UnmanagedType.Bool)] public bool bRestartable;
    }

    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    private static extern int RmStartSession(out uint session, int flags, StringBuilder key);
    [DllImport("rstrtmgr.dll")]
    private static extern int RmEndSession(uint session);
    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    private static extern int RmRegisterResources(uint session, uint nFiles, string[] files, uint nApps, RM_UNIQUE_PROCESS[]? apps, uint nServices, string[]? services);
    [DllImport("rstrtmgr.dll")]
    private static extern int RmGetList(uint session, out uint needed, ref uint count, [In, Out] RM_PROCESS_INFO[]? info, ref uint reboot);

    private const int ERROR_MORE_DATA = 234;
    private const int MaxFiles = 3000;

    /// <summary>Retourne les processus qui verrouillent le fichier ou (récursivement) le dossier.</summary>
    public static List<LockingProcess> Find(string path)
    {
        var files = new List<string>();
        if (Directory.Exists(path))
        {
            try
            {
                var opts = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
                foreach (var f in Directory.EnumerateFiles(path, "*", opts))
                {
                    files.Add(f);
                    if (files.Count >= MaxFiles) break;
                }
            }
            catch { }
        }
        else if (File.Exists(path)) files.Add(path);
        else throw new FileNotFoundException(null, path);
        if (files.Count == 0) return new List<LockingProcess>();

        var key = new StringBuilder(33);
        int started = RmStartSession(out uint session, 0, key);
        if (started != 0) throw new System.ComponentModel.Win32Exception(started); // never "nobody uses it" when Windows did not answer
        var result = new Dictionary<int, LockingProcess>();
        try
        {
            // Par paquets : l'API a une limite pratique sur le nombre de ressources par session.
            foreach (var chunk in files.Chunk(500))
            {
                if (RmRegisterResources(session, (uint)chunk.Length, chunk, 0, null, 0, null) != 0) continue;
                uint needed = 0, count = 0, reboot = 0;
                int r = RmGetList(session, out needed, ref count, null, ref reboot);
                if (r == ERROR_MORE_DATA && needed > 0)
                {
                    var info = new RM_PROCESS_INFO[needed];
                    count = needed;
                    if (RmGetList(session, out needed, ref count, info, ref reboot) == 0)
                        for (int i = 0; i < count; i++)
                        {
                            int pid = info[i].Process.dwProcessId;
                            result[pid] = new LockingProcess(pid, info[i].strAppName, info[i].strServiceShortName,
                                info[i].ApplicationType == 3 /* RmService */);
                        }
                }
            }
        }
        finally { RmEndSession(session); }
        return result.Values.ToList();
    }
}
