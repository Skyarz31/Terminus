using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using Terminus.Services;
using Terminus.ViewModels;

namespace Terminus.Views;

/// <summary>
/// Une ligne de la liste (section, processus ou service). Construite en code pour que les colonnes
/// choisies par l'utilisateur soient exactement celles de l'en-tête.
/// </summary>
public sealed class RowView : Grid
{
    /// <summary>Colonnes de données affichées (réglées par la page avant de créer les lignes).</summary>
    public static List<ColumnDef> Columns { get; set; } = new();
    public static bool SimpleMode { get; set; }
    public const double ActionColumnWidth = 92;

    public static event Action<RowItem>? ToggleRequested;
    public static event Action<RowItem>? CloseRequested;

    private static readonly FontFamily IconFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    private readonly Border _indent = new();
    private readonly Border _chevron;
    private readonly RotateTransform _arrowAngle = new(0);
    // Cadence des clics sur les flèches (partagée par toutes les lignes) : l'animation s'adapte à elle, jamais l'inverse.
    private static long _lastToggleTick;
    private static long _toggleGapMs = long.MaxValue;
    private double _animTo = double.NaN;
    private readonly System.Windows.Shapes.Path _arrow;
    private readonly Image _icon;
    private readonly TextBlock _name;
    private readonly TextBlock _secondary;
    private readonly Border _warn;       // bandeau « À vérifier » (processus suspect)
    private readonly TextBlock _lock;    // cadenas (processus indispensable à Windows)
    private readonly Border _bar;        // fine barre colorée à gauche de la ligne

    private static readonly Brush SuspectBar = Frozen(Color.FromRgb(0xB8, 0x5C, 0xE0));
    private static readonly Brush SuspectTint = Frozen(Color.FromArgb(40, 0xB8, 0x5C, 0xE0));
    private static readonly Brush ProtectedBar = Frozen(Color.FromRgb(0x30, 0xB0, 0xC7));      // turquoise : « système, on n'y touche pas »
    private static readonly Brush ProtectedTint = Frozen(Color.FromArgb(34, 0x30, 0xB0, 0xC7));

    private static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
    private readonly List<(Border Cell, TextBlock Text, ColumnDef Def)> _cells = new();
    private readonly Border? _badge;
    private readonly Button? _closeButton;

    public RowView()
    {
        MinHeight = 30;
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = ColumnCatalog.NameMinWidth });

        // ----- Colonne du nom : retrait, chevron, icône, nom, texte secondaire -----
        var nameGrid = new Grid { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 6, 0) };
        nameGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        nameGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
        nameGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(26) });
        nameGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        SetCol(_indent, 0); nameGrid.Children.Add(_indent);

        // Flèche fine et arrondie (style Apple) : tourne d'un quart de tour quand le groupe s'ouvre.
        _arrow = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M 0,0 L 5,5 L 0,10"), StrokeThickness = 1.9, Width = 7, Height = 11, Stretch = Stretch.Uniform,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = _arrowAngle, IsHitTestVisible = false,
        };
        _arrow.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "TMutedBrush");
        _chevron = new Border
        {
            Width = 22, Height = 24, CornerRadius = new CornerRadius(7), Background = Brushes.Transparent,
            Cursor = Cursors.Hand, Child = _arrow, VerticalAlignment = VerticalAlignment.Center,
        };
        _chevron.MouseEnter += (_, _) => { _chevron.SetResourceReference(Border.BackgroundProperty, "TSelectBrush"); _arrow.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "TAccentBrush"); };
        _chevron.MouseLeave += (_, _) => { _chevron.Background = Brushes.Transparent; _arrow.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "TMutedBrush"); };
        // Réagit dès l'appui (la ligne peut être reconstruite avant le relâchement). Aucun clic n'est jamais ignoré :
        // chacun bascule l'état immédiatement, c'est l'animation qui s'adapte à la vitesse des clics.
        _chevron.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            if (DataContext is not RowItem r) return;
            long now = Environment.TickCount64;
            _toggleGapMs = now - _lastToggleTick;
            _lastToggleTick = now;
            ToggleRequested?.Invoke(r);
        };
        _chevron.MouseLeftButtonUp += (_, e) => e.Handled = true;
        SetCol(_chevron, 1); nameGrid.Children.Add(_chevron);

        _icon = new Image { Width = 18, Height = 18, HorizontalAlignment = HorizontalAlignment.Left };
        RenderOptions.SetBitmapScalingMode(_icon, BitmapScalingMode.HighQuality);
        _icon.SetBinding(Image.SourceProperty, new Binding(nameof(RowItem.Icon)));
        SetCol(_icon, 2); nameGrid.Children.Add(_icon);

        var textPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        _name = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        _name.SetBinding(TextBlock.TextProperty, new Binding(nameof(RowItem.Name)));
        _secondary = new TextBlock
        {
            Margin = new Thickness(10, 0, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center, MaxWidth = 340,
        };
        _secondary.SetResourceReference(TextBlock.ForegroundProperty, "TFaintBrush");
        _secondary.SetBinding(TextBlock.TextProperty, new Binding(nameof(RowItem.Secondary)));
        _lock = new TextBlock
        {
            Text = "", FontFamily = IconFont, FontSize = 12, Margin = new Thickness(8, 0, 0, 0), Foreground = ProtectedBar,
            VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed,
        };
        _warn = new Border
        {
            Margin = new Thickness(10, 0, 0, 0), Padding = new Thickness(8, 1, 8, 2), CornerRadius = new CornerRadius(8),
            Background = SuspectBar, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed,
            Child = new TextBlock { Text = "⚠ " + Loc.T("sus.label"), FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White },
        };
        textPanel.Children.Add(_name); textPanel.Children.Add(_lock); textPanel.Children.Add(_warn); textPanel.Children.Add(_secondary);
        SetCol(textPanel, 3); nameGrid.Children.Add(textPanel);

        SetColumn(nameGrid, 0);
        Children.Add(nameGrid);

        // ----- Colonnes de données -----
        int col = 1;
        foreach (var def in Columns)
        {
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(def.Width) });
            var text = new TextBlock
            {
                VerticalAlignment = VerticalAlignment.Center,
                TextAlignment = def.RightAlign ? TextAlignment.Right : TextAlignment.Left,
                TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(8, 0, 8, 0),
            };

            Border cell;
            if (def.Id == "badge")
            {
                _badge = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(8, 1, 8, 2),
                    HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) };
                _badge.SetBinding(Border.BackgroundProperty, new Binding(nameof(RowItem.BadgeBackground)));
                text.Margin = new Thickness(0); text.FontSize = 11;
                text.SetBinding(TextBlock.ForegroundProperty, new Binding(nameof(RowItem.BadgeForeground)));
                text.SetBinding(TextBlock.TextProperty, new Binding(def.TextPath));
                _badge.Child = text;
                cell = new Border { Child = _badge };
            }
            else
            {
                text.SetBinding(TextBlock.TextProperty, new Binding(def.TextPath));
                cell = new Border { Child = text, Margin = new Thickness(0, 1, 0, 1) };
                if (def.HeatPath != null) cell.SetBinding(Border.BackgroundProperty, new Binding(def.HeatPath));
                if (def.Id == "gpu") cell.SetBinding(ToolTipProperty, new Binding(nameof(RowItem.GpuTip)));
            }
            SetColumn(cell, col++);
            Children.Add(cell);
            _cells.Add((cell, text, def));
        }

        // ----- Bouton Fermer (mode Simple) -----
        if (SimpleMode)
        {
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ActionColumnWidth) });
            // Discret : le bouton n'apparaît que lorsque la souris est sur la ligne (ou qu'il a le focus clavier).
            _closeButton = new Button { Content = Loc.T("simple.close"), Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(6, 0, 6, 0),
                VerticalAlignment = VerticalAlignment.Center, Opacity = 0, FontWeight = FontWeights.Medium };
            _closeButton.SetResourceReference(StyleProperty, "QuietButton");
            // Screen readers (and tests) must know which program this button closes: never "Close" alone.
            _closeButton.SetBinding(System.Windows.Automation.AutomationProperties.NameProperty, new Binding(nameof(RowItem.Name)) { StringFormat = Loc.T("simple.close") + " – {0}" });
            MouseEnter += (_, _) => _closeButton.Opacity = 1;
            MouseLeave += (_, _) => { if (!_closeButton.IsKeyboardFocusWithin) _closeButton.Opacity = 0; };
            _closeButton.GotKeyboardFocus += (_, _) => _closeButton.Opacity = 1;
            _closeButton.LostKeyboardFocus += (_, _) => { if (!IsMouseOver) _closeButton.Opacity = 0; };
            _closeButton.Click += (_, _) => { if (DataContext is RowItem r) CloseRequested?.Invoke(r); };
            SetColumn(_closeButton, col);
            Children.Add(_closeButton);
        }

        _bar = new Border { Width = 3, HorizontalAlignment = HorizontalAlignment.Left, CornerRadius = new CornerRadius(2),
            Margin = new Thickness(0, 4, 0, 4), IsHitTestVisible = false, Visibility = Visibility.Collapsed };
        SetColumn(_bar, 0);
        SetColumnSpan(_bar, 99);
        Children.Add(_bar);

        DataContextChanged += OnDataContextChanged;
        MouseLeftButtonDown += OnMouseDown;
    }

    private static void SetCol(UIElement e, int c) => SetColumn(e, c);

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.OldValue is RowItem old) old.PropertyChanged -= OnRowChanged;
        if (e.NewValue is RowItem now) now.PropertyChanged += OnRowChanged;
        Apply(animate: false);
    }

    private void OnRowChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(RowItem.Depth) or nameof(RowItem.IsAnomalous) or nameof(RowItem.Secondary)
            or nameof(RowItem.IsProtected) or nameof(RowItem.IsSuspect) or nameof(RowItem.Chevron)) Apply(animate: e.PropertyName == nameof(RowItem.Chevron));
    }

    private void OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        // Double-clic : déplie/replie les sections et groupes (le cas des processus simples est géré par la page).
        if (e.ClickCount == 2 && DataContext is RowItem r && (r.Kind == RowKind.Section || r.CanExpand))
        {
            ToggleRequested?.Invoke(r);
            e.Handled = true;
        }
    }

    /// <summary>
    /// Durée de la rotation selon la cadence des clics : 180 ms pour un clic isolé, de plus en plus courte quand on clique vite,
    /// et aucune animation (la flèche suit instantanément) en dessous de 110 ms entre deux clics.
    /// </summary>
    private static int ArrowDurationMs() =>
        _toggleGapMs < 110 ? 0 : (int)Math.Clamp(_toggleGapMs * 0.6, 60, 180);

    /// <summary>Adapte l'apparence au type de ligne et à son niveau de retrait.</summary>
    private void Apply(bool animate = false)
    {
        if (DataContext is not RowItem r) return;
        bool section0 = r.Kind == RowKind.Section;
        _chevron.Visibility = section0 || r.CanExpand ? Visibility.Visible : Visibility.Hidden;
        double target = r.IsExpanded ? 90 : 0;
        if (animate && Math.Abs(_arrowAngle.Angle - target) > 1 && ArrowDurationMs() is var ms and > 0)
        {
            // L'animation part de l'angle actuel : un second clic en cours de route inverse le mouvement sans saut.
            _animTo = target;
            var anim = new System.Windows.Media.Animation.DoubleAnimation(target, TimeSpan.FromMilliseconds(ms))
                { EasingFunction = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut } };
            anim.Completed += (_, _) => { if (_animTo == target) _animTo = double.NaN; };
            _arrowAngle.BeginAnimation(RotateTransform.AngleProperty, anim);
        }
        else if (_animTo != target)
        {
            // Pas d'animation en cours vers cette valeur : on s'aligne directement. Sinon (simple rafraîchissement
            // de la ligne pendant l'animation) on la laisse finir au lieu de la couper net.
            _arrowAngle.BeginAnimation(RotateTransform.AngleProperty, null);
            _arrowAngle.Angle = target;
            _animTo = double.NaN;
        }
        _indent.Width = r.Depth * 22;
        bool section = r.Kind == RowKind.Section;
        bool service = r.Kind == RowKind.Service;

        _icon.Visibility = section || service ? Visibility.Hidden : Visibility.Visible;
        _name.FontWeight = section || r.IsGroup ? FontWeights.SemiBold : FontWeights.Normal;
        _name.Opacity = service ? 0.8 : 1;
        _secondary.Visibility = string.IsNullOrEmpty(r.Secondary) ? Visibility.Collapsed : Visibility.Visible;
        bool process = !section && !service;
        bool suspect = process && r.IsSuspect;
        bool essential = process && r.IsProtected && !suspect;   // le suspect prime visuellement
        _warn.Visibility = suspect ? Visibility.Visible : Visibility.Collapsed;
        _lock.Visibility = process && r.IsProtected ? Visibility.Visible : Visibility.Collapsed;
        ToolTip = service ? r.Secondary : section ? null : r.Tooltip;

        // Violet = à vérifier, bleu = indispensable à Windows. La couleur de charge reste dans les cellules.
        _bar.Visibility = suspect || essential || section ? Visibility.Visible : Visibility.Collapsed;
        _bar.Background = section ? Skin.Accent : suspect ? SuspectBar : ProtectedBar;
        Background = section ? Skin.SectionTint : suspect ? SuspectTint : essential ? ProtectedTint : Brushes.Transparent;
        // Sections (« Applications », « Processus en arrière-plan »…) : titre en gras sur un bandeau teinté, trait d'accent à gauche.
        _name.FontSize = section ? 14.5 : 13.5;
        if (_badge != null) _badge.Visibility = section || service ? Visibility.Hidden : Visibility.Visible;
        foreach (var (cell, text, def) in _cells)
            { text.FontWeight = section ? FontWeights.SemiBold : FontWeights.Normal; }
        if (_closeButton != null) _closeButton.Visibility = section || service ? Visibility.Hidden : Visibility.Visible;
        MinHeight = section ? 42 : 36;
    }
}
