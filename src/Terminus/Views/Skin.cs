using System;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace Terminus.Views;

/// <summary>Les couleurs d'une ambiance (sombre ou claire).</summary>
public sealed record Palette(
    string Name, bool Dark,
    Color Bg, Color Panel, Color Raised, Color Hover, Color Line, Color LineStrong,
    Color Text, Color Muted, Color Faint, Color Accent, Color OnAccent,
    Color Danger, Color Warn, Color Ok, Color Thumb);

/// <summary>
/// Identité visuelle de Terminus : épurée et feutrée. Fonds doux, cartes blanches (ou graphite) aux grands arrondis,
/// un seul accent bleu, contrôles segmentés, filets très discrets, police système « Segoe UI Variable ».
/// Les couleurs de WPF-UI sont surchargées une par une : tous ses contrôles suivent cette palette.
/// </summary>
public static class Skin
{
    public static readonly FontFamily Font = new("Segoe UI Variable Text, Segoe UI");

    /// <summary>Clair : « Neige ».</summary>
    public static readonly Palette Snow = new("snow", false,
        Bg: C("F6F6F9"), Panel: C("ECECF1"), Raised: C("FFFFFF"), Hover: C("E5E5EB"),
        Line: C("E0E0E7"), LineStrong: C("C6C6CE"),
        Text: C("1D1D1F"), Muted: C("6C6C72"), Faint: C("9B9BA3"),
        Accent: C("0071E3"), OnAccent: C("FFFFFF"),
        Danger: C("E5372E"), Warn: C("B38600"), Ok: C("248A3D"),
        Thumb: C("FFFFFF"));

    /// <summary>Sombre : « Minuit ».</summary>
    public static readonly Palette Midnight = new("midnight", true,
        Bg: C("1C1C1E"), Panel: C("252527"), Raised: C("2C2C2E"), Hover: C("3A3A3C"),
        Line: C("38383B"), LineStrong: C("545458"),
        Text: C("F5F5F7"), Muted: C("9A9AA1"), Faint: C("68686E"),
        Accent: C("0A84FF"), OnAccent: C("FFFFFF"),
        Danger: C("FF453A"), Warn: C("FFD60A"), Ok: C("30D158"),
        Thumb: C("636366"));

    public static Palette Current { get; private set; } = Midnight;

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
        var p = dark ? Midnight : Snow;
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
        Set("TThumb", p.Thumb);
        Set("TSelect", A(p.Accent, dark ? (byte)46 : (byte)26));
        Set("TSection", A(p.Accent, dark ? (byte)26 : (byte)16));
        Set("TOverlay", A(p.Text, dark ? (byte)14 : (byte)9));   // survol : un voile de la couleur du texte
        Set("TWarnSoft", A(p.Warn, 46));
        Set("TDangerSoft", A(p.Danger, 34));

        // --- Fonds ---
        foreach (var k in new[] { "ApplicationBackground", "SolidBackgroundFillColorBase", "SolidBackgroundFillColorBaseAlt" }) Set(k, p.Bg);
        foreach (var k in new[]
                 {
                     "SolidBackgroundFillColorSecondary", "SolidBackgroundFillColorTertiary", "SolidBackgroundFillColorQuarternary",
                     "LayerFillColorDefault", "LayerFillColorAlt", "LayerOnAcrylicFillColorDefault",
                     "LayerOnMicaBaseAltFillColorDefault", "LayerOnMicaBaseAltFillColorSecondary", "LayerOnMicaBaseAltFillColorTertiary",
                     "ControlAltFillColorSecondary", "ControlFillColorDisabled",
                 }) Set(k, p.Panel);
        foreach (var k in new[]
                 {
                     "CardBackgroundFillColorDefault", "CardBackgroundFillColorSecondary", "ControlFillColorDefault",
                     "ControlSolidFillColorDefault", "ControlAltFillColorTertiary", "SubtleFillColorTertiary", "ControlFillColorInputActive",
                 }) Set(k, p.Raised);
        foreach (var k in new[] { "ControlFillColorSecondary", "SubtleFillColorSecondary", "ControlFillColorTertiary", "ControlAltFillColorQuarternary" }) Set(k, p.Hover);
        foreach (var k in new[] { "ControlFillColorTransparent", "SubtleFillColorTransparent", "SubtleFillColorDisabled", "ControlAltFillColorTransparent" })
            Set(k, Colors.Transparent);
        Set("SmokeFillColorDefault", A(Colors.Black, dark ? (byte)160 : (byte)90));

        // --- Filets : fins et discrets ---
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

        // --- Formes : grands arrondis doux ---
        res["ControlCornerRadius"] = new CornerRadius(8);
        res["OverlayCornerRadius"] = new CornerRadius(12);
        res["PopupCornerRadius"] = new CornerRadius(12);
        res["DialogOverlayCornerRadius"] = new CornerRadius(14);
        res["DialogFooterCornerRadius"] = new CornerRadius(0, 0, 14, 14);

        Accent = Freeze(p.Accent);
        Muted = Freeze(p.Muted);
        Text = Freeze(p.Text);
        Line = Freeze(p.Line);
        SectionTint = Freeze(A(p.Accent, dark ? (byte)26 : (byte)16));
        SelectedTint = Freeze(A(p.Accent, dark ? (byte)46 : (byte)26));
    }

    /// <summary>Police unique pour les textes et éléments qui vivent hors d'une fenêtre (menus, info-bulles).</summary>
    public static void Install()
    {
        // Chaque type n'accepte qu'une surcharge : on ignore celles déjà prises.
        foreach (var type in new[]
                 {
                     typeof(TextElement), typeof(System.Windows.Controls.TextBlock), typeof(System.Windows.Controls.ContextMenu),
                     typeof(System.Windows.Controls.MenuItem), typeof(System.Windows.Controls.ToolTip),
                 })
        {
            try { TextElement.FontFamilyProperty.OverrideMetadata(type, new FrameworkPropertyMetadata(Font)); }
            catch (ArgumentException) { }
        }
    }
}
