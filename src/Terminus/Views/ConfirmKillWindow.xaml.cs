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

    public ConfirmKillWindow(IReadOnlyList<ProcessSample> items, bool containsExplorer)
    {
        InitializeComponent();
        // Ouverte depuis le menu global, la fenêtre doit passer devant tout le reste.
        Loaded += (_, _) => { Activate(); Focus(); };
        Title = Loc.T("confirm.title");
        Heading.Text = items.Count == 1 ? Loc.T("confirm.heading1", items[0].Name) : Loc.T("confirm.headingN", items.Count);
        Warning.Text = Loc.T("confirm.warning");
        OkButton.Content = Loc.T("confirm.ok");
        CancelButton.Content = Loc.T("common.cancel");

        foreach (var p in items.Take(MaxListed))
        {
            var info = FileMetadata.GetNow(p.Path);
            string publisher = info.Publisher.Length > 0 ? info.Publisher : info.Company;
            var panel = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
            string friendly = info.Description.Length > 0 && !info.Description.EndsWith(".exe", System.StringComparison.OrdinalIgnoreCase)
                ? info.Description : p.Name;
            panel.Children.Add(new TextBlock { Text = UiMode.Expert ? $"{p.Name}  ·  PID {p.Pid}" : friendly, FontWeight = FontWeights.SemiBold });
            if (UiMode.Expert && p.Path.Length > 0)
                panel.Children.Add(new TextBlock { Text = p.Path, Foreground = Skin.Muted, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = p.Path });
            if (publisher.Length > 0)
                panel.Children.Add(new TextBlock { Text = publisher, Foreground = Skin.Muted });
            ItemsPanel.Children.Add(panel);
        }
        if (items.Count > MaxListed)
            ItemsPanel.Children.Add(new TextBlock { Text = Loc.T("confirm.more", items.Count - MaxListed), Foreground = Skin.Muted });

        if (containsExplorer)
        {
            ExplorerBox.Visibility = Visibility.Visible;
            ExplorerText.Text = Loc.T("confirm.explorer");
        }
    }

    private void OnOk(object sender, RoutedEventArgs e) { Confirmed = true; Close(); }
    private void OnCancel(object sender, RoutedEventArgs e) => Close();
}
