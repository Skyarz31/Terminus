using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SymbolIcon = Wpf.Ui.Controls.SymbolIcon;
using SymbolRegular = Wpf.Ui.Controls.SymbolRegular;

namespace Terminus.Views;

/// <summary>Fenêtre principale : menu de navigation à gauche, page courante à droite.</summary>
public partial class MainWindow
{
    private readonly AppServices _s;
    private readonly Dictionary<string, UIElement> _pages = new();
    private bool _building = true;

    private static readonly (string Id, SymbolRegular Icon, string Key)[] Entries =
    {
        ("processes", SymbolRegular.AppsListDetail24, "nav.processes"),
        ("connections", SymbolRegular.Globe24, "nav.connections"),
        ("locks", SymbolRegular.LockClosed24, "nav.locks"),
        ("history", SymbolRegular.History24, "nav.history"),
        ("services", SymbolRegular.Settings24, "nav.services"),
        ("startup", SymbolRegular.Rocket24, "nav.startup"),
        ("settings", SymbolRegular.Options24, "nav.settings"),
    };

    public MainWindow(AppServices services)
    {
        InitializeComponent();
        _s = services;
        foreach (var (id, icon, key) in Entries)
        {
            var panel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(4, 6, 4, 6) };
            panel.Children.Add(new SymbolIcon(icon) { Margin = new Thickness(0, 0, 12, 0), FontSize = 18 });
            panel.Children.Add(new TextBlock { Text = Loc.T(key), VerticalAlignment = VerticalAlignment.Center });
            Nav.Items.Add(new ListBoxItem { Content = panel, Tag = id });
        }
        _building = false;
        Nav.SelectedIndex = 0;
    }

    private void OnNavChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_building || Nav.SelectedItem is not ListBoxItem { Tag: string id }) return;
        PageHost.Content = GetPage(id);
    }

    /// <summary>Affiche une page par son identifiant (utilisé aussi par l'icône de notification).</summary>
    public void ShowPage(string id)
    {
        for (int i = 0; i < Entries.Length; i++)
            if (Entries[i].Id == id) { Nav.SelectedIndex = i; break; }
    }

    public UIElement GetPage(string id)
    {
        if (_pages.TryGetValue(id, out var page)) return page;
        page = id switch
        {
            "processes" => new ProcessesPage(_s.Vm, _s.Settings, _s.Procs, _s.Actions, _s.Menus),
            "connections" => new ConnectionsPage(_s),
            "locks" => new FileLocksPage(_s),
            "history" => new HistoryPage(_s),
            "services" => new ServicesPage(_s),
            "startup" => new StartupPage(_s),
            "settings" => new SettingsPage(_s),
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
        if (_s.Exiting) return;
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
