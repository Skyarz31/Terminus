using System;
using System.Globalization;

namespace Terminus.Core;

/// <summary>Formatage des valeurs affichées (octets, pourcentages, débits).</summary>
public static class Format
{
    private static readonly string[] Units = { "o", "Ko", "Mo", "Go", "To" };

    public static string Bytes(double bytes)
    {
        if (bytes < 0) bytes = 0;
        int i = 0;
        while (bytes >= 1024 && i < Units.Length - 1) { bytes /= 1024; i++; }
        string fmt = i == 0 ? "0" : bytes >= 100 ? "0" : bytes >= 10 ? "0.0" : "0.00";
        return bytes.ToString(fmt, CultureInfo.CurrentCulture) + " " + Units[i];
    }

    public static string Rate(double bytesPerSec) => Bytes(bytesPerSec) + "/s";

    public static string Percent(double p) =>
        p < 0.05 ? "0 %" : p.ToString(p >= 10 ? "0" : "0.0", CultureInfo.CurrentCulture) + " %";

    public static string Duration(TimeSpan t) =>
        t.TotalDays >= 1 ? $"{(int)t.TotalDays} j {t.Hours} h"
        : t.TotalHours >= 1 ? $"{(int)t.TotalHours} h {t.Minutes:00} min"
        : $"{t.Minutes} min {t.Seconds:00} s";
}
