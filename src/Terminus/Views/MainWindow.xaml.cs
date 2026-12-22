using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Terminus.Services;
using SymbolIcon = Wpf.Ui.Controls.SymbolIcon;
using SymbolRegular = Wpf.Ui.Controls.SymbolRegular;

namespace Terminus.Views;

/// <summary>A page that F5 refreshes.</summary>
public interface IRefreshable { void Refresh(); }

/// <summary>Fenêtre principale : menu de navigation à gauche, page courante à droite.</summary>
public partial class MainWindow
{
    private readonly AppServices _s;
    private readonly Dictionary<string, UIElement> _pages = new();
    private bool _building = true;

    // Les pages « grand public » d'abord ; les pages techniques ne s'affichent qu'en mode expert.
    private static readonly (string Id, string Key, SymbolRegular Icon, bool Expert)[] Entries =
    {
        ("processes", "nav.processes", SymbolRegular.AppsListDetail24, false),
        ("performance", "nav.perf", SymbolRegular.DataArea24, false),
        ("locks", "nav.locks", SymbolRegular.LockClosed24, false),
        ("startup", "nav.startup", SymbolRegular.Rocket24, false),
        ("checks", "nav.checks", SymbolRegular.ShieldCheckmark24, false),
        ("connections", "nav.connections", SymbolRegular.Globe24, true),
        ("history", "nav.history", SymbolRegular.History24, true),
        ("services", "nav.services", SymbolRegular.Settings24, true),
    };

    public MainWindow(AppServices services)
    {
        InitializeComponent();
        Skin.AnimateStateChanges(this);
        _s = services;
        ExpertBtn.Content = Loc.T("set.expert");
        ExpertBtn.ToolTip = Loc.T("set.expert.hint");
        ExpertBtn.IsChecked = _s.Settings.ExpertMode;
        SkinRail();
        Skin.Applied += SkinRail;
        Closed += (_, _) => Skin.Applied -= SkinRail;
        BuildNav("processes");
        UpdateVersionBadge();
        UpdateChecker.AvailabilityChanged += OnAvailabilityChanged;
        Closed += (_, _) => UpdateChecker.AvailabilityChanged -= OnAvailabilityChanged;
        _s.RestartPendingChanged += OnRestartPendingChanged;
        Closed += (_, _) => _s.RestartPendingChanged -= OnRestartPendingChanged;
        Closed += (_, _) => (_pages.GetValueOrDefault("processes") as ProcessesPage)?.Detach();
        // Fenêtre recréée (changement de langue) : le bandeau revient s'il était affiché.
        if (_s.RestartPending) SetRestartBar(true, animate: false);
    }

    // ----- Bandeau « Redémarrer » après un changement de réglage -----

    private void OnRestartPendingChanged() => Dispatcher.BeginInvoke(() => SetRestartBar(_s.RestartPending, animate: true));

    private void OnRestartNow(object sender, RoutedEventArgs e)
    {
        RestartNowBtn.IsEnabled = false;
        _s.Restart();
        RestartNowBtn.IsEnabled = true;   // seulement si le redémarrage a échoué (sinon l'appli est déjà fermée)
    }

    private void OnRestartLater(object sender, RoutedEventArgs e) => _s.DismissRestart();

    private void SetRestartBar(bool show, bool animate)
    {
        bool visible = RestartBar.Visibility == Visibility.Visible && RestartBar.Opacity > 0.5;
        if (show == visible && animate) return;
        var ease = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut };
        var duration = TimeSpan.FromMilliseconds(animate ? 260 : 0);
        if (show)
        {
            RestartBar.Visibility = Visibility.Visible;
            RestartBar.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(1, duration) { EasingFunction = ease });
            RestartBarShift.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty,
                new System.Windows.Media.Animation.DoubleAnimation(0, duration) { EasingFunction = ease });
        }
        else
        {
            var fade = new System.Windows.Media.Animation.DoubleAnimation(0, TimeSpan.FromMilliseconds(animate ? 180 : 0));
            fade.Completed += (_, _) => { if (!_s.RestartPending) RestartBar.Visibility = Visibility.Collapsed; };
            RestartBar.BeginAnimation(OpacityProperty, fade);
            RestartBarShift.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty,
                new System.Windows.Media.Animation.DoubleAnimation(24, TimeSpan.FromMilliseconds(animate ? 180 : 0)));
        }
    }

    private void OnAvailabilityChanged() => Dispatcher.BeginInvoke(UpdateVersionBadge);

    private void OnVersionClick(object sender, RoutedEventArgs e) => VersionsWindow.Show(_s, this);

    /// <summary>« v1.6.6 » en gris ; « ↑ 1.7.0 » en pastille pleine (couleur d'accent) quand une version plus récente est publiée.</summary>
    private void UpdateVersionBadge()
    {
        var available = UpdateChecker.Available;
        bool newer = available != null && available > Updater.Current;
        VersionBadgeText.Text = newer ? "↑ " + available : "v" + Updater.Current;
        // a newer version: a filled accent pill with white text, hard to miss; otherwise a faint label
        if (newer) VersionBadgeText.Foreground = System.Windows.Media.Brushes.White;
        else VersionBadgeText.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, CurrentPageId == "settings" ? "TAccentBrush" : "TFaintBrush");   // readable on the selected row too
        if (newer) VersionBadge.SetResourceReference(System.Windows.Controls.Control.BorderBrushProperty, "TAccentBrush");
        else VersionBadge.BorderBrush = System.Windows.Media.Brushes.Transparent;
        if (newer) VersionBadge.SetResourceReference(System.Windows.Controls.Control.BackgroundProperty, "TAccentBrush");
        else VersionBadge.Background = System.Windows.Media.Brushes.Transparent;
        VersionBadge.ToolTip = newer ? Loc.T("upd.badge.new", available!) : Loc.T("upd.badge.tip");
    }

    /// <summary>(Re)construit le menu de gauche selon le mode expert, en gardant la page courante si possible.</summary>
    private void BuildNav(string select)
    {
        _building = true;
        Nav.Items.Clear();
        NavFoot.Items.Clear();
        foreach (var (id, key, icon, expert) in Entries)
        {
            if (expert && !_s.Settings.ExpertMode) continue;
            Nav.Items.Add(MakeNavItem(id, key, icon));
        }
        NavFoot.Items.Add(MakeNavItem("about", "set.tab.about", SymbolRegular.Info24));
        NavFoot.Items.Add(MakeNavItem("settings", "nav.settings", SymbolRegular.Options24));
        _building = false;
        // Pied du rail : seulement ce qui compte (administrateur, mode expert).
        RailMode.Text = string.Join("  ·  ", new[]
        {
            ElevationHelper.IsElevated ? Loc.T("rail.admin") : "",
        }.Where(t => t.Length > 0));
        RailMode.Visibility = RailMode.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        Nav.SelectedIndex = -1;
        NavFoot.SelectedIndex = -1;
        if (FootIndex(select) is var foot and >= 0) { NavFoot.SelectedIndex = foot; return; }
        int index = 0;
        for (int i = 0; i < Nav.Items.Count; i++)
            if (Nav.Items[i] is ListBoxItem { Tag: string t } && t == select) index = i;
        Nav.SelectedIndex = index;
    }

    private static int FootIndex(string id) => id == "about" ? 0 : id == "settings" ? 1 : -1;

    /// <summary>The rail is a floating card; Vice City paints it blue, with its own text and selection colours.</summary>
    private void SkinRail()
    {
        Rail.Resources = Skin.RailResources();
        bool vice = Skin.Current == Skin.Vice;
        Rail.SetResourceReference(Border.BackgroundProperty, "TRaisedBrush");
        Rail.SetResourceReference(Border.BorderBrushProperty, "TLineBrush");
        if (!vice) return;
        Rail.Background = Skin.Accent;
        Rail.BorderBrush = System.Windows.Media.Brushes.Transparent;
    }

    private static ListBoxItem MakeNavItem(string id, string key, SymbolRegular icon)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        panel.Children.Add(new SymbolIcon(icon) { FontSize = 18, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center });
        panel.Children.Add(new TextBlock { Text = Loc.T(key), FontSize = 14, FontWeight = FontWeights.Medium,
            TextWrapping = TextWrapping.Wrap, MaxWidth = 152, VerticalAlignment = VerticalAlignment.Center });
        var item = new ListBoxItem { Content = panel, Tag = id };
        System.Windows.Automation.AutomationProperties.SetName(item, Loc.T(key));
        return item;
    }

    public string CurrentPageId =>
        Nav.SelectedItem is ListBoxItem { Tag: string id } ? id
        : NavFoot.SelectedItem is ListBoxItem { Tag: string foot } ? foot : "processes";

    /// <summary>Clic sur le bouton « Mode expert » du rail.</summary>
    private void OnExpertClick(object sender, RoutedEventArgs e)
    {
        _s.Settings.ExpertMode = ExpertBtn.IsChecked == true;
        _s.Settings.Save();
        _s.ExpertChanged();
    }

    /// <summary>Le mode expert vient de changer.</summary>
    public void ApplyExpert()
    {
        string current = CurrentPageId;
        if (!_s.Settings.ExpertMode && Entries.Any(e => e.Id == current && e.Expert)) current = "processes";
        ExpertBtn.IsChecked = _s.Settings.ExpertMode;
        BuildNav(current);
        (_pages.GetValueOrDefault("settings") as SettingsPage)?.RefreshExpert();
        (_pages.GetValueOrDefault("performance") as PerformancePage)?.RefreshExpert();
        if (_pages.TryGetValue("processes", out var p)) ((ProcessesPage)p).ApplyColumns();
    }

    private void OnNavChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_building || sender is not ListBox { SelectedItem: ListBoxItem { Tag: string id } } list) return;
        // Un seul élément est sélectionné dans tout le rail, en haut comme en bas.
        _building = true;
        (list == Nav ? NavFoot : Nav).SelectedIndex = -1;
        _building = false;
        UpdateVersionBadge();
        PageHost.Content = GetPage(id);
    }

    /// <summary>Affiche une page par son identifiant (utilisé aussi par l'icône de notification).</summary>
    public void ShowPage(string id)
    {
        if (FootIndex(id) is var foot and >= 0) { NavFoot.SelectedIndex = -1; NavFoot.SelectedIndex = foot; return; }
        for (int i = 0; i < Nav.Items.Count; i++)
            if (Nav.Items[i] is ListBoxItem { Tag: string t } && t == id) { Nav.SelectedIndex = i; break; }
    }

    public UIElement GetPage(string id)
    {
        if (_pages.TryGetValue(id, out var page)) return page;
        page = id switch
        {
            "processes" => new ProcessesPage(_s.Vm, _s.Settings, _s.Procs, _s.Actions, _s.Menus),
            "connections" => new ConnectionsPage(_s),
            "performance" => new PerformancePage(),
            "locks" => new FileLocksPage(_s),
            "history" => new HistoryPage(_s),
            "services" => new ServicesPage(_s),
            "startup" => new StartupPage(_s),
            "checks" => new ChecksPage(_s),
            "settings" => new SettingsPage(_s),
            "about" => new AboutPage(_s),
            _ => new TextBlock(),
        };
        _pages[id] = page;
        return page;
    }

    // ----- Glisser un fichier ou un dossier : « Qui utilise ce fichier ? » -----
    private void OnDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files)
        {
            ShowPage("locks");
            ((FileLocksPage)GetPage("locks")).Check(files[0]);
        }
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        if (e.Key == Key.F5)
        {
            _s.Procs.RequestRefresh();
            (PageHost.Content as IRefreshable)?.Refresh();
            e.Handled = true;
        }
        else if (ctrl && e.Key == Key.F)
        {
            ShowPage("processes");
            ((ProcessesPage)GetPage("processes")).FocusSearch();
            e.Handled = true;
        }
    }

    /// <summary>Fermer la fenêtre la cache seulement : Terminus reste dans la zone de notification.</summary>
    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_s.Exiting || _s.Reloading) return;
        e.Cancel = true;
        Hide();
    }

    private void OnVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        bool visible = IsVisible;
        // Fenêtre visible : priorité légèrement élevée pour rester réactif même CPU saturé.
        try { Process.GetCurrentProcess().PriorityClass = visible ? ProcessPriorityClass.AboveNormal : ProcessPriorityClass.Normal; } catch { }
        _s.ApplyPower();
        if (visible) _s.Procs.RequestRefresh();
    }
}
