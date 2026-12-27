using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Terminus.Services;

namespace Terminus.Views;

/// <summary>Applications au démarrage (mêmes emplacements que le Gestionnaire des tâches de Windows).</summary>
public partial class StartupPage : UserControl, IRefreshable
{
    public void Refresh() => _ = LoadAsync();

    private readonly AppServices _s;

    public StartupPage(AppServices services) { InitializeComponent(); _s = services; }

    private void OnVisibleChanged(object sender, DependencyPropertyChangedEventArgs e) { if (IsVisible) _ = LoadAsync(); }
    private void OnRefresh(object sender, RoutedEventArgs e) => _ = LoadAsync();

    private async Task LoadAsync()
    {
        int turn = ++_turn;
        try
        {
            var off = _s.Settings.StartupServicesOff.ToList();
            bool expert = UiMode.Expert;
            // Everything is read off the interface thread. The names show at once; the publishers and the icons follow,
            // since checking a signature can be slow (big file, sleeping disk) and must never leave the page empty.
            var apps = await Task.Run(() => StartupManager.GetAll(off));
            if (turn != _turn) return;
            List.ItemsSource = Sorted(apps.Select(a => StartupRow.Basic(a, expert)));
            LoadingText.Visibility = Visibility.Collapsed;
            var full = await Task.Run(() => Sorted(apps.Select(a => StartupRow.Create(a, expert))));
            if (turn == _turn) List.ItemsSource = full;
        }
        catch (Exception ex)
        {
            ActionLog.Write("Startup page", "Terminus", Environment.ProcessId, ex.ToString());
            if (turn != _turn) return;
            LoadingText.Text = Loc.T("startup.error", ex.Message);
            LoadingText.Visibility = Visibility.Visible;
        }
    }

    /// <summary>Only the latest reading is shown when several overlap.</summary>
    private int _turn;

    private static List<StartupRow> Sorted(IEnumerable<StartupRow> rows) => rows.OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase).ToList();

    private void OnRowEnable(object sender, RoutedEventArgs e) => Set(sender, true);
    private void OnRowDisable(object sender, RoutedEventArgs e) => Set(sender, false);

    private void RememberService(string service, bool off)
    {
        var set = _s.Settings;
        set.StartupServicesOff.RemoveAll(n => n.Equals(service, System.StringComparison.OrdinalIgnoreCase));
        if (off) set.StartupServicesOff.Add(service);
        set.Save();
    }

    private void Set(object sender, bool enabled)
    {
        if ((sender as FrameworkElement)?.DataContext is not StartupRow row) return;
        string? error = StartupManager.SetEnabled(row.App, enabled);
        ActionLog.Write(enabled ? "Démarrage activé" : "Démarrage désactivé", row.App.Name, 0, error ?? "OK");
        if (error == null && row.App.ServiceName.Length > 0) RememberService(row.App.ServiceName, off: !enabled);
        if (error == "ACCESS_DENIED")
        {
            if (!ElevationHelper.IsElevated && MessageWindow.Show(Loc.T("app.name"), Loc.T("access.heading"), Loc.T("startup.needadmin"), Loc.T("access.relaunch")))
                _s.Actions.RelaunchAsAdmin();
        }
        else if (error != null) MessageWindow.Show(Loc.T("app.name"), Loc.T("failed.heading"), error);
        _ = LoadAsync();
    }
}

public sealed record StartupRow(StartupApp App, string StatusText, string Detail, ImageSource? Icon)
{
    /// <summary>The row without what has to be read in the program's file.</summary>
    public static StartupRow Basic(StartupApp a, bool expert) =>
        new(a, Loc.T(a.Enabled ? "startup.enabled" : "startup.disabled"), expert ? a.Command : "", null);

    /// <summary>The complete row; a program whose file cannot be read keeps its basic one.</summary>
    public static StartupRow Create(StartupApp a, bool expert)
    {
        try { return Read(a, expert); }
        catch { return Basic(a, expert); }
    }

    private static StartupRow Read(StartupApp a, bool expert)
    {
        string? exe = a.PackageKey.Length > 0 ? null : StartupManager.CommandTarget(a.Command);
        exe = exe != null && File.Exists(exe) ? exe : null;
        var info = exe != null ? FileMetadata.GetNow(exe) : null;
        string publisher = info == null ? "" : info.Publisher.Length > 0 ? info.Publisher : info.Company;
        // A command line means nothing to most people: the publisher does. The command stays in the tooltip, and in expert mode.
        string detail = expert ? a.Command : publisher.Length > 0 ? publisher : exe != null ? Path.GetFileName(exe) : "";
        return new StartupRow(a, Loc.T(a.Enabled ? "startup.enabled" : "startup.disabled"), detail, exe != null ? IconCache.GetNow(exe) : null);
    }

    public bool Enabled => App.Enabled;
    public string Name => App.Name.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) ? App.Name[..^4] : App.Name;
    public Visibility DetailVisibility => Detail.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    public string Location => App.Location;
    public string Command => App.Command;
}
