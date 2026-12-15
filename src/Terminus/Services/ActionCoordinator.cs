using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using Terminus.Core;
using Terminus.Views;

namespace Terminus.Services;

/// <summary>
/// Chef d'orchestre des actions utilisateur : applique la politique de sécurité,
/// demande les confirmations (une seule par action), exécute hors du thread d'interface,
/// puis explique clairement les échecs (accès refusé, PID réutilisé...).
/// </summary>
public sealed class ActionCoordinator
{
    private readonly ProcessService _processes;
    private readonly AppSettings _settings;

    public ActionCoordinator(ProcessService processes, AppSettings settings)
    {
        _processes = processes;
        _settings = settings;
    }

    private static KillTarget ToTarget(ProcessSample s) => new(s.Identity, s.IsCritical, s.Path);

    private HashSet<string> DontAsk => _settings.DontAskApps.Select(a => a.ToLowerInvariant()).ToHashSet();

    // ===================== Fermeture propre, puis forcée =====================

    /// <summary>« Fermer le processus » : fermeture propre, attente 3 s, puis arrêt forcé avec confirmation.</summary>
    public async Task CloseAsync(IReadOnlyList<ProcessSample> targets)
    {
        var plan = KillPlan.Build(targets.Select(ToTarget), forced: false, DontAsk);
        if (!ReportDenied(plan)) return;

        if (plan.ContainsExplorer && !Confirm(Select(targets, plan), plan, forced: false)) return;

        // En parallèle : fermer un groupe (ex. 20 processus Chrome) attend 3 s au total, pas 3 s par processus.
        var results = await Task.WhenAll(plan.Allowed.Select(t => Task.Run(() => ProcessActions.CloseGracefully(t.Identity))));
        var outcomes = results.ToList();

        // Ceux qui ne se sont pas fermés : proposer l'arrêt forcé (une seule confirmation pour tous).
        var stuck = outcomes.Where(o => o.Result == ActionResult.StillRunning).Select(o => o.Target).ToHashSet();
        if (stuck.Count > 0)
        {
            var stuckSamples = targets.Where(s => stuck.Contains(s.Identity)).ToList();
            var forcePlan = KillPlan.Build(stuckSamples.Select(ToTarget), forced: true, DontAsk);
            bool go = !forcePlan.NeedsConfirmation || Confirm(stuckSamples, forcePlan, forced: true, notResponding: true);
            if (go)
            {
                var forced = await Task.Run(() => forcePlan.Allowed.Select(t => ProcessActions.Terminate(t.Identity)).ToList());
                outcomes = outcomes.Where(o => o.Result != ActionResult.StillRunning).Concat(forced).ToList();
            }
            else outcomes = outcomes.Where(o => o.Result != ActionResult.StillRunning).ToList();
        }
        ReportFailures(outcomes);
    }

    /// <summary>« Forcer l'arrêt immédiat ».</summary>
    public async Task ForceKillAsync(IReadOnlyList<ProcessSample> targets)
    {
        var plan = KillPlan.Build(targets.Select(ToTarget), forced: true, DontAsk);
        if (!ReportDenied(plan)) return;
        var samples = Select(targets, plan);
        if (plan.NeedsConfirmation && !Confirm(samples, plan, forced: true)) return;

        var outcomes = await Task.Run(() => plan.Allowed.Select(t => ProcessActions.Terminate(t.Identity)).ToList());
        ReportFailures(outcomes);
    }

    /// <summary>« Fermer le processus et ses sous-processus » : arrêt forcé de tout l'arbre, enfants d'abord.</summary>
    public async Task CloseTreeAsync(IReadOnlyList<ProcessSample> roots)
    {
        var all = _processes.Last?.Processes ?? new List<ProcessSample>();
        var tree = new List<ProcessSample>();
        foreach (var root in roots)
        {
            tree.AddRange(ProcessActions.GetDescendants(root, all).AsEnumerable().Reverse());
            tree.Add(root);
        }
        tree = tree.GroupBy(s => s.Pid).Select(g => g.First()).ToList();

        var plan = KillPlan.Build(tree.Select(ToTarget), forced: true, DontAsk);
        if (plan.IsEmpty) { ReportDenied(plan); return; }
        var samples = Select(tree, plan);
        // Un arbre implique toujours une confirmation récapitulative (plusieurs processus à la fois).
        if (!Confirm(samples, plan, forced: true, forceAsk: samples.Count > 1)) return;

        var outcomes = await Task.Run(() => plan.Allowed.Select(t => ProcessActions.Terminate(t.Identity)).ToList());
        if (plan.Denied.Count > 0) ActionLog.Write("Arbre", roots[0].Name, roots[0].Pid, $"{plan.Denied.Count} processus protégé(s) ignoré(s)");
        ReportFailures(outcomes);
    }

    // ===================== Confirmation et rapports =====================

    private static List<ProcessSample> Select(IReadOnlyList<ProcessSample> source, KillPlan plan)
    {
        var allowed = plan.Allowed.Select(t => t.Identity).ToHashSet();
        return source.Where(s => allowed.Contains(s.Identity)).ToList();
    }

    private bool Confirm(List<ProcessSample> items, KillPlan plan, bool forced, bool notResponding = false, bool forceAsk = false)
    {
        if (!plan.NeedsConfirmation && !forceAsk) return true;
        bool single = items.Select(i => i.Name.ToLowerInvariant()).Distinct().Count() == 1;
        var w = new ConfirmKillWindow(items, plan.ContainsExplorer, allowDontAsk: forced && single && !plan.ContainsExplorer);
        w.ShowDialog();
        if (!w.Confirmed) return false;
        if (w.DontAskAgain && single)
        {
            string key = ProcessIdentity.NormalizeName(items[0].Name).ToLowerInvariant();
            if (!_settings.DontAskApps.Contains(key)) { _settings.DontAskApps.Add(key); _settings.Save(); }
        }
        return true;
    }

    /// <summary>Informe l'utilisateur des processus refusés. Retourne faux s'il n'y a plus rien à faire.</summary>
    private bool ReportDenied(KillPlan plan)
    {
        foreach (var d in plan.Denied)
            ActionLog.Write("Refusé (protégé)", d.Identity.Name, d.Identity.Pid, "Processus protégé");
        if (plan.Denied.Count == 0) return true;

        string names = string.Join(", ", plan.Denied.Select(d => d.Identity.Name).Distinct().Take(6));
        MessageWindow.Show(Loc.T("app.name"), Loc.T("denied.heading"), Loc.T("denied.body", names));
        return !plan.IsEmpty;
    }

    /// <summary>Explique les échecs de façon claire, avec « Relancer en administrateur » si utile.</summary>
    private void ReportFailures(IEnumerable<ActionOutcome> outcomes)
    {
        var list = outcomes.Where(o => !o.Ok && o.Result != ActionResult.NotFound).ToList();
        if (list.Count == 0) return;

        var denied = list.Where(o => o.Result == ActionResult.AccessDenied).ToList();
        if (denied.Count > 0)
        {
            string names = string.Join(", ", denied.Select(o => o.Target.Name).Distinct().Take(6));
            if (ElevationHelper.IsElevated)
            {
                MessageWindow.Show(Loc.T("app.name"), Loc.T("access.heading"), Loc.T("access.stillDenied", names));
            }
            else if (MessageWindow.Show(Loc.T("app.name"), Loc.T("access.heading"), Loc.T("access.body", names), Loc.T("access.relaunch")))
            {
                RelaunchAsAdmin();
            }
            return;
        }

        var changed = list.Where(o => o.Result == ActionResult.IdentityChanged).ToList();
        if (changed.Count > 0)
        {
            MessageWindow.Show(Loc.T("app.name"), Loc.T("changed.heading"), Loc.T("changed.body", changed[0].Target.Name));
            return;
        }

        var o0 = list[0];
        MessageWindow.Show(Loc.T("app.name"), Loc.T("failed.heading"), Loc.T("failed.body", o0.Target.Name, o0.Result));
    }

    public void RelaunchAsAdmin()
    {
        if (ElevationHelper.RelaunchAsAdmin()) Application.Current.Shutdown();
    }

    // ===================== Autres actions du menu =====================

    public void ShowInfo(ProcessSample p) => new InfoWindow(p).Show();

    public void OpenLocation(ProcessSample p)
    {
        try
        {
            if (p.Path.Length > 0 && File.Exists(p.Path))
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{p.Path}\"") { UseShellExecute = true });
        }
        catch { }
    }

    public void CopyPath(ProcessSample p)
    {
        try { if (p.Path.Length > 0) Clipboard.SetText(p.Path); } catch { }
    }

    public void SetPriority(IReadOnlyList<ProcessSample> targets, PriorityLevel level)
    {
        var outcomes = targets.Select(t => ProcessActions.SetPriority(t.Identity, level)).ToList();
        ReportFailures(outcomes);
    }

    public void SetEfficiency(IReadOnlyList<ProcessSample> targets, bool enabled)
    {
        var outcomes = targets.Select(t => ProcessActions.SetEfficiencyMode(t.Identity, enabled)).ToList();
        ReportFailures(outcomes);
    }
}
