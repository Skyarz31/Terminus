using System;
using System.Windows.Media;

namespace Terminus.ViewModels;

/// <summary>
/// Couleurs de la « heatmap » : transparent au repos, puis jaune, orange et rouge à mesure que la consommation monte.
/// Un voile translucide (pas une couleur pleine) pour rester lisible en thème clair comme en thème sombre.
/// </summary>
public static class HeatBrushes
{
    private const int Levels = 24;
    /// <summary>En dessous de ce seuil (part de la valeur « chaude »), la cellule reste neutre.</summary>
    private const double Floor = 0.03;

    private static readonly Brush[] Levels_ = Build();

    private static Brush[] Build()
    {
        var arr = new Brush[Levels];
        arr[0] = System.Windows.Media.Brushes.Transparent;
        for (int i = 1; i < Levels; i++)
        {
            double t = (i - 1) / (double)(Levels - 2);          // 0 = jaune pâle, 1 = rouge franc
            var color = Blend(t);
            byte alpha = (byte)(46 + t * 124);                  // 46 → 170
            var b = new SolidColorBrush(Color.FromArgb(alpha, color.R, color.G, color.B));
            b.Freeze();
            arr[i] = b;
        }
        return arr;
    }

    /// <summary>Jaune (255,200,0) → orange (255,138,0) → rouge (232,24,40).</summary>
    private static Color Blend(double t)
    {
        (byte r, byte g, byte b) a = (255, 200, 0), m = (255, 138, 0), c = (232, 24, 40);
        return t < 0.5 ? Lerp(a, m, t / 0.5) : Lerp(m, c, (t - 0.5) / 0.5);
    }

    private static Color Lerp((byte r, byte g, byte b) x, (byte r, byte g, byte b) y, double f) => Color.FromRgb(
        (byte)(x.r + (y.r - x.r) * f), (byte)(x.g + (y.g - x.g) * f), (byte)(x.b + (y.b - x.b) * f));

    /// <summary>intensity entre 0 (rien) et 1 (très élevé).</summary>
    public static Brush For(double intensity)
    {
        if (double.IsNaN(intensity) || intensity < Floor) return Levels_[0];
        double t = (Math.Min(1, intensity) - Floor) / (1 - Floor);
        int i = 1 + (int)Math.Round(t * (Levels - 2));
        return Levels_[Math.Clamp(i, 1, Levels - 1)];
    }
}
