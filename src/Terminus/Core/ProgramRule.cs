using System;
using System.Collections.Generic;
using System.Linq;

namespace Terminus.Core;

public enum PriorityLevel { Unchanged, Idle, BelowNormal, Normal, AboveNormal, High }

/// <summary>Règle appliquée automatiquement à chaque lancement d'un programme.</summary>
public sealed class ProgramRule
{
    /// <summary>Nom du programme, par exemple « chrome.exe » ou « chrome ».</summary>
    public string ProgramName { get; set; } = "";
    public PriorityLevel Priority { get; set; } = PriorityLevel.Unchanged;
    public bool EfficiencyMode { get; set; }
    public bool Enabled { get; set; } = true;
}

public static class RuleMatcher
{
    /// <summary>Retourne la première règle active qui correspond au programme, sinon null.</summary>
    public static ProgramRule? Find(IEnumerable<ProgramRule> rules, string exeName)
    {
        string wanted = ProcessIdentity.NormalizeName(exeName);
        return rules.FirstOrDefault(r => r.Enabled
            && !string.IsNullOrWhiteSpace(r.ProgramName)
            && string.Equals(ProcessIdentity.NormalizeName(r.ProgramName), wanted, StringComparison.OrdinalIgnoreCase));
    }
}
