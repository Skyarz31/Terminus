using System;
using System.Windows.Interop;
using Terminus.Core;
using Terminus.Native;

namespace Terminus.Services;

/// <summary>Raccourci clavier global (RegisterHotKey) sur une fenêtre invisible qui ne sert qu'à recevoir WM_HOTKEY.</summary>
public sealed class GlobalHotkey : IDisposable
{
    private const int HotkeyId = 0x7E01;
    private const uint MOD_NOREPEAT = 0x4000;
    private HwndSource? _source;

    /// <summary>Résultat du dernier enregistrement (faux si une autre application utilise déjà ce raccourci).</summary>
    public bool Registered { get; private set; } = true;

    public event Action? Pressed;

    // La fenêtre invisible qui reçoit le raccourci n'est créée qu'au premier enregistrement (après l'affichage de la fenêtre principale).
    private HwndSource EnsureSource()
    {
        if (_source != null) return _source;
        // HWND_MESSAGE (-3) : fenêtre « message seulement », invisible, sans coût.
        var p = new HwndSourceParameters("TerminusHotkeySink") { ParentWindow = new IntPtr(-3), Width = 0, Height = 0 };
        _source = new HwndSource(p);
        _source.AddHook(WndProc);
        return _source;
    }

    /// <summary>Enregistre le raccourci. Retourne faux si une autre appli l'utilise déjà.</summary>
    public bool Register(ModifierKeys2 modifiers, int virtualKey)
    {
        var source = EnsureSource();
        NativeMethods.UnregisterHotKey(source.Handle, HotkeyId);
        if (virtualKey == 0 || modifiers == ModifierKeys2.None) return Registered = false;
        return Registered = NativeMethods.RegisterHotKey(source.Handle, HotkeyId, (uint)modifiers | MOD_NOREPEAT, (uint)virtualKey);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_HOTKEY && wParam.ToInt32() == HotkeyId)
        {
            handled = true;
            Pressed?.Invoke();
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_source == null) return;
        NativeMethods.UnregisterHotKey(_source.Handle, HotkeyId);
        _source.RemoveHook(WndProc);
        _source.Dispose();
        _source = null;
    }
}
