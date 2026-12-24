using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using Terminus.Core;
using Terminus.Native;
using Terminus.Services;
using SymbolIcon = Wpf.Ui.Controls.SymbolIcon;
using SymbolRegular = Wpf.Ui.Controls.SymbolRegular;

namespace Terminus.Views;

/// <summary>Construit le menu « Fermer le processus » : le même pour le clic droit global et pour la fenêtre principale.</summary>
public sealed class ContextMenuBuilder
{
    private readonly ActionCoordinator _actions;

    public ContextMenuBuilder(ActionCoordinator actions) { _actions = actions; }

    private static System.Windows.Controls.MenuItem Item(string header, SymbolRegular symbol, Action onClick, bool enabled = true)
    {
        var mi = new System.Windows.Controls.MenuItem { Header = header, IsEnabled = enabled, Icon = new SymbolIcon(symbol) };
        mi.Click += (_, _) => onClick();
        return mi;
    }

    /// <param name="window">The window under the mouse (global right-click), to offer closing only that one.</param>
    /// <param name="preview">The targets are only a part of a group (search): "Close" shows the list first.</param>
    public ContextMenu Build(IReadOnlyList<ProcessSample> targets, IntPtr window = default, bool preview = false)
    {
        var menu = new ContextMenu();
        if (targets.Count == 0) return menu;

        bool single = targets.Count == 1;
        var first = targets[0];
        bool allProtected = targets.All(t => ProtectedProcesses.IsProtected(t.Name, t.Pid, t.IsCritical, path: t.Path));
        bool anyDenied = targets.Any(t => t.AccessDenied);

        menu.Items.Add(BuildHeader(targets));
        menu.Items.Add(new Separator());

        menu.Items.Add(Item(Loc.T("menu.close"), SymbolRegular.Dismiss24, () => _ = _actions.CloseAsync(targets, preview), !allProtected));
        AddWindowItems(menu, targets, window);
        menu.Items.Add(Item(Loc.T("menu.force"), SymbolRegular.DismissCircle24, () => _ = _actions.ForceKillAsync(targets), !allProtected));
        if (UiMode.Expert)
            menu.Items.Add(Item(Loc.T("menu.tree"), SymbolRegular.TextBulletListTree24, () => _ = _actions.CloseTreeAsync(targets), !allProtected));

        menu.Items.Add(new Separator());
        menu.Items.Add(Item(Loc.T("menu.info"), SymbolRegular.Info24, () => _actions.ShowInfo(first), single));
        bool hasPath = single && first.Path.Length > 0;
        menu.Items.Add(Item(Loc.T("menu.location"), SymbolRegular.FolderOpen24, () => _actions.OpenLocation(first), hasPath));
        if (UiMode.Expert)
            menu.Items.Add(Item(Loc.T("menu.copypath"), SymbolRegular.Copy24, () => _actions.CopyPath(first), hasPath));

        menu.Items.Add(new Separator());
        bool eco = single && ProcessActions.IsEfficiencyMode(first.Pid);
        var ecoItem = Item(Loc.T("menu.efficiency"), SymbolRegular.LeafOne24, () => _actions.SetEfficiency(targets, !eco), !allProtected);
        ecoItem.IsCheckable = false;
        if (eco) ecoItem.Header = Loc.T("menu.efficiency") + "  ✓";
        menu.Items.Add(ecoItem);

        var prio = new System.Windows.Controls.MenuItem { Header = Loc.T("menu.priority"), Icon = new SymbolIcon(SymbolRegular.Gauge24), IsEnabled = !allProtected };
        var current = single ? ProcessActions.GetPriority(first.Pid) : PriorityLevel.Unchanged;
        foreach (var level in new[] { PriorityLevel.High, PriorityLevel.AboveNormal, PriorityLevel.Normal, PriorityLevel.BelowNormal, PriorityLevel.Idle })
        {
            string text = InfoWindow.PriorityText(level) + (level == current ? "  ✓" : "");
            var captured = level;
            var mi = new System.Windows.Controls.MenuItem { Header = text };
            mi.Click += (_, _) => _actions.SetPriority(targets, captured);
            prio.Items.Add(mi);
        }
        if (UiMode.Expert) menu.Items.Add(prio);

        // Processus d'une autre session élevée : proposer l'élévation (jamais automatique).
        if (anyDenied && !ElevationHelper.IsElevated)
        {
            menu.Items.Add(new Separator());
            menu.Items.Add(Item(Loc.T("menu.relaunchadmin"), SymbolRegular.ShieldKeyhole24, () => _actions.RelaunchAsAdmin()));
        }
        return menu;
    }

    /// <summary>
    /// "Close this window only", when the program has several windows (or is the File Explorer, which is never really closed).
    /// From the list, where no window is pointed at, a submenu names each window.
    /// </summary>
    private void AddWindowItems(ContextMenu menu, IReadOnlyList<ProcessSample> targets, IntPtr window)
    {
        var all = new List<(ProcessSample Owner, IntPtr Window)>();
        foreach (var t in targets.Where(t => t.HasWindow || ProtectedProcesses.IsExplorer(t.Name)))
            foreach (var w in WindowService.GetMainWindows(t.Pid)) all.Add((t, w));
        if (all.Count == 0) return;
        bool explorer = targets.Any(t => ProtectedProcesses.IsExplorer(t.Name));

        if (window != IntPtr.Zero)
        {
            var hit = all.FirstOrDefault(x => x.Window == window);
            if (hit.Owner != null && (all.Count > 1 || explorer))
                menu.Items.Add(Item(Loc.T("menu.closewindow"), SymbolRegular.WindowDevTools24, () => _ = _actions.CloseWindowAsync(hit.Owner, hit.Window)));
            return;
        }
        if (all.Count < 2 && !explorer) return;
        var sub = new System.Windows.Controls.MenuItem { Header = Loc.T("menu.windows"), Icon = new SymbolIcon(SymbolRegular.WindowMultiple20) };
        foreach (var (owner, w) in all.Take(20))
        {
            string title = WindowService.GetTitle(w);
            var mi = new System.Windows.Controls.MenuItem { Header = new TextBlock { Text = title, MaxWidth = 360, TextTrimming = TextTrimming.CharacterEllipsis } };
            System.Windows.Automation.AutomationProperties.SetName(mi, title);
            mi.Click += (_, _) => _ = _actions.CloseWindowAsync(owner, w);
            sub.Items.Add(mi);
        }
        menu.Items.Add(sub);
    }

    /// <summary>En-tête : icône + nom lisible + PID (ou « N processus » en sélection multiple).</summary>
    private static System.Windows.Controls.MenuItem BuildHeader(IReadOnlyList<ProcessSample> targets)
    {
        var first = targets[0];
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        string title, sub;
        if (targets.Count == 1)
        {
            var meta = FileMetadata.Get(first.Path);
            // Une description qui n'est que le nom du fichier (ex. « Notepad.exe ») n'apprend rien.
            bool usefulDescription = meta.Description.Length > 0
                && !meta.Description.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
            title = usefulDescription ? meta.Description
                : first.WindowTitle.Length > 0 ? first.WindowTitle : ProcessIdentity.NormalizeName(first.Name);
            sub = UiMode.Expert ? $"{first.Name}  ·  PID {first.Pid}" : first.Name;
            var icon = IconCache.Get(first.Path);
            if (icon != null) panel.Children.Add(new Image { Source = icon, Width = 24, Height = 24, Margin = new Thickness(0, 0, 10, 0) });
        }
        else
        {
            title = Loc.T("menu.nprocesses", targets.Count);
            sub = string.Join(", ", targets.Select(t => t.Name).Distinct().Take(3));
        }
        var text = new StackPanel();
        text.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, MaxWidth = 280, TextTrimming = TextTrimming.CharacterEllipsis });
        text.Children.Add(new TextBlock { Text = sub, Foreground = Skin.Muted, FontSize = 11.5, MaxWidth = 280, TextTrimming = TextTrimming.CharacterEllipsis });
        panel.Children.Add(text);
        // L'en-tête est informatif : ni cliquable ni focalisable.
        return new System.Windows.Controls.MenuItem { Header = panel, IsHitTestVisible = false, Focusable = false };
    }
}

/// <summary>Affiche un menu contextuel à une position de l'écran, quelle que soit l'appli au premier plan.</summary>
public static class MenuHost
{
    private const uint SWP_SHOWWINDOW = 0x0040, SWP_NOACTIVATE = 0x0010;
    private static readonly IntPtr HWND_TOPMOST = new(-1);

    /// <summary>Hides the preview of a taskbar button (Windows 11). The taskbar shows it again by itself the next time the mouse comes on a button.</summary>
    private static void HidePreview(IntPtr bar)
    {
        NativeMethods.GetWindowThreadProcessId(bar, out var explorer);
        for (IntPtr w = IntPtr.Zero; (w = NativeMethods.FindWindowEx(IntPtr.Zero, w, "XamlExplorerHostIslandWindow", null)) != IntPtr.Zero;)
        {
            NativeMethods.GetWindowThreadProcessId(w, out var owner);
            if (owner == explorer && NativeMethods.IsWindowVisible(w)) NativeMethods.ShowWindowAsync(w, 0);
        }
    }

    /// <summary>
    /// An almost invisible pane over the taskbar while the menu is open. Windows 11 shows the preview of a button above every other window, the menu
    /// included, and nothing can be put in front of it. With this pane the taskbar no longer feels the mouse, so it opens no other preview.
    /// A click on it closes the menu, as a click anywhere else does.
    /// </summary>
    private static Window? CoverTaskbar(IntPtr bar)
    {
        if (bar == IntPtr.Zero || !NativeMethods.GetWindowRect(bar, out var r) || r.Right <= r.Left || r.Bottom <= r.Top) return null;
        var pane = new Window
        {
            Width = 1, Height = 1, WindowStyle = WindowStyle.None, AllowsTransparency = true, ShowActivated = false,
            Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)), ShowInTaskbar = false, ResizeMode = ResizeMode.NoResize, Topmost = true,
        };
        pane.Show();
        NativeMethods.SetWindowPos(new WindowInteropHelper(pane).Handle, HWND_TOPMOST, r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top, SWP_SHOWWINDOW | SWP_NOACTIVATE);
        // The preview already there, or about to come: the taskbar leaves it open under a mouse that does not leave the button, so it is hidden.
        // Only during the first second: after that the pane is enough, and Alt+Tab uses a window of the same class.
        int left = 25;
        var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
        t.Tick += (_, _) => { if (!pane.IsVisible || --left < 0) t.Stop(); else HidePreview(bar); };
        HidePreview(bar);
        t.Start();
        return pane;
    }

    /// <summary>x, y en pixels physiques. À appeler sur le thread de l'interface.</summary>
    /// <param name="bar">The taskbar the click was on, or zero.</param>
    public static void ShowAt(ContextMenu menu, int x, int y, IntPtr bar = default, int attempt = 0)
    {
        var pane = CoverTaskbar(bar);
        // Mini-fenêtre invisible posée sous le curseur : le menu s'y accroche et se ferme au clic ailleurs.
        var host = new Window
        {
            Width = 1, Height = 1, WindowStyle = WindowStyle.None, AllowsTransparency = true,
            Background = Brushes.Transparent, ShowInTaskbar = false, ResizeMode = ResizeMode.NoResize, Topmost = true,
        };
        host.Show();
        IntPtr hwnd = new WindowInteropHelper(host).Handle;
        NativeMethods.SetWindowPos(hwnd, HWND_TOPMOST, x, y, 1, 1, SWP_SHOWWINDOW);
        BringToForeground(hwnd);

        menu.PlacementTarget = host;
        menu.Placement = PlacementMode.Relative;
        menu.HorizontalOffset = 0;
        menu.VerticalOffset = 0;
        long opened = Environment.TickCount64;
        menu.Closed += OnClosed;
        void OnClosed(object? s, RoutedEventArgs e)
        {
            menu.Closed -= OnClosed;
            host.Dispatcher.BeginInvoke(new Action(() => { host.Close(); pane?.Close(); }));
            // Refermé aussitôt sans que l'utilisateur ait rien fait : l'Explorateur a repris le focus (fréquent sur la barre des tâches).
            // On le rouvre, deux fois au plus.
            if (Environment.TickCount64 - opened < 400 && attempt < 2)
            {
                Terminus.Services.HookTrace.Write($"menu refermé après {Environment.TickCount64 - opened} ms : réouverture {attempt + 1}");
                var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
                t.Tick += (_, _) => { t.Stop(); ShowAt(menu, x, y, bar, attempt + 1); };
                t.Start();
            }
        }
        menu.IsOpen = true;
        if (!menu.IsOpen) { host.Close(); pane?.Close(); }      // it did not open: nothing may stay over the taskbar
    }

    /// <summary>Windows limite SetForegroundWindow : on se rattache brièvement au thread de la fenêtre active.</summary>
    private static void BringToForeground(IntPtr hwnd)
    {
        IntPtr fg = NativeMethods.GetForegroundWindow();
        uint fgThread = fg == IntPtr.Zero ? 0 : NativeMethods.GetWindowThreadProcessId(fg, out _);
        uint me = NativeMethods.GetCurrentThreadId();
        bool attached = fgThread != 0 && fgThread != me && NativeMethods.AttachThreadInput(me, fgThread, true);
        NativeMethods.SetForegroundWindow(hwnd);
        if (attached) NativeMethods.AttachThreadInput(me, fgThread, false);
    }
}
