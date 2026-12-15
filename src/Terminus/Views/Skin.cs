using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;
using Terminus.Native;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace Terminus.Views;

/// <summary>Les couleurs d'une ambiance (sombre ou claire).</summary>
public sealed record Palette(
    string Name, bool Dark,
    Color Bg, Color Panel, Color Raised, Color Hover, Color Line, Color LineStrong,
    Color Text, Color Muted, Color Faint, Color Accent, Color OnAccent, Color Danger, Color Warn, Color Ok);

/// <summary>
/// Identité visuelle de Terminus : « salle de contrôle ». Graphite très sombre (ou papier technique en clair),
/// un seul accent, angles droits, filets fins, police DIN industrielle (Bahnschrift).
/// Les couleurs de WPF-UI sont surchargées une par une : tous ses contrôles suivent cette palette.
/// </summary>
public static class Skin
{
    public static readonly FontFamily Font = new("Bahnschrift, Segoe UI");

    public static readonly Palette Graphite = new("graphite", true,
        Bg: C("0C0E11"), Panel: C("12151A"), Raised: C("1A1E25"), Hover: C("222831"),
        Line: C("262B33"), LineStrong: C("3A424E"),
        Text: C("E8ECF1"), Muted: C("8F99A7"), Faint: C("5C6673"),
        Accent: C("27D3C9"), OnAccent: C("04120F"),
        Danger: C("F0524F"), Warn: C("F2A33A"), Ok: C("3FC57C"));

    public static readonly Palette Paper = new("paper", false,
        Bg: C("ECE9E1"), Panel: C("F6F4EE"), Raised: C("FCFBF8"), Hover: C("E1DDD1"),
        Line: C("D3CEC1"), LineStrong: C("B3AC9A"),
        Text: C("15181D"), Muted: C("5C6470"), Faint: C("8E94A0"),
        Accent: C("007C86"), OnAccent: C("FFFFFF"),
        Danger: C("C9302C"), Warn: C("B7791F"), Ok: C("1E8E50"));

    public static Palette Current { get; private set; } = Graphite;

    // Pinceaux utilisés directement par le code (lignes de la liste, bandeaux…). Mis à jour par Apply.
    public static Brush Accent { get; private set; } = Brushes.Transparent;
    public static Brush Muted { get; private set; } = Brushes.Gray;
    public static Brush Text { get; private set; } = Brushes.White;
    public static Brush Line { get; private set; } = Brushes.Gray;
    public static Brush SectionTint { get; private set; } = Brushes.Transparent;
    public static Brush SelectedTint { get; private set; } = Brushes.Transparent;

    private static Color C(string hex) => (Color)ColorConverter.ConvertFromString("#" + hex);
    private static Color A(Color c, byte alpha) => Color.FromArgb(alpha, c.R, c.G, c.B);

    private static SolidColorBrush Freeze(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    /// <summary>Applique l'ambiance à toute l'application (peut être rappelée à chaud pour changer de thème).</summary>
    public static void Apply(bool dark)
    {
        var p = dark ? Graphite : Paper;
        Current = p;
        var theme = dark ? ApplicationTheme.Dark : ApplicationTheme.Light;

        // Les dictionnaires de WPF-UI d'abord (sans Mica : fond uni), puis notre accent, puis nos surcharges.
        ApplicationThemeManager.Apply(theme, WindowBackdropType.None, false);
        ApplicationAccentColorManager.Apply(p.Accent, theme, false);

        var res = Application.Current.Resources;
        void Set(string baseKey, Color color)
        {
            res[baseKey + "Brush"] = Freeze(color);
            res[baseKey + "Color"] = color;
        }

        // --- Nos propres clés (utilisées par Skin.xaml) ---
        Set("TBg", p.Bg); Set("TPanel", p.Panel); Set("TRaised", p.Raised); Set("THover", p.Hover);
        Set("TLine", p.Line); Set("TLineStrong", p.LineStrong);
        Set("TText", p.Text); Set("TMuted", p.Muted); Set("TFaint", p.Faint);
        Set("TAccent", p.Accent); Set("TOnAccent", p.OnAccent);
        Set("TDanger", p.Danger); Set("TWarn", p.Warn); Set("TOk", p.Ok);
        Set("TSelect", A(p.Accent, dark ? (byte)38 : (byte)34));
        Set("TOverlay", A(p.Text, 16));   // survol : un voile de la couleur du texte

        // --- Fonds ---
        foreach (var k in new[] { "ApplicationBackground", "SolidBackgroundFillColorBase", "SolidBackgroundFillColorBaseAlt" }) Set(k, p.Bg);
        foreach (var k in new[]
                 {
                     "SolidBackgroundFillColorSecondary", "SolidBackgroundFillColorTertiary", "SolidBackgroundFillColorQuarternary",
                     "LayerFillColorDefault", "LayerFillColorAlt", "LayerOnAcrylicFillColorDefault",
                     "LayerOnMicaBaseAltFillColorDefault", "LayerOnMicaBaseAltFillColorSecondary", "LayerOnMicaBaseAltFillColorTertiary",
                     "CardBackgroundFillColorDefault", "CardBackgroundFillColorSecondary", "ControlAltFillColorSecondary",
                     "ControlFillColorDisabled",
                 }) Set(k, p.Panel);
        foreach (var k in new[] { "ControlFillColorDefault", "ControlSolidFillColorDefault", "ControlAltFillColorTertiary", "SubtleFillColorTertiary" }) Set(k, p.Raised);
        foreach (var k in new[] { "ControlFillColorSecondary", "SubtleFillColorSecondary", "ControlFillColorTertiary", "ControlAltFillColorQuarternary" }) Set(k, p.Hover);
        Set("ControlFillColorInputActive", p.Bg);
        foreach (var k in new[] { "ControlFillColorTransparent", "SubtleFillColorTransparent", "SubtleFillColorDisabled", "ControlAltFillColorTransparent" })
            Set(k, Colors.Transparent);
        Set("SmokeFillColorDefault", A(Colors.Black, 150));

        // --- Filets (unis : fini les dégradés « relief » de Windows 11) ---
        foreach (var k in new[]
                 {
                     "ControlStrokeColorDefault", "ControlStrokeColorSecondary", "ControlStrokeColorTertiary", "CardStrokeColorDefault",
                     "CardStrokeColorDefaultSolid", "SurfaceStrokeColorDefault", "SurfaceStrokeColorFlyout", "DividerStrokeColorDefault",
                     "ControlElevationBorder", "TextControlElevationBorder", "AccentControlElevationBorder", "CircleElevationBorder",
                     "ContextMenuBorder", "MenuBorderColorDefault", "FlyoutBorder", "ComboBoxBorder", "ComboBoxDropDownBorder",
                     "ButtonBorder", "TextControlBorder", "CheckBoxBorder", "CardBorder", "ContentDialogBorder", "SeparatorBorder",
                 }) Set(k, p.Line);
        Set("ControlStrongStrokeColorDefault", p.LineStrong);
        Set("ControlStrongFillColorDefault", p.Muted);
        Set("ControlStrongFillColorDisabled", p.Faint);
        Set("TextControlFocusedBorder", p.Accent);

        // --- Textes ---
        Set("TextFillColorPrimary", p.Text);
        Set("TextFillColorSecondary", p.Muted);
        Set("TextFillColorTertiary", p.Faint);
        Set("TextFillColorDisabled", p.Faint);
        Set("TextFillColorInverse", p.OnAccent);
        foreach (var k in new[] { "TextOnAccentFillColorPrimary", "TextOnAccentFillColorSecondary", "TextOnAccentFillColorSelectedText" }) Set(k, p.OnAccent);
        foreach (var k in new[] { "AccentTextFillColorPrimary", "AccentTextFillColorSecondary", "AccentTextFillColorTertiary" }) Set(k, p.Accent);

        // --- Accent et états ---
        Set("AccentFillColorDefault", p.Accent);
        Set("AccentFillColorSecondary", A(p.Accent, 230));
        Set("AccentFillColorTertiary", A(p.Accent, 190));
        Set("AccentFillColorDisabled", p.LineStrong);
        foreach (var k in new[] { "SystemAccentColor", "SystemAccentColorPrimary", "SystemAccentColorSecondary", "SystemAccentColorTertiary" }) Set(k, p.Accent);
        foreach (var k in new[] { "ListViewItemPillFill", "ComboBoxItemPillFill", "FocusStrokeColorOuter", "KeyboardFocusBorderColor" }) Set(k, p.Accent);
        Set("FocusStrokeColorInner", p.Bg);
        Set("SystemFillColorCritical", p.Danger);
        Set("SystemFillColorCriticalBackground", A(p.Danger, 40));
        Set("SystemFillColorCaution", p.Warn);
        Set("SystemFillColorCautionBackground", A(p.Warn, 40));
        Set("SystemFillColorSuccess", p.Ok);
        Set("SystemFillColorSuccessBackground", A(p.Ok, 40));
        Set("SystemFillColorAttention", p.Accent);
        Set("SystemFillColorNeutral", p.Muted);

        // --- Formes : angles (presque) droits partout ---
        res["ControlCornerRadius"] = new CornerRadius(2);
        res["OverlayCornerRadius"] = new CornerRadius(2);
        res["PopupCornerRadius"] = new CornerRadius(2);
        res["DialogOverlayCornerRadius"] = new CornerRadius(2);
        res["DialogFooterCornerRadius"] = new CornerRadius(0);

        Accent = Freeze(p.Accent);
        Muted = Freeze(p.Muted);
        Text = Freeze(p.Text);
        Line = Freeze(p.Line);
        SectionTint = Freeze(A(p.Raised, 255));
        SelectedTint = Freeze(A(p.Accent, dark ? (byte)38 : (byte)34));
    }

    /// <summary>Angles de fenêtre droits (Windows 11 arrondit toutes les fenêtres par défaut).</summary>
    public static void SquareCorners(Window window)
    {
        try
        {
            IntPtr hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return;
            int doNotRound = 1; // DWMWCP_DONOTROUND
            NativeMethods.DwmSetWindowAttribute(hwnd, 33 /* DWMWA_WINDOW_CORNER_PREFERENCE */, ref doNotRound, sizeof(int));
        }
        catch { /* Windows 10 : rien à faire */ }
    }

    /// <summary>Police unique et angles droits pour toute fenêtre créée ensuite (menus, dialogues…).</summary>
    public static void Install()
    {
        // Les fenêtres Terminus fixent la police par leur style ; ici : textes et éléments qui vivent hors d'une fenêtre
        // (menus contextuels, info-bulles). Chaque type n'accepte qu'une surcharge : on ignore celles déjà prises.
        foreach (var type in new[]
                 {
                     typeof(TextElement), typeof(System.Windows.Controls.TextBlock), typeof(System.Windows.Controls.ContextMenu),
                     typeof(System.Windows.Controls.MenuItem), typeof(System.Windows.Controls.ToolTip),
                 })
        {
            try { TextElement.FontFamilyProperty.OverrideMetadata(type, new FrameworkPropertyMetadata(Font)); }
            catch (ArgumentException) { }
        }
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent,
            new RoutedEventHandler((s, _) => { if (s is Window w) SquareCorners(w); }));
    }
}
