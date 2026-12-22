using System.Windows;

namespace Terminus.Views;

/// <summary>Petite fenêtre de message, avec un bouton supplémentaire optionnel (ex. « Relancer en administrateur »).</summary>
public partial class MessageWindow
{
    /// <summary>Vrai si l'utilisateur a cliqué sur le bouton supplémentaire.</summary>
    public bool ExtraClicked { get; private set; }

    /// <summary>True when the main button was clicked (false when the window was just closed).</summary>
    public bool OkClicked { get; private set; }

    public MessageWindow(string title, string heading, string message, string? extraText = null, string? okText = null)
    {
        InitializeComponent();
        Native.TestScreen.Place(this);
        Title = title;
        Heading.Text = heading;
        Body.Text = message;
        OkButton.Content = okText ?? Loc.T("common.ok");
        if (extraText != null)
        {
            ExtraButton.Content = extraText;
            ExtraButton.Visibility = Visibility.Visible;
        }
    }

    private void OnOk(object sender, RoutedEventArgs e) { OkClicked = true; Close(); }

    /// <summary>Escape closes the window without choosing anything.</summary>
    private void OnKey(object sender, System.Windows.Input.KeyEventArgs e) { if (e.Key == System.Windows.Input.Key.Escape) { e.Handled = true; Close(); } }

    private void OnExtra(object sender, RoutedEventArgs e)
    {
        ExtraClicked = true;
        Close();
    }

    /// <summary>A question before something that cannot be undone: "Cancel" is the default, <paramref name="action"/> does it.</summary>
    public static bool Ask(string heading, string message, string action) =>
        Show(Loc.T("app.name"), heading, message, action, Loc.T("common.cancel"));

    /// <summary>Affiche le message ; retourne vrai si le bouton supplémentaire a été choisi.</summary>
    public static bool Show(string title, string heading, string message, string? extraText = null, string? okText = null)
    {
        var w = new MessageWindow(title, heading, message, extraText, okText);
        w.ShowDialog();
        return w.ExtraClicked;
    }
}
