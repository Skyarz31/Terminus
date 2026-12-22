using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.ServiceProcess;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Terminus.Services;

namespace Terminus.Views;

public sealed record ServiceRow(string Name, string DisplayName, string StatusText, int StartValue, string StartText, string PidText, string Description);

/// <summary>Services Windows : démarrer, arrêter, redémarrer, changer le type de démarrage.</summary>
public partial class ServicesPage : UserControl, IRefreshable
{
    public void Refresh() => _ = LoadAsync();

    private readonly AppServices _s;
    private List<ServiceRow> _all = new();

    public ServicesPage(AppServices services)
    {
        InitializeComponent();
        _s = services;
        foreach (var (v, key) in new[] { (2, "svc.auto"), (3, "svc.manual"), (4, "svc.disabled") })
            StartTypeCombo.Items.Add(new ComboBoxItem { Content = Loc.T(key), Tag = v });
        StartTypeCombo.SelectedIndex = 1;
    }

    private void OnVisibleChanged(object sender, DependencyPropertyChangedEventArgs e) { if (IsVisible && _all.Count == 0) _ = LoadAsync(); }
    private void OnRefresh(object sender, RoutedEventArgs e) => _ = LoadAsync();
    private void OnSearchChanged(object sender, TextChangedEventArgs e) { if (IsLoaded) ApplyFilter(); }

    private static string StatusText(uint s) => s switch
    {
        4 => Loc.T("svc.running"), 1 => Loc.T("svc.stopped"), 2 => Loc.T("svc.starting"), 3 => Loc.T("svc.stopping"), _ => "…",
    };

    private async Task LoadAsync()
    {
        _all = await Task.Run(() => ServiceCatalog.GetAll().Select(e =>
        {
            var (start, delayed) = ServiceCatalog.GetStartType(e.Name);
            string startText = start switch
            {
                2 => delayed ? Loc.T("svc.autodelayed") : Loc.T("svc.auto"), 3 => Loc.T("svc.manual"), 4 => Loc.T("svc.disabled"), 0 => "Boot", 1 => "System", _ => "?",
            };
            return new ServiceRow(e.Name, e.DisplayName, StatusText(e.State), start, startText, e.Pid > 0 ? e.Pid.ToString() : "", e.Description);
        }).OrderBy(r => r.DisplayName, StringComparer.CurrentCultureIgnoreCase).ToList());
        ApplyFilter();
    }

    private void ApplyFilter()
    {
        string q = SearchBox.Text.Trim();
        Grid.ItemsSource = q.Length == 0 ? _all : _all.Where(r => r.DisplayName.Contains(q, StringComparison.OrdinalIgnoreCase)
            || r.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || r.Description.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    private async Task Control(Func<ServiceController, Task> action, string label)
    {
        if (Grid.SelectedItem is not ServiceRow row) return;
        string? error = null;
        if (Native.TestLock.BlocksSystem("Service " + label + " " + row.Name)) { Report("ACCESS_DENIED"); return; }
        await Task.Run(() =>
        {
            try
            {
                using var sc = new ServiceController(row.Name);
                action(sc).Wait();
            }
            catch (Exception ex)
            {
                var inner = ex is AggregateException ae ? ae.InnerException ?? ex : ex;
                bool denied = inner is InvalidOperationException { InnerException: Win32Exception { NativeErrorCode: 5 } }
                              || inner is Win32Exception { NativeErrorCode: 5 } || inner is UnauthorizedAccessException;
                error = denied ? "ACCESS_DENIED" : inner.Message;
            }
        });
        ActionLog.Write("Service " + label, row.Name, 0, error ?? "OK");
        Report(error);
        await LoadAsync();
    }

    private void Report(string? error)
    {
        if (error == null) return;
        if (error == "ACCESS_DENIED")
        {
            if (!ElevationHelper.IsElevated)
            {
                if (MessageWindow.Show(Loc.T("app.name"), Loc.T("access.heading"), Loc.T("svc.needadmin"), Loc.T("access.relaunch"))) _s.Actions.RelaunchAsAdmin();
            }
            else MessageWindow.Show(Loc.T("app.name"), Loc.T("access.heading"), Loc.T("svc.protected"));
        }
        else MessageWindow.Show(Loc.T("app.name"), Loc.T("failed.heading"), error);
    }

    private static Task Wait(ServiceController sc, ServiceControllerStatus st) =>
        Task.Run(() => sc.WaitForStatus(st, TimeSpan.FromSeconds(20)));

    private async void OnStart(object sender, RoutedEventArgs e) =>
        await Control(async sc => { sc.Start(); await Wait(sc, ServiceControllerStatus.Running); }, "démarrer");

    private async void OnStop(object sender, RoutedEventArgs e)
    {
        if (Grid.SelectedItem is not ServiceRow row || !MessageWindow.Ask(Loc.T("svc.stop.heading", row.DisplayName), Loc.T("svc.stop.body"), Loc.T("svc.stop"))) return;
        await Control(async sc => { sc.Stop(); await Wait(sc, ServiceControllerStatus.Stopped); }, "arrêter");
    }

    private async void OnRestart(object sender, RoutedEventArgs e) =>
        await Control(async sc =>
        {
            if (sc.Status != ServiceControllerStatus.Stopped) { sc.Stop(); await Wait(sc, ServiceControllerStatus.Stopped); }
            sc.Start(); await Wait(sc, ServiceControllerStatus.Running);
        }, "redémarrer");

    private async void OnApplyType(object sender, RoutedEventArgs e)
    {
        if (Grid.SelectedItem is not ServiceRow row || StartTypeCombo.SelectedItem is not ComboBoxItem item) return;
        int type = (int)item.Tag;
        string? error = await Task.Run(() => ServiceCatalog.SetStartType(row.Name, type));
        ActionLog.Write("Service type démarrage", row.Name, 0, error ?? $"OK ({type})");
        Report(error);
        await LoadAsync();
    }
}
