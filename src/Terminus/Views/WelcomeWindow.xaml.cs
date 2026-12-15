using System.Linq;
using System.Windows;
using Terminus.Core;
using Wpf.Ui.Controls;

namespace Terminus.Views;

/// <summary>Guide de bienvenue (3 écrans) : clic droit global, vues, raccourci global.</summary>
public partial class WelcomeWindow
{
    private int _page;
    private readonly string _rightClick;
    private readonly string _hotkey;

    private static readonly (SymbolRegular Icon, string Title, string Body)[] Pages =
    {
        (SymbolRegular.CursorClick24, "welcome.1.title", "welcome.1.body"),
        (SymbolRegular.AppsListDetail24, "welcome.2.title", "welcome.2.body"),
        (SymbolRegular.Keyboard24, "welcome.3.title", "welcome.3.body"),
    };

    public WelcomeWindow(AppSettings settings)
    {
        InitializeComponent();
        Title = Loc.T("app.name");
        _rightClick = Format(settings.RightClickModifiers) + Loc.T("welcome.rightclick");
        _hotkey = SettingsPage.HotkeyText(settings.HotkeyModifiers, settings.HotkeyVirtualKey);
        Show(0);
    }

    private static string Format(ModifierKeys2 m)
    {
        var parts = new System.Collections.Generic.List<string>();
        if (m.HasFlag(ModifierKeys2.Ctrl)) parts.Add("Ctrl");
        if (m.HasFlag(ModifierKeys2.Alt)) parts.Add("Alt");
        if (m.HasFlag(ModifierKeys2.Shift)) parts.Add(Loc.T("key.shift"));
        if (m.HasFlag(ModifierKeys2.Win)) parts.Add("Win");
        return string.Join(" + ", parts);
    }

    private void Show(int page)
    {
        _page = page;
        var (icon, title, body) = Pages[page];
        PageNumber.Text = $"{page + 1:00} / {Pages.Length:00}";
        PageIcon.Symbol = icon;
        PageTitle.Text = Loc.T(title);
        PageBody.Text = Loc.T(body, _rightClick, _hotkey);
        Dots.Text = string.Concat(Enumerable.Range(0, Pages.Length).Select(i => i == page ? "● " : "○ "));
        BackButton.Content = Loc.T("welcome.back");
        BackButton.Visibility = page == 0 ? Visibility.Hidden : Visibility.Visible;
        NextButton.Content = page == Pages.Length - 1 ? Loc.T("welcome.start") : Loc.T("welcome.next");
    }

    private void OnBack(object sender, RoutedEventArgs e) => Show(_page - 1);

    private void OnNext(object sender, RoutedEventArgs e)
    {
        if (_page == Pages.Length - 1) Close();
        else Show(_page + 1);
    }
}
