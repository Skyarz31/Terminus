using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Terminus.Services;

namespace Terminus.Views;

/// <summary>
/// Confirmation unique avant un arrêt forcé : nom, PID, chemin, éditeur, et l'avertissement
/// « les données non enregistrées seront perdues ». Un seul récapitulatif même pour plusieurs processus.
/// </summary>
public partial class ConfirmKillWindow
{
    private const int MaxListed = 8;

    public bool Confirmed { get; private set; }
    public bool DontAskAgain => DontAskBox.IsChecked == true;

    public ConfirmKillWindow(IReadOnlyList<ProcessSample> items, bool containsExplorer, bool allowDontAsk)
    {
        InitializeComponent();
        Bar.Title = Loc.T("confirm.title");
        Heading.Text = items.Count == 1 ? Loc.T("confirm.heading1", items[0].Name) : Loc.T("confirm.headingN", items.Count);
        Warning.Text = Loc.T("confirm.warning");
        OkButton.Content = Loc.T("confirm.ok");
        CancelButton.Content = Loc.T("common.cancel");

        foreach (var p in items.Take(MaxListed))
        {
            var info = FileMetadata.GetNow(p.Path);
            string publisher = info.Publisher.Length > 0 ? info.Publisher : info.Company;
            var panel = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
            panel.Children.Add(new TextBlock { Text = $"{p.Name}  ·  PID {p.Pid}", FontWeight = FontWeights.SemiBold });
            if (p.Path.Length > 0)
                panel.Children.Add(new TextBlock { Text = p.Path, Opacity = 0.7, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = p.Path });
            if (publisher.Length > 0)
                panel.Children.Add(new TextBlock { Text = publisher, Opacity = 0.7 });
            ItemsPanel.Children.Add(panel);
        }
        if (items.Count > MaxListed)
            ItemsPanel.Children.Add(new TextBlock { Text = Loc.T("confirm.more", items.Count - MaxListed), Opacity = 0.7 });

        if (containsExplorer)
        {
            ExplorerBox.Visibility = Visibility.Visible;
            ExplorerText.Text = Loc.T("confirm.explorer");
        }
        else if (allowDontAsk)
        {
            DontAskBox.Content = Loc.T("confirm.dontask");
            DontAskBox.Visibility = Visibility.Visible;
        }
    }

    private void OnOk(object sender, RoutedEventArgs e) { Confirmed = true; Close(); }
    private void OnCancel(object sender, RoutedEventArgs e) => Close();
}
