using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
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

    public async void Check(string path)
    {
        Status.Text = Loc.T("locks.searching", path);
        Grid.ItemsSource = null;
        var found = await Task.Run(() => FileLockFinder.Find(path));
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
