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

    /// <summary>
    /// Retourne les processus d'application correspondant au bouton sous le curseur (liste vide si inconnu).
    /// <paramref name="probe"/> relit un processus absent de la dernière mesure (application ouverte à l'instant).
    /// </summary>
    /// <summary>Dernier diagnostic (bouton lu, fenêtres comparées) : pour la trace locale uniquement.</summary>
    public static string LastDiagnosis { get; private set; } = "";

    /// <summary>Vrai si le dernier bouton lu est une application épinglée qui n'est pas ouverte (rien à fermer).</summary>
    public static bool LastWasNotRunning { get; private set; }

    // Un bouton d'application ouverte porte le nombre de ses fenêtres (« … - 2 fenêtres en cours d'exécution ») ; un bouton épinglé non lancé non.
    private static readonly Regex WindowCount = new(@"\s[-–—]\s+\d+\s", RegexOptions.Compiled);

    public static List<ProcessSample> Resolve(int x, int y, IReadOnlyList<ProcessSample> processes, Func<int, ProcessSample?> probe)
    {
        var (label, automationId) = ReadButton(x, y);
        var diag = new System.Text.StringBuilder($"bouton «{label}» id «{automationId}»");
        LastDiagnosis = diag.ToString();
        LastWasNotRunning = TaskbarMatcher.AppIdOf(automationId).Length > 0 && label.Length > 0 && !WindowCount.IsMatch(label);
        var withWindows = processes.Where(p => p.HasWindow).ToList();

        // 1. Par identifiant d'application : c'est ce que la barre utilise pour ranger les fenêtres sous un bouton.
        //    Marche même quand le nom du bouton (« Grand Theft Auto VI ») n'a rien à voir avec le programme.
        string appId = TaskbarMatcher.AppIdOf(automationId);
        if (appId.Length > 0)
        {
            var byPid = processes.ToDictionary(p => p.Pid);
            var found = new Dictionary<int, ProcessSample>();
            foreach (var (_, pid, windowId) in WindowService.GetAppWindowHandles())
            {
                if (found.ContainsKey(pid)) continue;
                var p = byPid.TryGetValue(pid, out var known) ? known : probe(pid);
                if (p != null && TaskbarMatcher.Matches(appId, windowId, p.Path)) found[pid] = p;
                else if (p != null && windowId.Length > 0 && windowId.Contains(appId.Split('!')[0], StringComparison.OrdinalIgnoreCase)) diag.Append($" ; fenêtre pid {pid} {p.Name} id «{windowId}»");
                else if (p != null && windowId.Length == 0 && p.Name.Contains(Compact(label), StringComparison.OrdinalIgnoreCase)) diag.Append($" ; fenêtre pid {pid} {p.Name} sans id, chemin «{p.Path}»");
            }
            if (found.Count > 0) return SameProgram(found.Values.ToList());
            LastDiagnosis = diag.ToString();
        }

        // 2. À défaut, par le nom affiché sur le bouton.
        if (label.Length == 0) return new List<ProcessSample>();
        string clean = TaskbarMatcher.StripExe(Suffix.Replace(label, "").Trim());
        string compact = Compact(clean);
        if (compact.Length == 0) return new List<ProcessSample>();
        // Le nom exact du programme passe d'abord ; le titre de la fenêtre ne sert qu'en dernier recours (sinon « Terminus »
        // pourrait désigner une fenêtre dont le titre contient ce mot, comme un éditeur ouvert sur ce projet).
        var matches = withWindows.Where(p => IsExactMatch(p, compact)).ToList();
        if (matches.Count == 0)
            matches = withWindows.Where(p => p.WindowTitle.Length > 0 && p.WindowTitle.Contains(clean, StringComparison.OrdinalIgnoreCase)).ToList();
        return SameProgram(matches);
    }

    /// <summary>Une seule appli (même programme) : on retourne tous ses processus à fenêtre.</summary>
    private static List<ProcessSample> SameProgram(List<ProcessSample> matches)
    {
        if (matches.Count == 0) return matches;
        var exes = matches.Select(m => m.Name.ToLowerInvariant()).Distinct().ToList();
        return exes.Count == 1 ? matches : matches.Where(m => m.Name.ToLowerInvariant() == exes[0]).ToList();
    }

    /// <summary>Nom et identifiant du bouton sous le point. Les propriétés sont lues en une fois (cache UI Automation) : bien plus rapide.</summary>
    private static (string Name, string AutomationId) ReadButton(int x, int y)
    {
        try
        {
            var point = new System.Windows.Point(x, y);
            var cache = new CacheRequest { TreeScope = TreeScope.Element };
            cache.Add(AutomationElement.NameProperty);
            cache.Add(AutomationElement.AutomationIdProperty);
            cache.Add(AutomationElement.ControlTypeProperty);
            cache.Add(AutomationElement.ClassNameProperty);
            cache.Add(AutomationElement.BoundingRectangleProperty);

            AutomationElement? start;
            using (cache.Activate()) start = AutomationElement.FromPoint(point);

            // On remonte jusqu'à un bouton nommé (le point peut tomber sur une icône enfant).
            var element = start;
            for (int i = 0; i < 4 && element != null; i++)
            {
                var info = element.Cached;
                if (info.ControlType == ControlType.Button && info.Name.Length > 0) return (info.Name, info.AutomationId);
                element = TreeWalker.ControlViewWalker.GetParent(element, cache);
            }

            // Windows 11 : FromPoint renvoie souvent la barre entière (Shell_TrayWnd) et non le bouton.
            // On cherche alors, dans la barre, le bouton dont le rectangle contient le point.
            element = start;
            for (int i = 0; i < 3 && element != null; i++)
            {
                if (element.Cached.ClassName is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd")
                {
                    AutomationElementCollection buttons;
                    using (cache.Activate())
                        buttons = element.FindAll(TreeScope.Descendants,
                            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button));
                    foreach (AutomationElement b in buttons)
                    {
                        var c = b.Cached;
                        if (c.Name.Length > 0 && c.BoundingRectangle.Contains(point)) return (c.Name, c.AutomationId);
                    }
                    break;
                }
                element = TreeWalker.ControlViewWalker.GetParent(element, cache);
            }
        }
        catch (Exception ex) { HookTrace.Write("UI Automation : " + ex.GetType().Name + " " + ex.Message); }
        return ("", "");
    }

    private static string Compact(string s) => new string(s.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();

    /// <summary>Correspondance exacte : nom du programme, description ou produit identiques au nom du bouton.</summary>
    private static bool IsExactMatch(ProcessSample p, string compact)
    {
        var meta = FileMetadata.GetNow(p.Path);
        return Compact(ProcessIdentity.NormalizeName(p.Name)) == compact
            || (meta.Description.Length > 0 && Compact(meta.Description) == compact)
            || (meta.Product.Length > 0 && Compact(meta.Product) == compact);
    }
}
