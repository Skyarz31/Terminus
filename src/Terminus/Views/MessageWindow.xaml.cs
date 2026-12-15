using System.Windows;

namespace Terminus.Views;

/// <summary>Petite fenêtre de message, avec un bouton supplémentaire optionnel (ex. « Relancer en administrateur »).</summary>
public partial class MessageWindow
{
    /// <summary>Vrai si l'utilisateur a cliqué sur le bouton supplémentaire.</summary>
    public bool ExtraClicked { get; private set; }

    public MessageWindow(string title, string heading, string message, string? extraText = null)
    {
        InitializeComponent();
        Bar.Title = title;
        Heading.Text = heading;
        Body.Text = message;
        OkButton.Content = Loc.T("common.ok");
        if (extraText != null)
        {
            ExtraButton.Content = extraText;
            ExtraButton.Visibility = Visibility.Visible;
        }
    }

    private void OnOk(object sender, RoutedEventArgs e) => Close();

    private void OnExtra(object sender, RoutedEventArgs e)
    {
        ExtraClicked = true;
        Close();
    }

    /// <summary>Affiche le message ; retourne vrai si le bouton supplémentaire a été choisi.</summary>
    public static bool Show(string title, string heading, string message, string? extraText = null)
    {
        var w = new MessageWindow(title, heading, message, extraText);
        w.ShowDialog();
        return w.ExtraClicked;
    }
}
