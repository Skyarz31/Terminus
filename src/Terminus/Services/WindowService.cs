using System;
using System.Collections.Generic;
using System.Text;
using Terminus.Native;

namespace Terminus.Services;

/// <summary>Fenêtres visibles : sert à repérer les « applications » et à retrouver le PID sous le curseur.</summary>
internal static class WindowService
{
    private const string UwpFrameClass = "ApplicationFrameWindow";
    private const string UwpCoreClass = "Windows.UI.Core.CoreWindow";

    public static string GetClass(IntPtr hwnd)
    {
        var sb = new StringBuilder(256);
        return NativeMethods.GetClassName(hwnd, sb, sb.Capacity) > 0 ? sb.ToString() : "";
    }

    public static string GetTitle(IntPtr hwnd)
    {
        int len = NativeMethods.GetWindowTextLength(hwnd);
        if (len <= 0) return "";
        var sb = new StringBuilder(len + 1);
        NativeMethods.GetWindowText(hwnd, sb, sb.Capacity);
        return sb.ToString();
    }

    public static int GetPid(IntPtr hwnd)
    {
        NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid);
        return (int)pid;
    }

    private static bool IsCloaked(IntPtr hwnd) =>
        NativeMethods.DwmGetWindowAttribute(hwnd, NativeMethods.DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0;

    /// <summary>Une vraie fenêtre d'application : visible, avec titre, non masquée, pas une fenêtre d'outil.</summary>
    private static bool IsAppWindow(IntPtr hwnd, bool allowCloaked = false)
    {
        if (!NativeMethods.IsWindowVisible(hwnd)) return false;
        if (NativeMethods.GetWindow(hwnd, NativeMethods.GW_OWNER) != IntPtr.Zero) return false;
        long ex = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
        if ((ex & NativeMethods.WS_EX_TOOLWINDOW) != 0 && (ex & NativeMethods.WS_EX_APPWINDOW) == 0) return false;
        if (!allowCloaked && IsCloaked(hwnd)) return false;
        if (NativeMethods.GetWindowTextLength(hwnd) <= 0) return false;
        string cls = GetClass(hwnd);
        return cls is not ("Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd");
    }

    /// <summary>PID du vrai processus d'une application UWP/Store derrière ApplicationFrameHost (0 si introuvable).</summary>
    public static int ResolveUwpChildPid(IntPtr frameWindow)
    {
        int hostPid = GetPid(frameWindow);
        int found = 0;
        NativeMethods.EnumChildWindows(frameWindow, (child, _) =>
        {
            if (GetClass(child) == UwpCoreClass)
            {
                int pid = GetPid(child);
                if (pid != hostPid) { found = pid; return false; }
            }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    /// <summary>PID → titre de la première fenêtre d'application. Les apps UWP pointent vers leur vrai processus.</summary>
    public static Dictionary<int, string> GetAppWindows()
    {
        var map = new Dictionary<int, string>();
        NativeMethods.EnumWindows((hwnd, _) =>
        {
            if (!IsAppWindow(hwnd)) return true;
            int pid = GetPid(hwnd);
            if (GetClass(hwnd) == UwpFrameClass)
            {
                int real = ResolveUwpChildPid(hwnd);
                if (real != 0) pid = real;
            }
            if (!map.ContainsKey(pid)) map[pid] = GetTitle(hwnd);
            return true;
        }, IntPtr.Zero);
        return map;
    }

    /// <summary>Fenêtres d'application visibles avec le PID de leur vrai processus et leur identifiant d'application (barre des tâches).</summary>
    public static List<(IntPtr Hwnd, int Pid, string AppId)> GetAppWindowHandles(bool allowCloaked = true)
    {
        var list = new List<(IntPtr, int, string)>();
        NativeMethods.EnumWindows((hwnd, _) =>
        {
            if (!IsAppWindow(hwnd, allowCloaked)) return true;
            int pid = GetPid(hwnd);
            if (GetClass(hwnd) == UwpFrameClass)
            {
                int real = ResolveUwpChildPid(hwnd);
                if (real != 0) pid = real;
            }
            list.Add((hwnd, pid, AppUserModel.ForWindow(hwnd)));
            return true;
        }, IntPtr.Zero);
        return list;
    }

    /// <summary>Toutes les fenêtres de haut niveau (visibles ou non) appartenant à un PID.</summary>
    public static List<IntPtr> GetWindowsOfProcess(int pid)
    {
        var list = new List<IntPtr>();
        NativeMethods.EnumWindows((hwnd, _) =>
        {
            if (GetPid(hwnd) == pid && NativeMethods.GetWindow(hwnd, NativeMethods.GW_OWNER) == IntPtr.Zero) list.Add(hwnd);
            return true;
        }, IntPtr.Zero);
        return list;
    }

    public enum HitKind { None, Application, Taskbar, Desktop }

    public readonly record struct HitResult(HitKind Kind, int Pid, IntPtr Window, string Title);

    /// <summary>La barre des tâches (principale ou d'un autre écran) qui contient ce point, ou 0.</summary>
    private static IntPtr TaskbarAt(int x, int y)
    {
        IntPtr found = IntPtr.Zero;
        NativeMethods.EnumWindows((hwnd, _) =>
        {
            if (GetClass(hwnd) is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd"
                && NativeMethods.IsWindowVisible(hwnd) && NativeMethods.GetWindowRect(hwnd, out var r)
                && x >= r.Left && x < r.Right && y >= r.Top && y < r.Bottom)
            {
                found = hwnd;
                return false;
            }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    /// <summary>
    /// Ce qu'il y a sous le curseur (coordonnées écran en pixels physiques).
    /// Appelé depuis un thread de travail, jamais depuis le callback du hook.
    /// </summary>
    public static HitResult HitTest(int x, int y)
    {
        IntPtr hwnd = NativeMethods.WindowFromPoint(new NativeMethods.POINT { X = x, Y = y });
        IntPtr bar = TaskbarAt(x, y);
        if (hwnd == IntPtr.Zero)
            return bar != IntPtr.Zero ? new(HitKind.Taskbar, GetPid(bar), bar, "") : new(HitKind.None, 0, IntPtr.Zero, "");
        IntPtr root = NativeMethods.GetAncestor(hwnd, NativeMethods.GA_ROOT);
        if (root == IntPtr.Zero) root = hwnd;

        // Sur Windows 11 la barre n'est pas toujours ce que WindowFromPoint renvoie (zones transparentes, fenêtres de survol
        // de l'Explorateur). Si le point est dans la barre et que la fenêtre trouvée appartient à l'Explorateur, c'est la barre.
        // Une autre appli posée par-dessus (jeu plein écran…) reste, elle, traitée comme une application.
        if (bar != IntPtr.Zero && GetPid(root) == GetPid(bar)) return new(HitKind.Taskbar, GetPid(bar), bar, "");

        string cls = GetClass(root);
        if (cls is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd") return new(HitKind.Taskbar, GetPid(root), root, "");
        if (cls is "Progman" or "WorkerW") return new(HitKind.Desktop, GetPid(root), root, "");

        int pid = GetPid(root);
        if (cls == UwpFrameClass)
        {
            int real = ResolveUwpChildPid(root);
            if (real != 0) pid = real;
        }
        return new(HitKind.Application, pid, root, GetTitle(root));
    }
}
