using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using Terminus.Core;
using Terminus.Native;

namespace Terminus.Services;

public enum ActionResult { Success, AccessDenied, NotFound, IdentityChanged, Protected, StillRunning, Failed }

public sealed record ActionOutcome(ProcessIdentity Target, ActionResult Result, string Detail = "")
{
    public bool Ok => Result == ActionResult.Success;
}

/// <summary>
/// Actions sur les processus avec les API Windows uniquement (jamais taskkill.exe ni taskmgr.exe).
/// Chaque action rouvre le processus, revérifie nom + heure de démarrage, et agit sur CE handle :
/// le PID ne peut donc plus être réutilisé entre la vérification et l'action.
/// </summary>
public static class ProcessActions
{
    private const uint ERROR_ACCESS_DENIED = 5;

    /// <summary>Ouvre le processus et vérifie que c'est toujours celui qu'on a montré à l'utilisateur.</summary>
    private static IntPtr OpenVerified(ProcessIdentity id, uint access, out ActionResult error)
    {
        error = ActionResult.Success;
        IntPtr h = NativeMethods.OpenProcess(access | NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION, false, (uint)id.Pid);
        if (h == IntPtr.Zero)
        {
            error = Marshal.GetLastWin32Error() == ERROR_ACCESS_DENIED ? ActionResult.AccessDenied : ActionResult.NotFound;
            return IntPtr.Zero;
        }

        var sb = new StringBuilder(1024);
        uint size = (uint)sb.Capacity;
        string currentName = NativeMethods.QueryFullProcessImageName(h, 0, sb, ref size)
            ? System.IO.Path.GetFileName(sb.ToString()) : id.Name;
        DateTime currentStart = NativeMethods.GetProcessTimes(h, out var c, out _, out _, out _) ? c.ToUtc() : default;

        // Un PID réutilisé par un autre programme : on refuse d'y toucher.
        if (!id.Matches(currentName, currentStart))
        {
            NativeMethods.CloseHandle(h);
            error = ActionResult.IdentityChanged;
            return IntPtr.Zero;
        }
        return h;
    }

    private static bool IsProtectedLive(ProcessIdentity id, IntPtr handle)
    {
        NativeMethods.IsProcessCritical(handle, out bool critical);
        var sb = new StringBuilder(1024);
        uint size = (uint)sb.Capacity;
        string path = NativeMethods.QueryFullProcessImageName(handle, 0, sb, ref size) ? sb.ToString() : "";
        return ProtectedProcesses.IsProtected(id.Name, id.Pid, critical, path: path);
    }

    private static ActionOutcome Log(string action, ActionOutcome o)
    {
        ActionLog.Write(action, o.Target.Name, o.Target.Pid, o.Ok ? "OK" : o.Result + (o.Detail.Length > 0 ? " " + o.Detail : ""));
        return o;
    }

    /// <summary>Arrêt forcé immédiat (TerminateProcess).</summary>
    public static ActionOutcome Terminate(ProcessIdentity id)
    {
        IntPtr h = OpenVerified(id, NativeMethods.PROCESS_TERMINATE, out var err);
        if (h == IntPtr.Zero) return Log("Arrêt forcé", new ActionOutcome(id, err));
        try
        {
            if (IsProtectedLive(id, h)) return Log("Arrêt forcé", new ActionOutcome(id, ActionResult.Protected));
            bool ok = NativeMethods.TerminateProcess(h, 1);
            return Log("Arrêt forcé", ok ? new ActionOutcome(id, ActionResult.Success)
                : new ActionOutcome(id, Marshal.GetLastWin32Error() == ERROR_ACCESS_DENIED ? ActionResult.AccessDenied : ActionResult.Failed));
        }
        finally { NativeMethods.CloseHandle(h); }
    }

    /// <summary>
    /// Fermeture propre : WM_CLOSE sur les fenêtres du processus puis attente.
    /// Retourne StillRunning si le processus n'a pas quitté dans le délai (l'appelant propose alors l'arrêt forcé).
    /// </summary>
    public static ActionOutcome CloseGracefully(ProcessIdentity id, int waitMs = 3000)
    {
        IntPtr h = OpenVerified(id, NativeMethods.SYNCHRONIZE, out var err);
        if (h == IntPtr.Zero) return Log("Fermeture propre", new ActionOutcome(id, err));
        try
        {
            if (IsProtectedLive(id, h)) return Log("Fermeture propre", new ActionOutcome(id, ActionResult.Protected));
            foreach (var w in WindowService.GetWindowsOfProcess(id.Pid))
                NativeMethods.PostMessage(w, NativeMethods.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
            bool exited = NativeMethods.WaitForSingleObject(h, (uint)waitMs) == NativeMethods.WAIT_OBJECT_0;
            return Log("Fermeture propre", new ActionOutcome(id, exited ? ActionResult.Success : ActionResult.StillRunning));
        }
        finally { NativeMethods.CloseHandle(h); }
    }

    /// <summary>Tous les descendants d'un processus (enfants, petits-enfants...), parent exclu.</summary>
    public static List<ProcessSample> GetDescendants(ProcessSample root, IReadOnlyList<ProcessSample> all)
    {
        var result = new List<ProcessSample>();
        var queue = new Queue<ProcessSample>();
        var seen = new HashSet<int> { root.Pid };
        queue.Enqueue(root);
        while (queue.Count > 0)
        {
            var parent = queue.Dequeue();
            foreach (var child in all)
            {
                if (child.ParentPid != parent.Pid || seen.Contains(child.Pid)) continue;
                // Le PID parent peut avoir été réutilisé : un enfant ne peut pas être plus ancien que son parent.
                if (parent.StartTimeUtc != default && child.StartTimeUtc != default && child.StartTimeUtc < parent.StartTimeUtc) continue;
                seen.Add(child.Pid);
                result.Add(child);
                queue.Enqueue(child);
            }
        }
        return result;
    }

    // ---------- Priorité et mode efficacité ----------

    private static uint ToWinPriority(PriorityLevel p) => p switch
    {
        PriorityLevel.Idle => NativeMethods.IDLE_PRIORITY_CLASS,
        PriorityLevel.BelowNormal => NativeMethods.BELOW_NORMAL_PRIORITY_CLASS,
        PriorityLevel.Normal => NativeMethods.NORMAL_PRIORITY_CLASS,
        PriorityLevel.AboveNormal => NativeMethods.ABOVE_NORMAL_PRIORITY_CLASS,
        PriorityLevel.High => NativeMethods.HIGH_PRIORITY_CLASS,
        _ => 0,
    };

    public static PriorityLevel GetPriority(int pid)
    {
        IntPtr h = NativeMethods.OpenProcess(NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION, false, (uint)pid);
        if (h == IntPtr.Zero) return PriorityLevel.Unchanged;
        try
        {
            return NativeMethods.GetPriorityClass(h) switch
            {
                NativeMethods.IDLE_PRIORITY_CLASS => PriorityLevel.Idle,
                NativeMethods.BELOW_NORMAL_PRIORITY_CLASS => PriorityLevel.BelowNormal,
                NativeMethods.NORMAL_PRIORITY_CLASS => PriorityLevel.Normal,
                NativeMethods.ABOVE_NORMAL_PRIORITY_CLASS => PriorityLevel.AboveNormal,
                NativeMethods.HIGH_PRIORITY_CLASS => PriorityLevel.High,
                _ => PriorityLevel.Unchanged,
            };
        }
        finally { NativeMethods.CloseHandle(h); }
    }


    /// <summary>Vrai si le mode efficacité (EcoQoS) est actif pour ce processus.</summary>
    public static bool IsEfficiencyMode(int pid)
    {
        IntPtr h = NativeMethods.OpenProcess(NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION, false, (uint)pid);
        if (h == IntPtr.Zero) return false;
        try
        {
            var state = new NativeMethods.PROCESS_POWER_THROTTLING_STATE { Version = 1 };
            return NativeMethods.GetProcessInformation(h, NativeMethods.ProcessPowerThrottling, ref state,
                (uint)Marshal.SizeOf<NativeMethods.PROCESS_POWER_THROTTLING_STATE>())
                && (state.ControlMask & 1) != 0 && (state.StateMask & 1) != 0;
        }
        finally { NativeMethods.CloseHandle(h); }
    }

    public static ActionOutcome SetPriority(ProcessIdentity id, PriorityLevel level, bool log = true)
    {
        uint cls = ToWinPriority(level);
        if (cls == 0) return new ActionOutcome(id, ActionResult.Failed);
        IntPtr h = OpenVerified(id, NativeMethods.PROCESS_SET_INFORMATION, out var err);
        if (h == IntPtr.Zero) return log ? Log("Priorité " + level, new ActionOutcome(id, err)) : new ActionOutcome(id, err);
        try
        {
            if (IsProtectedLive(id, h)) return new ActionOutcome(id, ActionResult.Protected);
            bool ok = NativeMethods.SetPriorityClass(h, cls);
            var o = new ActionOutcome(id, ok ? ActionResult.Success
                : Marshal.GetLastWin32Error() == ERROR_ACCESS_DENIED ? ActionResult.AccessDenied : ActionResult.Failed);
            return log ? Log("Priorité " + level, o) : o;
        }
        finally { NativeMethods.CloseHandle(h); }
    }

    /// <summary>
    /// Mode efficacité, comme le Gestionnaire des tâches : priorité « basse » + limitation de puissance (EcoQoS).
    /// </summary>
    public static ActionOutcome SetEfficiencyMode(ProcessIdentity id, bool enabled, bool log = true)
    {
        IntPtr h = OpenVerified(id, NativeMethods.PROCESS_SET_INFORMATION, out var err);
        if (h == IntPtr.Zero) return log ? Log("Mode efficacité", new ActionOutcome(id, err)) : new ActionOutcome(id, err);
        try
        {
            if (IsProtectedLive(id, h)) return new ActionOutcome(id, ActionResult.Protected);
            var state = new NativeMethods.PROCESS_POWER_THROTTLING_STATE
            {
                Version = 1,
                ControlMask = 1,                // PROCESS_POWER_THROTTLING_EXECUTION_SPEED
                StateMask = enabled ? 1u : 0u,
            };
            bool ok1 = NativeMethods.SetProcessInformation(h, NativeMethods.ProcessPowerThrottling, ref state,
                (uint)Marshal.SizeOf<NativeMethods.PROCESS_POWER_THROTTLING_STATE>());
            bool ok2 = NativeMethods.SetPriorityClass(h, enabled ? NativeMethods.IDLE_PRIORITY_CLASS : NativeMethods.NORMAL_PRIORITY_CLASS);
            var o = new ActionOutcome(id, ok1 || ok2 ? ActionResult.Success
                : Marshal.GetLastWin32Error() == ERROR_ACCESS_DENIED ? ActionResult.AccessDenied : ActionResult.Failed);
            return log ? Log(enabled ? "Mode efficacité activé" : "Mode efficacité désactivé", o) : o;
        }
        finally { NativeMethods.CloseHandle(h); }
    }
}

/// <summary>Élévation UAC : toujours à la demande de l'utilisateur, jamais silencieuse.</summary>
public static class ElevationHelper
{
    public static bool IsElevated
    {
        get
        {
            using var identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }
    }

    /// <summary>Relance Terminus via l'invite UAC de Windows. Retourne faux si l'utilisateur refuse.</summary>
    public static bool RelaunchAsAdmin()
    {
        try
        {
            string exe = Environment.ProcessPath ?? "";
            var psi = new System.Diagnostics.ProcessStartInfo(exe) { UseShellExecute = true, Verb = "runas", Arguments = "--elevated" };
            System.Diagnostics.Process.Start(psi);
            return true;
        }
        catch { return false; } // UAC refusée ou annulée
    }
}
