using System;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace Terminus.Views;

/// <summary>Affiche le petit sous-ensemble de Markdown des notes de version : titres, puces, **gras**, `code`, paragraphes.</summary>
public static class NotesView
{
    private static readonly Regex Inline = new(@"(\*\*.+?\*\*|`.+?`)", RegexOptions.Compiled);

    public static StackPanel Build(string markdown)
    {
        var panel = new StackPanel();
        foreach (var raw in markdown.Replace("\r", "").Split('\n'))
        {
            string line = raw.TrimEnd();
            if (line.Length == 0) continue;
            if (line.StartsWith('#'))
            {
                int level = line.TakeWhile(c => c == '#').Count();
                var h = new TextBlock { Text = line.Substring(level).Trim(), FontWeight = FontWeights.SemiBold, FontSize = level <= 2 ? 15 : 13.5,
                    Margin = new Thickness(0, panel.Children.Count == 0 ? 0 : 12, 0, 4), TextWrapping = TextWrapping.Wrap };
                h.SetResourceReference(TextBlock.ForegroundProperty, level <= 2 ? "TTextBrush" : "TAccentBrush");
                panel.Children.Add(h);
            }
            else if (line.TrimStart().StartsWith("- ") || line.TrimStart().StartsWith("* "))
            {
                var row = new Grid { Margin = new Thickness(0, 2, 0, 2) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                var dot = new TextBlock { Text = "•", HorizontalAlignment = HorizontalAlignment.Left };
                dot.SetResourceReference(TextBlock.ForegroundProperty, "TMutedBrush");
                var t = Text(line.TrimStart().Substring(2));
                Grid.SetColumn(t, 1);
                row.Children.Add(dot); row.Children.Add(t);
                panel.Children.Add(row);
            }
            else
            {
                var t = Text(line); t.Margin = new Thickness(0, 2, 0, 2);
                panel.Children.Add(t);
            }
        }
        return panel;
    }

    private static TextBlock Text(string s)
    {
        var tb = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 13.5, LineHeight = 20 };
        tb.SetResourceReference(TextBlock.ForegroundProperty, "TTextBrush");
        int pos = 0;
        foreach (Match m in Inline.Matches(s))
        {
            if (m.Index > pos) tb.Inlines.Add(new Run(s.Substring(pos, m.Index - pos)));
            if (m.Value.StartsWith("**")) tb.Inlines.Add(new Run(m.Value.Substring(2, m.Value.Length - 4)) { FontWeight = FontWeights.SemiBold });
            else
            {
                var code = new Run(m.Value.Substring(1, m.Value.Length - 2)) { FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 12.5 };
                code.SetResourceReference(TextElement.ForegroundProperty, "TAccentBrush");
                tb.Inlines.Add(code);
            }
            pos = m.Index + m.Length;
        }
        if (pos < s.Length) tb.Inlines.Add(new Run(s.Substring(pos)));
        return tb;
    }
}
