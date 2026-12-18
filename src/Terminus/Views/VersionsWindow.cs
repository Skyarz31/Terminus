using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using Terminus.Core;
using Terminus.Services;
using ControlAppearance = Wpf.Ui.Controls.ControlAppearance;

namespace Terminus.Views;

/// <summary>
/// Versions : ce qui est installé, s'il existe plus récent, et chaque version publiée avec sa taille, sa date et ses notes.
/// N'importe quelle version peut être installée : revenir en arrière est aussi simple que mettre à jour.
/// </summary>
public sealed class VersionsWindow
{
    private readonly Window _w;
    private readonly AppServices _s;
    private readonly Updater _updater = new();
    private readonly StackPanel _list = new();
    private readonly TextBlock _status = new() { FontSize = 13, TextWrapping = TextWrapping.Wrap };
    private readonly Wpf.Ui.Controls.Button _check = new() { MinWidth = 150 };
    private readonly CancellationTokenSource _closing = new();
    private CancellationTokenSource? _download;
    private bool _installing;
    private List<ReleaseInfo> _releases = new();

    private static VersionsWindow? _open;

    public static void Show(AppServices services, Window? owner = null)
    {
        if (_open != null) { _open._w.Activate(); return; }
        _open = new VersionsWindow(services, owner);
    }

    private VersionsWindow(AppServices services, Window? owner)
    {
        _s = services;
        _check.Content = Loc.T("upd.check");
        _w = new Window
        {
            Style = (Style)Application.Current.FindResource("TerminusWindow"), Title = Loc.T("upd.title"),
            Width = 700, Height = 640, MinWidth = 520, MinHeight = 420, ResizeMode = ResizeMode.CanResize,
            WindowStartupLocation = owner is { IsVisible: true } ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
        };
        if (owner is { IsVisible: true }) _w.Owner = owner;
        var root = new Grid { Margin = new Thickness(24, 20, 24, 18) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        var head = new Grid { Margin = new Thickness(0, 0, 0, 14) };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var title = new StackPanel();
        title.Children.Add(new TextBlock { Text = Loc.T("upd.heading", Updater.Current), FontSize = 19, FontWeight = FontWeights.SemiBold });
        _status.SetResourceReference(TextBlock.ForegroundProperty, "TMutedBrush");
        _status.Margin = new Thickness(0, 4, 12, 0);
        title.Children.Add(_status);
        head.Children.Add(title);
        Grid.SetColumn(_check, 1); head.Children.Add(_check);
        root.Children.Add(head);
        var sv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _list };
        Grid.SetRow(sv, 1); root.Children.Add(sv);
        _w.Content = root;
        _check.Click += (_, _) => Refresh();
        _w.Closed += (_, _) => { _closing.Cancel(); _download?.Cancel(); _open = null; };
        _w.Loaded += (_, _) => Refresh();
        _w.Show();
    }

    private async void Refresh()
    {
        if (_installing) return;
        _check.IsEnabled = false;
        _status.Text = Loc.T("upd.checking");
        try
        {
            _releases = await _updater.ListReleasesAsync(_closing.Token);
            UpdateChecker.Record(_s.Settings, _releases);
            _status.Text = UpdateChecker.Available != null ? Loc.T("upd.available", UpdateChecker.Available) : Loc.T("upd.uptodate");
            Render();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { _status.Text = Loc.T("upd.checkfail", ex is System.Net.Http.HttpRequestException ? Loc.T("upd.offline") : ex.Message); }
        finally { _check.IsEnabled = true; }
    }

    private void Render()
    {
        _list.Children.Clear();
        var latest = _releases.FirstOrDefault(r => r.HasAsset);
        foreach (var r in _releases) _list.Children.Add(new ReleaseCard(this, r, r == latest));
        if (_releases.Count == 0) _list.Children.Add(new TextBlock { Text = Loc.T("upd.none"), Margin = new Thickness(0, 12, 0, 0) });
    }

    private async void Install(ReleaseInfo r, ReleaseCard card)
    {
        if (_installing) return;
        string? exe = Environment.ProcessPath;
        if (exe == null) return;
        if (!Updater.CanWriteNextTo(exe))
        {
            MessageWindow.Show(Loc.T("upd.title"), Loc.T("upd.cantwrite.title"), Loc.T("upd.cantwrite", Path.GetDirectoryName(exe) ?? ""));
            return;
        }
        bool newer = r.Version > Updater.Current;
        string message = r.Version == Updater.Current ? Loc.T("upd.confirm.reinstall", r.Version)
            : newer ? Loc.T("upd.confirm.update", r.Version) : Loc.T("upd.confirm.rollback", r.Version);
        string action = r.Version == Updater.Current ? Loc.T("upd.reinstall") : newer ? Loc.T("upd.update") : Loc.T("upd.install");
        // Le bouton supplémentaire est la confirmation ; « Annuler » ferme sans rien faire.
        if (!MessageWindow.Show(Loc.T("upd.title"), Loc.T("upd.heading", r.Version), message, action, Loc.T("common.cancel"))) return;

        _installing = true; _check.IsEnabled = false;
        var cts = _download = new CancellationTokenSource();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            var progress = new Progress<(long Done, long Total)>(p => card.ShowProgress(p.Done, p.Total, clock.Elapsed.TotalSeconds));
            card.BeginDownload(() => cts.Cancel());
            string file = await _updater.DownloadAsync(r, exe, progress, cts.Token);
            card.ShowStatus(Loc.T("upd.installing"));
            Updater.Install(file, exe);
            Updater.Relaunch(exe);
            _w.Close();
            _s.Quit();
        }
        catch (OperationCanceledException) { card.Reset(); }
        catch (Exception ex)
        {
            card.Reset();
            MessageWindow.Show(Loc.T("upd.title"), Loc.T("upd.fail.title"), Loc.T("upd.fail", ex.Message));
        }
        finally { _installing = false; _check.IsEnabled = true; }
    }

    // ------------------------------------------------------------------------------------------------

    private sealed class ReleaseCard : Border
    {
        private readonly VersionsWindow _owner;
        private readonly ReleaseInfo _r;
        private readonly Border _notesHost = new() { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 12, 0, 0) };
        private readonly Wpf.Ui.Controls.Button _chevron = new() { Content = "\uE70D", Width = 32, Height = 32, FontSize = 12, Padding = new Thickness(0), VerticalAlignment = VerticalAlignment.Center };
        private readonly ContentControl _action = new() { VerticalAlignment = VerticalAlignment.Center };
        private bool _notesLoaded;
        private TextBlock? _progressText;
        private ProgressBar? _bar;

        public ReleaseCard(VersionsWindow owner, ReleaseInfo r, bool latest)
        {
            _owner = owner; _r = r;
            Style = (Style)Application.Current.FindResource("Tile");
            Padding = new Thickness(14, 12, 14, 12); Margin = new Thickness(0, 0, 0, 8);
            _chevron.FontFamily = (System.Windows.Media.FontFamily)Application.Current.FindResource("TIcons");
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _chevron.ToolTip = Loc.T("upd.notes.tip");
            _chevron.Click += (_, _) => ToggleNotes();
            grid.Children.Add(_chevron);

            var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var line = new StackPanel { Orientation = Orientation.Horizontal };
            line.Children.Add(new TextBlock { Text = r.Version.ToString(), FontSize = 15, FontWeight = FontWeights.SemiBold });
            if (r.Version == Updater.Current) line.Children.Add(Badge(Loc.T("upd.installed"), "TAccentBrush"));
            if (latest) line.Children.Add(Badge(Loc.T("upd.latest"), "TAccentBrush"));
            info.Children.Add(line);
            string sub = r.Published == default ? "" : r.Published.ToString("d", System.Globalization.CultureInfo.CurrentCulture);
            sub += (sub.Length > 0 ? " · " : "") + (r.HasAsset
                ? (r.Version == Updater.Current ? Format.Bytes(r.AssetSize) : Loc.T("upd.todownload", Format.Bytes(r.AssetSize)))
                : Loc.T("upd.nofile"));
            var subText = new TextBlock { Text = sub, FontSize = 12.5, Margin = new Thickness(0, 2, 0, 0) };
            subText.SetResourceReference(TextBlock.ForegroundProperty, "TMutedBrush");
            info.Children.Add(subText);
            Grid.SetColumn(info, 1); grid.Children.Add(info);

            Reset();
            Grid.SetColumn(_action, 2); grid.Children.Add(_action);
            Grid.SetRow(_notesHost, 1); Grid.SetColumnSpan(_notesHost, 3); grid.Children.Add(_notesHost);
            Child = grid;
        }

        private static Border Badge(string text, string brushKey)
        {
            var b = new Border { CornerRadius = new CornerRadius(9), Padding = new Thickness(8, 1, 8, 2), Margin = new Thickness(8, 1, 0, 0), BorderThickness = new Thickness(1) };
            b.SetResourceReference(Border.BorderBrushProperty, brushKey);
            var t = new TextBlock { Text = text, FontSize = 11.5 };
            t.SetResourceReference(TextBlock.ForegroundProperty, brushKey);
            b.Child = t;
            return b;
        }

        /// <summary>Le bouton d'action : Mettre à jour, Revenir à cette version ou Réinstaller.</summary>
        public void Reset()
        {
            string label = _r.Version == Updater.Current ? Loc.T("upd.reinstall") : _r.Version > Updater.Current ? Loc.T("upd.update") : Loc.T("upd.rollback");
            var btn = new Wpf.Ui.Controls.Button { Content = label, MinWidth = 130, IsEnabled = _r.HasAsset,
                Appearance = _r.Version > Updater.Current ? ControlAppearance.Primary : ControlAppearance.Secondary };
            btn.Click += (_, _) => _owner.Install(_r, this);
            _action.Content = btn;
        }

        public void BeginDownload(Action cancel)
        {
            _bar = new ProgressBar { Style = (Style)Application.Current.FindResource("Gauge"), Height = 6, Width = 200, Maximum = 1 };
            _progressText = new TextBlock { FontSize = 12, Margin = new Thickness(0, 4, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
            _progressText.SetResourceReference(TextBlock.ForegroundProperty, "TMutedBrush");
            var cancelBtn = new Wpf.Ui.Controls.Button { Content = Loc.T("common.cancel"), Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            cancelBtn.Click += (_, _) => cancel();
            var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; left.Children.Add(_bar); left.Children.Add(_progressText);
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(left); row.Children.Add(cancelBtn);
            _action.Content = row;
        }

        public void ShowProgress(long done, long total, double seconds)
        {
            if (_bar == null || _progressText == null || total <= 0) return;
            _bar.Value = (double)done / total;
            string speed = seconds > 0.5 ? $" · {Format.Rate(done / seconds)}" : "";
            _progressText.Text = $"{Format.Bytes(done)} / {Format.Bytes(total)}{speed}";
        }

        public void ShowStatus(string text)
        {
            var t = new TextBlock { Text = text, FontSize = 13 };
            t.SetResourceReference(TextBlock.ForegroundProperty, "TMutedBrush");
            _action.Content = t;
        }

        private async void ToggleNotes()
        {
            bool show = _notesHost.Visibility != Visibility.Visible;
            _notesHost.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            _chevron.Content = show ? "\uE70E" : "\uE70D";
            if (!show || _notesLoaded) return;
            _notesLoaded = true;
            _notesHost.Child = new TextBlock { Text = Loc.T("upd.loading"), FontSize = 13 };
            string md;
            try { md = await _owner._updater.NotesAsync(_r, Loc.Language, _owner._closing.Token); }
            catch (OperationCanceledException) { return; }
            catch { md = _r.Body; }
            _notesHost.Child = md.Trim().Length == 0 ? new TextBlock { Text = Loc.T("upd.nonotes") } : NotesView.Build(md);
        }
    }
}
