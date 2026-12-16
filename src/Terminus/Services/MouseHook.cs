using System;
using System.Collections.Concurrent;
using System.Threading;
using Terminus.Core;
using Terminus.Native;

namespace Terminus.Services;

/// <summary>
/// Hook souris global bas niveau (WH_MOUSE_LL) : repère « modificateur + clic droit ».
/// Le callback ne fait que lire l'état des touches et poster un message dans une file :
/// Windows supprime les hooks trop lents, tout le travail réel se fait sur un autre thread.
/// Le clic droit SANS le modificateur n'est jamais touché.
/// </summary>
public sealed class MouseHook : IDisposable
{
    private const int VK_SHIFT = 0x10, VK_CONTROL = 0x11, VK_MENU = 0x12, VK_LWIN = 0x5B, VK_RWIN = 0x5C;

    // Le delegate est gardé dans un champ : sinon le ramasse-miettes le détruit et le hook plante.
    private readonly NativeMethods.LowLevelMouseProc _callback;
    private readonly BlockingCollection<(int X, int Y)> _queue = new();
    private Thread? _hookThread;
    private Thread? _workerThread;
    private uint _hookThreadId;
    private volatile bool _swallowNextUp;
    private volatile bool _disposed;

    /// <summary>Modificateurs exigés (exactement ceux-là, pas d'autres).</summary>
    public volatile ModifierKeys2 Modifiers = ModifierKeys2.Ctrl | ModifierKeys2.Shift;
    public volatile bool Enabled = true;

    /// <summary>Levé sur un thread de travail avec les coordonnées écran (pixels physiques).</summary>
    public event Action<int, int>? Triggered;

    /// <summary>Vrai si Windows a accepté l'installation du crochet souris.</summary>
    public bool Installed { get; private set; }

    public MouseHook() { _callback = HookCallback; }

    public bool Install()
    {
        var ready = new ManualResetEventSlim(false);
        bool ok = false;

        // Thread dédié avec sa boucle de messages : le hook reste réactif même si l'interface est occupée.
        _hookThread = new Thread(() =>
        {
            _hookThreadId = NativeMethods.GetCurrentThreadId();
            IntPtr hook = NativeMethods.SetWindowsHookEx(NativeMethods.WH_MOUSE_LL, _callback, NativeMethods.GetModuleHandle(null), 0);
            ok = hook != IntPtr.Zero;
            ready.Set();
            if (!ok) return;
            while (NativeMethods.GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
            {
                NativeMethods.TranslateMessage(ref msg);
                NativeMethods.DispatchMessage(ref msg);
            }
            NativeMethods.UnhookWindowsHookEx(hook);
        }) { IsBackground = true, Name = "Terminus.MouseHook", Priority = ThreadPriority.Highest };
        _hookThread.Start();
        ready.Wait(2000);

        _workerThread = new Thread(() =>
        {
            foreach (var p in _queue.GetConsumingEnumerable())
            {
                try { Triggered?.Invoke(p.X, p.Y); } catch { }
            }
        }) { IsBackground = true, Name = "Terminus.MouseWorker" };
        _workerThread.Start();
        Installed = ok;
        return ok;
    }

    private bool ModifiersMatch()
    {
        var want = Modifiers;
        if (want == ModifierKeys2.None) return false; // jamais de clic droit « nu »
        return Down(VK_CONTROL) == want.HasFlag(ModifierKeys2.Ctrl)
            && Down(VK_SHIFT) == want.HasFlag(ModifierKeys2.Shift)
            && Down(VK_MENU) == want.HasFlag(ModifierKeys2.Alt)
            && (Down(VK_LWIN) || Down(VK_RWIN)) == want.HasFlag(ModifierKeys2.Win);
    }

#if DEBUG
    private static readonly bool AllowInjectedForTests = Environment.GetEnvironmentVariable("TERMINUS_TEST_INJECTED") == "1";
#endif

    private static bool Down(int vk) => (NativeMethods.GetAsyncKeyState(vk) & 0x8000) != 0;

    private unsafe IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && Enabled && !_disposed)
        {
            int msg = (int)wParam;
            if (msg == NativeMethods.WM_RBUTTONDOWN)
            {
                var info = (NativeMethods.MSLLHOOKSTRUCT*)lParam;
                bool injected = (info->flags & NativeMethods.LLMHF_INJECTED) != 0;
#if DEBUG
                // Test uniquement (build Debug) : permet de simuler le clic avec SendInput.
                if (AllowInjectedForTests) injected = false;
#endif
                if (!injected && ModifiersMatch())
                {
                    _swallowNextUp = true;
                    _queue.Add((info->pt.X, info->pt.Y));
                    return (IntPtr)1; // clic consommé : l'appli en dessous ne le voit pas
                }
            }
            else if (msg == NativeMethods.WM_RBUTTONUP && _swallowNextUp)
            {
                _swallowNextUp = false;
                return (IntPtr)1; // le relâchement aussi
            }
        }
        return NativeMethods.CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _queue.CompleteAdding();
        if (_hookThreadId != 0) NativeMethods.PostThreadMessage(_hookThreadId, NativeMethods.WM_QUIT, UIntPtr.Zero, IntPtr.Zero);
        _hookThread?.Join(1000);
        _workerThread?.Join(500);
    }
}
