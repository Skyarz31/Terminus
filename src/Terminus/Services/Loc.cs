using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Windows.Markup;

namespace Terminus;

/// <summary>
/// Textes de l'interface. Ils vivent dans Resources/Strings.tsv (une ligne par texte :
/// clé, français, anglais...). Pour ajouter une langue, ajouter une colonne.
/// </summary>
public static class Loc
{
    private static Dictionary<string, string> _current = new();
    private static Dictionary<string, string> _fallback = new();

    public static string Language { get; private set; } = "fr";

    public static void Load(string language)
    {
        Language = language;
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Terminus.Strings.tsv");
        if (stream == null) return;
        using var reader = new StreamReader(stream);

        string[] header = (reader.ReadLine() ?? "").TrimEnd('\r').Split('\t');
        int col = Array.FindIndex(header, h => string.Equals(h, language, StringComparison.OrdinalIgnoreCase));
        int fr = Array.FindIndex(header, h => h == "fr");
        var current = new Dictionary<string, string>();
        var fallback = new Dictionary<string, string>();

        string? line;
        while ((line = reader.ReadLine()) != null)
        {
            line = line.TrimEnd('\r');
            if (line.Length == 0 || line[0] == '#') continue;
            var parts = line.Split('\t');
            string key = parts[0];
            if (fr > 0 && fr < parts.Length) fallback[key] = Unescape(parts[fr]);
            if (col > 0 && col < parts.Length && parts[col].Length > 0) current[key] = Unescape(parts[col]);
        }
        _current = current;
        _fallback = fallback;
    }

    private static string Unescape(string s) => s.Replace("\\n", "\n");

    /// <summary>Texte traduit ; si la clé manque on affiche la clé (visible, donc facile à repérer).</summary>
    public static string T(string key) =>
        _current.TryGetValue(key, out var v) ? v : _fallback.TryGetValue(key, out var f) ? f : key;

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
