using System;
using System.Diagnostics;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Terminus.Services;

namespace Terminus.Views;

/// <summary>« À propos » : version, créateur, confidentialité et rapport de diagnostic.</summary>
public partial class AboutPage : UserControl
{
    private readonly AppServices _s;

    public AboutPage(AppServices services)
    {
        InitializeComponent();
        _s = services;
        string version = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.0";
        VersionText.Text = "v" + version;
        AboutText.Text = Loc.T("set.about.text", version, "Skyarz");
        CheckUpdatesToggle.IsChecked = _s.Settings.CheckUpdates;
        AutoReportErrorToggle.IsChecked = _s.Settings.AutoReportOnError;
        AutoReportDailyToggle.IsChecked = _s.Settings.AutoReportDaily;
    }

    private void OnDiscordNavigate(object sender, System.Windows.Navigation.RequestNavigateEventArgs e)
    {
        e.Handled = true;
        try { Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true }); } catch { }
    }

    private void OnCheckUpdates(object sender, RoutedEventArgs e)
    {
        _s.Settings.CheckUpdates = CheckUpdatesToggle.IsChecked == true;
        _s.Settings.Save();
        _s.OfferRestart();
    }

    private void OnVersions(object sender, RoutedEventArgs e) => VersionsWindow.Show(_s, Window.GetWindow(this));

    private void OnAutoReport(object sender, RoutedEventArgs e)
    {
        _s.Settings.AutoReportOnError = AutoReportErrorToggle.IsChecked == true;
        _s.Settings.AutoReportDaily = AutoReportDailyToggle.IsChecked == true;
        _s.Settings.Save();
        _s.OfferRestart();
    }

    private void OnReportFolder(object sender, RoutedEventArgs e) => DiagnosticsReport.OpenFolder();

    private async void OnReportExport(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            FileName = $"terminus-rapport-{DateTime.Now:yyyyMMdd-HHmm}.zip",
            Filter = Loc.T("diag.filter") + " (*.zip)|*.zip",
            DefaultExt = ".zip",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
        };
        if (dlg.ShowDialog() != true) return;
        string target = dlg.FileName;
        try
        {
            string path = await Task.Run(() => DiagnosticsReport.Create(_s, "manuel", target));
            ReportStatus.Text = Loc.T("diag.done", path);
        }
        catch (Exception ex) { ReportStatus.Text = Loc.T("diag.failed", ex.Message); }
        ReportStatus.Visibility = Visibility.Visible;
    }
}
