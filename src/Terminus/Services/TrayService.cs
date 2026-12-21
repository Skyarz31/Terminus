using System;
using System.Drawing;
using System.Windows;
using System.Windows.Forms;
using Terminus.Core;

namespace Terminus.Services;

/// <summary>Icône dans la zone de notification : Ouvrir, Réglages, Quitter ; CPU/RAM au survol.</summary>
public sealed class TrayService : IDisposable
{
    private readonly NotifyIcon _icon;
    private DateTime _lastTooltip = DateTime.MinValue;

    public event Action? OpenRequested;
    public event Action? SettingsRequested;
    public event Action? QuitRequested;

    public TrayService()
    {
        var stream = System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/Resources/terminus.ico"))!.Stream;
        _icon = new NotifyIcon { Icon = new Icon(stream), Visible = true, Text = "Terminus" };

        Rebuild();
        _icon.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) OpenRequested?.Invoke(); };
        _icon.BalloonTipClicked += (_, _) => { var a = _balloonClick; _balloonClick = null; a?.Invoke(); };
        _icon.BalloonTipClosed += (_, _) => _balloonClick = null;
    }

    /// <summary>(Re)construit le menu avec la langue courante.</summary>
    public void Rebuild()
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add(Loc.T("tray.open"), null, (_, _) => OpenRequested?.Invoke());
        menu.Items.Add(Loc.T("tray.settings"), null, (_, _) => SettingsRequested?.Invoke());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(Loc.T("tray.quit"), null, (_, _) => QuitRequested?.Invoke());
        var old = _icon.ContextMenuStrip;
        _icon.ContextMenuStrip = menu;
        old?.Dispose();
    }

    /// <summary>Met à jour l'infobulle (au plus une fois par seconde pour rester léger).</summary>
    public void UpdateTooltip(SystemSnapshot snap)
    {
        if ((DateTime.Now - _lastTooltip).TotalSeconds < 1) return;
        _lastTooltip = DateTime.Now;
        int ram = snap.RamTotal > 0 ? (int)(snap.RamUsed * 100 / snap.RamTotal) : 0;
        var up = UpdateChecker.Available;
        string text = (up != null && up > Updater.Current ? $"Terminus ↑ {up}" : "Terminus") + $" — CPU {snap.Cpu:0} %  ·  RAM {ram} %";
        _icon.Text = text.Length > 63 ? text[..63] : text;
    }

    private Action? _balloonClick;

    /// <summary>Information bubble; a click on it runs <paramref name="onClick"/>.</summary>
    public void NotifyInfo(string title, string text, Action onClick)
    {
        _balloonClick = onClick;
        try { _icon.ShowBalloonTip(15000, title, text, ToolTipIcon.Info); } catch { }
    }

    public void Notify(string title, string text)
    {
        _balloonClick = null;
        try { _icon.ShowBalloonTip(5000, title, text, ToolTipIcon.Warning); } catch { }
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
    }
}
