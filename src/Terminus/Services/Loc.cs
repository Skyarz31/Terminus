using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Windows.Markup;

namespace Terminus;

/// <summary>
/// Textes de l'interface. Ils vivent dans Resources/Strings.tsv (une ligne par texte :
/// clé, français, anglais, puis une colonne par langue). Une langue incomplète retombe sur l'anglais, puis le français.
/// </summary>
public static class Loc
{
    private static Dictionary<string, string> _current = new();
    private static Dictionary<string, string> _fallback = new();
    private static Dictionary<string, string> _english = new();

    public static string Language { get; private set; } = "fr";

    /// <summary>Langues proposées (code, nom écrit dans sa propre langue). L'ordre est celui du menu.</summary>
    public static readonly (string Code, string Name)[] Languages =
    {
        ("fr", "Français"), ("en", "English"), ("es", "Español"), ("pt-BR", "Português (Brasil)"), ("de", "Deutsch"),
        ("it", "Italiano"), ("ru", "Русский"), ("pl", "Polski"), ("tr", "Türkçe"), ("ko", "한국어"),
        ("zh-Hans", "简体中文"), ("zh-Hant", "繁體中文"),
    };

    /// <summary>Langue de Windows si Terminus la parle, sinon l'anglais (utilisée au tout premier lancement).</summary>
    public static string Detect()
    {
        var c = System.Globalization.CultureInfo.CurrentUICulture;
        string name = c.Name;
        if (name.StartsWith("zh", StringComparison.OrdinalIgnoreCase))
            return name.Contains("Hant", StringComparison.OrdinalIgnoreCase) || name.EndsWith("TW", StringComparison.OrdinalIgnoreCase)
                || name.EndsWith("HK", StringComparison.OrdinalIgnoreCase) || name.EndsWith("MO", StringComparison.OrdinalIgnoreCase) ? "zh-Hant" : "zh-Hans";
        if (c.TwoLetterISOLanguageName == "pt") return "pt-BR";
        foreach (var (code, _) in Languages)
            if (string.Equals(code, c.TwoLetterISOLanguageName, StringComparison.OrdinalIgnoreCase)) return code;
        return "en";
    }

    public static void Load(string language)
    {
        Language = language;
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Terminus.Strings.tsv");
        if (stream == null) return;
        using var reader = new StreamReader(stream);

        string[] header = (reader.ReadLine() ?? "").TrimEnd('\r').Split('\t');
        int col = Array.FindIndex(header, h => string.Equals(h, language, StringComparison.OrdinalIgnoreCase));
        int fr = Array.FindIndex(header, h => h == "fr");
        int en = Array.FindIndex(header, h => h == "en");
        var current = new Dictionary<string, string>();
        var fallback = new Dictionary<string, string>();
        var english = new Dictionary<string, string>();

        string? line;
        while ((line = reader.ReadLine()) != null)
        {
            line = line.TrimEnd('\r');
            if (line.Length == 0 || line[0] == '#') continue;
            var parts = line.Split('\t');
            string key = parts[0];
            if (fr > 0 && fr < parts.Length) fallback[key] = Unescape(parts[fr]);
            if (en > 0 && en < parts.Length && parts[en].Length > 0) english[key] = Unescape(parts[en]);
            if (col > 0 && col < parts.Length && parts[col].Length > 0) current[key] = Unescape(parts[col]);
        }
        _current = current;
        _fallback = fallback;
        _english = english;
        Core.Format.SetUnits(T("units.bytes"), T("units.time"));
    }

    private static string Unescape(string s) => s.Replace("\\n", "\n");

    /// <summary>Texte traduit ; si la clé manque on affiche la clé (visible, donc facile à repérer).</summary>
    public static string T(string key) =>
        _current.TryGetValue(key, out var v) ? v : _english.TryGetValue(key, out var e) ? e : _fallback.TryGetValue(key, out var f) ? f : key;

    public static string T(string key, params object[] args) => string.Format(T(key), args);
}

/// <summary>Utilisation en XAML : Text="{t:Loc menu.close}".</summary>
[MarkupExtensionReturnType(typeof(string))]
public sealed class LocExtension : MarkupExtension
{
    public string Key { get; set; } = "";
    public LocExtension() { }
    public LocExtension(string key) { Key = key; }
    public override object ProvideValue(IServiceProvider serviceProvider) => Loc.T(Key);
}
