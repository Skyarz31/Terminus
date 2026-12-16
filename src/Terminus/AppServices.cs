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
}
