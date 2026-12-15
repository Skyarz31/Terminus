using System;
using System.Collections.Generic;

namespace Terminus.Core;

/// <summary>
/// Détecte « un processus dépasse X % de CPU pendant Y secondes ».
/// Logique pure : le temps est fourni par l'appelant, donc testable.
/// </summary>
public sealed class AlertTracker
{
    private readonly Dictionary<string, DateTime> _overSince = new();
    private readonly Dictionary<string, DateTime> _lastAlert = new();

    public double ThresholdPercent { get; set; } = 90;
    public int Seconds { get; set; } = 30;
    /// <summary>Délai minimal entre deux alertes pour le même processus.</summary>
    public TimeSpan Cooldown { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>Retourne vrai quand l'alerte doit être déclenchée pour cette clé (ex. "1234|chrome").</summary>
    public bool Update(string key, double cpuPercent, DateTime now)
    {
        if (cpuPercent < ThresholdPercent)
        {
            _overSince.Remove(key);
            return false;
        }

        if (!_overSince.TryGetValue(key, out var since))
        {
            _overSince[key] = now;
            return Seconds <= 0 && TryFire(key, now);
        }

        if ((now - since).TotalSeconds < Seconds) return false;
        return TryFire(key, now);
    }

    private bool TryFire(string key, DateTime now)
    {
        if (_lastAlert.TryGetValue(key, out var last) && now - last < Cooldown) return false;
        _lastAlert[key] = now;
        return true;
    }

    /// <summary>Oublie les processus qui n'existent plus.</summary>
    public void Forget(ICollection<string> aliveKeys)
    {
        foreach (var k in new List<string>(_overSince.Keys)) if (!aliveKeys.Contains(k)) _overSince.Remove(k);
        foreach (var k in new List<string>(_lastAlert.Keys)) if (!aliveKeys.Contains(k)) _lastAlert.Remove(k);
    }
}
