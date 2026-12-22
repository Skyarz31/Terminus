using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using Terminus.Native;

namespace Terminus.Services;

public sealed record ConnectionInfo(
    string Protocol, string LocalAddress, int LocalPort, string RemoteAddress, int RemotePort, string State, int Pid)
{
    /// <summary>Windows TCP state (2 = listening, 5 = established, 11 = just closed); 0 for UDP. Never compare the translated text.</summary>
    public int StateCode { get; init; }
    /// <summary>A port waiting for others: a TCP listener, or any UDP socket (UDP has no state).</summary>
    public bool IsListening => StateCode == 2 || Protocol.StartsWith("UDP");

    public bool IsTcpIpv4 { get; init; }
    public uint RawLocalAddr { get; init; }
    public uint RawLocalPortNet { get; init; }
    public uint RawRemoteAddr { get; init; }
    public uint RawRemotePortNet { get; init; }
}

/// <summary>Connexions TCP/UDP avec le processus propriétaire (iphlpapi) et débit réseau global.</summary>
public static class NetworkService
{
    private const int AF_INET = 2, AF_INET6 = 23;
    private const int TCP_TABLE_OWNER_PID_ALL = 5;
    private const int UDP_TABLE_OWNER_PID = 1;


    public static List<ConnectionInfo> GetConnections()
    {
        var list = new List<ConnectionInfo>();
        ReadTcp(list, AF_INET);
        ReadTcp(list, AF_INET6);
        ReadUdp(list, AF_INET);
        ReadUdp(list, AF_INET6);
        return list;
    }

    private static uint CallTable(bool tcp, IntPtr buf, ref int size, int family) => tcp
        ? NativeMethods.GetExtendedTcpTable(buf, ref size, false, family, TCP_TABLE_OWNER_PID_ALL, 0)
        : NativeMethods.GetExtendedUdpTable(buf, ref size, false, family, UDP_TABLE_OWNER_PID, 0);

    private static IntPtr GetTable(bool tcp, int family, out int size)
    {
        size = 0;
        CallTable(tcp, IntPtr.Zero, ref size, family); // 1er appel : taille nécessaire
        for (int attempt = 0; attempt < 5 && size > 0; attempt++)
        {
            size += 1024; // la table peut grandir entre les deux appels
            IntPtr buf = Marshal.AllocHGlobal(size);
            if (CallTable(tcp, buf, ref size, family) == 0) return buf;
            Marshal.FreeHGlobal(buf);
        }
        return IntPtr.Zero;
    }

    private static int Port(int raw) => ((raw & 0xFF) << 8) | ((raw >> 8) & 0xFF);

    private static void ReadTcp(List<ConnectionInfo> list, int family)
    {
        IntPtr table = GetTable(true, family, out _);
        if (table == IntPtr.Zero) return;
        try
        {
            int n = Marshal.ReadInt32(table);
            int rowSize = family == AF_INET ? 24 : 56;
            for (int i = 0; i < n; i++)
            {
                IntPtr row = table + 4 + i * rowSize;
                if (family == AF_INET)
                {
                    int state = Marshal.ReadInt32(row, 0);
                    uint la = (uint)Marshal.ReadInt32(row, 4), lp = (uint)Marshal.ReadInt32(row, 8);
                    uint ra = (uint)Marshal.ReadInt32(row, 12), rp = (uint)Marshal.ReadInt32(row, 16);
                    int pid = Marshal.ReadInt32(row, 20);
                    list.Add(new ConnectionInfo("TCP", new IPAddress(la).ToString(), Port((int)lp),
                        new IPAddress(ra).ToString(), Port((int)rp), StateName(state), pid)
                    { StateCode = state, IsTcpIpv4 = true, RawLocalAddr = la, RawLocalPortNet = lp, RawRemoteAddr = ra, RawRemotePortNet = rp });
                }
                else
                {
                    int state = Marshal.ReadInt32(row, 48);
                    int pid = Marshal.ReadInt32(row, 52);
                    list.Add(new ConnectionInfo("TCP6", Ip6(row, 0), Port(Marshal.ReadInt32(row, 20)),
                        Ip6(row, 24), Port(Marshal.ReadInt32(row, 44)), StateName(state), pid) { StateCode = state });
                }
            }
        }
        finally { Marshal.FreeHGlobal(table); }
    }

    private static void ReadUdp(List<ConnectionInfo> list, int family)
    {
        IntPtr table = GetTable(false, family, out _);
        if (table == IntPtr.Zero) return;
        try
        {
            int n = Marshal.ReadInt32(table);
            int rowSize = family == AF_INET ? 12 : 28;
            for (int i = 0; i < n; i++)
            {
                IntPtr row = table + 4 + i * rowSize;
                if (family == AF_INET)
                    list.Add(new ConnectionInfo("UDP", new IPAddress((uint)Marshal.ReadInt32(row, 0)).ToString(),
                        Port(Marshal.ReadInt32(row, 4)), "*", 0, "", Marshal.ReadInt32(row, 8)));
                else
                    list.Add(new ConnectionInfo("UDP6", Ip6(row, 0), Port(Marshal.ReadInt32(row, 20)), "*", 0, "", Marshal.ReadInt32(row, 24)));
            }
        }
        finally { Marshal.FreeHGlobal(table); }
    }

    private static string Ip6(IntPtr row, int offset)
    {
        var bytes = new byte[16];
        Marshal.Copy(row + offset, bytes, 0, 16);
        return new IPAddress(bytes).ToString();
    }

    private static string StateName(int s) => s >= 1 && s <= 12 ? Loc.T("net.state." + s) : s.ToString();

    /// <summary>Nombre de connexions par PID (colonne « Réseau » de la liste des processus).</summary>
    public static Dictionary<int, int> CountByPid(List<ConnectionInfo> connections) =>
        connections.Where(c => c.Pid > 0).GroupBy(c => c.Pid).ToDictionary(g => g.Key, g => g.Count());

    /// <summary>
    /// Ferme une connexion TCP IPv4 (état « supprimée »). Windows exige les droits administrateur.
    /// Retourne null si OK, sinon un message d'erreur.
    /// </summary>
    public static string? CloseConnection(ConnectionInfo c)
    {
        if (!c.IsTcpIpv4) return Loc.T("net.cannotclose");
        IntPtr row = Marshal.AllocHGlobal(20);
        try
        {
            Marshal.WriteInt32(row, 0, 12); // MIB_TCP_STATE_DELETE_TCB
            Marshal.WriteInt32(row, 4, (int)c.RawLocalAddr);
            Marshal.WriteInt32(row, 8, (int)c.RawLocalPortNet);
            Marshal.WriteInt32(row, 12, (int)c.RawRemoteAddr);
            Marshal.WriteInt32(row, 16, (int)c.RawRemotePortNet);
            uint r = NativeMethods.SetTcpEntry(row);
            return r == 0 ? null : r == 5 ? "ACCESS_DENIED" : Loc.T("net.closefailed", r);
        }
        finally { Marshal.FreeHGlobal(row); }
    }

    // ----- Débit réseau global (somme des interfaces actives) -----
    private static long _lastBytes;
    private static long _lastTick;

    public static double GetTotalBytesPerSecond()
    {
        try
        {
            long total = 0;
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                var s = nic.GetIPv4Statistics();
                total += s.BytesReceived + s.BytesSent;
            }
            long now = Environment.TickCount64;
            double rate = 0;
            if (_lastTick != 0 && now > _lastTick && total >= _lastBytes) rate = (total - _lastBytes) * 1000.0 / (now - _lastTick);
            _lastBytes = total; _lastTick = now;
            return rate;
        }
        catch { return 0; }
    }
}
