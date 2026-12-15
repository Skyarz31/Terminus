using System;

namespace Terminus.Core;

/// <summary>
/// Identité d'un processus à un instant donné : PID + nom + heure de démarrage.
/// Le PID seul ne suffit pas, Windows réutilise les PID après la fin d'un processus.
/// </summary>
public readonly record struct ProcessIdentity(int Pid, string Name, DateTime StartTimeUtc)
{
    /// <summary>Tolérance sur l'heure de démarrage (les API arrondissent différemment).</summary>
    private const double StartToleranceSeconds = 1.0;

    /// <summary>
    /// Vérifie que le processus actuellement sous ce PID est bien celui qu'on a affiché à l'utilisateur.
    /// </summary>
    public bool Matches(string currentName, DateTime currentStartUtc) =>
        string.Equals(NormalizeName(Name), NormalizeName(currentName), StringComparison.OrdinalIgnoreCase)
        && (StartTimeUtc == default // heure inconnue (processus qu'on ne pouvait pas lire) : seul le nom compte
            || Math.Abs((StartTimeUtc - currentStartUtc).TotalSeconds) <= StartToleranceSeconds);

    /// <summary>"Chrome.EXE" et "chrome" désignent le même programme.</summary>
    public static string NormalizeName(string name)
    {
        name = name.Trim();
        return name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
    }
}
