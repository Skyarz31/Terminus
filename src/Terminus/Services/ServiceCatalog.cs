using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;
using Terminus.Native;

namespace Terminus.Services;

public sealed record ServiceEntry(string Name, string DisplayName, int Pid, uint State, string Description);

/// <summary>Liste des services Windows avec le PID du processus qui les héberge (utile pour les svchost).</summary>
public static class ServiceCatalog
{
    private static readonly Dictionary<string, string> DescriptionCache = new(StringComparer.OrdinalIgnoreCase);

    public static List<ServiceEntry> GetAll()
    {
        var result = new List<ServiceEntry>();
        IntPtr scm = NativeMethods.OpenSCManager(null, null, NativeMethods.SC_MANAGER_ENUMERATE_SERVICE);
        if (scm == IntPtr.Zero) return result;
        try
        {
            uint resume = 0, needed, count;
            IntPtr buf = IntPtr.Zero;
            uint size = 0;
            // 1er appel pour connaître la taille, 2e pour lire.
            NativeMethods.EnumServicesStatusEx(scm, 0, 0x30, 3, IntPtr.Zero, 0, out needed, out count, ref resume, null);
            size = needed + 4096;
            buf = Marshal.AllocHGlobal((int)size);
            try
            {
                resume = 0;
                if (!NativeMethods.EnumServicesStatusEx(scm, 0, 0x30, 3, buf, size, out needed, out count, ref resume, null))
                    return result;
                int stride = Marshal.SizeOf<NativeMethods.ENUM_SERVICE_STATUS_PROCESS>();
                for (int i = 0; i < count; i++)
                {
                    var e = Marshal.PtrToStructure<NativeMethods.ENUM_SERVICE_STATUS_PROCESS>(buf + i * stride);
                    string name = Marshal.PtrToStringUni(e.lpServiceName) ?? "";
                    string display = Marshal.PtrToStringUni(e.lpDisplayName) ?? name;
                    result.Add(new ServiceEntry(name, display, (int)e.ServiceStatusProcess.dwProcessId,
                        e.ServiceStatusProcess.dwCurrentState, GetDescription(name)));
                }
            }
            finally { Marshal.FreeHGlobal(buf); }
        }
        catch { }
        finally { NativeMethods.CloseServiceHandle(scm); }
        return result;
    }

    /// <summary>Description lue dans le registre ; les textes « @dll,-123 » sont résolus via SHLoadIndirectString.</summary>
    public static string GetDescription(string serviceName)
    {
        lock (DescriptionCache)
        {
            if (DescriptionCache.TryGetValue(serviceName, out var cached)) return cached;
            string text = "";
            try
            {
                using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + serviceName);
                text = key?.GetValue("Description") as string ?? "";
                if (text.StartsWith("@"))
                {
                    var sb = new StringBuilder(1024);
                    text = NativeMethods.SHLoadIndirectString(text, sb, (uint)sb.Capacity, IntPtr.Zero) == 0 ? sb.ToString() : "";
                }
            }
            catch { }
            DescriptionCache[serviceName] = text;
            return text;
        }
    }

    /// <summary>Type de démarrage lu dans le registre : 2 auto, 3 manuel, 4 désactivé (+ « différé »).</summary>
    public static (int Start, bool Delayed) GetStartType(string serviceName)
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + serviceName);
            int start = Convert.ToInt32(key?.GetValue("Start") ?? 3);
            bool delayed = Convert.ToInt32(key?.GetValue("DelayedAutostart") ?? 0) == 1;
            return (start, delayed);
        }
        catch { return (3, false); }
    }

    /// <summary>Change le type de démarrage (2 auto, 3 manuel, 4 désactivé). Droits administrateur requis.</summary>
    public static string? SetStartType(string serviceName, int start)
    {
        if (TestLock.BlocksSystem("SetStartType " + serviceName)) return "ACCESS_DENIED";
        IntPtr scm = NativeMethods.OpenSCManager(null, null, NativeMethods.SC_MANAGER_CONNECT);
        if (scm == IntPtr.Zero) return "ACCESS_DENIED";
        try
        {
            IntPtr svc = NativeMethods.OpenService(scm, serviceName, NativeMethods.SERVICE_CHANGE_CONFIG);
            if (svc == IntPtr.Zero) return Marshal.GetLastWin32Error() == 5 ? "ACCESS_DENIED" : Loc.T("svc.openfailed");
            try
            {
                bool ok = NativeMethods.ChangeServiceConfig(svc, NativeMethods.SERVICE_NO_CHANGE, (uint)start,
                    NativeMethods.SERVICE_NO_CHANGE, null, null, IntPtr.Zero, null, null, null, null);
                if (ok) return null;
                return Marshal.GetLastWin32Error() == 5 ? "ACCESS_DENIED" : Loc.T("svc.changefailed");
            }
            finally { NativeMethods.CloseServiceHandle(svc); }
        }
        finally { NativeMethods.CloseServiceHandle(scm); }
    }
}
