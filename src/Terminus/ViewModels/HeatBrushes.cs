using System.Windows.Media;

namespace Terminus.ViewModels;

/// <summary>Couleurs de la « heatmap » : la couleur d'accent du système, plus ou moins opaque selon la consommation.</summary>
public static class HeatBrushes
{
    private const int Levels = 12;
    private static Brush[] _brushes = Build(Color.FromRgb(0x00, 0x78, 0xD4));

    private static Brush[] Build(Color accent)
    {
        var arr = new Brush[Levels];
        for (int i = 0; i < Levels; i++)
        {
            byte alpha = (byte)(i == 0 ? 0 : 28 + i * 12);
            var b = new SolidColorBrush(Color.FromArgb(alpha, accent.R, accent.G, accent.B));
            b.Freeze();
            arr[i] = b;
        }
        return arr;
    }

    public static void SetAccent(Color accent) => _brushes = Build(accent);

    /// <summary>intensity entre 0 et 1.</summary>
    public static Brush For(double intensity)
    {
        if (double.IsNaN(intensity) || intensity <= 0.004) return _brushes[0];
        int i = (int)(System.Math.Min(1, intensity) * (Levels - 1) + 0.5);
        return _brushes[System.Math.Max(1, i)];
    }
}
