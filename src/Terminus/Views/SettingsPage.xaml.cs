using System.Diagnostics;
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
        Fill(LanguageCombo, Loc.Languages.Select(l => (l.Code, l.Name)), _set.Language);
        Fill(AlertCpuCombo, new[] { 50, 60, 70, 80, 90, 95 }.Select(v => ((object)(double)v, v + " %")), (double)_set.AlertCpuPercent);
        Fill(AlertSecCombo, new[] { 5, 10, 15, 30, 60, 120, 300 }.Select(v => ((object)v, v + " s")), _set.AlertSeconds);
        Fill(RetentionCombo, new[] { 1, 3, 7, 14, 30 }.Select(v => ((object)v, Loc.T("set.days", v))), _set.HistoryRetentionDays);
        Fill(MaxMbCombo, new[] { 50, 100, 200, 500, 1000 }.Select(v => ((object)v, v + " MB")), _set.HistoryMaxMegabytes);

        PriorityColumn.ItemsSource = Enum.GetValues<PriorityLevel>();
        _rules = new ObservableCollection<ProgramRule>(_set.Rules);
        RulesGrid.ItemsSource = _rules;

        Action onSaved = () => Dispatcher.BeginInvoke(new Action(FlashSaved));
        Loaded += (_, _) => AppSettings.Saved += onSaved;
        Unloaded += (_, _) => AppSettings.Saved -= onSaved;

        AboutText.Text = Loc.T("set.about.text", typeof(SettingsPage).Assembly.GetName().Version?.ToString(3) ?? "1.0.0", "Skyarz");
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
        AutoReportErrorToggle.IsChecked = _set.AutoReportOnError;
        AutoReportDailyToggle.IsChecked = _set.AutoReportDaily;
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
            ("appearance", PanelAppearance), ("control", PanelControl), ("system", PanelSystem), ("advanced", PanelAdvanced), ("about", PanelAbout),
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
        ResetTabLink.Visibility = tab == "about" ? Visibility.Collapsed : Visibility.Visible;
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
                _set.Theme = d.Theme; _set.Palette = d.Palette;
                Pick(ThemeCombo, d.Theme); Pick(PaletteCombo, d.Palette);
                break;
            case "control":
                _set.GlobalRightClickEnabled = d.GlobalRightClickEnabled; _set.RightClickModifiers = d.RightClickModifiers;
                _set.HotkeyModifiers = d.HotkeyModifiers; _set.HotkeyVirtualKey = d.HotkeyVirtualKey;
                _s.Hook.Modifiers = d.RightClickModifiers; _s.Hook.Enabled = d.GlobalRightClickEnabled;
                break;
            case "system":
                _set.LaunchAtStartup = d.LaunchAtStartup; _set.StartHidden = d.StartHidden;
                StartupManager.SetLaunchAtLogin(d.LaunchAtStartup);
                _set.AlertsEnabled = d.AlertsEnabled; _set.AlertCpuPercent = d.AlertCpuPercent; _set.AlertSeconds = d.AlertSeconds;
                Pick(AlertCpuCombo, (object)(double)d.AlertCpuPercent); Pick(AlertSecCombo, (object)d.AlertSeconds);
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

    private void OnDiscordNavigate(object sender, System.Windows.Navigation.RequestNavigateEventArgs e)
    {
        e.Handled = true;
        try { Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true }); } catch { }
    }

    private void OnLanguageChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        string lang = Selected(LanguageCombo, "fr");
        if (lang == _set.Language) return;
        _set.Language = lang;
        _set.Save();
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
        _set.HistoryRetentionDays = Selected(RetentionCombo, 30);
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
        _rules.Add(new ProgramRule { ProgramName = "program.exe", Priority = PriorityLevel.BelowNormal });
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
    private void OnAutoReport(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _set.AutoReportOnError = AutoReportErrorToggle.IsChecked == true;
        _set.AutoReportDaily = AutoReportDailyToggle.IsChecked == true;
        _set.Save();
    }

    private void OnReportFolder(object sender, RoutedEventArgs e) => DiagnosticsReport.OpenFolder();

    private async void OnReportExport(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            FileName = $"terminus-rapport-{DateTime.Now:yyyyMMdd-HHmm}.zip",
            Filter = Loc.T("diag.filter") + " (*.zip)|*.zip",
            DefaultExt = ".zip",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
        };
        if (dlg.ShowDialog() != true) return;
        string target = dlg.FileName;
        try
        {
            string path = await System.Threading.Tasks.Task.Run(() => DiagnosticsReport.Create(_s, "manuel", target));
            ReportStatus.Text = Loc.T("diag.done", path);
        }
        catch (Exception ex) { ReportStatus.Text = Loc.T("diag.failed", ex.Message); }
        ReportStatus.Visibility = Visibility.Visible;
    }

    private void OnLogOpen(object sender, RoutedEventArgs e) => ActionLog.Open();
    private void OnLogClear(object sender, RoutedEventArgs e) => ActionLog.Clear();
    private void OnAdmin(object sender, RoutedEventArgs e) => _s.Actions.RelaunchAsAdmin();
}
