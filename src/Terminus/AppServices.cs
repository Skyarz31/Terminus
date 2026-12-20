using System;
using Terminus.Core;
using Terminus.Services;
using Terminus.ViewModels;
using Terminus.Views;

namespace Terminus;

/// <summary>Les services partagés par les fenêtres. Un seul objet, créé au démarrage par App, passé explicitement.</summary>
public sealed class AppServices
{
    public AppSettings Settings { get; init; } = null!;
    public ProcessService Procs { get; init; } = null!;
    public ActionCoordinator Actions { get; init; } = null!;
    public ContextMenuBuilder Menus { get; init; } = null!;
    public MainViewModel Vm { get; init; } = null!;
    public AlertService Alerts { get; init; } = null!;
    public HistoryStore? History { get; set; }
    public MouseHook Hook { get; init; } = null!;
    public GlobalHotkey Hotkey { get; init; } = null!;

    public bool Exiting { get; set; }

    // Fournis par App : appliquer les réglages qui touchent le système.
    public Action ApplyTheme { get; set; } = () => { };
    public Action ApplyHotkey { get; set; } = () => { };
    public Action ApplyPower { get; set; } = () => { };
    public Action ExpertChanged { get; set; } = () => { };
    public Action ChangeLanguage { get; set; } = () => { };
    /// <summary>Vrai pendant le remplacement de la fenêtre (changement de langue) : la fermeture n'est alors pas interceptée.</summary>
    public bool Reloading { get; set; }
    public Action<string> ShowPage { get; set; } = _ => { };
    public Action Quit { get; set; } = () => { };
    /// <summary>Ferme Terminus et le relance aussitôt (même exe, mêmes droits), rouvert sur la page Réglages.</summary>
    public Action Restart { get; set; } = () => { };

    /// <summary>Vrai quand un réglage a changé depuis le démarrage et que l'utilisateur n'a pas répondu « Plus tard ».</summary>
    public bool RestartPending { get; private set; }
    /// <summary>Le bandeau « Redémarrer » doit apparaître ou disparaître.</summary>
    public event Action? RestartPendingChanged;

    /// <summary>Appelé après chaque changement de réglage fait par l'utilisateur : propose de redémarrer Terminus.</summary>
    public void OfferRestart()
    {
        RestartPending = true;
        RestartPendingChanged?.Invoke();
    }

    public void DismissRestart()
    {
        RestartPending = false;
        RestartPendingChanged?.Invoke();
    }
}
