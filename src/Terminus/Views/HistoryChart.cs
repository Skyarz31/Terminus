using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace Terminus.Views;

/// <summary>Courbe de l'historique (axes, grille, repère cliquable). Dessin direct, sans bibliothèque.</summary>
public sealed class HistoryChart : FrameworkElement
{
    private List<(DateTime Time, double Value)> _points = new();
    private double _max = 1;
    private DateTime? _marker;
    private const double Left = 64, Right = 10, Top = 10, Bottom = 24;

    public Func<double, string> ValueFormat { get; set; } = v => v.ToString("0", CultureInfo.CurrentCulture);
    public double? FixedMax { get; set; }

    /// <summary>Levé quand l'utilisateur clique : l'instant le plus proche d'un point enregistré.</summary>
    public event Action<DateTime>? TimeClicked;

    public void SetData(List<(DateTime Time, double Value)> points)
    {
        _points = points;
        double m = 0;
        foreach (var p in points) if (p.Value > m) m = p.Value;
        _max = FixedMax ?? Math.Max(1e-6, m * 1.1);
        _marker = null;
        InvalidateVisual();
    }

    public void SetMarker(DateTime? t) { _marker = t; InvalidateVisual(); }

    private Brush Text => TryFindResource("TextFillColorSecondaryBrush") as Brush ?? Brushes.Gray;
    private Brush Accent => TryFindResource("SystemAccentColorSecondaryBrush") as Brush ?? Brushes.DodgerBlue;

    private FormattedText Format(string s, double size = 11) =>
        new(s, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI Variable, Segoe UI"), size, Text,
            VisualTreeHelper.GetDpi(this).PixelsPerDip);

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        double pw = w - Left - Right, ph = h - Top - Bottom;
        if (pw <= 10 || ph <= 10) return;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h)); // pour recevoir les clics

        var grid = new Pen(new SolidColorBrush(Color.FromArgb(38, 128, 128, 128)), 1);
        for (int i = 0; i <= 4; i++)
        {
            double y = Top + ph - ph * i / 4;
            dc.DrawLine(grid, new Point(Left, y), new Point(w - Right, y));
            var label = Format(ValueFormat(_max * i / 4));
            dc.DrawText(label, new Point(Left - label.Width - 6, y - label.Height / 2));
        }

        if (_points.Count == 0)
        {
            var empty = Format(Loc.T("history.nodata"), 13);
            dc.DrawText(empty, new Point((w - empty.Width) / 2, (h - empty.Height) / 2));
            return;
        }

        DateTime t0 = _points[0].Time, t1 = _points[^1].Time;
        double span = Math.Max(1, (t1 - t0).TotalSeconds);
        Point P(DateTime t, double v) => new(Left + (t - t0).TotalSeconds / span * pw, Top + ph - Math.Clamp(v / _max, 0, 1) * ph);

        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            ctx.BeginFigure(new Point(P(_points[0].Time, 0).X, Top + ph), true, true);
            DateTime prev = _points[0].Time;
            foreach (var (t, v) in _points)
            {
                // Une pause de plus de 2 minutes (appli fermée, PC en veille) coupe la courbe au lieu de la relier.
                if ((t - prev).TotalSeconds > 120)
                {
                    ctx.LineTo(new Point(P(prev, 0).X, Top + ph), true, false);
                    ctx.LineTo(new Point(P(t, 0).X, Top + ph), false, false);
                }
                ctx.LineTo(P(t, v), true, false);
                prev = t;
            }
            ctx.LineTo(new Point(P(prev, 0).X, Top + ph), true, false);
        }
        geo.Freeze();
        var fill = Accent.Clone(); fill.Opacity = 0.22;
        dc.DrawGeometry(fill, new Pen(Accent, 1.6), geo);

        // Repères de temps.
        string fmt = span > 36 * 3600 ? "dd/MM HH:mm" : "HH:mm";
        for (int i = 0; i <= 3; i++)
        {
            var t = t0.AddSeconds(span * i / 3);
            var label = Format(t.ToString(fmt));
            double x = Left + pw * i / 3 - (i == 3 ? label.Width : i == 0 ? 0 : label.Width / 2);
            dc.DrawText(label, new Point(x, h - Bottom + 5));
        }

        if (_marker is { } m && m >= t0 && m <= t1)
        {
            double x = P(m, 0).X;
            dc.DrawLine(new Pen(Accent, 1) { DashStyle = DashStyles.Dash }, new Point(x, Top), new Point(x, Top + ph));
        }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_points.Count == 0) return;
        double pw = ActualWidth - Left - Right;
        double x = Math.Clamp(e.GetPosition(this).X - Left, 0, pw);
        DateTime t0 = _points[0].Time, t1 = _points[^1].Time;
        var target = t0.AddSeconds((t1 - t0).TotalSeconds * x / Math.Max(1, pw));
        var best = _points[0].Time;
        foreach (var p in _points) if (Math.Abs((p.Time - target).TotalSeconds) < Math.Abs((best - target).TotalSeconds)) best = p.Time;
        SetMarker(best);
        TimeClicked?.Invoke(best);
    }
}
