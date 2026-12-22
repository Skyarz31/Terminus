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

    /// <summary>Quits Terminus cleanly (notification icon removed, instance lock released). Provided by App.</summary>
    public Action Quit { get; set; } = () => { };

    // Programs being closed right now: a second click must not start a second close (and a second question) on the same ones.
    private readonly HashSet<ProcessIdentity> _closing = new();

    private static KillTarget ToTarget(ProcessSample s) => new(s.Identity, s.IsCritical, s.Path);

    // ===================== Fermeture propre, puis forcée =====================

    /// <summary>« Fermer le processus » : fermeture propre, attente 3 s, puis arrêt forcé avec confirmation.</summary>
    /// <param name="preview">Always show what will be closed first (the row shows only a part of its group, e.g. during a search).</param>
    public async Task CloseAsync(IReadOnlyList<ProcessSample> targets, bool preview = false)
    {
        targets = targets.Where(t => !_closing.Contains(t.Identity)).ToList();
        if (targets.Count == 0) return;
        var mine = targets.Select(t => t.Identity).ToList();
        foreach (var id in mine) _closing.Add(id);
        try { await CloseCoreAsync(targets, preview); }
        finally { foreach (var id in mine) _closing.Remove(id); }
    }

    private async Task CloseCoreAsync(IReadOnlyList<ProcessSample> targets, bool preview)
    {
        var plan = KillPlan.Build(targets.Select(ToTarget), forced: false);
        if (!ReportDenied(plan)) return;
        var allowed = Select(targets, plan);

        if (plan.ContainsExplorer)
        {
            // The Explorer is also the taskbar and the desktop: closing it politely means nothing. Either its folder windows, or a real stop.
            var explorers = allowed.Where(s => ProtectedProcesses.IsExplorer(s.Name)).ToList();
            var folders = explorers.SelectMany(s => WindowService.GetMainWindows(s.Pid).Select(w => (s, w))).ToList();
            var ask = new ConfirmKillWindow(allowed, containsExplorer: true, offerFolders: folders.Count > 0);
            ask.ShowDialog();
            if (ask.FoldersOnly)
            {
                await Task.Run(() => { foreach (var (s, w) in folders) ProcessActions.CloseWindow(s.Identity, w); });
                return;
            }
            if (!ask.Confirmed) return;
            var stopped = await Task.Run(() => explorers.Select(s => ProcessActions.Terminate(s.Identity)).ToList());
            ReportFailures(stopped);
            plan = KillPlan.Build(allowed.Except(explorers).Select(ToTarget), forced: false);
            if (plan.IsEmpty) return;
        }
        else if (preview || ProgramGroups.HasOtherPrograms(allowed.Select(ToMember).ToList()))
        {
            // The row holds more than the program it is named after: say what is about to close, before closing it.
            var ask = new ConfirmKillWindow(allowed, containsExplorer: false, polite: true);
            ask.ShowDialog();
            if (!ask.Confirmed) return;
        }

        // En parallèle : fermer un groupe (ex. 20 processus Chrome) attend 3 s au total, pas 3 s par processus.
        var results = await Task.WhenAll(plan.Allowed.Select(t => Task.Run(() => ProcessActions.CloseGracefully(t.Identity))));
        var outcomes = results.ToList();

        // A program that is asking something ("Save?") gets no forced stop: that would throw away exactly what it wants to save.
        // Its own helpers are still running for the same reason, so they are left alone too.
        var asking = outcomes.FirstOrDefault(o => o.Result == ActionResult.Asking);
        if (asking != null)
        {
            var sample = targets.First(s => s.Identity == asking.Target);
            string name = DisplayName(sample);
            var w = new MessageWindow(Loc.T("app.name"), Loc.T("asking.heading", name), Loc.T("asking.body"), Loc.T("menu.force"), Loc.T("asking.show"));
            w.ShowDialog();
            if (w.OkClicked) WindowService.BringForward(ProcessActions.QuestionWindow(sample.Pid));
            else if (w.ExtraClicked)
                await ForceKillAsync(targets.Where(s => outcomes.Any(o => o.Target == s.Identity && o.Result is ActionResult.Asking or ActionResult.StillRunning)).ToList());
            return;
        }

        // Ceux qui ne se sont pas fermés : proposer l'arrêt forcé (une seule confirmation pour tous).
        var stuck = outcomes.Where(o => o.Result == ActionResult.StillRunning).Select(o => o.Target).ToHashSet();
        if (stuck.Count > 0)
        {
            var stuckSamples = targets.Where(s => stuck.Contains(s.Identity)).ToList();
            var forcePlan = KillPlan.Build(stuckSamples.Select(ToTarget), forced: true);
            bool go = Confirm(stuckSamples, forcePlan, forced: true);
            if (go)
            {
                var forced = await Task.Run(() => forcePlan.Allowed.Select(t => ProcessActions.Terminate(t.Identity)).ToList());
                outcomes = outcomes.Where(o => o.Result != ActionResult.StillRunning).Concat(forced).ToList();
            }
            else outcomes = outcomes.Where(o => o.Result != ActionResult.StillRunning).ToList();
        }
        ReportFailures(outcomes);
    }

    /// <summary>"Close this window only": the program keeps running with its other windows.</summary>
    public async Task CloseWindowAsync(ProcessSample target, IntPtr window)
    {
        var outcome = await Task.Run(() => ProcessActions.CloseWindow(target.Identity, window));
        ReportFailures(new[] { outcome });
    }

    private static GroupMember ToMember(ProcessSample s) => new(s.Pid, s.ParentPid, s.Name, s.Path, s.HasWindow, s.StartTimeUtc);

    /// <summary>Readable name: the file's description, or the program name without ".exe".</summary>
    public static string DisplayName(ProcessSample s)
    {
        string d = FileMetadata.Get(s.Path).Description;
        return d.Length > 0 && !d.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? d : ProcessIdentity.NormalizeName(s.Name);
    }

    /// <summary>« Forcer l'arrêt immédiat ».</summary>
    public async Task ForceKillAsync(IReadOnlyList<ProcessSample> targets)
    {
        var plan = KillPlan.Build(targets.Select(ToTarget), forced: true);
        if (!ReportDenied(plan)) return;
        var samples = Select(targets, plan);
        if (!Confirm(samples, plan, forced: true)) return;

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

        var plan = KillPlan.Build(tree.Select(ToTarget), forced: true);
        if (plan.IsEmpty) { ReportDenied(plan); return; }
        var samples = Select(tree, plan);
        // Un arbre implique toujours une confirmation récapitulative (plusieurs processus à la fois).
        if (!Confirm(samples, plan, forced: true)) return;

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

    /// <summary>Affiche la confirmation si le plan l'exige. Un arrêt forcé l'exige toujours (voir KillPolicy).</summary>
    private static bool Confirm(List<ProcessSample> items, KillPlan plan, bool forced)
    {
        if (!plan.NeedsConfirmation) return true;
        var w = new ConfirmKillWindow(items, plan.ContainsExplorer);
        w.ShowDialog();
        return w.Confirmed;
    }

    /// <summary>Informe l'utilisateur des processus refusés. Retourne faux s'il n'y a plus rien à faire.</summary>
    private bool ReportDenied(KillPlan plan)
    {
        foreach (var d in plan.Denied)
            ActionLog.Write("Refusé (protégé)", d.Identity.Name, d.Identity.Pid, "Processus protégé");
        if (plan.Denied.Count == 0) return true;
        // Une action sur un groupe (ex. un navigateur et ses sous-processus) qui contient aussi un processus protégé :
        // on ferme le reste sans interrompre l'utilisateur avec un refus. Le refus n'est affiché que s'il n'y a plus rien à faire.
        if (!plan.IsEmpty) return true;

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
        if (ElevationHelper.RelaunchAsAdmin()) Quit();   // a clean quit: a plain Shutdown left a dead icon in the notification area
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
