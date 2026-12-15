using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Automation;
using Terminus.Core;

namespace Terminus.Services;

/// <summary>
/// Clic droit sur un bouton de la barre des tâches, via UI Automation (au mieux).
/// La barre des tâches ne donne pas le PID de ses boutons : on lit le nom du bouton
/// (« Google Chrome - 3 fenêtres en cours d'exécution ») et on le rapproche des applis ouvertes.
/// Si Windows ne l'expose pas, ou si plusieurs applis correspondent mal, on le dit au lieu d'inventer.
/// </summary>
public static class TaskbarInspector
{
    // « Nom - 2 fenêtres en cours d'exécution » / « Name - 1 running window » / « Nom épinglé »
    private static readonly Regex Suffix = new(@"\s[-–—]\s+\d+\s.*$|\s[-–—]\s+(épinglé|pinned).*$|\s(épinglé|pinned)$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>Retourne les processus d'application correspondant au bouton sous le curseur (liste vide si inconnu).</summary>
    public static List<ProcessSample> Resolve(int x, int y, IReadOnlyList<ProcessSample> processes)
    {
        string label = ReadButtonName(x, y);
        if (label.Length == 0) return new List<ProcessSample>();

        string clean = Suffix.Replace(label, "").Trim();
        string compact = Compact(clean);
        if (compact.Length == 0) return new List<ProcessSample>();

        var withWindows = processes.Where(p => p.HasWindow).ToList();
        var matches = withWindows.Where(p => IsMatch(p, clean, compact)).ToList();
        if (matches.Count == 0) return matches;

        // Une seule appli (même programme) : on retourne tous ses processus à fenêtre.
        var exes = matches.Select(m => m.Name.ToLowerInvariant()).Distinct().ToList();
        return exes.Count == 1 ? matches : matches.Where(m => m.Name.ToLowerInvariant() == exes[0]).ToList();
    }

    private static string ReadButtonName(int x, int y)
    {
        try
        {
            var point = new System.Windows.Point(x, y);
            var start = AutomationElement.FromPoint(point);
            // On remonte jusqu'à un bouton nommé (le point peut tomber sur une icône enfant).
            var element = start;
            for (int i = 0; i < 4 && element != null; i++)
            {
                var info = element.Current;
                if (info.ControlType == ControlType.Button && info.Name.Length > 0) return info.Name;
                element = TreeWalker.ControlViewWalker.GetParent(element);
            }

            // Windows 11 : FromPoint renvoie souvent la barre entière (Shell_TrayWnd) et non le bouton.
            // On cherche alors, dans la barre, le bouton dont le rectangle contient le point.
            element = start;
            for (int i = 0; i < 3 && element != null; i++)
            {
                if (element.Current.ClassName is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd")
                {
                    var buttons = element.FindAll(TreeScope.Descendants,
                        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button));
                    foreach (AutomationElement b in buttons)
                        if (b.Current.Name.Length > 0 && b.Current.BoundingRectangle.Contains(point)) return b.Current.Name;
                    break;
                }
                element = TreeWalker.ControlViewWalker.GetParent(element);
            }
        }
        catch { /* Windows n'expose pas ce bouton */ }
        return "";
    }

    private static string Compact(string s) => new string(s.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();

    private static bool IsMatch(ProcessSample p, string clean, string compact)
    {
        var meta = FileMetadata.GetNow(p.Path);
        if (Compact(ProcessIdentity.NormalizeName(p.Name)) == compact) return true;
        if (meta.Description.Length > 0 && Compact(meta.Description) == compact) return true;
        if (meta.Product.Length > 0 && Compact(meta.Product) == compact) return true;
        if (p.WindowTitle.Length > 0 && p.WindowTitle.Contains(clean, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }
}
