using System;
using System.Globalization;

namespace Terminus.Core;

/// <summary>Formatage des valeurs affichées (octets, pourcentages, débits, durées), dans les unités de la langue choisie.</summary>
public static class Format
{
    private static string[] _bytes = { "o", "Ko", "Mo", "Go", "To" };
    private static string[] _time = { "j", "h", "min", "s" };

    /// <summary>Unités de la langue courante : « o,Ko,Mo,Go,To » et « j,h,min,s ». Une liste incomplète est ignorée.</summary>
    public static void SetUnits(string bytes, string time)
    {
        if (bytes.Split(',') is { Length: 5 } b) _bytes = b;
        if (time.Split(',') is { Length: 4 } t) _time = t;
    }

    public static string Bytes(double bytes)
    {
        if (bytes < 0) bytes = 0;
        int i = 0;
        while (bytes >= 1024 && i < _bytes.Length - 1) { bytes /= 1024; i++; }
        string fmt = i == 0 ? "0" : bytes >= 100 ? "0" : bytes >= 10 ? "0.0" : "0.00";
        return bytes.ToString(fmt, CultureInfo.CurrentCulture) + " " + _bytes[i];
    }

    public static string Rate(double bytesPerSec) => Bytes(bytesPerSec) + "/" + _time[3];

    public static string Percent(double p) =>
        p < 0.05 ? "0 %" : p.ToString(p >= 10 ? "0" : "0.0", CultureInfo.CurrentCulture) + " %";

    /// <summary>« 1 », « 2,5 » : nombre de cœurs occupés.</summary>
    public static string Cores(double cores) => cores.ToString(cores >= 10 ? "0" : "0.#", CultureInfo.CurrentCulture);

    /// <summary>« 30 s », « 2 min » : un délai choisi dans une liste.</summary>
    public static string Delay(int seconds) => seconds >= 60 && seconds % 60 == 0 ? $"{seconds / 60} {_time[2]}" : $"{seconds} {_time[3]}";

    public static string Duration(TimeSpan t) =>
        t.TotalDays >= 1 ? $"{(int)t.TotalDays} {_time[0]} {t.Hours} {_time[1]}"
        : t.TotalHours >= 1 ? $"{(int)t.TotalHours} {_time[1]} {t.Minutes:00} {_time[2]}"
        : $"{t.Minutes} {_time[2]} {t.Seconds:00} {_time[3]}";
}
