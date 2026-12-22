using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Terminus.Services;

namespace Terminus.Views;

public sealed record ConnRow(ConnectionInfo Info, string ProcessName)
{
    public string Protocol => Info.Protocol;
    public int Pid => Info.Pid;
    public string Local => $"{Info.LocalAddress}:{Info.LocalPort}";
    public string Remote => Info.RemotePort == 0 && Info.RemoteAddress == "*" ? "*" : $"{Info.RemoteAddress}:{Info.RemotePort}";
    public string State => Info.State;
}

/// <summary>Connexions TCP/UDP avec leur processus, recherche par port exact, fermeture d'une connexion.</summary>
public partial class ConnectionsPage : UserControl, IRefreshable
{
    public void Refresh() => _ = LoadAsync();

    private readonly AppServices _s;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(3) };
    private List<ConnRow> _all = new();
    private bool _busy;

    public ConnectionsPage(AppServices services)
    {
        InitializeComponent();
        _s = services;
        _timer.Tick += (_, _) => _ = LoadAsync();
    }

    private void OnVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        // Actualisation automatique uniquement tant que la page est visible.
        if (IsVisible) { _ = LoadAsync(); _timer.Start(); } else _timer.Stop();
    }

    private async Task LoadAsync()
    {
        if (_busy) return;
        _busy = true;
        try
        {
            var names = (_s.Procs.Last?.Processes ?? new()).ToDictionary(p => p.Pid, p => p.Name);
            var rows = await Task.Run(() => NetworkService.GetConnections()
                .Select(c => new ConnRow(c, names.TryGetValue(c.Pid, out var n) ? n : (c.Pid == 0 ? "" : $"PID {c.Pid}"))).ToList());
            _all = rows;
            ApplyFilter();
        }
        finally { _busy = false; }
    }

    private void ApplyFilter()
    {
        string q = SearchBox.Text.Trim();
        IEnumerable<ConnRow> rows = _all;
        if (ListenOnly.IsChecked == true) rows = rows.Where(r => r.Info.IsListening);
        if (q.Length > 0)
        {
            if (int.TryParse(q, out int port))
                rows = rows.Where(r => r.Info.LocalPort == port || r.Info.RemotePort == port);
            else
                rows = rows.Where(r => r.ProcessName.Contains(q, StringComparison.OrdinalIgnoreCase)
                    || r.Local.Contains(q, StringComparison.OrdinalIgnoreCase) || r.Remote.Contains(q, StringComparison.OrdinalIgnoreCase));
        }
        // Connections that belong to nobody any more (just closed) go last: they are the least interesting ones.
        var list = rows.OrderBy(r => r.Pid == 0).ThenBy(r => r.ProcessName, StringComparer.CurrentCultureIgnoreCase).ThenBy(r => r.Info.LocalPort).ToList();
        var selected = (Grid.SelectedItem as ConnRow)?.Info;
        Grid.ItemsSource = list;
        // The list is rebuilt every 3 s: keep the selected connection selected.
        if (selected != null) Grid.SelectedItem = list.FirstOrDefault(r => r.Info == selected);
        CountText.Text = Loc.T("conn.count", list.Count);
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e) { if (IsLoaded) ApplyFilter(); }
    private void OnFilterChanged(object sender, RoutedEventArgs e) => ApplyFilter();
    private void OnRefresh(object sender, RoutedEventArgs e) => _ = LoadAsync();

    private async void OnCloseConnection(object sender, RoutedEventArgs e)
    {
        if (Grid.SelectedItem is not ConnRow row) return;
        string? error = NetworkService.CloseConnection(row.Info);
        Terminus.Services.ActionLog.Write("Fermeture connexion", row.ProcessName, row.Pid, error ?? "OK");
        if (error == "ACCESS_DENIED")
        {
            if (!ElevationHelper.IsElevated
                && MessageWindow.Show(Loc.T("app.name"), Loc.T("access.heading"), Loc.T("conn.needadmin"), Loc.T("access.relaunch")))
                _s.Actions.RelaunchAsAdmin();
            else if (ElevationHelper.IsElevated)
                MessageWindow.Show(Loc.T("app.name"), Loc.T("access.heading"), Loc.T("net.closefailed", "5"));
        }
        else if (error != null) MessageWindow.Show(Loc.T("app.name"), Loc.T("failed.heading"), error);
        await LoadAsync();
    }
}
