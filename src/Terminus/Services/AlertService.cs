using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Toolkit.Uwp.Notifications;
using Terminus.Core;
using Terminus.Native;

namespace Terminus.Services;

/// <summary>
/// Notifications Windows avec boutons : un programme en arrière-plan qui occupe un cœur entier trop longtemps,
/// la mémoire du PC presque pleine, un programme qui s'ajoute au démarrage.
/// </summary>
public sealed class AlertService
{
    private readonly AppSettings _settings;
    private readonly AlertTracker _cpu = new();
    private readonly AlertTracker _memory = new() { Seconds = 60 };
    private readonly AnomalyDetector _anomalies = new();

    /// <summary>A test instance never shows a notification on the user's screen: it only logs it.</summary>
    public bool Muted { get; set; }

    /// <summary>Clés « pid|démarrage » des processus au comportement suspect (badge dans la liste).</summary>
    public HashSet<int> AnomalousPids { get; private set; } = new();

    /// <summary>Levé quand l'utilisateur clique sur « Fermer » dans la notification (pid, nom, heure de démarrage).</summary>
    public event Action<int, string, long>? CloseRequested;
    /// <summary>"Show" in a notification: the page to open.</summary>
    public event Action<string>? PageRequested;
    /// <summary>"Switch off" in the startup notification: the key of the startup entry.</summary>
    public event Action<string>? StartupOffRequested;
    /// <summary>Levé quand l'alerte doit aussi être affichée dans la zone de notification (repli si les toasts échouent).</summary>
    public event Action<string, string>? FallbackNotice;

    public AlertService(AppSettings settings) => _settings = settings;

    /// <summary>Branche la réponse aux boutons des toasts (coûteux au premier appel : fait après l'affichage de la fenêtre).</summary>
    public void RegisterToastActivation()
    {
        if (Muted) return; // a test instance leaves no notification registration behind
        try
        {
            ToastNotificationManagerCompat.OnActivated += toast =>
            {
                var args = ToastArguments.Parse(toast.Argument);
                if (!args.TryGetValue("action", out var action)) return;
                if (action == "close"
                    && args.TryGetValue("pid", out var pidText) && int.TryParse(pidText, out int pid)
                    && args.TryGetValue("name", out var name) && args.TryGetValue("start", out var startText)
                    && long.TryParse(startText, out long start))
                    CloseRequested?.Invoke(pid, name, start);
                else if (action == "page" && args.TryGetValue("page", out var page)) PageRequested?.Invoke(page);
                else if (action == "startupoff" && args.TryGetValue("key", out var key)) StartupOffRequested?.Invoke(key);
            };
        }
        catch { }
    }

    public void Process(SystemSnapshot snap)
    {
        var alive = new HashSet<string>();
        var anomalous = new HashSet<int>();
        var children = snap.Processes.GroupBy(p => p.ParentPid).ToDictionary(g => g.Key, g => g.Count());
        string front = _settings.AlertsEnabled ? FrontProgram(snap) : "";
        _cpu.Threshold = AlertCores(_settings.AlertCores, Environment.ProcessorCount);
        _cpu.Seconds = _settings.AlertSeconds;

        foreach (var p in snap.Processes)
        {
            string key = $"{p.Pid}|{p.StartTimeUtc.Ticks}";
            alive.Add(key);

            if (_anomalies.Update(key, p.Handles, children.TryGetValue(p.Pid, out int c) ? c : 0))
                anomalous.Add(p.Pid);

            if (!_settings.AlertsEnabled) continue;
            double cores = p.Cpu * Environment.ProcessorCount / 100.0;
            // The program in front (a game, a video export one is watching) is expected to work hard: only the others are reported.
            if (front.Length > 0 && Program(p).Equals(front, StringComparison.OrdinalIgnoreCase)) { _cpu.Reset(key); continue; }
            // Le système et Terminus lui-même ne déclenchent pas d'alerte.
            if (cores >= _cpu.Threshold && ProtectedProcesses.IsProtected(p.Name, p.Pid, p.IsCritical, path: p.Path)) continue;
            if (_cpu.Update(key, cores, snap.Time, Program(p))) RaiseCpu(p, cores);
        }
        _cpu.Forget(alive);
        _anomalies.Forget(alive);
        AnomalousPids = anomalous;

        if (!_settings.MemoryAlertsEnabled || snap.RamTotal <= 0) return;
        _memory.Threshold = _settings.AlertMemoryPercent;
        if (_memory.Update("pc", snap.RamUsed * 100.0 / snap.RamTotal, snap.Time)) RaiseMemory(snap);
    }

    /// <summary>The setting is in cores, never more than what the PC has (0 = the whole processor).</summary>
    internal static double AlertCores(double setting, int cores) =>
        (setting <= 0 ? cores : Math.Min(setting, cores)) * 0.9;   // a "full" core is measured a little under 100 %

    private static string Program(ProcessSample p) => p.Path.Length > 0 ? p.Path : p.Name;

    private static string FrontProgram(SystemSnapshot snap)
    {
        IntPtr w = NativeMethods.GetForegroundWindow();
        if (w == IntPtr.Zero) return "";
        int pid = WindowService.OwnerPid(w);
        return snap.Processes.FirstOrDefault(p => p.Pid == pid) is { } s ? Program(s) : "";
    }

    private void RaiseCpu(ProcessSample p, double cores)
    {
        string load = Format.Cores(cores);
        ActionLog.Write("Alerte CPU", p.Name, p.Pid, load + " cores");
        Toast(Loc.T("alert.title", ActionCoordinator.DisplayName(p)), Loc.T("alert.body.cores", load, _settings.AlertSeconds), b => b
            .AddButton(new ToastButton().SetContent(Loc.T("alert.close"))
                .AddArgument("action", "close").AddArgument("pid", p.Pid).AddArgument("name", p.Name).AddArgument("start", p.StartTimeUtc.Ticks))
            .AddButton(new ToastButton().SetContent(Loc.T("alert.ignore")).AddArgument("action", "ignore")));
    }

    private void RaiseMemory(SystemSnapshot snap)
    {
        var (root, members) = ViewModels.MainViewModel.AppGroups(snap).OrderByDescending(g => g.Members.Sum(m => m.WorkingSet)).First();
        string percent = Format.Percent(snap.RamUsed * 100.0 / snap.RamTotal), size = Format.Bytes(members.Sum(m => m.WorkingSet));
        ActionLog.Write("Alerte mémoire", root.Name, root.Pid, percent + ", " + size);
        // No "Close" here: which program to close is a real choice, made in front of the list.
        Toast(Loc.T("alert.mem.title", percent), Loc.T("alert.mem.body", ActionCoordinator.DisplayName(root), size), b => b
            .AddButton(new ToastButton().SetContent(Loc.T("alert.show")).AddArgument("action", "page").AddArgument("page", "processes"))
            .AddButton(new ToastButton().SetContent(Loc.T("alert.ignore")).AddArgument("action", "ignore")));
    }

    public void RaiseStartup(StartupApp app)
    {
        ActionLog.Write("Nouveau au démarrage", app.Name, 0, app.Kind);
        Toast(Loc.T("alert.startup.title", app.Name), Loc.T("alert.startup.body"), b => b
            .AddButton(new ToastButton().SetContent(Loc.T("startup.disable")).AddArgument("action", "startupoff").AddArgument("key", app.Key))
            .AddButton(new ToastButton().SetContent(Loc.T("alert.show")).AddArgument("action", "page").AddArgument("page", "startup")));
    }

    private void Toast(string title, string body, Func<ToastContentBuilder, ToastContentBuilder> buttons)
    {
        if (Muted) { ActionLog.Write("Notification (test)", title, 0, body); return; }
        try { buttons(new ToastContentBuilder().AddText(title).AddText(body)).Show(); }
        catch { FallbackNotice?.Invoke(title, body); }
    }
}
