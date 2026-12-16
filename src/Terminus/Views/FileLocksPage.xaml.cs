using System;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Win32;
using Terminus.Services;

namespace Terminus.Views;

/// <summary>« Qui utilise ce fichier ? » : fichier ou dossier glissé, processus qui le verrouillent (Restart Manager).</summary>
public partial class FileLocksPage : UserControl
{
    private readonly AppServices _s;

    public FileLocksPage(AppServices services)
    {
        InitializeComponent();
        _s = services;
        Status.Text = Loc.T("locks.hint");
        CloseApp.IsEnabled = false;
        Grid.SelectionChanged += (_, _) => CloseApp.IsEnabled = Grid.SelectedItem is LockingProcess;
    }

    private void OnDropHere(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files) Check(files[0]);
        e.Handled = true;
    }

    private void OnBrowseFile(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { CheckFileExists = true };
        if (dlg.ShowDialog() == true) Check(dlg.FileName);
    }

    private void OnBrowseFolder(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog();
        if (dlg.ShowDialog() == true) Check(dlg.FolderName);
    }

    // ----- Barre de progression : elle ne peut pas connaître la durée réelle de l'analyse, alors elle avance
    // vite puis ralentit (jamais au-delà de 92 %), et file à 100 % dès que le résultat arrive. -----
    private readonly DispatcherTimer _scanTimer = new() { Interval = TimeSpan.FromMilliseconds(30) };
    private double _scanValue;
    private int _scanRun;

    private void ShowScan(double value)
    {
        _scanValue = value;
        ScanBar.Value = value;
        ScanPct.Text = $"{(int)value} %";
    }

    private void StartScan()
    {
        ScanPanel.BeginAnimation(OpacityProperty, null);
        ScanPanel.Opacity = 1;
        ScanPanel.Visibility = Visibility.Visible;
        ShowScan(0);
        _scanTimer.Tick -= OnScanTick;
        _scanTimer.Tick += OnScanTick;
        _scanTimer.Start();
    }

    private void OnScanTick(object? sender, EventArgs e) => ShowScan(_scanValue + Math.Max(0.12, (92 - _scanValue) * 0.05));

    private async Task FinishScanAsync(int run)
    {
        _scanTimer.Stop();
        while (_scanValue < 100 && run == _scanRun)
        {
            ShowScan(Math.Min(100, _scanValue + Math.Max(2.5, (100 - _scanValue) * 0.22)));
            await Task.Delay(16);
        }
        if (run != _scanRun) return;
        await Task.Delay(260);
        if (run != _scanRun) return;
        var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(380)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        fade.Completed += (_, _) => { if (run == _scanRun) ScanPanel.Visibility = Visibility.Collapsed; };
        ScanPanel.BeginAnimation(OpacityProperty, fade);
    }

    public async void Check(string path)
    {
        int run = ++_scanRun;
        Status.Text = Loc.T("locks.searching", path);
        Grid.ItemsSource = null;
        StartScan();
        var clock = Stopwatch.StartNew();
        var found = await Task.Run(() => FileLockFinder.Find(path));
        // Une analyse quasi instantanée garde au moins une animation visible.
        if (clock.ElapsedMilliseconds < 900) await Task.Delay(900 - (int)clock.ElapsedMilliseconds);
        if (run != _scanRun) return;
        await FinishScanAsync(run);
        if (run != _scanRun) return;
        Grid.ItemsSource = found;
        Status.Text = found.Count == 0 ? Loc.T("locks.none", path) : Loc.T("locks.found", found.Count, path);
        ActionLog.Write("Verrous fichier", System.IO.Path.GetFileName(path), 0, $"{found.Count} processus");
    }

    private async void OnCloseApp(object sender, RoutedEventArgs e)
    {
        if (Grid.SelectedItem is not LockingProcess lp) return;
        var sample = _s.Procs.Probe(lp.Pid);
        if (sample == null) { MessageWindow.Show(Loc.T("app.name"), Loc.T("failed.heading"), Loc.T("locks.gone")); return; }
        await _s.Actions.CloseAsync(new[] { sample });
    }
}
