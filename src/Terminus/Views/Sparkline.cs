using System;
using System.Windows;
using System.Windows.Media;

namespace Terminus.Views;

/// <summary>Mini-graphique en courbe (CPU ou RAM des dernières minutes). Dessin direct, très léger.</summary>
public sealed class Sparkline : FrameworkElement
{
    private double[] _values = Array.Empty<double>();
    private double _max = 1;

    public Brush Stroke { get; set; } = Brushes.DodgerBlue;
    /// <summary>Vrai : l'échelle s'adapte au maximum des valeurs ; sinon elle va de 0 à FixedMax.</summary>
    public bool AutoScale { get; set; }
    public double FixedMax { get; set; } = 100;
    /// <summary>Nombre de points qui remplissent toute la largeur (par défaut : 5 minutes à 1 s).</summary>
    public int Capacity { get; set; } = ViewModels.Series.Length;

    public void SetValues(double[] values)
    {
        _values = values;
        _max = AutoScale ? Math.Max(1, Max(values) * 1.15) : FixedMax;
        InvalidateVisual();
    }

    private static double Max(double[] v) { double m = 0; foreach (var x in v) if (x > m) m = x; return m; }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        var frame = new Pen(new SolidColorBrush(Color.FromArgb(40, 128, 128, 128)), 1);
        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(14, 128, 128, 128)), frame, new Rect(0.5, 0.5, w - 1, h - 1), 4, 4);
        if (_values.Length < 2) return;

        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            double step = w / (Math.Max(2, Capacity) - 1);
            double x0 = w - (_values.Length - 1) * step; // les valeurs récentes sont à droite
            ctx.BeginFigure(new Point(x0, h - 1), true, true);
            for (int i = 0; i < _values.Length; i++)
                ctx.LineTo(new Point(x0 + i * step, Y(_values[i], h)), true, false);
            ctx.LineTo(new Point(w, h - 1), true, false);
        }
        geo.Freeze();

        var fill = Stroke.Clone();
        fill.Opacity = 0.25;
        dc.DrawGeometry(fill, new Pen(Stroke, 1.5), geo);
    }

    private double Y(double v, double h) => h - 1 - Math.Clamp(v / _max, 0, 1) * (h - 4);
}
