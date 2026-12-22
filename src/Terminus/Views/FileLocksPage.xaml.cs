using System;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Win32;
using Terminus.Services;

namespace Terminus.Views;

/// <summary>
/// « Qui utilise ce fichier ? » en trois temps : une grande zone de dépôt, un chargement animé, puis le résultat
/// (jamais de résultat à moitié affiché).
/// </summary>
public partial class FileLocksPage : UserControl
{
    private readonly AppServices _s;
    private readonly DispatcherTimer _scanTimer = new() { Interval = TimeSpan.FromMilliseconds(30) };
    private double _scanValue;
    private int _scanRun;

    public FileLocksPage(AppServices services)
    {
        InitializeComponent();
        _s = services;
        _scanTimer.Tick += (_, _) => ShowScan(_scanValue + Math.Max(0.12, (92 - _scanValue) * 0.05));
    }

    // ----- Dépôt -----
    private void OnDragEnter(object sender, DragEventArgs e)
    {
        bool ok = e.Data.GetDataPresent(DataFormats.FileDrop) && IdlePanel.Visibility == Visibility.Visible;
        e.Effects = ok ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
        if (!ok) return;
        DropTitle.Text = Loc.T("locks.release");
        DropDash.Stroke = (Brush)FindResource("TAccentBrush");
        DropZone.Background = (Brush)FindResource("TSelectBrush");
    }

    private void OnDragLeave(object sender, DragEventArgs e) => ResetDropVisual();

    private void ResetDropVisual()
    {
        DropTitle.Text = Loc.T("locks.drop.title");
        DropDash.Stroke = (Brush)FindResource("TLineStrongBrush");
        DropZone.Background = (Brush)FindResource("TRaisedBrush");
    }

    private void OnDropHere(object sender, DragEventArgs e)
    {
        e.Handled = true;
        ResetDropVisual();
        if (IdlePanel.Visibility != Visibility.Visible) return;
        if (e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files) Check(files[0]);
    }

    private void OnBrowseFile(object sender, RoutedEventArgs e)
    {
        // Share-aware dialog: the standard one refuses a file that another program holds exclusively.
        var owner = Window.GetWindow(this) is { } w ? new System.Windows.Interop.WindowInteropHelper(w).Handle : IntPtr.Zero;
        try { if (Native.FilePicker.Pick(owner) is { } path) Check(path); }
        catch (Exception ex) { ActionLog.Write("Verrous fichier", "Terminus", Environment.ProcessId, "Dialog: " + ex.Message); }
    }

    private void OnBrowseFolder(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog();
        if (dlg.ShowDialog() == true) Check(dlg.FolderName);
    }

    // ----- Changement d'état avec un fondu discret -----
    private void Show(UIElement panel)
    {
        foreach (var p in new UIElement[] { IdlePanel, LoadPanel, ResultPanel })
            p.Visibility = p == panel ? Visibility.Visible : Visibility.Collapsed;
        panel.Opacity = 0;
        panel.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }

    private void OnAgain(object sender, RoutedEventArgs e) { _scanRun++; Show(IdlePanel); }

    // ----- Barre de progression : elle ne peut pas connaître la durée réelle de l'analyse, alors elle avance
    // vite puis ralentit (jamais au-delà de 92 %), et file à 100 % dès que le résultat arrive. -----
    private void ShowScan(double value)
    {
        _scanValue = value;
        ScanBar.Value = value;
        ScanPct.Text = $"{(int)value} %";
    }

    public async void Check(string path)
    {
        int run = ++_scanRun;
        string name = System.IO.Path.GetFileName(path.TrimEnd('\\', '/'));
        if (name.Length == 0) name = path;
        LoadTitle.Text = Loc.T("locks.searching", name);
        ShowScan(0);
        Show(LoadPanel);
        _scanTimer.Start();

        var clock = Stopwatch.StartNew();
        System.Collections.Generic.List<LockingProcess>? found = null;
        string? error = null;
        try { found = await Task.Run(() => FileLockFinder.Find(path)); }
        catch (System.IO.FileNotFoundException) { error = Loc.T("locks.missing"); }
        catch (Exception ex) { error = Loc.T("locks.failed", ex.Message); }
        // Une analyse quasi instantanée garde au moins une animation visible.
        if (clock.ElapsedMilliseconds < 1100) await Task.Delay(1100 - (int)clock.ElapsedMilliseconds);
        if (run != _scanRun) return;

        _scanTimer.Stop();
        while (_scanValue < 100 && run == _scanRun)
        {
            ShowScan(Math.Min(100, _scanValue + Math.Max(2.5, (100 - _scanValue) * 0.22)));
            await Task.Delay(16);
        }
        if (run != _scanRun) return;
        await Task.Delay(320);
        if (run != _scanRun) return;

        ActionLog.Write("Verrous fichier", name, 0, error ?? $"{found!.Count} processus");
        if (error != null) ShowError(path, error); else ShowResult(path, name, found!);
    }

    /// <summary>The check could not be done: say so, never "nobody uses this file".</summary>
    private void ShowError(string path, string error)
    {
        ResultBadge.Background = (Brush)FindResource("TDangerSoftBrush");
        ResultIcon.Symbol = Wpf.Ui.Controls.SymbolRegular.ErrorCircle24;
        ResultIcon.Foreground = (Brush)FindResource("TWarnBrush");
        ResultTitle.Text = error;
        ResultPath.Text = path;
        ResultList.ItemsSource = null;
        Show(ResultPanel);
    }

    private void ShowResult(string path, string name, System.Collections.Generic.IReadOnlyList<LockingProcess> found)
    {
        bool none = found.Count == 0;
        ResultBadge.Background = (Brush)FindResource(none ? "TOkSoftBrush" : "TWarnSoftBrush");
        ResultIcon.Symbol = none ? Wpf.Ui.Controls.SymbolRegular.CheckmarkCircle24 : Wpf.Ui.Controls.SymbolRegular.LockClosed24;
        ResultIcon.Foreground = (Brush)FindResource(none ? "TOkBrush" : "TWarnBrush");
        ResultTitle.Text = none ? Loc.T("locks.none", name) : Loc.T("locks.found", found.Count, name);
        ResultPath.Text = path;
        ResultList.ItemsSource = found.Select(f => new LockRow(f, UiMode.Expert)).ToList();
        Show(ResultPanel);
    }

    private async void OnCloseRow(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not LockRow row) return;
        var sample = _s.Procs.Probe(row.Pid);
        if (sample == null) { MessageWindow.Show(Loc.T("app.name"), Loc.T("locks.gone"), Loc.T("locks.gone.body")); return; }
        await _s.Actions.CloseAsync(new[] { sample });
    }
}

public sealed record LockRow(LockingProcess P, bool Expert)
{
    public int Pid => P.Pid;
    public string AppName => P.AppName;
    /// <summary>Le service éventuel ; le PID seulement en mode expert.</summary>
    public string Detail => string.Join("  ·  ", new[] { P.IsService || P.ServiceName.Length > 0 ? P.ServiceName : "", Expert ? "PID " + P.Pid : "" }.Where(x => x.Length > 0));
}
