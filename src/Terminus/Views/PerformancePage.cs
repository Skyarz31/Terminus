using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Terminus.Core;
using Terminus.Services;
using TextBlock = System.Windows.Controls.TextBlock;

namespace Terminus.Views;

/// <summary>
/// « Performances », comme dans le Gestionnaire des tâches : processeur, mémoire, chaque disque, chaque carte réseau, GPU.
/// Mode simple = l'essentiel ; mode expert = les détails en plus. Les mesures ne tournent que quand la page est visible.
/// </summary>
public sealed class PerformancePage : UserControl, IRefreshable
{
    public void Refresh() => Tick();

    private const int Points = 60;

    private sealed class Item
    {
        public string Id = "";
        public Border Card = null!;
        public TextBlock Title = null!, Sub = null!;
        public Sparkline Mini = null!;
        public readonly Queue<double> History = new();
        public string Brush = "TAccentBrush";
        public bool Percent = true; // sinon : échelle automatique (débit)
    }

    private sealed record Stat(string Label, Func<PerfSample, string> Get, bool Expert);

    private readonly PerformanceService _svc = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly Dictionary<string, Item> _items = new();
    private readonly StackPanel _list = new();
    private readonly TextBlock _detailTitle = new(), _detailSub = new(), _scaleTop = new(), _loading = new();
    private readonly Sparkline _big = new() { Height = 230, Capacity = Points };
    private readonly WrapPanel _stats = new(), _statsExpert = new();
    private readonly Border _expertBox = new();
    private readonly List<TextBlock> _statValues = new(), _statValuesExpert = new();
    private List<Stat> _shown = new();
    private string _selected = "cpu";
    private string _builtFor = "";
    private bool _builtExpert;
    private bool _busy;
    private PerfSample? _last;
#if DEBUG
    private bool _testApplied;
#endif

    public PerformancePage()
    {
        var root = new Grid();
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(270) });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var title = new TextBlock { Text = Loc.T("nav.perf"), FontSize = 24, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 14) };
        Grid.SetColumnSpan(title, 2);
        root.Children.Add(title);

        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _list, Margin = new Thickness(0, 0, 14, 0) };
        Grid.SetRow(scroll, 1);
        root.Children.Add(scroll);

        // Détail
        var detail = new StackPanel();
        var head = new Grid();
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _detailTitle.FontSize = 22; _detailTitle.FontWeight = FontWeights.SemiBold;
        _detailSub.SetResourceReference(TextBlock.ForegroundProperty, "TMutedBrush");
        _detailSub.VerticalAlignment = VerticalAlignment.Bottom; _detailSub.TextTrimming = TextTrimming.CharacterEllipsis; _detailSub.Margin = new Thickness(16, 0, 0, 3);
        head.Children.Add(_detailTitle);
        Grid.SetColumn(_detailSub, 1); head.Children.Add(_detailSub);
        detail.Children.Add(head);

        var caption = new Grid { Margin = new Thickness(0, 10, 0, 4) };
        var left = new TextBlock { Text = Loc.T("perf.graph"), FontSize = 12 };
        left.SetResourceReference(TextBlock.ForegroundProperty, "TMutedBrush");
        _scaleTop.FontSize = 12; _scaleTop.HorizontalAlignment = HorizontalAlignment.Right;
        _scaleTop.SetResourceReference(TextBlock.ForegroundProperty, "TMutedBrush");
        caption.Children.Add(left); caption.Children.Add(_scaleTop);
        detail.Children.Add(caption);
        detail.Children.Add(_big);

        _loading.Text = Loc.T("perf.loading"); _loading.Margin = new Thickness(0, 12, 0, 0);
        _loading.SetResourceReference(TextBlock.ForegroundProperty, "TMutedBrush");
        detail.Children.Add(_loading);

        _stats.Margin = new Thickness(0, 18, 0, 0);
        detail.Children.Add(_stats);

        _expertBox.Margin = new Thickness(0, 6, 0, 0); _expertBox.Padding = new Thickness(0, 14, 0, 0);
        _expertBox.BorderThickness = new Thickness(0, 1, 0, 0);
        _expertBox.SetResourceReference(Border.BorderBrushProperty, "TLineBrush");
        _expertBox.Child = _statsExpert;
        detail.Children.Add(_expertBox);

        var detailScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = detail };
        Grid.SetRow(detailScroll, 1); Grid.SetColumn(detailScroll, 1);
        root.Children.Add(detailScroll);

        Content = root;
        _timer.Tick += (_, _) => Tick();
        IsVisibleChanged += (_, _) => { if (IsVisible) { _timer.Start(); Tick(); } else _timer.Stop(); };
        Unloaded += (_, _) => _timer.Stop();
    }

    /// <summary>Le mode expert vient de changer : met à jour tout de suite les informations affichées.</summary>
    public void RefreshExpert()
    {
        if (_last == null) return;
        _builtFor = ""; // force la reconstruction des informations
        UpdateDetail(_last);
        if (IsVisible) Tick(); // les cartes réseau « virtuelles » apparaissent ou disparaissent selon le mode
    }

    private static Brush Res(string key) => (Brush)Application.Current.FindResource(key);

    private void Tick()
    {
        if (_busy) return;
        _busy = true;
        bool expert = UiMode.Expert;
        Task.Run(() => { try { return _svc.Sample(expert); } catch { return null; } })
            .ContinueWith(t => Dispatcher.BeginInvoke(() => { _busy = false; if (t.Result != null) Apply(t.Result); }));
    }

    // ---------------- Mise à jour ----------------

    private void Apply(PerfSample s)
    {
        _last = s;
        _loading.Visibility = Visibility.Collapsed;
        var ids = new List<string> { "cpu", "mem" };
        ids.AddRange(s.Disks.Select(d => "disk:" + d.Id));
        ids.AddRange(s.Nets.Select(n => "net:" + n.Id));
        ids.AddRange(s.Gpus.Select(g => "gpu:" + g.Luid));
        if (!ids.SequenceEqual(_items.Keys)) RebuildList(ids);
#if DEBUG
        // Aide aux tests visuels : TERMINUS_TEST_PERF=<numéro> sélectionne la ressource à l'ouverture.
        if (!_testApplied && int.TryParse(Environment.GetEnvironmentVariable("TERMINUS_TEST_PERF"), out int ti) && ti >= 0 && ti < ids.Count) _selected = ids[ti];
        _testApplied = true;
#endif

        Push("cpu", s.Cpu.Usage, $"{Pct(s.Cpu.Usage)}   {s.Cpu.SpeedGHz.ToString("0.00", CultureInfo.CurrentCulture)} GHz");
        Push("mem", s.Mem.Usage, $"{Format.Bytes(s.Mem.Used)} / {Format.Bytes(s.Mem.Total)}  ({Pct(s.Mem.Usage)})");
        int di = 0;
        foreach (var d in s.Disks)
        {
            Push("disk:" + d.Id, d.Active, $"{(d.Kind.Length > 0 ? d.Kind + " · " : "")}{Pct(d.Active)}");
            Rename("disk:" + d.Id, DiskTitle(d));
            di++;
        }
        foreach (var n in s.Nets)
            Push("net:" + n.Id, n.SendBps + n.RecvBps, $"↑ {Format.Rate(n.SendBps)}   ↓ {Format.Rate(n.RecvBps)}");
        int gi = 0;
        foreach (var g in s.Gpus)
        {
            Push("gpu:" + g.Luid, g.Usage, g.Name.Length > 0 ? $"{Pct(g.Usage)} · {g.Name}" : Pct(g.Usage));
            Rename("gpu:" + g.Luid, Loc.T("perf.gpu", gi++));
        }

        if (!_items.ContainsKey(_selected)) _selected = "cpu";
        foreach (var it in _items.Values)
        {
            bool sel = it.Id == _selected;
            it.Card.Background = sel ? Res("TSelectBrush") : Brushes.Transparent;
            it.Mini.Stroke = Res(it.Brush);
        }
        UpdateDetail(s);
    }

    private static string Pct(double v) => Format.Percent(v);

    private static string DiskTitle(DiskStats d) =>
        Loc.T("perf.disk", d.Index) + (d.Letters.Length > 0 ? $" ({d.Letters})" : "");

    private void RebuildList(List<string> ids)
    {
        var old = new Dictionary<string, Item>(_items);
        _items.Clear(); _list.Children.Clear();
        foreach (string id in ids)
        {
            var it = old.TryGetValue(id, out var prev) ? prev : MakeItem(id);
            _items[id] = it;
            _list.Children.Add(it.Card);
        }
    }

    private Item MakeItem(string id)
    {
        var it = new Item { Id = id };
        (string name, string brush, bool pct) = id switch
        {
            "cpu" => (Loc.T("perf.cpu"), "TAccentBrush", true),
            "mem" => (Loc.T("perf.mem"), "TAccent2Brush", true),
            _ when id.StartsWith("disk:") => ("", "TOkBrush", true),
            _ when id.StartsWith("net:") => ("", "TAccentBrush", false),
            _ => ("", "TAccent2Brush", true),
        };
        if (id.StartsWith("net:") && _last?.Nets.FirstOrDefault(n => "net:" + n.Id == id) is { } nic) name = nic.Kind == "Wi-Fi" ? Loc.T("perf.wifi") : Loc.T("perf.eth");
        it.Brush = brush; it.Percent = pct;
        it.Title = new TextBlock { Text = name, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        it.Sub = new TextBlock { FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 3, 0, 0) };
        it.Sub.SetResourceReference(TextBlock.ForegroundProperty, "TMutedBrush");
        it.Mini = new Sparkline { Width = 72, Height = 38, Capacity = Points, AutoScale = !pct, Margin = new Thickness(10, 0, 0, 0), Stroke = Res(brush) };
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(it.Title); text.Children.Add(it.Sub);
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(text); Grid.SetColumn(it.Mini, 1); grid.Children.Add(it.Mini);
        it.Card = new Border { Child = grid, Padding = new Thickness(12, 9, 12, 9), CornerRadius = new CornerRadius(10), Margin = new Thickness(0, 0, 0, 6), Cursor = Cursors.Hand };
        it.Card.MouseEnter += (_, _) => { if (it.Id != _selected) it.Card.Background = Res("THoverBrush"); };
        it.Card.MouseLeave += (_, _) => it.Card.Background = it.Id == _selected ? Res("TSelectBrush") : Brushes.Transparent;
        it.Card.MouseLeftButtonDown += (_, e) => { _selected = id; e.Handled = true; if (_last != null) Apply(_last); };
        return it;
    }

    private void Rename(string id, string name) { if (_items.TryGetValue(id, out var it)) it.Title.Text = name; }

    private void Push(string id, double value, string sub)
    {
        if (!_items.TryGetValue(id, out var it)) return;
        it.History.Enqueue(value);
        while (it.History.Count > Points) it.History.Dequeue();
        it.Mini.SetValues(it.History.ToArray());
        it.Sub.Text = sub;
    }

    // ---------------- Détail ----------------

    private IEnumerable<Stat> StatsFor(string id)
    {
        static string G(double v) => v.ToString("0.00", CultureInfo.CurrentCulture) + " GHz";
        if (id == "cpu")
        {
            yield return new(Loc.T("perf.usage"), s => Pct(s.Cpu.Usage), false);
            yield return new(Loc.T("perf.speed"), s => G(s.Cpu.SpeedGHz), false);
            yield return new(Loc.T("perf.procs"), s => s.Cpu.Processes.ToString(CultureInfo.CurrentCulture), false);
            yield return new(Loc.T("perf.uptime"), s => Format.Duration(s.Cpu.Uptime), false);
            yield return new(Loc.T("perf.threads"), s => s.Cpu.Threads.ToString(CultureInfo.CurrentCulture), true);
            yield return new(Loc.T("perf.cores"), _ => _svc.CpuCores.ToString(CultureInfo.CurrentCulture), true);
            yield return new(Loc.T("perf.logical"), _ => _svc.CpuLogical.ToString(CultureInfo.CurrentCulture), true);
            yield return new(Loc.T("perf.base"), _ => G(_svc.CpuBaseGHz), true);
            if (_svc.CpuCache.Length > 0) yield return new(Loc.T("perf.cache"), _ => _svc.CpuCache, true);
        }
        else if (id == "mem")
        {
            yield return new(Loc.T("perf.inuse"), s => $"{Format.Bytes(s.Mem.Used)} ({Pct(s.Mem.Usage)})", false);
            yield return new(Loc.T("perf.avail"), s => Format.Bytes(s.Mem.Available), false);
            yield return new(Loc.T("perf.capacity"), s => Format.Bytes(s.Mem.Total), false);
            yield return new(Loc.T("perf.commit"), s => $"{Format.Bytes(s.Mem.CommitUsed)} / {Format.Bytes(s.Mem.CommitLimit)}", true);
            yield return new(Loc.T("perf.cached"), s => Format.Bytes(s.Mem.Cached), true);
            yield return new(Loc.T("perf.paged"), s => Format.Bytes(s.Mem.PagedPool), true);
            yield return new(Loc.T("perf.nonpaged"), s => Format.Bytes(s.Mem.NonPagedPool), true);
            if (_svc.MemSpeed.Length > 0) yield return new(Loc.T("perf.memspeed"), _ => _svc.MemSpeed, true);
            if (_svc.MemSlots.Length > 0) yield return new(Loc.T("perf.slots"), _ => _svc.MemSlots, true);
        }
        else if (id.StartsWith("disk:"))
        {
            string key = id[5..];
            yield return new(Loc.T("perf.active"), s => Pct(s.Disks.FirstOrDefault(d => d.Id == key)?.Active ?? 0), false);
            yield return new(Loc.T("perf.read"), s => Format.Rate(s.Disks.FirstOrDefault(d => d.Id == key)?.ReadBps ?? 0), false);
            yield return new(Loc.T("perf.write"), s => Format.Rate(s.Disks.FirstOrDefault(d => d.Id == key)?.WriteBps ?? 0), false);
            yield return new(Loc.T("perf.capacity"), s => Cap(s.Disks.FirstOrDefault(d => d.Id == key)?.Capacity ?? 0), false);
            yield return new(Loc.T("perf.free"), s => Cap(s.Disks.FirstOrDefault(d => d.Id == key)?.Free ?? 0), false);
            yield return new(Loc.T("perf.response"), s => (s.Disks.FirstOrDefault(d => d.Id == key)?.ResponseMs ?? 0).ToString("0.0", CultureInfo.CurrentCulture) + " ms", true);
            yield return new(Loc.T("perf.type"), s => s.Disks.FirstOrDefault(d => d.Id == key)?.Kind is { Length: > 0 } k ? k : "—", true);
        }
        else if (id.StartsWith("net:"))
        {
            string key = id[4..];
            yield return new(Loc.T("perf.send"), s => Format.Rate(s.Nets.FirstOrDefault(n => n.Id == key)?.SendBps ?? 0), false);
            yield return new(Loc.T("perf.recv"), s => Format.Rate(s.Nets.FirstOrDefault(n => n.Id == key)?.RecvBps ?? 0), false);
            yield return new(Loc.T("perf.ip"), s => Dash(s.Nets.FirstOrDefault(n => n.Id == key)?.IPv4), false);
            yield return new(Loc.T("perf.link"), s => Rate8(s.Nets.FirstOrDefault(n => n.Id == key)?.LinkBps ?? 0), true);
            yield return new(Loc.T("perf.ipv6"), s => Dash(s.Nets.FirstOrDefault(n => n.Id == key)?.IPv6), true);
            yield return new(Loc.T("perf.mac"), s => Dash(s.Nets.FirstOrDefault(n => n.Id == key)?.Mac), true);
            yield return new(Loc.T("perf.gateway"), s => Dash(s.Nets.FirstOrDefault(n => n.Id == key)?.Gateway), true);
        }
        else if (id.StartsWith("gpu:"))
        {
            string key = id[4..];
            yield return new(Loc.T("perf.usage"), s => Pct(s.Gpus.FirstOrDefault(g => g.Luid == key)?.Usage ?? 0), false);
            yield return new(Loc.T("perf.vram"), s =>
            {
                var g = s.Gpus.FirstOrDefault(x => x.Luid == key);
                return g == null ? "—" : g.DedicatedTotal > 0 ? $"{Format.Bytes(g.DedicatedUsed)} / {Format.Bytes(g.DedicatedTotal)}" : Format.Bytes(g.DedicatedUsed);
            }, false);
            yield return new(Loc.T("perf.shared"), s =>
            {
                var g = s.Gpus.FirstOrDefault(x => x.Luid == key);
                return g == null ? "—" : g.SharedTotal > 0 ? $"{Format.Bytes(g.SharedUsed)} / {Format.Bytes(g.SharedTotal)}" : Format.Bytes(g.SharedUsed);
            }, true);
            yield return new(Loc.T("perf.driver"), s => Dash(s.Gpus.FirstOrDefault(g => g.Luid == key)?.Driver), true);
        }
    }

    private static string Dash(string? v) => string.IsNullOrEmpty(v) ? "—" : v;
    private static string Cap(long b) => b > 0 ? Format.Bytes(b) : "—";
    private static string Rate8(long bytesPerSec) => bytesPerSec <= 0 ? "—" : (bytesPerSec * 8 / 1_000_000.0).ToString("0.#", CultureInfo.CurrentCulture) + " Mbit/s";

    private void BuildStats(bool expert)
    {
        _stats.Children.Clear(); _statsExpert.Children.Clear();
        _statValues.Clear(); _statValuesExpert.Clear();
        _shown = StatsFor(_selected).Where(x => expert || !x.Expert).ToList();
        foreach (var st in _shown)
        {
            var label = new TextBlock { Text = st.Label, FontSize = 12 };
            label.SetResourceReference(TextBlock.ForegroundProperty, "TMutedBrush");
            var value = new TextBlock { FontSize = 20, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 2, 0, 0) };
            var box = new StackPanel { MinWidth = 150, Margin = new Thickness(0, 0, 28, 16) };
            box.Children.Add(label); box.Children.Add(value);
            (st.Expert ? _statsExpert : _stats).Children.Add(box);
            (st.Expert ? _statValuesExpert : _statValues).Add(value);
        }
        _expertBox.Visibility = _statsExpert.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        _builtFor = _selected; _builtExpert = expert;
    }

    private void UpdateDetail(PerfSample s)
    {
        bool expert = UiMode.Expert;
        if (_builtFor != _selected || _builtExpert != expert) BuildStats(expert);

        int a = 0, b = 0;
        foreach (var st in _shown)
            (st.Expert ? _statValuesExpert[b++] : _statValues[a++]).Text = st.Get(s);

        var it = _items[_selected];
        _big.Stroke = Res(it.Brush);
        _big.AutoScale = !it.Percent;
        _big.SetValues(it.History.ToArray());
        _scaleTop.Text = it.Percent ? "100 %" : Format.Rate(Math.Max(1, it.History.Count == 0 ? 0 : it.History.Max() * 1.15));

        (string t, string sub) = _selected switch
        {
            "cpu" => (Loc.T("perf.cpu"), _svc.CpuName),
            "mem" => (Loc.T("perf.mem"), Format.Bytes(s.Mem.Total)),
            _ when _selected.StartsWith("disk:") => s.Disks.FirstOrDefault(d => "disk:" + d.Id == _selected) is { } d ? (DiskTitle(d), d.Model) : ("", ""),
            _ when _selected.StartsWith("net:") => s.Nets.FirstOrDefault(n => "net:" + n.Id == _selected) is { } n ? (n.Kind == "Wi-Fi" ? Loc.T("perf.wifi") : Loc.T("perf.eth"), expert ? n.Description : n.Name) : ("", ""),
            _ => s.Gpus.FirstOrDefault(g => "gpu:" + g.Luid == _selected) is { } g ? (Loc.T("perf.gpu", s.Gpus.IndexOf(g)), g.Name) : ("", ""),
        };
        _detailTitle.Text = t; _detailSub.Text = sub;
    }
}
