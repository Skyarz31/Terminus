using System;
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
        var off = _s.Settings.StartupServicesOff.ToList();
        bool expert = UiMode.Expert;
        // The list, the publishers and the icons are read off the interface thread: the page opens at once.
        List.ItemsSource = await Task.Run(() => StartupManager.GetAll(off).Select(a => StartupRow.Create(a, expert))
            .OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase).ToList());
        LoadingText.Visibility = Visibility.Collapsed;
    }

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
    public static StartupRow Create(StartupApp a, bool expert)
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
