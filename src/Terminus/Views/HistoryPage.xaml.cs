using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Terminus.Core;
using Terminus.Services;

namespace Terminus.Views;

public sealed record TopRow(string Name, int Pid, string CpuText, string RamText, string DiskText);

/// <summary>Historique local : courbes système ou d'un programme ; un clic sur la courbe liste les processus les plus actifs à cet instant.</summary>
public partial class HistoryPage : UserControl, IRefreshable
{
    public void Refresh() => _ = LoadAsync();

    private readonly AppServices _s;
    private bool _loading = true;

    public HistoryPage(AppServices services)
    {
        InitializeComponent();
        _s = services;
        foreach (var (hours, key) in new[] { (1, "range.1h"), (6, "range.6h"), (24, "range.24h"), (168, "range.7d") })
            RangeCombo.Items.Add(new ComboBoxItem { Content = Loc.T(key), Tag = hours });
        foreach (var (id, key) in new[] { ("cpu", "col.cpu"), ("ram", "col.ram"), ("disk", "col.disk"), ("net", "col.net") })
            MetricCombo.Items.Add(new ComboBoxItem { Content = Loc.T(key), Tag = id });
        RangeCombo.SelectedIndex = 0;
        MetricCombo.SelectedIndex = 0;
        Chart.TimeClicked += OnTimeClicked;
        _loading = false;
    }

    private void OnVisibleChanged(object sender, DependencyPropertyChangedEventArgs e) { if (IsVisible) _ = LoadAsync(); }
    private void OnChanged(object sender, SelectionChangedEventArgs e) { if (!_loading) _ = LoadAsync(); }
    private void OnRefresh(object sender, RoutedEventArgs e) => _ = LoadAsync();
    private void OnProcessKey(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) _ = LoadAsync(); }

    private async Task LoadAsync()
    {
        var store = _s.History;
        if (store == null) { TopTitle.Text = Loc.T("history.unavailable"); return; }
        try { await LoadCoreAsync(store); }
        catch (Exception ex)
        {
            ActionLog.Write("Historique illisible", "Terminus", Environment.ProcessId, ex.Message);
            TopTitle.Text = Loc.T("history.unavailable");
        }
    }

    private async Task LoadCoreAsync(HistoryStore store)
    {
        if (RangeCombo.SelectedItem is not ComboBoxItem range || MetricCombo.SelectedItem is not ComboBoxItem metric) return;
        int hours = (int)range.Tag;
        string m = (string)metric.Tag;
        string proc = ProcessBox.Text.Trim();
        DateTime to = DateTime.Now, from = to.AddHours(-hours);

        var points = await Task.Run(() =>
        {
            if (proc.Length == 0)
                return store.GetSystem(from, to).Select(p => (p.Time, m switch
                {
                    "cpu" => p.Cpu, "ram" => p.RamPercent, "disk" => p.DiskBps, _ => p.NetBps,
                })).ToList();
            return store.GetProcess(proc, from, to).Select(p => (p.Time, m switch
            {
                "ram" => (double)p.Ram, "disk" => p.DiskBps, _ => p.Cpu,
            })).ToList();
        });

        bool percent = m == "cpu" || (m == "ram" && proc.Length == 0);
        Chart.FixedMax = percent && proc.Length == 0 ? 100 : null;
        Chart.ValueFormat = m switch
        {
            "cpu" => v => v.ToString("0") + " %",
            "ram" when proc.Length == 0 => v => v.ToString("0") + " %",
            "ram" => v => Format.Bytes(v),
            _ => v => Format.Rate(v),
        };
        Chart.SetData(points);
        SizeText.Text = Loc.T("history.size", Format.Bytes(store.SizeOnDisk()));
        TopGrid.ItemsSource = null;
        TopTitle.Text = Loc.T("history.clickhint");
    }

    private async void OnTimeClicked(DateTime t)
    {
        var store = _s.History;
        if (store == null) return;
        var rows = await Task.Run(() => store.GetTopAt(t).Select(p =>
            new TopRow(p.Name, p.Pid, Format.Percent(p.Cpu), Format.Bytes(p.Ram), Format.Rate(p.DiskBps))).ToList());
        TopTitle.Text = Loc.T("history.topat", t.ToString("g"));
        TopGrid.ItemsSource = rows;
    }

    private async void OnClear(object sender, RoutedEventArgs e)
    {
        if (_s.History is not { } store || !MessageWindow.Ask(Loc.T("history.clear.heading"), Loc.T("history.clear.body"), Loc.T("history.clear"))) return;
        await Task.Run(store.Clear);
        await LoadAsync();
    }
}
