using System;
using System.Management;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Terminus.Native;

namespace Terminus.Services;

/// <summary>Détails coûteux d'un processus, lus à la demande (panneau de détails, fenêtre d'infos).</summary>
public sealed record ProcessDetails(string CommandLine, string User, string Integrity, bool Elevated);

public static class ProcessDetailsReader
{
    private const int TokenUser = 1, TokenElevation = 20, TokenIntegrityLevel = 25;
    private const uint TOKEN_QUERY = 0x8;

    public static ProcessDetails Read(int pid)
    {
        string user = "—", integrity = "—";
        bool elevated = false;

        IntPtr h = NativeMethods.OpenProcess(NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION, false, (uint)pid);
        if (h != IntPtr.Zero)
        {
            try
            {
                if (NativeMethods.OpenProcessToken(h, TOKEN_QUERY, out IntPtr token))
                {
                    try
                    {
                        user = ReadUser(token) ?? user;
                        integrity = ReadIntegrity(token) ?? integrity;
                        elevated = ReadElevated(token);
                    }
                    finally { NativeMethods.CloseHandle(token); }
                }
            }
            finally { NativeMethods.CloseHandle(h); }
        }
        return new ProcessDetails(ReadCommandLine(pid), user, integrity, elevated);
    }

    private static byte[]? GetToken(IntPtr token, int infoClass)
    {
        NativeMethods.GetTokenInformation(token, infoClass, IntPtr.Zero, 0, out int needed);
        if (needed <= 0) return null;
        IntPtr buf = Marshal.AllocHGlobal(needed);
        try
        {
            if (!NativeMethods.GetTokenInformation(token, infoClass, buf, needed, out _)) return null;
            var bytes = new byte[needed];
            Marshal.Copy(buf, bytes, 0, needed);
            return bytes;
        }
        finally { Marshal.FreeHGlobal(buf); }
    }

    /// <summary>Lit un SID situé dans un buffer de jeton (le pointeur du SID est le premier champ).</summary>
    private static SecurityIdentifier? ReadSid(IntPtr token, int infoClass)
    {
        NativeMethods.GetTokenInformation(token, infoClass, IntPtr.Zero, 0, out int needed);
        if (needed <= 0) return null;
        IntPtr buf = Marshal.AllocHGlobal(needed);
        try
        {
            if (!NativeMethods.GetTokenInformation(token, infoClass, buf, needed, out _)) return null;
            return new SecurityIdentifier(Marshal.ReadIntPtr(buf));
        }
        finally { Marshal.FreeHGlobal(buf); }
    }

    private static string? ReadUser(IntPtr token)
    {
        try
        {
            var sid = ReadSid(token, TokenUser);
            if (sid == null) return null;
            try { return sid.Translate(typeof(NTAccount)).Value; } catch { return sid.Value; }
        }
        catch { return null; }
    }

    private static string? ReadIntegrity(IntPtr token)
    {
        try
        {
            var sid = ReadSid(token, TokenIntegrityLevel);
            if (sid == null) return null;
            int rid = int.Parse(sid.Value[(sid.Value.LastIndexOf('-') + 1)..]);
            return rid switch
            {
                < 0x1000 => Loc.T("integrity.untrusted"),
                < 0x2000 => Loc.T("integrity.low"),
                < 0x3000 => Loc.T("integrity.medium"),
                < 0x4000 => Loc.T("integrity.high"),
                _ => Loc.T("integrity.system"),
            };
        }
        catch { return null; }
    }

    private static bool ReadElevated(IntPtr token)
    {
        var data = GetToken(token, TokenElevation);
        return data != null && data.Length >= 4 && BitConverter.ToInt32(data, 0) != 0;
    }

    private static string ReadCommandLine(int pid)
    {
        try
        {
            using var searcher = new ManagementObjectSearcher($"SELECT CommandLine FROM Win32_Process WHERE ProcessId = {pid}");
            foreach (ManagementBaseObject obj in searcher.Get())
                return obj["CommandLine"] as string ?? "";
        }
        catch { }
        return "";
    }
}
