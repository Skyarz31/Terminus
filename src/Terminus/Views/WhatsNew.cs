using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Terminus.Core;
using Terminus.Services;
using ControlAppearance = Wpf.Ui.Controls.ControlAppearance;

namespace Terminus.Views;

/// <summary>La fenêtre « Nouveautés », affichée une seule fois après une mise à jour, avec les notes embarquées dans ce build (aucun réseau).</summary>
public static class WhatsNew
{
    private static bool _checked;

    /// <summary>Notes de la version qui tourne, dans la langue de l'interface, sinon en anglais.</summary>
    public static string? EmbeddedNotes(string lang)
    {
        foreach (var l in new[] { lang, "en" })
        {
            using var s = typeof(WhatsNew).Assembly.GetManifestResourceStream($"Terminus.Notes.{l}.md");
            if (s == null) continue;
            using var r = new StreamReader(s);
            return r.ReadToEnd();
        }
        return null;
    }

    /// <summary>
    /// Affiche la fenêtre au premier démarrage d'une version installée par-dessus une autre. Une première installation reste silencieuse.
    /// Une seule vérification par lancement, et seulement quand la fenêtre principale est visible (pas au démarrage en arrière-plan).
    /// </summary>
    public static void ShowIfNeeded(AppSettings s, Window owner, Action openVersions)
    {
        if (_checked) return;
        _checked = true;
        string now = Updater.Current.ToString();
        string last = s.LastRunVersion;
        if (last == now) return;
        s.LastRunVersion = now;
        s.Save();
        if (last.Length == 0) return;
        Show(owner, openVersions);
    }

    public static void Show(Window owner, Action openVersions)
    {
        string? md = EmbeddedNotes(Loc.Language);
        if (md == null) return;
        var w = new Window
        {
            Style = (Style)Application.Current.FindResource("TerminusWindow"), Title = Loc.T("upd.whatsnew.title", Updater.Current),
            Width = 560, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        if (owner.IsVisible) w.Owner = owner;
        var stack = new StackPanel { Margin = new Thickness(26, 22, 26, 22) };
        stack.Children.Add(new TextBlock { Text = Loc.T("upd.heading", Updater.Current), FontSize = 20, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 10) });
        stack.Children.Add(new ScrollViewer { MaxHeight = 420, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = NotesView.Build(md) });
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 22, 0, 0) };
        var all = new Wpf.Ui.Controls.Button { Content = Loc.T("upd.whatsnew.all"), Margin = new Thickness(0, 0, 8, 0) };
        var close = new Wpf.Ui.Controls.Button { Content = Loc.T("common.close"), Appearance = ControlAppearance.Primary, MinWidth = 96, IsDefault = true };
        all.Click += (_, _) => { w.Close(); openVersions(); };
        close.Click += (_, _) => w.Close();
        buttons.Children.Add(all); buttons.Children.Add(close);
        stack.Children.Add(buttons);
        w.Content = stack;
        w.ShowDialog();
    }
}
