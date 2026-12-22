using System;
using System.Collections.Generic;

namespace Terminus.Core;

/// <summary>
/// Détecte « une valeur dépasse un seuil pendant Y secondes » (cœurs occupés par un programme, mémoire du PC).
/// Logique pure : le temps est fourni par l'appelant, donc testable.
/// </summary>
public sealed class AlertTracker
{
    private readonly Dictionary<string, DateTime> _overSince = new();
    private readonly Dictionary<string, DateTime> _lastAlert = new(StringComparer.OrdinalIgnoreCase);

    public double Threshold { get; set; } = 90;
    public int Seconds { get; set; } = 30;
    /// <summary>Délai minimal entre deux alertes pour le même programme.</summary>
    public TimeSpan Cooldown { get; set; } = TimeSpan.FromMinutes(30);

    /// <summary>Retourne vrai quand l'alerte doit être déclenchée pour cette clé (ex. "1234|chrome").</summary>
    /// <param name="program">Les alertes sont espacées par programme : dix onglets d'un navigateur ne donnent pas dix alertes.</param>
    public bool Update(string key, double value, DateTime now, string? program = null)
    {
        if (value < Threshold)
        {
            _overSince.Remove(key);
            return false;
        }

        if (!_overSince.TryGetValue(key, out var since))
        {
            _overSince[key] = now;
            return Seconds <= 0 && TryFire(program ?? key, now);
        }

        if ((now - since).TotalSeconds < Seconds) return false;
        return TryFire(program ?? key, now);
    }

    /// <summary>The condition does not count right now (the program came to the front): start again from zero.</summary>
    public void Reset(string key) => _overSince.Remove(key);

    private bool TryFire(string program, DateTime now)
    {
        if (_lastAlert.TryGetValue(program, out var last) && now - last < Cooldown) return false;
        _lastAlert[program] = now;
        return true;
    }

    /// <summary>Oublie les processus qui n'existent plus (les programmes déjà signalés restent en mémoire jusqu'à la fin du délai).</summary>
    public void Forget(ICollection<string> aliveKeys)
    {
        foreach (var k in new List<string>(_overSince.Keys)) if (!aliveKeys.Contains(k)) _overSince.Remove(k);
    }
}
