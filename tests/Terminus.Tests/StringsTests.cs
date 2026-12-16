using System.Text.RegularExpressions;

namespace Terminus.Tests;

/// <summary>Vérifie le fichier de textes : bien formé, et chaque clé utilisée dans le code existe.</summary>
[TestClass]
public class StringsTests
{
    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Terminus.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Racine du dépôt introuvable");
    }

    private static string[] Header() =>
        File.ReadLines(Path.Combine(RepoRoot(), "src", "Terminus", "Resources", "Strings.tsv")).First().TrimEnd('\r').Split('\t');

    private static Dictionary<string, string[]> Load()
    {
        var path = Path.Combine(RepoRoot(), "src", "Terminus", "Resources", "Strings.tsv");
        var map = new Dictionary<string, string[]>();
        foreach (var line in File.ReadLines(path).Skip(1))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            var parts = line.TrimEnd('\r').Split('\t');
            Assert.AreEqual(Header().Length, parts.Length, $"Ligne mal formée : {line}");
            Assert.IsFalse(map.ContainsKey(parts[0]), $"Clé en double : {parts[0]}");
            map[parts[0]] = parts;
        }
        return map;
    }

    [TestMethod]
    public void Every_text_has_french_and_english()
    {
        foreach (var (key, parts) in Load())
        {
            Assert.IsTrue(parts[1].Length > 0, $"{key} : français manquant");
            Assert.IsTrue(parts[2].Length > 0, $"{key} : anglais manquant");
        }
    }

    [TestMethod]
    public void Every_language_is_complete_with_same_placeholders()
    {
        var header = Header();
        var placeholder = new Regex(@"\{\d+\}");
        var problems = new List<string>();
        foreach (var (key, parts) in Load())
            for (int c = 3; c < header.Length; c++)
            {
                if (parts[c].Length == 0) { problems.Add($"{header[c]}:{key} manquant"); continue; }
                var want = placeholder.Matches(parts[2]).Select(m => m.Value).OrderBy(x => x);
                var got = placeholder.Matches(parts[c]).Select(m => m.Value).OrderBy(x => x);
                if (!want.SequenceEqual(got)) problems.Add($"{header[c]}:{key} marqueurs différents");
            }
        Assert.AreEqual(0, problems.Count, string.Join("; ", problems.Take(25)));
    }

    [TestMethod]
    public void Every_key_used_in_code_exists()
    {
        var keys = Load().Keys.ToHashSet();
        var prefixes = keys.Select(k => k.Split('.')[0]).ToHashSet();
        var literal = new Regex("\"([a-z][A-Za-z0-9]*(?:\\.[A-Za-z0-9]+)+)\"");
        var xamlKey = new Regex(@"\{t:Loc ([A-Za-z0-9.]+)\}");
        var missing = new List<string>();

        foreach (var file in Directory.EnumerateFiles(Path.Combine(RepoRoot(), "src", "Terminus"), "*.*", SearchOption.AllDirectories)
                     .Where(f => (f.EndsWith(".cs") || f.EndsWith(".xaml")) && !f.Contains(@"\obj\") && !f.Contains(@"\bin\")))
        {
            string text = File.ReadAllText(file);
            if (file.EndsWith(".cs"))
                foreach (Match m in literal.Matches(text))
                {
                    string k = m.Groups[1].Value;
                    if (prefixes.Contains(k.Split('.')[0]) && !keys.Contains(k)) missing.Add($"{Path.GetFileName(file)}: {k}");
                }
            foreach (Match m in xamlKey.Matches(text))
                if (!keys.Contains(m.Groups[1].Value)) missing.Add($"{Path.GetFileName(file)}: {m.Groups[1].Value}");
        }
        Assert.AreEqual(0, missing.Count, "Clés manquantes dans Strings.tsv : " + string.Join(", ", missing.Distinct()));
    }
}
