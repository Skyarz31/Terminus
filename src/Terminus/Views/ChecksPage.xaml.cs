using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using TextBlock = System.Windows.Controls.TextBlock;
using Path = System.IO.Path;
using Terminus.Core;
using Terminus.Services;

namespace Terminus.Views;

/// <summary>
/// « Vérifications » : l'état de ce dont Terminus a besoin pour bien fonctionner, avec un bouton pour corriger.
/// Rien n'est modifié tant que l'utilisateur n'appuie pas sur un bouton.
/// </summary>
public partial class ChecksPage : UserControl, IRefreshable
{
    private enum Level { Ok, Recommended, Bad }

    private sealed record Check(string Title, string Detail, Level Level, string? ActionLabel, Action? Action, bool Batch);

    private readonly AppServices _s;
    private List<Check> _checks = new();

    public ChecksPage(AppServices services)
    {
        InitializeComponent();
        _s = services;
        Refresh();
    }

    private void OnVisibleChanged(object sender, DependencyPropertyChangedEventArgs e) { if (IsVisible) Refresh(); }
    private void OnRecheck(object sender, RoutedEventArgs e) => Refresh();

    private static Brush Res(string key) => (Brush)Application.Current.FindResource(key);

    private List<Check> Evaluate()
    {
        var set = _s.Settings;
        var list = new List<Check>();

        // Version de Windows
        var v = Environment.OSVersion.Version;
        string win = v.Build >= 22000 ? "11" : "10";
        list.Add(v.Build >= 19045
            ? new Check(Loc.T("chk.os.t"), Loc.T("chk.os.ok", win + " (" + v.Build + ")"), Level.Ok, null, null, false)
            : new Check(Loc.T("chk.os.t"), Loc.T("chk.os.bad", win + " (" + v.Build + ")"), Level.Bad, null, null, false));

        // Clic droit global
        if (!set.GlobalRightClickEnabled)
            list.Add(new Check(Loc.T("chk.hook.t"), Loc.T("chk.hook.off"), Level.Recommended, Loc.T("chk.enable"), () =>
            {
                set.GlobalRightClickEnabled = true; set.Save(); _s.Hook.Enabled = true;
            }, true));
        else if (!_s.Hook.Installed)
            list.Add(new Check(Loc.T("chk.hook.t"), Loc.T("chk.hook.bad"), Level.Bad, null, null, false));
        else
            list.Add(new Check(Loc.T("chk.hook.t"), Loc.T("chk.hook.ok", ModifiersText(set.RightClickModifiers)), Level.Ok, null, null, false));

        // Raccourci global
        string hotkey = SettingsPage.HotkeyText(set.HotkeyModifiers, set.HotkeyVirtualKey);
        list.Add(_s.Hotkey.Registered
            ? new Check(Loc.T("chk.hotkey.t"), Loc.T("chk.hotkey.ok", hotkey), Level.Ok, null, null, false)
            : new Check(Loc.T("chk.hotkey.t"), Loc.T("chk.hotkey.bad"), Level.Bad, Loc.T("chk.openset"), () => _s.ShowPage("settings"), false));

        // Lancement avec Windows
        list.Add(StartupManager.IsLaunchAtLoginEnabled()
            ? new Check(Loc.T("chk.startup.t"), Loc.T("chk.startup.on"), Level.Ok, null, null, false)
            : new Check(Loc.T("chk.startup.t"), Loc.T("chk.startup.off"), Level.Recommended, Loc.T("chk.enable"), () =>
            {
                StartupManager.SetLaunchAtLogin(true); set.LaunchAtStartup = true; set.Save();
            }, true));

        // Droits administrateur : jamais obligatoires, donc jamais « à corriger ».
        list.Add(ElevationHelper.IsElevated
            ? new Check(Loc.T("chk.admin.t"), Loc.T("chk.admin.on"), Level.Ok, null, null, false)
            : new Check(Loc.T("chk.admin.t"), Loc.T("chk.admin.off"), Level.Ok, Loc.T("access.relaunch"), () => _s.Actions.RelaunchAsAdmin(), false));

        // Données locales
        bool writable = true;
        try
        {
            Directory.CreateDirectory(AppSettings.DataFolder);
            string probe = Path.Combine(AppSettings.DataFolder, ".probe");
            File.WriteAllText(probe, "ok"); File.Delete(probe);
        }
        catch { writable = false; }
        list.Add(writable
            ? new Check(Loc.T("chk.data.t"), Loc.T("chk.data.ok"), Level.Ok, null, null, false)
            : new Check(Loc.T("chk.data.t"), Loc.T("chk.data.bad"), Level.Bad, Loc.T("chk.retry"), null, false));
        return list;
    }

    private static string ModifiersText(ModifierKeys2 m)
    {
        var parts = new List<string>();
        if (m.HasFlag(ModifierKeys2.Ctrl)) parts.Add("Ctrl");
        if (m.HasFlag(ModifierKeys2.Shift)) parts.Add(Loc.T("key.shift"));
        if (m.HasFlag(ModifierKeys2.Alt)) parts.Add("Alt");
        if (m.HasFlag(ModifierKeys2.Win)) parts.Add("Win");
        return string.Join(" + ", parts);
    }

    public void Refresh()
    {
        _checks = Evaluate();
        Rows.Children.Clear();
        int i = 0;
        foreach (var c in _checks) Rows.Children.Add(BuildRow(c, i++));

        int todo = _checks.Count(c => c.Level != Level.Ok);
        int batch = _checks.Count(c => c.Level != Level.Ok && c.Batch);
        Summary.Text = todo == 0 ? Loc.T("checks.heading.ok") : Loc.T("checks.heading.todo", todo);
        SummaryDot.Fill = Res(todo == 0 ? "TOkBrush" : _checks.Any(c => c.Level == Level.Bad) ? "TDangerBrush" : "TWarnBrush");
        ApplyAllBtn.Content = Loc.T("checks.applyall", batch);
        ApplyAllBtn.Visibility = batch > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private UIElement BuildRow(Check c, int index)
    {
        var accent = Res(c.Level switch { Level.Ok => "TOkBrush", Level.Recommended => "TWarnBrush", _ => "TDangerBrush" });
        var card = new Border
        {
            Margin = new Thickness(0, 0, 0, 8), Padding = new Thickness(18, 14, 14, 14), CornerRadius = new CornerRadius(12),
            Background = Res("TRaisedBrush"), BorderBrush = Res("TLineBrush"), BorderThickness = new Thickness(1),
            Opacity = 0, RenderTransform = new TranslateTransform(0, 6),
        };
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var dot = new Ellipse { Width = 10, Height = 10, Fill = accent, Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center };
        grid.Children.Add(dot);

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) };
        text.Children.Add(new TextBlock { Text = c.Title, FontWeight = FontWeights.SemiBold, FontSize = 14 });
        text.Children.Add(new TextBlock { Text = c.Detail, Foreground = Res("TMutedBrush"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);

        string badgeText = c.Level switch { Level.Ok => Loc.T("checks.badge.ok"), Level.Recommended => Loc.T("checks.badge.rec"), _ => Loc.T("checks.badge.bad") };
        var badge = new Border
        {
            CornerRadius = new CornerRadius(10), Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center,
            BorderBrush = accent, BorderThickness = new Thickness(1),
            Child = new TextBlock { Text = badgeText, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = accent },
        };
        Grid.SetColumn(badge, 2);
        grid.Children.Add(badge);

        if (c.ActionLabel != null)
        {
            var btn = new Wpf.Ui.Controls.Button { Content = c.ActionLabel, VerticalAlignment = VerticalAlignment.Center, MinWidth = 96 };
            btn.Click += (_, _) => { c.Action?.Invoke(); Refresh(); };
            Grid.SetColumn(btn, 3);
            grid.Children.Add(btn);
        }
        card.Child = grid;

        // Apparition en cascade, discrète.
        var delay = TimeSpan.FromMilliseconds(40 * index);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        card.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260)) { BeginTime = delay, EasingFunction = ease });
        ((TranslateTransform)card.RenderTransform).BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(6, 0, TimeSpan.FromMilliseconds(260)) { BeginTime = delay, EasingFunction = ease });
        return card;
    }

    private async void OnApplyAll(object sender, RoutedEventArgs e)
    {
        ApplyAllBtn.IsEnabled = false;
        ApplyAllBtn.Content = Loc.T("checks.applying");
        await Task.Delay(180);
        foreach (var c in _checks.Where(c => c.Level != Level.Ok && c.Batch))
        {
            try { c.Action?.Invoke(); } catch { }
            await Task.Delay(120);
        }
        ApplyAllBtn.IsEnabled = true;
        Refresh();
    }
}
