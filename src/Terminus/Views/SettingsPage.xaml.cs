using System.Diagnostics;
using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;
using Terminus.Core;
using Terminus.Services;

namespace Terminus.Views;

/// <summary>Réglages : thème, langue, clic droit global, raccourci, démarrage, alertes, historique, règles, journal.</summary>
public partial class SettingsPage : UserControl
{
    private readonly AppServices _s;
    private readonly AppSettings _set;
    private readonly ObservableCollection<ProgramRule> _rules;
    private bool _loading = true;

    public SettingsPage(AppServices services)
    {
        InitializeComponent();
        _s = services;
        _set = services.Settings;

        FillThemes();
        Fill(LanguageCombo, Loc.Languages.Select(l => (l.Code, l.Name)), _set.Language);
        Fill(AlertCpuCombo, new[] { 1, 2, 4, 8, 0 }.Where(v => v < Environment.ProcessorCount).Select(v => ((object)(double)v,
            v == 0 ? Loc.T("set.alerts.allcores") : v == 1 ? Loc.T("set.alerts.core1") : Loc.T("set.alerts.cores", v))), _set.AlertCores);
        Fill(AlertSecCombo, new[] { 30, 60, 120, 300, 600 }.Select(v => ((object)v, Format.Delay(v))), _set.AlertSeconds);
        Fill(RetentionCombo, new[] { 1, 3, 7, 14, 30 }.Select(v => ((object)v, Loc.T("set.days", v))), _set.HistoryRetentionDays);
        Fill(MaxMbCombo, new[] { 50, 100, 200, 500, 1000 }.Select(v => ((object)v, Format.Bytes(v * 1048576.0))), _set.HistoryMaxMegabytes);

        PriorityColumn.ItemsSource = Enum.GetValues<PriorityLevel>();
        _rules = new ObservableCollection<ProgramRule>(_set.Rules);
        RulesGrid.ItemsSource = _rules;

        Action onSaved = () => Dispatcher.BeginInvoke(new Action(FlashSaved));
        Loaded += (_, _) => AppSettings.Saved += onSaved;
        Unloaded += (_, _) => AppSettings.Saved -= onSaved;

        _loading = false;
        Load();
    }

    private static void Fill<T>(ComboBox box, System.Collections.Generic.IEnumerable<(T Value, string Label)> items, T selected)
    {
        foreach (var (v, label) in items)
        {
            var item = new ComboBoxItem { Content = label, Tag = v };
            box.Items.Add(item);
            if (Equals(v, selected)) box.SelectedItem = item;
        }
        if (box.SelectedItem == null && box.Items.Count > 0) box.SelectedIndex = 0;
    }

    private static T Selected<T>(ComboBox box, T fallback) => box.SelectedItem is ComboBoxItem { Tag: T v } ? v : fallback;

    private void OnVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (IsVisible) Load();
        else Persist();
    }

    private void Load()
    {
        _loading = true;
        RightClickToggle.IsChecked = _set.GlobalRightClickEnabled;
        ModCtrl.IsChecked = _set.RightClickModifiers.HasFlag(ModifierKeys2.Ctrl);
        ModShift.IsChecked = _set.RightClickModifiers.HasFlag(ModifierKeys2.Shift);
        ModAlt.IsChecked = _set.RightClickModifiers.HasFlag(ModifierKeys2.Alt);
        ModWin.IsChecked = _set.RightClickModifiers.HasFlag(ModifierKeys2.Win);
        HotkeyBox.Text = HotkeyText(_set.HotkeyModifiers, _set.HotkeyVirtualKey);
        LaunchToggle.IsChecked = StartupManager.IsLaunchAtLoginEnabled();
        HiddenToggle.IsChecked = _set.StartHidden;
        AlertsToggle.IsChecked = _set.AlertsEnabled;
        MemoryAlertsToggle.IsChecked = _set.MemoryAlertsEnabled;
        StartupWatchToggle.IsChecked = _set.StartupWatch;
        HistoryToggle.IsChecked = _set.HistoryEnabled;
        ShowExpertParts();
        RulesToggle.IsChecked = _set.RulesEnabled;
        LogPath.Text = ActionLog.FilePath;
        bool elevated = ElevationHelper.IsElevated;
        AdminText.Text = elevated ? Loc.T("set.admin.on") : Loc.T("set.admin.off");
        AdminButton.Visibility = elevated ? Visibility.Collapsed : Visibility.Visible;
        _loading = false;
    }

    public void RefreshExpert() => ShowExpertParts();

    private void ShowExpertParts()
    {
        var v = _set.ExpertMode ? Visibility.Visible : Visibility.Collapsed;
        ExpertSections.Visibility = v;
        AlertDetails.Visibility = v;
        TabAdvanced.Visibility = v;
        if (!_set.ExpertMode && TabAdvanced.IsChecked == true) TabAppearance.IsChecked = true;
    }

    // ----- Onglets, indicateur « Enregistré », réinitialisation de l'onglet -----
    private string _tab = "appearance";

    private void OnTabChecked(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton { Tag: string tab } || PanelAppearance == null) return;
        _tab = tab;
        var panels = new (string Id, UIElement Panel)[]
        {
            ("appearance", PanelAppearance), ("control", PanelControl), ("system", PanelSystem), ("advanced", PanelAdvanced),
        };
        foreach (var (id, panel) in panels)
        {
            bool on = id == tab;
            panel.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            if (on)
            {
                panel.Opacity = 0;
                panel.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)));
            }
        }
    }

    private void FlashSaved()
    {
        var anim = new System.Windows.Media.Animation.DoubleAnimationUsingKeyFrames();
        anim.KeyFrames.Add(new System.Windows.Media.Animation.LinearDoubleKeyFrame(1, TimeSpan.FromMilliseconds(140)));
        anim.KeyFrames.Add(new System.Windows.Media.Animation.LinearDoubleKeyFrame(1, TimeSpan.FromMilliseconds(1500)));
        anim.KeyFrames.Add(new System.Windows.Media.Animation.LinearDoubleKeyFrame(0, TimeSpan.FromMilliseconds(1900)));
        SavedBadge.BeginAnimation(OpacityProperty, anim);
    }

    private static void Pick<T>(ComboBox box, T value)
    {
        foreach (var o in box.Items)
            if (o is ComboBoxItem { Tag: T v } item && Equals(v, value)) { box.SelectedItem = item; return; }
    }

    /// <summary>Remet les valeurs par défaut des réglages de l'onglet courant (la langue et le mode expert ne sont jamais touchés).</summary>
    private void OnResetTab(object sender, RoutedEventArgs e)
    {
        var d = new AppSettings();
        _loading = true;
        switch (_tab)
        {
            case "appearance":
                _set.Theme = d.Theme;
                FillThemes();
                break;
            case "control":
                _set.GlobalRightClickEnabled = d.GlobalRightClickEnabled; _set.RightClickModifiers = d.RightClickModifiers;
                _set.HotkeyModifiers = d.HotkeyModifiers; _set.HotkeyVirtualKey = d.HotkeyVirtualKey;
                _s.Hook.Modifiers = d.RightClickModifiers; _s.Hook.Enabled = d.GlobalRightClickEnabled;
                break;
            case "system":
                _set.LaunchAtStartup = d.LaunchAtStartup; _set.StartHidden = d.StartHidden;
                StartupManager.SetLaunchAtLogin(d.LaunchAtStartup);
                _set.AlertsEnabled = d.AlertsEnabled; _set.AlertCores = d.AlertCores; _set.AlertSeconds = d.AlertSeconds;
                _set.MemoryAlertsEnabled = d.MemoryAlertsEnabled; _set.StartupWatch = d.StartupWatch;
                Pick(AlertCpuCombo, (object)d.AlertCores); Pick(AlertSecCombo, (object)d.AlertSeconds);
                break;
            case "advanced":
                _set.HistoryEnabled = d.HistoryEnabled; _set.HistoryRetentionDays = d.HistoryRetentionDays; _set.HistoryMaxMegabytes = d.HistoryMaxMegabytes;
                _set.RulesEnabled = d.RulesEnabled;
                Pick(RetentionCombo, (object)d.HistoryRetentionDays); Pick(MaxMbCombo, (object)d.HistoryMaxMegabytes);
                break;
        }
        _loading = false;
        _set.Save();
        Load();
        _s.ApplyTheme();
        _s.ApplyHotkey();
        _s.ApplyPower();
        _s.OfferRestart();
    }

    private void Persist()
    {
        _set.Rules = _rules.Where(r => !string.IsNullOrWhiteSpace(r.ProgramName)).ToList();
        _set.Save();
    }

    // ----- Apparence -----
    /// <summary>One picture per theme: a small window drawn with its real colours. A click applies it at once.</summary>
    private void FillThemes()
    {
        Themes.Children.Clear();
        foreach (string id in new[] { "system", "light", "dark", "vice" })
        {
            var art = new Grid { Height = 74 };
            if (id == "system")
            {
                // Half light, half dark: it follows Windows.
                art.Children.Add(Preview(Skin.Light));
                var dark = Preview(Skin.Dark);
                art.Children.Add(dark);
                art.SizeChanged += (_, _) =>
                {
                    double w = art.ActualWidth, h = art.ActualHeight;
                    var half = new StreamGeometry();
                    using (var c = half.Open())
                    {
                        c.BeginFigure(new Point(w * 0.62, 0), true, true);
                        c.LineTo(new Point(w, 0), false, false); c.LineTo(new Point(w, h), false, false); c.LineTo(new Point(w * 0.38, h), false, false);
                    }
                    dark.Clip = half;
                };
            }
            else art.Children.Add(Preview(Skin.For(id, false)));
            art.SizeChanged += (_, _) => art.Clip = new RectangleGeometry(new Rect(0, 0, art.ActualWidth, art.ActualHeight), 8, 8);

            string name = Loc.T("theme." + id);
            bool on = _set.Theme == id;
            var stack = new StackPanel();
            stack.Children.Add(art);
            var label = new TextBlock { Text = name, FontSize = 13, FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal, TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 9, 0, 0) };
            label.SetResourceReference(TextBlock.ForegroundProperty, "TTextBrush");
            stack.Children.Add(label);
            var card = new RadioButton { Style = (Style)FindResource("ThemeCard"), Content = stack, GroupName = "Themes", IsChecked = on, Margin = new Thickness(0, 0, 10, 0) };
            System.Windows.Automation.AutomationProperties.SetName(card, name);
            card.Checked += (_, _) =>
            {
                if (_loading || _set.Theme == id) return;
                _set.Theme = id;
                _set.Save();
                Dispatcher.BeginInvoke(() => { _s.ApplyTheme(); FillThemes(); });
            };
            Themes.Children.Add(card);
        }
    }

    private static FrameworkElement Preview(Palette p)
    {
        static SolidColorBrush B(Color c) => new(c);
        bool vice = p == Skin.Vice;
        var g = new Grid { Background = B(p.Bg) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(26) });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        var bars = new StackPanel { Margin = new Thickness(3, 6, 3, 0) };
        for (int i = 0; i < 3; i++)
            bars.Children.Add(new Border { Height = 4, CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 0, 0, 3),
                Background = B(i == 0 ? p.Accent2 : vice ? Color.FromArgb(110, 255, 255, 255) : p.LineStrong) });
        g.Children.Add(new Border { CornerRadius = new CornerRadius(5), Margin = new Thickness(5, 5, 0, 5), Background = B(vice ? p.Accent : p.Raised), Child = bars });
        var lines = new StackPanel { Margin = new Thickness(7, 8, 7, 0) };
        foreach (int w in new[] { 34, 60, 48 })
            lines.Children.Add(new Border { Height = 4, Width = w, CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 0, 0, 6), Background = B(w == 34 ? p.Text : p.Muted) });
        lines.Children.Add(new Border { Height = 8, Width = 30, CornerRadius = new CornerRadius(3), HorizontalAlignment = HorizontalAlignment.Left, Background = B(p.Accent) });
        var page = new Border { CornerRadius = new CornerRadius(5), Margin = new Thickness(5), Background = B(p.Raised), Child = lines };
        Grid.SetColumn(page, 1);
        g.Children.Add(page);
        return g;
    }

    private void OnLanguageChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        string lang = Selected(LanguageCombo, "fr");
        if (lang == _set.Language) return;
        _set.Language = lang;
        _set.Save();
        _s.OfferRestart();
        // La page courante est détruite par le changement : on laisse d'abord finir ce gestionnaire.
        Dispatcher.BeginInvoke(_s.ChangeLanguage);
    }

    // ----- Clic droit global -----
    private void OnRightClickChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var mods = ModifierKeys2.None;
        if (ModCtrl.IsChecked == true) mods |= ModifierKeys2.Ctrl;
        if (ModShift.IsChecked == true) mods |= ModifierKeys2.Shift;
        if (ModAlt.IsChecked == true) mods |= ModifierKeys2.Alt;
        if (ModWin.IsChecked == true) mods |= ModifierKeys2.Win;
        if (mods == ModifierKeys2.None)
        {
            // Jamais de clic droit « nu » : on garde au moins un modificateur.
            mods = ModifierKeys2.Ctrl | ModifierKeys2.Shift;
            ModCtrl.IsChecked = ModShift.IsChecked = true;
            ModAlt.IsChecked = ModWin.IsChecked = false;
        }
        _set.RightClickModifiers = mods;
        _set.GlobalRightClickEnabled = RightClickToggle.IsChecked == true;
        _set.Save();
        _s.Hook.Modifiers = mods;
        _s.Hook.Enabled = _set.GlobalRightClickEnabled;
        _s.OfferRestart();
    }

    // ----- Raccourci global -----
    private void OnHotkeyFocus(object sender, RoutedEventArgs e) => HotkeyHint.Text = Loc.T("set.hotkey.press");

    private void OnHotkeyKey(object sender, KeyEventArgs e)
    {
        e.Handled = true;
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt
            or Key.LWin or Key.RWin or Key.None) return;

        var mods = ModifierKeys2.None;
        var km = Keyboard.Modifiers;
        if (km.HasFlag(ModifierKeys.Control)) mods |= ModifierKeys2.Ctrl;
        if (km.HasFlag(ModifierKeys.Shift)) mods |= ModifierKeys2.Shift;
        if (km.HasFlag(ModifierKeys.Alt)) mods |= ModifierKeys2.Alt;
        if (km.HasFlag(ModifierKeys.Windows)) mods |= ModifierKeys2.Win;
        if (mods == ModifierKeys2.None) { HotkeyHint.Text = Loc.T("set.hotkey.needmod"); return; }

        _set.HotkeyModifiers = mods;
        _set.HotkeyVirtualKey = KeyInterop.VirtualKeyFromKey(key);
        _set.Save();
        HotkeyBox.Text = HotkeyText(mods, _set.HotkeyVirtualKey);
        _s.ApplyHotkey();
        HotkeyHint.Text = Loc.T("set.hotkey.hint");
        _s.OfferRestart();
    }

    private void OnHotkeyReset(object sender, RoutedEventArgs e)
    {
        _set.HotkeyModifiers = ModifierKeys2.Ctrl | ModifierKeys2.Alt;
        _set.HotkeyVirtualKey = 0x1B;
        _set.Save();
        HotkeyBox.Text = HotkeyText(_set.HotkeyModifiers, _set.HotkeyVirtualKey);
        _s.ApplyHotkey();
        _s.OfferRestart();
    }

    public static string HotkeyText(ModifierKeys2 mods, int vk)
    {
        var sb = new StringBuilder();
        if (mods.HasFlag(ModifierKeys2.Ctrl)) sb.Append("Ctrl+");
        if (mods.HasFlag(ModifierKeys2.Alt)) sb.Append("Alt+");
        if (mods.HasFlag(ModifierKeys2.Shift)) sb.Append(Loc.T("key.shift")).Append('+');
        if (mods.HasFlag(ModifierKeys2.Win)) sb.Append("Win+");
        var key = KeyInterop.KeyFromVirtualKey(vk);
        sb.Append(key == Key.Escape ? Loc.T("key.escape") : key.ToString());
        return sb.ToString();
    }

    // ----- Démarrage, alertes, historique -----
    private void OnStartupChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        StartupManager.SetLaunchAtLogin(LaunchToggle.IsChecked == true);
        _set.LaunchAtStartup = LaunchToggle.IsChecked == true;
        _set.StartHidden = HiddenToggle.IsChecked == true;
        _set.Save();
        _s.OfferRestart();
    }

    private void OnAlertsChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _set.AlertsEnabled = AlertsToggle.IsChecked == true;
        _set.AlertCores = Selected(AlertCpuCombo, 1.0);
        _set.AlertSeconds = Selected(AlertSecCombo, 120);
        _set.MemoryAlertsEnabled = MemoryAlertsToggle.IsChecked == true;
        _set.StartupWatch = StartupWatchToggle.IsChecked == true;
        _set.Save();
        _s.ApplyPower();
    }

    private void OnHistoryChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _set.HistoryEnabled = HistoryToggle.IsChecked == true;
        _set.HistoryRetentionDays = Selected(RetentionCombo, 30);
        _set.HistoryMaxMegabytes = Selected(MaxMbCombo, 200);
        _set.Save();
        _s.ApplyPower();
        _s.OfferRestart();
    }

    // ----- Règles -----
    private void OnRulesToggle(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _set.RulesEnabled = RulesToggle.IsChecked == true;
        _set.Save();
        _s.ApplyPower();
        _s.OfferRestart();
    }

    private void OnRuleAdd(object sender, RoutedEventArgs e)
    {
        _rules.Add(new ProgramRule { ProgramName = "program.exe", Priority = PriorityLevel.BelowNormal });
        Persist();
        _s.ApplyPower();
        _s.OfferRestart();
    }

    private void OnRuleRemove(object sender, RoutedEventArgs e)
    {
        if (RulesGrid.SelectedItem is ProgramRule r) { _rules.Remove(r); Persist(); _s.OfferRestart(); }
    }

    private void OnRuleEdited(object sender, DataGridCellEditEndingEventArgs e) =>
        Dispatcher.BeginInvoke(new Action(() => { Persist(); _s.OfferRestart(); }), System.Windows.Threading.DispatcherPriority.Background);

    // ----- Journal, admin -----
    private void OnLogOpen(object sender, RoutedEventArgs e) => ActionLog.Open();
    private void OnLogClear(object sender, RoutedEventArgs e) => ActionLog.Clear();
    private void OnAdmin(object sender, RoutedEventArgs e) => _s.Actions.RelaunchAsAdmin();
}
