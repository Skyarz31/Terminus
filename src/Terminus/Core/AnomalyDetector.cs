using System.Collections.Generic;
using System.Linq;

namespace Terminus.Core;

/// <summary>
/// Détection simple : un programme dont le nombre de handles ou de processus enfants
/// augmente sans jamais redescendre sur une longue période est signalé (badge, jamais de fermeture automatique).
/// </summary>
public sealed class AnomalyDetector
{
    /// <summary>Nombre d'échantillons consécutifs analysés.</summary>
    public int Window { get; set; } = 20;
    /// <summary>Augmentation minimale de handles sur la fenêtre.</summary>
    public int MinHandleGrowth { get; set; } = 400;
    /// <summary>Augmentation minimale du nombre d'enfants sur la fenêtre.</summary>
    public int MinChildGrowth { get; set; } = 8;

    private readonly Dictionary<string, Queue<(int Handles, int Children)>> _history = new();

    /// <summary>Ajoute un échantillon et retourne vrai si le comportement paraît anormal.</summary>
    public bool Update(string key, int handles, int children)
    {
        if (!_history.TryGetValue(key, out var q)) _history[key] = q = new Queue<(int, int)>();
        q.Enqueue((handles, children));
        while (q.Count > Window) q.Dequeue();
        if (q.Count < Window) return false;

        var items = q.ToArray();
        return Grows(items.Select(i => i.Handles).ToArray(), MinHandleGrowth)
            || Grows(items.Select(i => i.Children).ToArray(), MinChildGrowth);
    }

    /// <summary>Vrai si la série ne baisse jamais et augmente d'au moins minGrowth au total.</summary>
    private static bool Grows(int[] values, int minGrowth)
    {
        for (int i = 1; i < values.Length; i++)
            if (values[i] < values[i - 1]) return false;
        return values[^1] - values[0] >= minGrowth;
    }

    public void Forget(ICollection<string> aliveKeys)
    {
        foreach (var k in _history.Keys.Where(k => !aliveKeys.Contains(k)).ToList()) _history.Remove(k);
    }
}
