using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using Terminus.Services;

namespace Terminus.Views;

/// <summary>First launch from a download: shows where Terminus will be installed, and lets the user choose another folder.</summary>
public partial class InstallWindow
{
    /// <summary>The installed exe, or null when nothing was installed.</summary>
    public string? InstalledExe { get; private set; }

    /// <summary>True when the user chose to keep running the exe from where it is (closing the window only postpones the question).</summary>
    public bool Declined { get; private set; }

    public InstallWindow(string folder)
    {
        InitializeComponent();
        Title = Loc.T("app.name");
        FolderBox.Text = folder;
    }

    private void OnBrowse(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = Loc.T("install.folder") };
        if (dialog.ShowDialog(this) != true) return;
        // "D:\Programs" becomes "D:\Programs\Terminus": the exe always gets a folder of its own.
        string chosen = dialog.FolderName;
        FolderBox.Text = Path.GetFileName(Path.TrimEndingDirectorySeparator(chosen)).Equals("Terminus", StringComparison.OrdinalIgnoreCase)
            ? chosen : Path.Combine(chosen, "Terminus");
    }

    private void OnKeep(object sender, RoutedEventArgs e) { Declined = true; Close(); }

    private async void OnInstall(object sender, RoutedEventArgs e)
    {
        string folder = FolderBox.Text;
        InstallButton.IsEnabled = false;
        ErrorText.Visibility = Visibility.Collapsed;
        try
        {
            InstalledExe = await Task.Run(() => Installer.Install(folder));
            Close();
        }
        catch (Exception ex)
        {
            ErrorText.Text = Loc.T("install.error", ex.Message);
            ErrorText.Visibility = Visibility.Visible;
            InstallButton.IsEnabled = true;
        }
    }
}
