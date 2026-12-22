using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Terminus.Core;
using Terminus.Services;

namespace Terminus.Views;

/// <summary>
/// Confirmation unique avant un arrêt forcé, ou aperçu avant de fermer un groupe qui contient plusieurs programmes :
/// une ligne par programme (« Claude × 20 »), jamais vingt fois le même nom.
/// </summary>
public partial class ConfirmKillWindow
{
    public bool Confirmed { get; private set; }
    /// <summary>The user chose to close only the folder windows of the File Explorer.</summary>
    public bool FoldersOnly { get; private set; }

    /// <param name="polite">Preview of a normal close (programs may still offer to save); false = forced stop, unsaved data is lost.</param>
    /// <param name="offerFolders">The File Explorer has folder windows open: offer to close only those.</param>
    public ConfirmKillWindow(IReadOnlyList<ProcessSample> items, bool containsExplorer, bool polite = false, bool offerFolders = false)
    {
        InitializeComponent();
        Native.TestScreen.Place(this);
        // Ouverte depuis le menu global, la fenêtre doit passer devant tout le reste.
        ShowActivated = !Native.TestLock.Active;
        Loaded += (_, _) => { if (ShowActivated) { Activate(); Focus(); } };

        var programs = items.GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(g => g.Any(p => p.HasWindow)).ThenByDescending(g => g.Count()).ToList();
        string first = ActionCoordinator.DisplayName(programs[0].First());

        Title = Loc.T(polite ? "confirm.close.title" : "confirm.title");
        Heading.Text = programs.Count == 1
            ? Loc.T(polite ? "confirm.close.heading1" : "confirm.heading1", first)
            : Loc.T(polite ? "confirm.close.headingN" : "confirm.headingN", programs.Count);
        Warning.Text = Loc.T(polite ? "confirm.close.note" : "confirm.warning");
        if (polite)
        {
            WarningBox.SetResourceReference(Border.BackgroundProperty, "TSelectBrush");
            WarningBox.Visibility = programs.Count > 1 ? Visibility.Visible : Visibility.Collapsed;   // it explains why there are several
            OkButton.Appearance = Wpf.Ui.Controls.ControlAppearance.Primary;                          // nothing is lost: no red
        }
        OkButton.Content = Loc.T(polite ? "common.close" : "confirm.ok");
        CancelButton.Content = Loc.T("common.cancel");

        foreach (var g in programs)
        {
            var p = g.First();
            var info = FileMetadata.GetNow(p.Path);
            string publisher = info.Publisher.Length > 0 ? info.Publisher : info.Company;
            int count = g.Count();
            string pids = count <= 4 ? string.Join(", ", g.Select(x => x.Pid)) : string.Join(", ", g.Take(4).Select(x => x.Pid)) + "…";

            var row = new Grid { Margin = new Thickness(0, 0, 0, 10) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.Children.Add(new Image { Source = IconCache.GetNow(p.Path), Width = 22, Height = 22, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center });
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(text, 1);
            text.Children.Add(new TextBlock { Text = ActionCoordinator.DisplayName(p) + (count > 1 ? "  × " + count : ""), FontWeight = FontWeights.SemiBold });
            string sub = UiMode.Expert ? $"{p.Name}  ·  PID {pids}" : publisher.Length > 0 ? publisher : p.Name;
            text.Children.Add(new TextBlock { Text = sub, FontSize = 12, Foreground = Skin.Muted, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = p.Path.Length > 0 ? p.Path : null });
            row.Children.Add(text);
            ItemsPanel.Children.Add(row);
        }

        if (containsExplorer)
        {
            ExplorerBox.Visibility = Visibility.Visible;
            ExplorerText.Text = Loc.T("confirm.explorer");
        }
        if (offerFolders)
        {
            FoldersButton.Content = Loc.T("confirm.folders");
            FoldersButton.Visibility = Visibility.Visible;
        }
    }

    private void OnOk(object sender, RoutedEventArgs e) { Confirmed = true; Close(); }
    private void OnFolders(object sender, RoutedEventArgs e) { FoldersOnly = true; Close(); }
    private void OnCancel(object sender, RoutedEventArgs e) => Close();
}
