using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Toolkit.Uwp.Notifications;
using Terminus.Core;

namespace Terminus.Services;

/// <summary>
/// Alertes « une appli dépasse X % de CPU pendant Y s » avec notification Windows
/// et boutons « Fermer » / « Ignorer ».
/// </summary>
public sealed class AlertService
{
    private readonly AppSettings _settings;
    private readonly AlertTracker _tracker = new();
    private readonly AnomalyDetector _anomalies = new();

    /// <summary>Clés « pid|démarrage » des processus au comportement suspect (badge dans la liste).</summary>
    public HashSet<int> AnomalousPids { get; private set; } = new();

    /// <summary>Levé quand l'utilisateur clique sur « Fermer » dans la notification (pid, nom, heure de démarrage).</summary>
    public event Action<int, string, long>? CloseRequested;
    /// <summary>Levé quand l'alerte doit aussi être affichée dans la zone de notification (repli si les toasts échouent).</summary>
    public event Action<string, string>? FallbackNotice;

    public AlertService(AppSettings settings) => _settings = settings;

    /// <summary>Branche la réponse au bouton « Fermer » des toasts (coûteux au premier appel : fait après l'affichage de la fenêtre).</summary>
    public void RegisterToastActivation()
    {
        try
        {
            ToastNotificationManagerCompat.OnActivated += toast =>
            {
                var args = ToastArguments.Parse(toast.Argument);
                if (args.TryGetValue("action", out var action) && action == "close"
                    && args.TryGetValue("pid", out var pidText) && int.TryParse(pidText, out int pid)
                    && args.TryGetValue("name", out var name) && args.TryGetValue("start", out var startText)
                    && long.TryParse(startText, out long start))
                    CloseRequested?.Invoke(pid, name, start);
            };
        }
        catch { }
    }

    public void Process(SystemSnapshot snap)
    {
        var alive = new HashSet<string>();
        var anomalous = new HashSet<int>();
        var children = snap.Processes.GroupBy(p => p.ParentPid).ToDictionary(g => g.Key, g => g.Count());

        foreach (var p in snap.Processes)
        {
            string key = $"{p.Pid}|{p.StartTimeUtc.Ticks}";
            alive.Add(key);

            if (_anomalies.Update(key, p.Handles, children.TryGetValue(p.Pid, out int c) ? c : 0))
                anomalous.Add(p.Pid);

            if (!_settings.AlertsEnabled) continue;
            _tracker.ThresholdPercent = _settings.AlertCpuPercent;
            _tracker.Seconds = _settings.AlertSeconds;
            // Le système et Terminus lui-même ne déclenchent pas d'alerte.
            if (ProtectedProcesses.IsProtected(p.Name, p.Pid, p.IsCritical, path: p.Path)) continue;
            if (_tracker.Update(key, p.Cpu, snap.Time)) Raise(p);
        }
        _tracker.Forget(alive);
        _anomalies.Forget(alive);
        AnomalousPids = anomalous;
    }

    private void Raise(ProcessSample p)
    {
        string title = Loc.T("alert.title", p.Name);
        string body = Loc.T("alert.body", Format.Percent(p.Cpu), _settings.AlertSeconds);
        ActionLog.Write("Alerte CPU", p.Name, p.Pid, Format.Percent(p.Cpu));
        try
        {
            new ToastContentBuilder()
                .AddText(title)
                .AddText(body)
                .AddButton(new ToastButton().SetContent(Loc.T("alert.close"))
                    .AddArgument("action", "close").AddArgument("pid", p.Pid).AddArgument("name", p.Name)
                    .AddArgument("start", p.StartTimeUtc.Ticks))
                .AddButton(new ToastButton().SetContent(Loc.T("alert.ignore")).AddArgument("action", "ignore"))
                .Show();
        }
        catch { FallbackNotice?.Invoke(title, body); }
    }
}
