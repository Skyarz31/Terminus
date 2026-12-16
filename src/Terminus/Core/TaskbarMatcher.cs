using System;
using System.Text.RegularExpressions;

namespace Terminus.Core;

/// <summary>Rapproche un bouton de la barre des tâches d'une fenêtre ou d'un programme (logique pure, testable).</summary>
public static class TaskbarMatcher
{
    private static readonly Regex Prefix = new(@"^\s*Appid:\s*", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>« Appid: Chrome » → « Chrome ». Vide si ce n'est pas un identifiant d'application.</summary>
    public static string AppIdOf(string automationId) =>
        Prefix.IsMatch(automationId ?? "") ? Prefix.Replace(automationId!, "").Trim() : "";

    /// <summary>
    /// Vrai si la fenêtre (identifiant explicite, ou à défaut le chemin de son programme) est celle du bouton.
    /// Un bouton épinglé sans identifiant explicite porte le chemin du programme.
    /// </summary>
    public static bool Matches(string buttonAppId, string windowAppId, string processPath)
    {
        if (buttonAppId.Length == 0) return false;
        if (windowAppId.Length > 0) return string.Equals(buttonAppId, windowAppId, StringComparison.OrdinalIgnoreCase);
        return processPath.Length > 0 && string.Equals(buttonAppId, processPath, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>« vodka.exe » → « vodka » : certains boutons portent le nom du fichier.</summary>
    public static string StripExe(string label) =>
        label.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? label[..^4] : label;
}
