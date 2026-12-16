using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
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

        Fill(ThemeCombo, new[] { ("auto", Loc.T("theme.auto")), ("light", Loc.T("theme.light")), ("dark", Loc.T("theme.dark")) }, _set.Theme);
        Fill(PaletteCombo, new[] { ("vice", Loc.T("palette.vice")), ("classic", Loc.T("palette.classic")) }, _set.Palette);
        Fill(LanguageCombo, new[] { ("fr", "Français"), ("en", "English") }, _set.Language);
        Fill(AlertCpuCombo, new[] { 50, 60, 70, 80, 90, 95 }.Select(v => ((object)(double)v, v + " %")), (double)_set.AlertCpuPercent);
        Fill(AlertSecCombo, new[] { 5, 10, 15, 30, 60, 120, 300 }.Select(v => ((object)v, v + " s")), _set.AlertSeconds);
        Fill(RetentionCombo, new[] { 1, 3, 7, 14, 30 }.Select(v => ((object)v, Loc.T("set.days", v))), _set.HistoryRetentionDays);
        Fill(MaxMbCombo, new[] { 50, 100, 200, 500, 1000 }.Select(v => ((object)v, v + " Mo")), _set.HistoryMaxMegabytes);

        PriorityColumn.ItemsSource = Enum.GetValues<PriorityLevel>();
        _rules = new ObservableCollection<ProgramRule>(_set.Rules);
        RulesGrid.ItemsSource = _rules;

        AboutText.Text = Loc.T("set.about.text", typeof(SettingsPage).Assembly.GetName().Version?.ToString(3) ?? "1.0.0");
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
        HistoryToggle.IsChecked = _set.HistoryEnabled;
        ExpertToggle.IsChecked = _set.ExpertMode;
        ShowExpertParts();
        RulesToggle.IsChecked = _set.RulesEnabled;
        LogPath.Text = ActionLog.FilePath;
        bool elevated = ElevationHelper.IsElevated;
        AdminText.Text = elevated ? Loc.T("set.admin.on") : Loc.T("set.admin.off");
        AdminButton.Visibility = elevated ? Visibility.Collapsed : Visibility.Visible;
        _loading = false;
    }

    private void ShowExpertParts()
    {
        var v = _set.ExpertMode ? Visibility.Visible : Visibility.Collapsed;
        ExpertSections.Visibility = v;
        AlertDetails.Visibility = v;
    }

    private void OnExpertChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _set.ExpertMode = ExpertToggle.IsChecked == true;
        _set.Save();
        ShowExpertParts();
        _s.ExpertChanged();
    }

    private void Persist()
    {
        _set.Rules = _rules.Where(r => !string.IsNullOrWhiteSpace(r.ProgramName)).ToList();
        _set.Save();
    }

    // ----- Apparence -----
    private void OnThemeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        _set.Theme = Selected(ThemeCombo, "auto");
        _set.Save();
        _s.ApplyTheme();
    }

    private void OnPaletteChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        _set.Palette = Selected(PaletteCombo, "vice");
        _set.Save();
        _s.ApplyTheme();
    }

    private void OnLanguageChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        _set.Language = Selected(LanguageCombo, "fr");
        _set.Save();
        LanguageHint.Visibility = Visibility.Visible;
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
    }

    private void OnHotkeyReset(object sender, RoutedEventArgs e)
    {
        _set.HotkeyModifiers = ModifierKeys2.Ctrl | ModifierKeys2.Alt;
        _set.HotkeyVirtualKey = 0x1B;
        _set.Save();
        HotkeyBox.Text = HotkeyText(_set.HotkeyModifiers, _set.HotkeyVirtualKey);
        _s.ApplyHotkey();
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
    }

    private void OnAlertsChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _set.AlertsEnabled = AlertsToggle.IsChecked == true;
        _set.AlertCpuPercent = Selected(AlertCpuCombo, 90.0);
        _set.AlertSeconds = Selected(AlertSecCombo, 30);
        _set.Save();
        _s.ApplyPower();
    }

    private void OnHistoryChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _set.HistoryEnabled = HistoryToggle.IsChecked == true;
        _set.HistoryRetentionDays = Selected(RetentionCombo, 7);
        _set.HistoryMaxMegabytes = Selected(MaxMbCombo, 200);
        _set.Save();
        _s.ApplyPower();
    }

    // ----- Règles -----
    private void OnRulesToggle(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _set.RulesEnabled = RulesToggle.IsChecked == true;
        _set.Save();
        _s.ApplyPower();
    }

    private void OnRuleAdd(object sender, RoutedEventArgs e)
    {
        _rules.Add(new ProgramRule { ProgramName = "programme.exe", Priority = PriorityLevel.BelowNormal });
        Persist();
        _s.ApplyPower();
    }

    private void OnRuleRemove(object sender, RoutedEventArgs e)
    {
        if (RulesGrid.SelectedItem is ProgramRule r) { _rules.Remove(r); Persist(); }
    }

    private void OnRuleEdited(object sender, DataGridCellEditEndingEventArgs e) =>
        Dispatcher.BeginInvoke(new Action(Persist), System.Windows.Threading.DispatcherPriority.Background);

    // ----- Journal, admin -----
    private void OnLogOpen(object sender, RoutedEventArgs e) => ActionLog.Open();
    private void OnLogClear(object sender, RoutedEventArgs e) => ActionLog.Clear();
    private void OnAdmin(object sender, RoutedEventArgs e) => _s.Actions.RelaunchAsAdmin();
}
