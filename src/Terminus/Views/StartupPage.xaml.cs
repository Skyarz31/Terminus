using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Terminus.Services;

namespace Terminus.Views;

/// <summary>Applications au démarrage (mêmes emplacements que le Gestionnaire des tâches de Windows).</summary>
public partial class StartupPage : UserControl
{
    private readonly AppServices _s;

    public StartupPage(AppServices services) { InitializeComponent(); _s = services; }

    private void OnVisibleChanged(object sender, DependencyPropertyChangedEventArgs e) { if (IsVisible) Load(); }
    private void OnRefresh(object sender, RoutedEventArgs e) => Load();

    private void Load()
    {
        List.ItemsSource = StartupManager.GetAll(_s.Settings.StartupServicesOff)
            .Select(a => new StartupRow(a, a.Enabled ? Loc.T("startup.enabled") : Loc.T("startup.disabled")))
            .OrderBy(r => r.App.Name).ToList();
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
        Load();
    }
}

public sealed record StartupRow(StartupApp App, string StatusText)
{
    public bool Enabled => App.Enabled;
    public string Name => App.Name;
    public string Location => App.Location;
    public string Command => App.Command;
}
