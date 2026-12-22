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

    // The four themes are the ones of Wander and SZ Uninstaller (same author): the three programs look like one family.
    /// <summary>Light: neutral, one blue accent.</summary>
    public static readonly Palette Light = new("light", false,
        Bg: C("F6F6F9"), Panel: C("ECECF1"), Raised: C("FFFFFF"), Hover: C("E5E5EB"),
        Line: C("E0E0E7"), LineStrong: C("C6C6CE"),
        Text: C("1D1D1F"), Muted: C("66666C"), Faint: C("8E8E96"),
        Accent: C("0071E3"), OnAccent: C("FFFFFF"),
        Danger: C("E5372E"), Warn: C("946F00"), Ok: C("248A3D"),
        Thumb: C("FFFFFF"), Accent2: C("0071E3"));

    /// <summary>Dark: true neutral greys, not a darkened Vice City.</summary>
    public static readonly Palette Dark = new("dark", true,
        Bg: C("1C1C1E"), Panel: C("252527"), Raised: C("2C2C2E"), Hover: C("3A3A3C"),
        Line: C("38383B"), LineStrong: C("545458"),
        Text: C("F5F5F7"), Muted: C("A2A2A9"), Faint: C("77777E"),
        Accent: C("0A84FF"), OnAccent: C("FFFFFF"),
        Danger: C("FF453A"), Warn: C("FFD60A"), Ok: C("30D158"),
        Thumb: C("636366"), Accent2: C("0A84FF"));

    /// <summary>Vice City: the blue and the pink of the GTA VI logo. Pale blue window, white cards, blue rail, pink selection.</summary>
    public static readonly Palette Vice = new("vice", false,
        Bg: C("E4EBFF"), Panel: C("D3DEFC"), Raised: C("FFFFFF"), Hover: C("D9E3FF"),
        Line: C("C3D1F5"), LineStrong: C("97ACE6"),
        Text: C("101B45"), Muted: C("45558F"), Faint: C("7A89BA"),
        Accent: C("395FCE"), OnAccent: C("FFFFFF"),
        Danger: C("C23A2E"), Warn: C("A86200"), Ok: C("1E8A6E"),
        Thumb: C("395FCE"), Accent2: C("FF8395"));

    /// <summary>The theme of a setting: vice | light | dark | system.</summary>
    public static Palette For(string theme, bool systemIsDark) => theme switch
    {
        "vice" => Vice, "light" => Light, "dark" => Dark, _ => systemIsDark ? Dark : Light,
    };

    /// <summary>Raised after a theme was applied (the rail and the pictures of the themes redraw themselves).</summary>
    public static event Action? Applied;

    /// <summary>Vice City puts the blue on the rail itself: white text and a pink selection, inside the rail only.</summary>
    public static ResourceDictionary RailResources()
    {
        var d = new ResourceDictionary();
        if (Current != Vice) return d;
        void Set(string key, Color c) { d[key + "Brush"] = Freeze(c); d[key + "Color"] = c; }
        var w = Colors.White;
        Set("TText", w); Set("TMuted", A(w, 230)); Set("TFaint", A(w, 200)); Set("TSelect", Vice.Accent2); Set("TOverlay", A(w, 40));
        Set("THover", A(w, 60)); Set("TLine", A(w, 70)); Set("TLineStrong", A(w, 90)); Set("TAccent", Vice.Text); Set("TOnAccent", w); Set("TThumb", w);
        return d;
    }

    public static Palette Current { get; private set; } = Dark;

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
    public static void Apply(Palette p)
    {
        bool dark = p.Dark, vice = p == Vice;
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
        Set("TThumbFg", vice ? Colors.White : p.Text);
        // White text on a filled button needs a contrast of 4.5: the bright blue of the dark theme is too light for that.
        Color fill = dark ? C("0868D2") : p.Accent;
        Set("TAccent2", p.Accent2);
        var grad = new LinearGradientBrush(p.Accent, p.Accent2, 0);
        grad.Freeze();
        res["TAccentGradBrush"] = grad;
        Set("TSelect", vice ? A(p.Accent2, 66) : A(p.Accent, dark ? (byte)46 : (byte)26));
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
        Set("AccentFillColorDefault", fill);
        Set("AccentFillColorSecondary", A(fill, 230));
        Set("AccentFillColorTertiary", A(fill, 190));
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
        SelectedTint = Freeze(vice ? A(p.Accent2, 66) : A(p.Accent, dark ? (byte)46 : (byte)26));

        // WPF-UI paints the windows that are already open with its own grey: give them our background back.
        foreach (Window w in Application.Current.Windows) w.SetResourceReference(System.Windows.Controls.Control.BackgroundProperty, "TBgBrush");
        Applied?.Invoke();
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
