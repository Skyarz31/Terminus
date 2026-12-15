using System.Collections.Generic;
using Terminus.Core;

namespace Terminus.Services;

/// <summary>
/// Règles par programme : applique priorité et mode efficacité à chaque nouveau lancement
/// (et aux programmes déjà ouverts au premier passage).
/// </summary>
public sealed class RulesEngine
{
    private readonly AppSettings _settings;
    private readonly HashSet<(int Pid, long Start)> _handled = new();

    public RulesEngine(AppSettings settings) { _settings = settings; }

    public void Process(SystemSnapshot snap)
    {
        if (!_settings.RulesEnabled || _settings.Rules.Count == 0) { _handled.Clear(); return; }

        var alive = new HashSet<(int, long)>();
        foreach (var p in snap.Processes)
        {
            var key = (p.Pid, p.StartTimeUtc.Ticks);
            alive.Add(key);
            if (_handled.Contains(key) || p.AccessDenied) continue;
            _handled.Add(key);

            var rule = RuleMatcher.Find(_settings.Rules, p.Name);
            if (rule == null) continue;
            if (rule.Priority != PriorityLevel.Unchanged)
                ProcessActions.SetPriority(p.Identity, rule.Priority);
            if (rule.EfficiencyMode)
                ProcessActions.SetEfficiencyMode(p.Identity, true);
        }
        _handled.RemoveWhere(k => !alive.Contains(k));
    }
}
