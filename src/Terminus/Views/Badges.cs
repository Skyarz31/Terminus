using System.Windows.Media;
using Terminus.Core;

namespace Terminus.Views;

/// <summary>Couleurs et textes des badges « Système critique / Prudence / Sûr à fermer ».</summary>
public static class Badges
{
    private static SolidColorBrush Make(byte r, byte g, byte b, byte a = 255)
    {
        var br = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        br.Freeze();
        return br;
    }

    public static readonly Brush CriticalBg = Make(0xD1, 0x34, 0x38, 0x38);
    public static readonly Brush CautionBg = Make(0xE0, 0x8A, 0x00, 0x38);
    public static readonly Brush SafeBg = Make(0x2E, 0xA0, 0x5C, 0x38);
    public static readonly Brush SuspectBg = Make(0xB8, 0x5C, 0xE0, 0x38);
    public static readonly Brush SuspectFg = Make(0xC0, 0x74, 0xE6);
    public static readonly Brush CriticalFg = Make(0xE5, 0x5B, 0x5F);
    public static readonly Brush CautionFg = Make(0xF0, 0xA0, 0x20);
    public static readonly Brush SafeFg = Make(0x4C, 0xC0, 0x7A);

    public static Brush Background(Safety s) => s switch { Safety.Critical => CriticalBg, Safety.Caution => CautionBg, _ => SafeBg };
    public static Brush Foreground(Safety s) => s switch { Safety.Critical => CriticalFg, Safety.Caution => CautionFg, _ => SafeFg };
    public static string Label(Safety s) => s switch
    {
        Safety.Critical => Loc.T("badge.critical"),
        Safety.Caution => Loc.T("badge.caution"),
        _ => Loc.T("badge.safe"),
    };
}
