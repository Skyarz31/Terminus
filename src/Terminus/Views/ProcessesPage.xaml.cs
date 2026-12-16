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
public partial class ProcessesPage : UserControl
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
        _vm.PropertyChanged += (_, e) => { if (e.PropertyName is nameof(MainViewModel.SortColumn)) BuildHeader(); };
        _vm.Rebuilt += OnRebuilt;
        RowList.Loaded += (_, _) => HookScroll();

        _loading = false;
        ApplyModeButtons();
        ApplyColumns();
    }

    // ===================== Colonnes et en-tête =====================

    public void ApplyColumns()
    {
        RowView.Columns = ColumnCatalog.Active(_settings);
        RowView.SimpleMode = _settings.EffectiveSimple;
        DetailPanel.Visibility = _settings.EffectiveSimple ? Visibility.Collapsed : Visibility.Visible;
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
        _freeLabels.Clear();
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 240 });
        grid.Children.Add(HeaderCell("name", Loc.T("col.name"), false, 0, new Thickness(32, 0, 0, 0)));
        int i = 1;
        foreach (var c in ColumnCatalog.Active(_settings))
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(c.Width) });
            grid.Children.Add(HeaderCell(c.Id, Loc.T(c.HeaderKey), c.RightAlign, i++, new Thickness(8, 0, 8, 0)));
        }
        if (_settings.EffectiveSimple) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(RowView.ActionColumnWidth) });
        HeaderHost.Child = grid;
        UpdateFree();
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
        // Processeur, GPU et mémoire : une seconde ligne indique ce qui reste de disponible.
        var cell = new StackPanel { Margin = margin, Cursor = Cursors.Hand, Background = Brushes.Transparent, VerticalAlignment = VerticalAlignment.Center };
        cell.Children.Add(tb);
        if (id is "cpu" or "gpu" or "ram")
        {
            var free = new TextBlock { FontSize = 10.5, TextAlignment = tb.TextAlignment, TextTrimming = TextTrimming.CharacterEllipsis };
            free.SetResourceReference(TextBlock.ForegroundProperty, "TFaintBrush");
            cell.Children.Add(free);
            _freeLabels[id] = free;
        }
        cell.MouseLeftButtonUp += (_, _) => _vm.SetSort(id);
        Grid.SetColumn(cell, column);
        return cell;
    }

    private readonly Dictionary<string, TextBlock> _freeLabels = new();

    /// <summary>Met à jour les capacités disponibles sous « Processeur », « GPU » et « Mémoire » (chiffres en Go comme dans le Gestionnaire des tâches).</summary>
    private void UpdateFree()
    {
        if (_vm.Snapshot is not { } s) return;
        const double Gb = 1024.0 * 1024 * 1024;
        string F(double v) => v.ToString(v >= 100 ? "0" : "0.0", System.Globalization.CultureInfo.CurrentCulture);
        if (_freeLabels.TryGetValue("cpu", out var cpu))
        {
            int n = Environment.ProcessorCount;
            cpu.Text = Loc.T("head.free.cores", F(Math.Clamp(n * (1 - s.Cpu / 100.0), 0, n)), n);
        }
        if (_freeLabels.TryGetValue("ram", out var ram))
            ram.Text = Loc.T("head.free.mem", F(Math.Max(0, s.RamTotal - s.RamUsed) / Gb), F(s.RamTotal / Gb));
        if (_freeLabels.TryGetValue("gpu", out var gpu))
            gpu.Text = s.HasGpu && s.GpuMemTotal > 0
                ? Loc.T("head.free.mem", F(Math.Max(0, s.GpuMemTotal - s.GpuMemUsed) / Gb), F(s.GpuMemTotal / Gb)) : "—";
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

    private void OnCloseRequested(RowItem row) => _ = _actions.CloseAsync(row.Members);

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
        var menu = _menus.Build(targets);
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
            else _ = _actions.CloseAsync(targets);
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
        UpdateFree();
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
        if (_settings.EffectiveSimple) return;
        var row = SingleSelected();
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
        var (_, key) = ProcessAdvice.Evaluate(p.Name, p.Pid, p.IsCritical, p.HasWindow, p.InWindowsFolder, p.Path);
        DetBadgeText.Text = row.BadgeText + " — " + Loc.T(key);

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
        if (t.Count > 0) _ = _actions.CloseAsync(t);
    }

    private void OnDetailForce(object sender, RoutedEventArgs e)
    {
        var t = SelectedTargets();
        if (t.Count > 0) _ = _actions.ForceKillAsync(t);
    }
}
