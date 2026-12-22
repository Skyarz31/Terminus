using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using Terminus.Core;
using Terminus.Services;
using Terminus.ViewModels;

namespace Terminus.Views;

/// <summary>Page « Processus » : liste, recherche, vues, tri, détails du processus sélectionné.</summary>
public partial class ProcessesPage : UserControl, IRefreshable
{
    private readonly MainViewModel _vm;
    private readonly AppSettings _settings;
    private readonly ProcessService _procs;
    private readonly ActionCoordinator _actions;
    private readonly ContextMenuBuilder _menus;
    private RowView _stickyRow;
    private readonly Dictionary<string, TextBlock> _fields = new();
    private ScrollViewer? _scroll;
    private string _detailKey = "";
    private bool _loading = true;

    public ProcessesPage(MainViewModel vm, AppSettings settings, ProcessService procs, ActionCoordinator actions, ContextMenuBuilder menus)
    {
        InitializeComponent();
        _vm = vm; _settings = settings; _procs = procs; _actions = actions; _menus = menus;

        foreach (var (ms, label) in new[] { (500, Loc.T("refresh.half")), (1000, Loc.T("refresh.1s")), (2000, Loc.T("refresh.2s")), (0, Loc.T("refresh.pause")) })
            RefreshCombo.Items.Add(new ComboBoxItem { Content = label, Tag = ms });
        RefreshCombo.SelectedItem = RefreshCombo.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (int)i.Tag == settings.RefreshMs)
                                    ?? RefreshCombo.Items[1];

        BuildFieldRows();
        _stickyRow = new RowView();
        StickyHost.Child = _stickyRow;

        RowList.ItemsSource = _vm.Rows;
        RowView.ToggleRequested += OnToggleRequested;
        RowView.CloseRequested += OnCloseRequested;
        _vm.PropertyChanged += OnVmChanged;
        _vm.Rebuilt += OnRebuilt;
        RowList.Loaded += (_, _) => HookScroll();
        ListArea.SizeChanged += (_, _) => FitToWidth();

        _loading = false;
        ApplyModeButtons();
        ApplyColumns();
    }

    /// <summary>
    /// The window is being replaced (language change): this page must stop listening. The rows and the view model outlive it,
    /// so a forgotten page would close every program once more per language change, and never leave memory.
    /// </summary>
    public void Detach()
    {
        RowView.ToggleRequested -= OnToggleRequested;
        RowView.CloseRequested -= OnCloseRequested;
        _vm.PropertyChanged -= OnVmChanged;
        _vm.Rebuilt -= OnRebuilt;
        RowList.ItemsSource = null;
        StickyHost.Child = null;
    }

    private void OnVmChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MainViewModel.SortColumn)) BuildHeader();
    }

    // ===================== Colonnes et en-tête =====================

    private List<ColumnDef> _columns = new();
    private const double DetailWidth = 294;      // panel + its margin
    private const double DetailFrom = 900;       // narrower than this, the list needs the whole width

    private bool DetailFits => !_settings.EffectiveSimple && (ListArea.ActualWidth == 0 || ListArea.ActualWidth >= DetailFrom);

    private List<ColumnDef> ColumnsThatFit()
    {
        double width = ListArea.ActualWidth;
        return ColumnCatalog.Active(_settings, width == 0 ? double.PositiveInfinity : width - (DetailFits ? DetailWidth : 0) - 10);
    }

    /// <summary>The window was resized: rebuild the rows only when the set of columns that fit really changes.</summary>
    private void FitToWidth()
    {
        bool panel = DetailPanel.Visibility == Visibility.Visible;
        if (panel == DetailFits && ColumnsThatFit().SequenceEqual(_columns)) return;
        var selected = RowList.SelectedItems.OfType<RowItem>().ToList();
        ApplyColumns();
        foreach (var r in selected) if (_vm.Rows.Contains(r)) RowList.SelectedItems.Add(r);
    }

    public void ApplyColumns()
    {
        _columns = ColumnsThatFit();
        RowView.Columns = _columns;
        RowView.SimpleMode = _settings.EffectiveSimple;
        DetailPanel.Visibility = DetailFits ? Visibility.Visible : Visibility.Collapsed;
        ApplyModeButtons();
        BuildHeader();
        // Réassigner la source recrée les lignes avec les nouvelles colonnes.
        RowList.ItemsSource = null;
        RowList.ItemsSource = _vm.Rows;
        _vm.Rebuild();
        _stickyRow = new RowView();
        StickyHost.Child = _stickyRow;
    }


    private void BuildHeader()
    {
        // La barre de défilement fine du thème se superpose à la liste : aucune largeur à réserver.
        _usageLabels.Clear();
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = ColumnCatalog.NameMinWidth });
        grid.Children.Add(HeaderCell("name", Loc.T("col.name"), false, 0, new Thickness(32, 0, 0, 0)));
        int i = 1;
        foreach (var c in _columns)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(c.Width) });
            grid.Children.Add(HeaderCell(c.Id, Loc.T(c.HeaderKey), c.RightAlign, i++, new Thickness(8, 0, 8, 0)));
        }
        if (_settings.EffectiveSimple) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(RowView.ActionColumnWidth) });
        HeaderHost.Child = grid;
        UpdateUsage();
    }

    private UIElement HeaderCell(string id, string title, bool right, int column, Thickness margin)
    {
        bool sorted = _vm.SortColumn == id;
        string arrow = sorted ? (_vm.SortDescending ? " ▼" : " ▲") : "";
        var tb = new TextBlock
        {
            Text = title + arrow, FontWeight = FontWeights.SemiBold, FontSize = 12,
            Foreground = sorted ? Skin.Accent : Skin.Muted,
            TextAlignment = right ? TextAlignment.Right : TextAlignment.Left,
        };
        // Processeur, GPU et mémoire : une seconde ligne indique « utilisé / total ».
        var cell = new StackPanel { Margin = margin, Cursor = Cursors.Hand, Background = Brushes.Transparent, VerticalAlignment = VerticalAlignment.Center };
        cell.Children.Add(tb);
        if (id == "disk") cell.ToolTip = Loc.T("col.disk.tip");   // Windows counts every read and write of a process, not only the disk's
        if (id is "cpu" or "gpu" or "ram")
        {
            var free = new TextBlock { FontSize = 10.5, TextAlignment = tb.TextAlignment, TextTrimming = TextTrimming.CharacterEllipsis };
            free.SetResourceReference(TextBlock.ForegroundProperty, "TFaintBrush");
            cell.Children.Add(free);
            _usageLabels[id] = free;
        }
        cell.MouseLeftButtonUp += (_, _) => _vm.SetSort(id);
        Grid.SetColumn(cell, column);
        return cell;
    }

    private readonly Dictionary<string, TextBlock> _usageLabels = new();

    /// <summary>Met à jour « utilisé / total » sous « Processeur », « GPU » et « Mémoire » (chiffres en Go comme dans le Gestionnaire des tâches).</summary>
    private void UpdateUsage()
    {
        if (_vm.Snapshot is not { } s) return;
        const double Gb = 1024.0 * 1024 * 1024;
        string F(double v) => v.ToString(v >= 100 ? "0" : "0.0", System.Globalization.CultureInfo.CurrentCulture);
        if (_usageLabels.TryGetValue("cpu", out var cpu))
        {
            int n = Environment.ProcessorCount;
            cpu.Text = Loc.T("head.used.cores", F(Math.Clamp(n * s.Cpu / 100.0, 0, n)), n);
        }
        if (_usageLabels.TryGetValue("ram", out var ram))
            ram.Text = Loc.T("head.used.mem", F(Math.Clamp(s.RamUsed, 0, s.RamTotal) / Gb), F(s.RamTotal / Gb));
        if (_usageLabels.TryGetValue("gpu", out var gpu))
            gpu.Text = s.HasGpu && s.GpuMemTotal > 0
                ? Loc.T("head.used.mem", F(Math.Clamp(s.GpuMemUsed, 0, s.GpuMemTotal) / Gb), F(s.GpuMemTotal / Gb)) : "—";
    }

    // ===================== Barre d'outils =====================

    private void ApplyModeButtons()
    {
        ViewByApp.IsChecked = _settings.View == ViewMode.ByApp;
        ViewTree.IsChecked = _settings.View == ViewMode.Tree;
        ViewFlat.IsChecked = _settings.View == ViewMode.Flat;
        ModeSimple.IsChecked = _settings.EffectiveSimple;
        ModeDetail.IsChecked = !_settings.EffectiveSimple;
        // Sans mode expert : seulement la recherche, la liste par application et « tout développer / réduire ».
        bool expert = _settings.ExpertMode;
        bool detailed = expert && !_settings.SimpleMode;
        ViewGroup.Visibility = detailed ? Visibility.Visible : Visibility.Collapsed;
        ModeGroup.Visibility = expert ? Visibility.Visible : Visibility.Collapsed;
        RefreshCombo.Visibility = expert ? Visibility.Visible : Visibility.Collapsed;
        ColumnsButton.Visibility = detailed ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnViewClick(object sender, RoutedEventArgs e)
    {
        _settings.View = Enum.Parse<ViewMode>((string)((ToggleButton)sender).Tag);
        _settings.Save();
        ApplyModeButtons();
        _vm.Rebuild();
    }

    private void OnModeClick(object sender, RoutedEventArgs e)
    {
        _settings.SimpleMode = (string)((ToggleButton)sender).Tag == "simple";
        _settings.Save();
        ApplyModeButtons();
        ApplyColumns();
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e) => _vm.Search = SearchBox.Text;

    private void OnRefreshChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || RefreshCombo.SelectedItem is not ComboBoxItem item) return;
        _settings.RefreshMs = (int)item.Tag;
        _settings.Save();
        _procs.IntervalMs = _settings.RefreshMs;
        _procs.Poke();
    }

    private void OnRefreshClick(object sender, RoutedEventArgs e) => Refresh();
    public void Refresh() => _procs.RequestRefresh();
    public void FocusSearch() { SearchBox.Focus(); SearchBox.SelectAll(); }
    private void OnExpandAll(object sender, RoutedEventArgs e) => _vm.ExpandAll(true);
    private void OnCollapseAll(object sender, RoutedEventArgs e) => _vm.ExpandAll(false);

    private void OnColumnsClick(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu();
        foreach (var c in ColumnCatalog.All)
        {
            var captured = c;
            var item = new MenuItem { Header = Loc.T(c.HeaderKey), IsCheckable = true, IsChecked = _settings.Columns.Contains(c.Id), StaysOpenOnClick = true };
            item.Click += (_, _) =>
            {
                if (item.IsChecked) { if (!_settings.Columns.Contains(captured.Id)) _settings.Columns.Add(captured.Id); }
                else _settings.Columns.Remove(captured.Id);
                _settings.Save();
                ApplyColumns();
            };
            menu.Items.Add(item);
        }
        menu.PlacementTarget = ColumnsButton;
        menu.IsOpen = true;
    }

    // ===================== Liste =====================

    private void OnToggleRequested(RowItem row) => ToggleKeepingSelection(row);

    private void ToggleKeepingSelection(RowItem row) => _vm.ToggleExpand(row);

    private void OnCloseRequested(RowItem row) => _ = _actions.CloseAsync(row.Members, preview: row.IsPartial);

    /// <summary>A search hides a part of a selected group: always show what is about to close.</summary>
    private bool SelectionIsPartial() => RowList.SelectedItems.OfType<RowItem>().Any(r => r.IsPartial);

    private List<ProcessSample> SelectedTargets() =>
        RowList.SelectedItems.OfType<RowItem>().Where(r => r.Kind == RowKind.Process)
            .SelectMany(r => r.Members).GroupBy(m => m.Pid).Select(g => g.First()).ToList();

    private void OnRightDown(object sender, MouseButtonEventArgs e)
    {
        // Le clic droit sélectionne la ligne visée (sans écraser une sélection multiple qui la contient).
        var item = ItemUnderMouse(e);
        if (item != null && !item.IsSelected)
        {
            if ((Keyboard.Modifiers & ModifierKeys.Control) == 0) RowList.SelectedItems.Clear();
            item.IsSelected = true;
        }
    }

    private static ListBoxItem? ItemUnderMouse(MouseEventArgs e)
    {
        DependencyObject? d = e.OriginalSource as DependencyObject;
        while (d != null && d is not ListBoxItem) d = VisualTreeHelper.GetParent(d);
        return d as ListBoxItem;
    }

    private void OnRightUp(object sender, MouseButtonEventArgs e)
    {
        var targets = SelectedTargets();
        if (targets.Count == 0) return;
        var menu = _menus.Build(targets, preview: SelectionIsPartial());
        menu.PlacementTarget = RowList;
        menu.Placement = PlacementMode.MousePoint;
        menu.IsOpen = true;
        e.Handled = true;
    }

    private void OnListKeyDown(object sender, KeyEventArgs e)
    {
        var targets = SelectedTargets();
        if (targets.Count == 0) return;
        if (e.Key == Key.Delete)
        {
            if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0) _ = _actions.ForceKillAsync(targets);
            else _ = _actions.CloseAsync(targets, SelectionIsPartial());
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && targets.Count == 1) { _actions.ShowInfo(targets[0]); e.Handled = true; }
    }

    private void OnListDoubleClick(object sender, MouseButtonEventArgs e)
    {
        // Les sections et groupes se déplient par RowView ; un processus simple ouvre ses infos.
        if (RowList.SelectedItem is RowItem { Kind: RowKind.Process, CanExpand: false, Sample: not null } r && ItemUnderMouse(e) != null)
            _actions.ShowInfo(r.Sample);
    }

    // ===================== En-tête de section collé =====================

    private void HookScroll()
    {
        _scroll = FindChild<ScrollViewer>(RowList);
        if (_scroll != null) _scroll.ScrollChanged += (_, _) => UpdateSticky();
        UpdateSticky();
    }

    private void OnRebuilt()
    {
        UpdateUsage();
        UpdateSticky();
        UpdateDetails(selectionChanged: false);
    }

    private void UpdateSticky()
    {
        if (_scroll == null || _vm.Rows.Count == 0 || _settings.View == ViewMode.Tree)
        {
            StickyHost.Visibility = Visibility.Collapsed;
            return;
        }
        int index = Math.Clamp((int)_scroll.VerticalOffset, 0, _vm.Rows.Count - 1);
        var first = _vm.Rows[index];
        var section = first.Kind == RowKind.Section ? null : first.Section;
        if (section == null || index == 0) { StickyHost.Visibility = Visibility.Collapsed; return; }
        if (!ReferenceEquals(_stickyRow.DataContext, section)) _stickyRow.DataContext = section;
        StickyHost.Visibility = Visibility.Visible;
    }

    private static T? FindChild<T>(DependencyObject parent) where T : DependencyObject
    {
        int n = VisualTreeHelper.GetChildrenCount(parent);
        for (int i = 0; i < n; i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T t) return t;
            var deeper = FindChild<T>(child);
            if (deeper != null) return deeper;
        }
        return null;
    }

    // ===================== « Pourquoi mon PC est lent ? » =====================

    private SlowReport? _slow;
    private int _slowRun;

    private async void OnSlow(object sender, RoutedEventArgs e)
    {
        int run = ++_slowRun;
        var ease = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut };
        if (SlowCard.Visibility != Visibility.Visible)
        {
            SlowCard.Visibility = Visibility.Visible;
            SlowCard.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)));
            SlowShift.BeginAnimation(TranslateTransform.YProperty, new System.Windows.Media.Animation.DoubleAnimation(-8, 0, TimeSpan.FromMilliseconds(260)) { EasingFunction = ease });
        }
        _slow = null;
        SlowButton.IsEnabled = false;
        SlowText.Text = Loc.T("slow.measuring");
        SlowAction.Visibility = Visibility.Collapsed;
        SlowBar.Visibility = Visibility.Visible;
        SlowBar.BeginAnimation(ProgressBar.ValueProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 100, TimeSpan.FromMilliseconds(3900)));
        SetSlowBadge("TSelectBrush", "TAccentBrush", Wpf.Ui.Controls.SymbolRegular.Stethoscope24);
        SlowReport report;
        try { report = await SlowPcProbe.RunAsync(_procs); }
        catch (Exception ex) { report = new SlowReport(Core.SlowCause.Nothing, Loc.T("failed.heading") + " : " + ex.Message, "", Array.Empty<ProcessSample>()); }
        finally { SlowButton.IsEnabled = true; }
        if (run != _slowRun) return;   // the card was closed meanwhile

        _slow = report;
        SlowBar.Visibility = Visibility.Collapsed;
        SlowText.Text = report.Text;
        SlowText.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260)));
        bool fine = report.Cause == Core.SlowCause.Nothing;
        SetSlowBadge(fine ? "TOkSoftBrush" : "TWarnSoftBrush", fine ? "TOkBrush" : "TWarnBrush",
            fine ? Wpf.Ui.Controls.SymbolRegular.CheckmarkCircle24 : Wpf.Ui.Controls.SymbolRegular.Warning24);
        SlowAction.Content = report.Cause == Core.SlowCause.DiskSpace ? Loc.T("slow.free")
            : report.CloseTargets.Count > 0 ? Loc.T("slow.close", report.CulpritName) : Loc.T("slow.again");
        SlowAction.Visibility = Visibility.Visible;
    }

    private void SetSlowBadge(string back, string fore, Wpf.Ui.Controls.SymbolRegular icon)
    {
        SlowBadge.SetResourceReference(Border.BackgroundProperty, back);
        SlowIcon.SetResourceReference(Control.ForegroundProperty, fore);
        SlowIcon.Symbol = icon;
    }

    private void OnSlowAction(object sender, RoutedEventArgs e)
    {
        if (_slow is not { } r) return;
        if (r.Cause == Core.SlowCause.DiskSpace)
        {
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ms-settings:storagesense") { UseShellExecute = true }); } catch { }
        }
        else if (r.CloseTargets.Count > 0) { OnSlowClose(sender, e); _ = _actions.CloseAsync(r.CloseTargets); }
        else OnSlow(sender, e);
    }

    private void OnSlowClose(object sender, RoutedEventArgs e) { _slowRun++; SlowCard.Visibility = Visibility.Collapsed; }

    // ===================== Panneau de détails =====================

    private static readonly string[] FieldKeys = { "path", "publisher", "signature", "started", "user", "integrity", "handles", "cmdline" };

    private void BuildFieldRows()
    {
        int r = 0;
        foreach (string key in FieldKeys)
        {
            DetFields.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var label = new TextBlock { Text = Loc.T("detail." + key), Foreground = Skin.Muted, Margin = new Thickness(0, 0, 8, 8), VerticalAlignment = VerticalAlignment.Top };
            var value = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8), IsHitTestVisible = true };
            Grid.SetRow(label, r); Grid.SetRow(value, r); Grid.SetColumn(value, 1);
            DetFields.Children.Add(label); DetFields.Children.Add(value);
            _fields[key] = value;
            r++;
        }
    }

    private RowItem? SingleSelected() =>
        RowList.SelectedItems.Count == 1 && RowList.SelectedItem is RowItem { Kind: RowKind.Process, Sample: not null } r ? r : null;

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateDetails(selectionChanged: true);

    private void UpdateDetails(bool selectionChanged)
    {
        if (DetailPanel.Visibility != Visibility.Visible) return;
        var row = SingleSelected();
        var many = row == null ? RowList.SelectedItems.OfType<RowItem>().Where(r => r.Kind == RowKind.Process).ToList() : null;
        DetailEmpty.Text = many is { Count: > 1 }
            ? Loc.T("detail.multi", many.Count, Format.Percent(many.Sum(r => r.Cpu)), Format.Bytes(many.Sum(r => r.Ram)))
            : Loc.T("detail.empty");
        if (row?.Sample == null)
        {
            DetailEmpty.Visibility = Visibility.Visible;
            DetailContent.Visibility = Visibility.Collapsed;
            _detailKey = "";
            return;
        }
        DetailEmpty.Visibility = Visibility.Collapsed;
        DetailContent.Visibility = Visibility.Visible;
        var p = row.Sample;

        bool isNew = selectionChanged || _detailKey != row.Key;
        _detailKey = row.Key;

        DetName.Text = row.Name;
        DetSub.Text = $"{p.Name}  ·  PID {p.Pid}";
        DetIcon.Source = row.Icon;
        DetBadgeBox.Background = row.BadgeBackground;
        DetBadgeText.Foreground = row.BadgeForeground;
        DetBadgeText.Text = row.IsSuspect ? row.Advice : row.BadgeText + " — " + row.Advice;

        var series = _vm.GetSeries(p);
        CpuSpark.Stroke = RamSpark.Stroke = Skin.Accent;
        CpuSpark.SetValues(series?.Cpu ?? Array.Empty<double>());
        RamSpark.SetValues(series?.Ram.Select(v => v / (1024.0 * 1024)).ToArray() ?? Array.Empty<double>());
        DetCpuNow.Text = row.CpuText;
        DetRamNow.Text = row.RamText;

        _fields["path"].Text = p.Path.Length > 0 ? p.Path : Loc.T("info.unavailable");
        _fields["publisher"].Text = row.PublisherText.Length > 0 ? row.PublisherText : "—";
        _fields["signature"].Text = row.SignatureText.Length > 0 ? row.SignatureText : "—";
        _fields["started"].Text = row.StartedText.Length > 0 ? row.StartedText : "—";
        _fields["handles"].Text = $"{p.Handles}  ·  {p.Threads} {Loc.T("info.threads")}";

        if (isNew)
        {
            _fields["user"].Text = "…"; _fields["integrity"].Text = "…"; _fields["cmdline"].Text = "…";
            string expected = row.Key;
            int pid = p.Pid;
            Task.Run(() => ProcessDetailsReader.Read(pid)).ContinueWith(t =>
            {
                if (_detailKey != expected) return; // la sélection a changé entre-temps
                var d = t.Result;
                _fields["user"].Text = d.User;
                _fields["integrity"].Text = d.Integrity + (d.Elevated ? " — " + Loc.T("info.elevated") : "");
                _fields["cmdline"].Text = d.CommandLine.Length > 0 ? d.CommandLine : "—";
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }
    }

    private void OnDetailClose(object sender, RoutedEventArgs e)
    {
        var t = SelectedTargets();
        if (t.Count > 0) _ = _actions.CloseAsync(t, SelectionIsPartial());
    }

    private void OnDetailForce(object sender, RoutedEventArgs e)
    {
        var t = SelectedTargets();
        if (t.Count > 0) _ = _actions.ForceKillAsync(t);
    }
}
