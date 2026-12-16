using System;
using System.Windows;
using System.Windows.Input;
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
    Color Danger, Color Warn, Color Ok, Color Thumb, Color Accent2);

/// <summary>
/// Identité visuelle de Terminus : épurée et feutrée. Fonds doux, cartes blanches (ou graphite) aux grands arrondis,
/// un seul accent bleu, contrôles segmentés, filets très discrets, police système « Segoe UI Variable ».
/// Les couleurs de WPF-UI sont surchargées une par une : tous ses contrôles suivent cette palette.
/// </summary>
public static class Skin
{
    public static readonly FontFamily Font = new("Segoe UI Variable Text, Segoe UI, Microsoft YaHei UI, Microsoft JhengHei UI, Malgun Gothic");

    /// <summary>Clair : « Neige ».</summary>
    public static readonly Palette Snow = new("snow", false,
        Bg: C("F6F6F9"), Panel: C("ECECF1"), Raised: C("FFFFFF"), Hover: C("E5E5EB"),
        Line: C("E0E0E7"), LineStrong: C("C6C6CE"),
        Text: C("1D1D1F"), Muted: C("6C6C72"), Faint: C("9B9BA3"),
        Accent: C("0071E3"), OnAccent: C("FFFFFF"),
        Danger: C("E5372E"), Warn: C("B38600"), Ok: C("248A3D"),
        Thumb: C("FFFFFF"), Accent2: C("0071E3"));

    /// <summary>Sombre : « Minuit ».</summary>
    public static readonly Palette Midnight = new("midnight", true,
        Bg: C("1C1C1E"), Panel: C("252527"), Raised: C("2C2C2E"), Hover: C("3A3A3C"),
        Line: C("38383B"), LineStrong: C("545458"),
        Text: C("F5F5F7"), Muted: C("9A9AA1"), Faint: C("68686E"),
        Accent: C("0A84FF"), OnAccent: C("FFFFFF"),
        Danger: C("FF453A"), Warn: C("FFD60A"), Ok: C("30D158"),
        Thumb: C("636366"), Accent2: C("0A84FF"));

    // Palette « Vice » (par défaut) : le bleu #395FCE et le rose #FF8395 de GTA VI, sur des fonds bleu nuit (sombre) ou bleu glacé (clair).
    // Clair : l'accent est le bleu (le rose clair serait illisible sur blanc) et le rose sert de second ton ; sombre : l'inverse.
    /// <summary>Clair : « Vice jour ».</summary>
    public static readonly Palette ViceDay = new("vice-day", false,
        Bg: C("F6F8FF"), Panel: C("ECF0FC"), Raised: C("FFFFFF"), Hover: C("E3E9FA"),
        Line: C("DDE3F5"), LineStrong: C("C3CCE8"),
        Text: C("14193A"), Muted: C("566090"), Faint: C("8791BA"),
        Accent: C("395FCE"), OnAccent: C("FFFFFF"),
        Danger: C("D92D20"), Warn: C("A66F00"), Ok: C("1F8A4C"),
        Thumb: C("FFFFFF"), Accent2: C("FF8395"));

    /// <summary>Sombre : « Vice nuit ».</summary>
    public static readonly Palette ViceNight = new("vice-night", true,
        Bg: C("0D1128"), Panel: C("141A3D"), Raised: C("1B2350"), Hover: C("28336B"),
        Line: C("2A3466"), LineStrong: C("44509A"),
        Text: C("F6F7FF"), Muted: C("A9B2DC"), Faint: C("7882B5"),
        Accent: C("FF8395"), OnAccent: C("2A0A14"),
        Danger: C("FF5A4F"), Warn: C("FFD60A"), Ok: C("34D399"),
        Thumb: C("5B67B0"), Accent2: C("5B84F0"));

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
    public static void Apply(bool dark, string palette = "vice")
    {
        bool classic = palette == "classic";
        var p = classic ? (dark ? Midnight : Snow) : (dark ? ViceNight : ViceDay);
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
        Set("TAccent2", p.Accent2);
        var grad = new LinearGradientBrush(p.Accent, p.Accent2, 0);
        grad.Freeze();
        res["TAccentGradBrush"] = grad;
        Set("TSelect", A(p.Accent, dark ? (byte)46 : (byte)26));
        Set("TSection", A(p.Accent, dark ? (byte)26 : (byte)16));
        Set("TOverlay", A(p.Text, dark ? (byte)14 : (byte)9));   // survol : un voile de la couleur du texte
        Set("TWarnSoft", A(p.Warn, 46)); Set("TOkSoft", A(p.Ok, 40));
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

    /// <summary>
    /// Animation douce quand la fenêtre passe en plein écran, revient à sa taille ou sort de la barre des tâches : le contenu se pose
    /// (zoom léger avec un fondu, 280 à 300 ms), sans jamais bloquer l'interface.
    /// </summary>
    public static void AnimateStateChanges(Window window)
    {
        WindowState previous = window.WindowState;
        window.StateChanged += (_, _) =>
        {
            var now = window.WindowState;
            bool resized = (previous == WindowState.Maximized) != (now == WindowState.Maximized) && now != WindowState.Minimized
                           && previous != WindowState.Minimized;
            bool restored = previous == WindowState.Minimized && now != WindowState.Minimized;
            previous = now;
            if (window.Content is not UIElement root) return;
            if (now == WindowState.Minimized) { ResetVisual(root); return; }
            if (resized) Play(root, 0.94, 280);
            else if (restored) Play(root, 0.90, 300);
        };
    }

    /// <summary>
    /// Réduction en barre des tâches : le contenu rapetisse et s'efface en 160 ms, puis la fenêtre est réduite.
    /// (Une fenêtre à bordure personnalisée n'a pas l'animation de Windows : on la recrée.)
    /// </summary>
    public static void MinimizeAnimated(Window window)
    {
        if (window.Content is not UIElement root || window.WindowState == WindowState.Minimized) { SystemCommands.MinimizeWindow(window); return; }
        var scale = EnsureScale(root);
        var ease = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseIn };
        var time = TimeSpan.FromMilliseconds(160);
        var fade = new System.Windows.Media.Animation.DoubleAnimation(1, 0, time) { EasingFunction = ease };
        fade.Completed += (_, _) =>
        {
            SystemCommands.MinimizeWindow(window);
            ResetVisual(root);
        };
        var zoom = new System.Windows.Media.Animation.DoubleAnimation(1, 0.9, time) { EasingFunction = ease };
        scale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleXProperty, zoom);
        scale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleYProperty, zoom);
        root.BeginAnimation(UIElement.OpacityProperty, fade);
    }

    private static System.Windows.Media.ScaleTransform EnsureScale(UIElement root)
    {
        if (root.RenderTransform is not System.Windows.Media.ScaleTransform { IsFrozen: false } scale)
        {
            scale = new System.Windows.Media.ScaleTransform(1, 1);
            root.RenderTransform = scale;
            root.RenderTransformOrigin = new Point(0.5, 0.5);
        }
        return scale;
    }

    private static void ResetVisual(UIElement root)
    {
        var scale = EnsureScale(root);
        scale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleXProperty, null);
        scale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleYProperty, null);
        root.BeginAnimation(UIElement.OpacityProperty, null);
        scale.ScaleX = scale.ScaleY = 1;
        root.Opacity = 1;
    }

    /// <summary>Le contenu « se pose » : léger zoom depuis <paramref name="from"/> avec un fondu.</summary>
    private static void Play(UIElement root, double from, int ms)
    {
        var scale = EnsureScale(root);
        var ease = new System.Windows.Media.Animation.QuinticEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut };
        var time = TimeSpan.FromMilliseconds(ms);
        var zoom = new System.Windows.Media.Animation.DoubleAnimation(from, 1, time) { EasingFunction = ease };
        scale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleXProperty, zoom);
        scale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleYProperty, zoom);
        root.BeginAnimation(UIElement.OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0.0, 1, time) { EasingFunction = ease });
    }

    /// <summary>Police unique pour les textes et éléments qui vivent hors d'une fenêtre (menus, info-bulles).</summary>
    public static void Install()
    {
        // Les boutons de la barre de titre (réduire, agrandir, restaurer, fermer) utilisent les commandes système :
        // sans liaison sur la fenêtre ils restent désactivés et Windows prend toute la zone pour la barre de titre.
        void Bind(RoutedCommand cmd, Action<Window> run, Func<Window, bool>? can = null)
            => CommandManager.RegisterClassCommandBinding(typeof(Window), new CommandBinding(cmd,
                (sender, e) => { if (sender is Window w) run(w); },
                (sender, e) => { e.CanExecute = sender is Window w && (can?.Invoke(w) ?? true); e.Handled = true; }));
        Bind(SystemCommands.MinimizeWindowCommand, MinimizeAnimated);
        Bind(SystemCommands.MaximizeWindowCommand, SystemCommands.MaximizeWindow, w => w.ResizeMode == ResizeMode.CanResize || w.ResizeMode == ResizeMode.CanResizeWithGrip);
        Bind(SystemCommands.RestoreWindowCommand, SystemCommands.RestoreWindow);
        Bind(SystemCommands.CloseWindowCommand, SystemCommands.CloseWindow);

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
