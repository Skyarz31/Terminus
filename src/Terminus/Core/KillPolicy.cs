using System.Collections.Generic;
using System.Linq;

namespace Terminus.Core;

public enum KillVerdict
{
    /// <summary>Interdit : processus protégé.</summary>
    Denied,
    /// <summary>On peut y aller sans demander (fermeture propre, ou « ne plus demander » activé).</summary>
    AllowedNoConfirm,
    /// <summary>Confirmation obligatoire avant l'arrêt forcé.</summary>
    NeedsConfirm,
    /// <summary>Confirmation obligatoire avec l'avertissement spécial explorer.exe.</summary>
    NeedsConfirmExplorer,
}

/// <summary>Un processus visé par une action d'arrêt.</summary>
public sealed record KillTarget(ProcessIdentity Identity, bool IsCritical = false, string Path = "");

/// <summary>Décision de confirmation : logique pure, testable sans Windows.</summary>
public static class KillPolicy
{
    /// <param name="forced">Arrêt forcé (TerminateProcess) ; faux = fermeture propre.</param>
    /// <param name="dontAskForApp">L'utilisateur a coché « ne plus demander pour cette appli ».</param>
    public static KillVerdict Decide(KillTarget target, bool forced, bool dontAskForApp)
    {
        var id = target.Identity;
        if (ProtectedProcesses.IsProtected(id.Name, id.Pid, target.IsCritical, path: target.Path)) return KillVerdict.Denied;

        // explorer.exe : toujours confirmer, même en fermeture propre et même avec « ne plus demander ».
        if (ProtectedProcesses.IsExplorer(id.Name)) return KillVerdict.NeedsConfirmExplorer;

        if (!forced) return KillVerdict.AllowedNoConfirm;
        return dontAskForApp ? KillVerdict.AllowedNoConfirm : KillVerdict.NeedsConfirm;
    }
}

/// <summary>Résultat de l'analyse d'un lot de processus : une seule confirmation récapitulative.</summary>
public sealed class KillPlan
{
    public List<KillTarget> Allowed { get; } = new();
    public List<KillTarget> Denied { get; } = new();
    public bool NeedsConfirmation { get; private set; }
    public bool ContainsExplorer { get; private set; }

    public static KillPlan Build(IEnumerable<KillTarget> targets, bool forced, ISet<string>? dontAskApps = null)
    {
        var plan = new KillPlan();
        foreach (var t in targets)
        {
            bool dontAsk = dontAskApps?.Contains(ProcessIdentity.NormalizeName(t.Identity.Name).ToLowerInvariant()) == true;
            switch (KillPolicy.Decide(t, forced, dontAsk))
            {
                case KillVerdict.Denied: plan.Denied.Add(t); break;
                case KillVerdict.AllowedNoConfirm: plan.Allowed.Add(t); break;
                case KillVerdict.NeedsConfirm: plan.Allowed.Add(t); plan.NeedsConfirmation = true; break;
                case KillVerdict.NeedsConfirmExplorer:
                    plan.Allowed.Add(t); plan.NeedsConfirmation = true; plan.ContainsExplorer = true; break;
            }
        }
        return plan;
    }

    public bool IsEmpty => Allowed.Count == 0;
    public IEnumerable<string> AllowedNames => Allowed.Select(t => t.Identity.Name).Distinct();
}
