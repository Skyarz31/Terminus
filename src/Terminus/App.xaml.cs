using System;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using Terminus.Core;
using Terminus.Services;
using Terminus.ViewModels;
using Terminus.Views;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace Terminus;

/// <summary>Démarrage de Terminus : instance unique, services, fenêtre, zone de notification, hook souris.</summary>
public partial class App : Application
{
    private Mutex? _mutex;
    private string _suffix = "";
    private EventWaitHandle? _showEvent;
    private AppServices _s = null!;
    private MainWindow? _main;
    private TrayService? _tray;
    private RulesEngine _rules = null!;
    private volatile bool _windowVisible;
    private int _uiPending;
    private StartupWatcher? _startupWatch;
    private DispatcherTimer? _trim;
    private DateTime _lastTray = DateTime.MinValue;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Installation d'une version sans fenêtre (scripts, tests) : Terminus.exe --install-version 1.7.0 [--no-restart] [--out fichier]
        int iv = Array.IndexOf(e.Args, "--install-version");
        if (iv >= 0 && iv + 1 < e.Args.Length) Environment.Exit(UpdaterCli.Run(e.Args[iv + 1], e.Args));
        // Liste de démarrage sans fenêtre (vérification de l'exe publié) : Terminus.exe --list-startup --out liste.txt
        if (Array.IndexOf(e.Args, "--list-startup") >= 0) Environment.Exit(StartupCli.Run(e.Args));
        // Après une mise à jour, le nouvel exe démarre pendant que l'ancien se ferme : on l'attend avant de prendre le verrou d'instance unique.
        int wp = Array.IndexOf(e.Args, "--wait-pid");
        if (wp >= 0 && wp + 1 < e.Args.Length && int.TryParse(e.Args[wp + 1], out int waitPid))
        {
            try { using var old = System.Diagnostics.Process.GetProcessById(waitPid); old.WaitForExit(15000); } catch { }
        }

        Skin.Install();
        bool elevatedRelaunch = e.Args.Contains("--elevated");
        bool background = e.Args.Contains("--background");

        // ----- Une seule instance à la fois -----
        string suffix = "";
#if DEBUG
        // Tests uniquement (build Debug) : instance parallèle avec ses propres réglages, sans toucher à l'instance de l'utilisateur.
        suffix = Environment.GetEnvironmentVariable("TERMINUS_TEST_SUFFIX") ?? "";
        if (suffix.Length > 0)
            AppSettings.DataFolder = System.IO.Path.Combine(AppSettings.DataFolder, "test-" + suffix);
#endif
        UpdateChecker.Disabled = suffix.Length > 0;   // une instance de test ne contacte jamais le réseau d'elle-même
        _suffix = suffix;
        _mutex = new Mutex(true, @"Local\Terminus.SingleInstance" + suffix, out bool created);
        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\Terminus.ShowWindow" + suffix);
        if (!created)
        {
            if (elevatedRelaunch)
            {
                // Relance en administrateur : on attend que l'ancienne instance se ferme.
                try { created = _mutex.WaitOne(TimeSpan.FromSeconds(10)); } catch (AbandonedMutexException) { created = true; }
            }
            if (!created)
            {
                _showEvent.Set(); // réveille l'instance existante
                Shutdown();
                return;
            }
        }

        DispatcherUnhandledException += (_, ex) =>
        {
            ex.Handled = true; // une erreur d'affichage ne doit pas fermer l'appli
            var s = _s;
            System.Threading.Tasks.Task.Run(() => DiagnosticsReport.OnUnexpectedError(s, ex.Exception, "interface"));
        };
        AppDomain.CurrentDomain.UnhandledException += (_, ex) =>
            DiagnosticsReport.OnUnexpectedError(_s, ex.ExceptionObject as Exception, "plantage");
        System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (_, ex) =>
        {
            ex.SetObserved();
            var s = _s;
            System.Threading.Tasks.Task.Run(() => DiagnosticsReport.OnUnexpectedError(s, ex.Exception, "tâche"));
        };

        var settings = AppSettings.Load();
        // Un fichier système authentique est toujours signé par Microsoft : sert à démasquer les imposteurs.
        ProtectedProcesses.TrustResolver = path => FileMetadata.Get(path).Signature switch
        {
            SignatureState.Valid => Trust.Valid,
            SignatureState.Invalid => Trust.Invalid,
            SignatureState.Unsigned => Trust.Unsigned,
            _ => Trust.Unknown,
        };
        Loc.Load(settings.Language);

        // Installed by 0.9.4 as Terminus\Terminus.exe, which Discord takes for a game: same folder, new name.
        if (suffix.Length == 0 && Installer.Rename(settings, e.Args))
        {
            try { _mutex.ReleaseMutex(); } catch { }
            Shutdown();
            return;
        }

        // Launched by the user from a download: offer a lasting folder first. Never at sign-in, after an update or in a test instance.
        if (suffix.Length == 0 && !background && !elevatedRelaunch && !e.Args.Contains("--updated") && ShowArgument(e.Args) == null
            && Installer.ShouldOffer(settings) && OfferInstall(settings)) return;

        var procs = new ProcessService { IntervalMs = settings.RefreshMs };
        var alerts = new AlertService(settings) { Muted = suffix.Length > 0 };
        _rules = new RulesEngine(settings);
        var actions = new ActionCoordinator(procs, settings);
        var menus = new ContextMenuBuilder(actions);
        var vm = new MainViewModel(settings, alerts);
        var hook = new MouseHook { Modifiers = settings.RightClickModifiers, Enabled = settings.GlobalRightClickEnabled };
        var hotkey = new GlobalHotkey();

        _s = new AppServices
        {
            Settings = settings, Procs = procs, Actions = actions, Menus = menus, Vm = vm, Alerts = alerts, Hook = hook, Hotkey = hotkey,
            ApplyTheme = ApplyTheme, ApplyHotkey = ApplyHotkey, ApplyPower = ApplyPower, ExpertChanged = ApplyExpert, ShowPage = p => ShowMain(p), ChangeLanguage = ChangeLanguage, Quit = Quit, Restart = Restart,
        };

        actions.Quit = Quit;

        UiMode.Expert = settings.ExpertMode;
        ApplyTheme();
        // Thème « automatique » : suivre Windows quand l'utilisateur change de mode clair/sombre.
        SystemEvents.UserPreferenceChanged += (_, ev) =>
        {
            if (ev.Category == UserPreferenceCategory.General && _s.Settings.Theme == "system")
                Dispatcher.BeginInvoke(ApplyTheme);
        };
        _main = CreateMain();

        procs.SnapshotReady += OnSnapshot;
        procs.Start();
        ApplyPower();

        // Le plus important d'abord : la fenêtre et sa liste. Tout le reste (icône de notification, clic droit global,
        // raccourci, historique, toasts, minuteries) démarre juste après, sans retarder l'affichage.
        // Après « Redémarrer » : la fenêtre revient toujours, sur la page d'où l'on venait (même si « Démarrer masqué » est actif).
        string? showPage = ShowArgument(e.Args);
        if (showPage != null) ShowMain(showPage.Length > 0 ? showPage : null);
        else if (!background && !settings.StartHidden) ShowMain();
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () => FinishStartup(settings, alerts, hook, hotkey, vm));

        if (!settings.FirstRunDone)
        {
            settings.FirstRunDone = true;
            settings.Save();
            new WelcomeWindow(settings).Show();
        }
    }

    /// <summary>Shows the installation window. True when the installed copy was started: this one then stops.</summary>
    private bool OfferInstall(AppSettings settings)
    {
        Skin.Apply(Skin.For(settings.Theme, SystemIsDark()));
        var window = new InstallWindow(settings.InstalledExe.Length > 0
            ? System.IO.Path.GetDirectoryName(settings.InstalledExe) ?? Installer.DefaultFolder : Installer.DefaultFolder);
        window.ShowDialog();
        if (window.InstalledExe is not { } exe)
        {
            if (window.Declined) { settings.InstallDeclinedFor = Environment.ProcessPath ?? ""; settings.Save(); }
            return false;
        }
        settings.InstalledExe = exe;
        settings.Save();
        // The very same file was chosen: nothing to start again.
        if (exe.Equals(Environment.ProcessPath, StringComparison.OrdinalIgnoreCase)) return false;
        try { Installer.Start(exe, "--show"); }
        catch (Exception ex)
        {
            ActionLog.Write("Installation", "Terminus", Environment.ProcessId, ex.Message);
            MessageWindow.Show(Loc.T("app.name"), Loc.T("failed.heading"), ex.Message);
            return false;
        }
        try { _mutex?.ReleaseMutex(); } catch { }
        Shutdown();
        return true;
    }

    /// <summary>Services de fond, lancés une fois la fenêtre affichée.</summary>
    private void FinishStartup(AppSettings settings, AlertService alerts, MouseHook hook, GlobalHotkey hotkey, MainViewModel vm)
    {
        alerts.RegisterToastActivation();
        // Ménage laissé par une mise à jour (ancien exe, téléchargement interrompu), puis vérification discrète des versions.
        if (Environment.ProcessPath is { } exePath) Updater.CleanupOld(exePath);
        if (_suffix.Length == 0) Installer.CleanupReplaced(settings);
        UpdateChecker.CheckInBackground(settings);
        // Le lancement avec Windows ne doit pas rester cassé si le dossier de Terminus a été déplacé ou supprimé.
        if (!UpdateChecker.Disabled) StartupManager.RepairLaunchAtLogin();
        try { _s.History = HistoryStore.Open(settings); } catch (Exception ex) { ActionLog.Write("Historique indisponible", "Terminus", Environment.ProcessId, ex.Message); }

        // Private channel for Quai (the file explorer): it recognizes Terminus with a shared key and can ask it to close a program.
        QuaiBridge.Start(_s, _suffix);

        _tray = new TrayService();
        _tray.OpenRequested += () => Dispatcher.Invoke(() => ShowMain());
        _tray.SettingsRequested += () => Dispatcher.Invoke(() => ShowMain("settings"));
        _tray.QuitRequested += () => Dispatcher.Invoke(Quit);
        alerts.FallbackNotice += (t, b) => Dispatcher.BeginInvoke(() => _tray?.Notify(t, b));
        alerts.CloseRequested += OnToastClose;
        alerts.PageRequested += page => Dispatcher.BeginInvoke(() => ShowMain(page));
        alerts.StartupOffRequested += OnToastStartupOff;
        _startupWatch = new StartupWatcher(settings);
        _startupWatch.Added += alerts.RaiseStartup;

        // Something was damaged and replaced: say it, once, instead of silently losing the user's choices.
        string? lost = AppSettings.DamagedCopy != null ? Loc.T("damaged.settings", System.IO.Path.GetFileName(AppSettings.DamagedCopy))
            : _s.History?.Restarted == true ? Loc.T("damaged.history") : null;
        if (AppSettings.DamagedCopy != null) ActionLog.Write("Réglages illisibles", "Terminus", Environment.ProcessId, "Copie gardée");
        if (lost != null && !alerts.Muted) _tray.NotifyInfo(Loc.T("app.name"), lost, () => ShowMain("settings"));

        // A newer version: a notification once per version (click: the Versions window), and a fresh look every hour,
        // since Terminus often runs for days in the notification area (GitHub is still asked at most every 12 hours).
        UpdateChecker.AvailabilityChanged += () => Dispatcher.BeginInvoke(AnnounceUpdate);
        AnnounceUpdate();
        var updateTimer = new DispatcherTimer { Interval = TimeSpan.FromHours(1) };
        updateTimer.Tick += (_, _) => UpdateChecker.CheckInBackground(settings);
        updateTimer.Start();

        hook.Triggered += OnHookTriggered;
        if (!hook.Install())
            ActionLog.Write("Hook souris", "Terminus", Environment.ProcessId, "Installation impossible");
        hotkey.Pressed += () => Dispatcher.BeginInvoke(ToggleMain);
        ApplyHotkey();

        // Réveil par une seconde instance ou par le chargement tardif d'icônes / métadonnées.
        var wait = new Thread(() =>
        {
            while (!_s.Exiting)
            {
                if (_showEvent!.WaitOne(500)) Dispatcher.BeginInvoke(() => ShowMain());
            }
        }) { IsBackground = true, Name = "Terminus.ShowSignal" };
        wait.Start();

        var refreshTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(400) };
        refreshTimer.Tick += (_, _) => { if (_pendingRefresh && _windowVisible) { _pendingRefresh = false; vm.RefreshLoaded(); } };
        refreshTimer.Start();
        IconCache.Loaded += _ => _pendingRefresh = true;
        FileMetadata.Loaded += _ => _pendingRefresh = true;

        // Rapport quotidien optionnel : un peu après le démarrage, puis une vérification par heure.
        var reportTimer = new DispatcherTimer { Interval = TimeSpan.FromHours(1) };
        reportTimer.Tick += (_, _) => System.Threading.Tasks.Task.Run(() => DiagnosticsReport.CreateDailyIfDue(_s));
        reportTimer.Start();
        var firstReport = new DispatcherTimer { Interval = TimeSpan.FromSeconds(45) };
        firstReport.Tick += (_, _) => { firstReport.Stop(); System.Threading.Tasks.Task.Run(() => DiagnosticsReport.CreateDailyIfDue(_s)); };
        firstReport.Start();
    }

    private volatile bool _pendingRefresh;

    // ===================== Réglages système =====================

    private static bool SystemIsDark()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int v && v == 0;
        }
        catch { return true; }
    }

    private MainWindow CreateMain()
    {
        var w = new MainWindow(_s);
        // After a language change the old window hides last: only the current one says whether the list must be refreshed.
        w.IsVisibleChanged += (_, _) => { _windowVisible = _main?.IsVisible == true; };
        Native.TestScreen.Place(w, 1320, 800);
        if (ElevationHelper.IsElevated) w.Title = "Terminus — " + Loc.T("admin.title");
        return w;
    }

    /// <summary>
    /// Changement de langue sans redémarrage : les textes XAML sont lus à la création, donc on recrée la fenêtre
    /// au même endroit, sur la même page, puis on reconstruit le menu de la zone de notification.
    /// </summary>
    private void ChangeLanguage()
    {
        Loc.Load(_s.Settings.Language);
        var old = _main;
        if (old == null) return;
        ApplyTheme(); // le thème est réappliqué avant de créer la nouvelle fenêtre : elle ne doit jamais s'afficher avec un autre thème
        bool wasVisible = old.IsVisible;
        string page = old.CurrentPageId;
        var bounds = old.WindowState == WindowState.Normal ? new Rect(old.Left, old.Top, old.Width, old.Height) : old.RestoreBounds;
        var state = old.WindowState == WindowState.Maximized ? WindowState.Maximized : WindowState.Normal;

        var fresh = CreateMain();
        fresh.WindowStartupLocation = WindowStartupLocation.Manual;
        if (!bounds.IsEmpty) { fresh.Left = bounds.Left; fresh.Top = bounds.Top; fresh.Width = bounds.Width; fresh.Height = bounds.Height; }
        fresh.WindowState = state;
        _main = fresh;
        fresh.Show();
        fresh.ShowPage(page);
        _s.Reloading = true;
        try { old.Close(); } finally { _s.Reloading = false; }
        if (!wasVisible) fresh.Hide();
        ApplyTheme();
        _tray?.Rebuild();
    }

    /// <summary>Mode expert activé ou désactivé : menus, navigation et liste suivent immédiatement.</summary>
    private void ApplyExpert()
    {
        UiMode.Expert = _s.Settings.ExpertMode;
        _main?.ApplyExpert();
    }

    private void ApplyTheme()
    {
        var s = _s.Settings;
        Skin.Apply(Skin.For(s.Theme, SystemIsDark()));
        (_main?.GetPage("processes") as ProcessesPage)?.ApplyColumns();
    }

    private void ApplyHotkey()
    {
        var s = _s.Settings;
        if (!_s.Hotkey.Register(s.HotkeyModifiers, s.HotkeyVirtualKey))
            ActionLog.Write("Raccourci global", "Terminus", Environment.ProcessId, "Déjà utilisé par une autre application");
    }

    /// <summary>
    /// Consommation minimale quand la fenêtre est cachée : collecte lente (3 s) seulement si une fonction
    /// de fond (historique, alertes, règles) en a besoin, sinon la collecte est en pause.
    /// </summary>
    private void ApplyPower()
    {
        // Pendant la fermeture, la fenêtre qui se cache rappelle ceci alors que la collecte est déjà libérée.
        if (_s.Exiting) return;
        var s = _s.Settings;
        bool visible = _main?.IsVisible == true;
        _windowVisible = visible;
        bool needsBackground = s.HistoryEnabled || s.AlertsEnabled || s.MemoryAlertsEnabled || (s.RulesEnabled && s.Rules.Count > 0);
        int ms = s.RefreshMs;
        if (!visible) ms = needsBackground ? Math.Max(ms == 0 ? 3000 : ms, 3000) : 0;
        _s.Procs.IntervalMs = ms;
        _s.Procs.Poke();

        // Hidden for a while: give back the memory the window needed. Shown again before that: nothing happens.
        _trim?.Stop();
        if (visible) return;
        _trim = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        _trim.Tick += (_, _) =>
        {
            _trim.Stop();
            if (_s.Exiting || _main?.IsVisible == true) return;
            System.Threading.Tasks.Task.Run(() =>
            {
                GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
                using var me = System.Diagnostics.Process.GetCurrentProcess();
                Native.NativeMethods.SetProcessWorkingSetSize(me.Handle, new IntPtr(-1), new IntPtr(-1));
            });
        };
        _trim.Start();
    }

    // ===================== Fenêtre =====================

    private void ShowMain(string? page = null)
    {
        if (_main == null) return;
        if (!_main.IsVisible) _main.Show();
        if (_main.WindowState == WindowState.Minimized) _main.WindowState = WindowState.Normal;
        _main.Activate();
        _main.Topmost = true; _main.Topmost = false; // amène la fenêtre devant
        if (page != null) _main.ShowPage(page);
        // Première ouverture après une mise à jour : les nouveautés, une seule fois.
        var main = _main;
        Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => WhatsNew.ShowIfNeeded(_s.Settings, main, () => VersionsWindow.Show(_s, main)));
    }

    private void ToggleMain()
    {
        if (_main == null) return;
        if (_main.IsVisible && _main.IsActive) _main.Hide(); else ShowMain();
    }

    /// <summary>« --show » seul donne "", « --show settings » donne "settings", absent donne null.</summary>
    internal static string? ShowArgument(string[] args)
    {
        int i = Array.IndexOf(args, "--show");
        if (i < 0) return null;
        return i + 1 < args.Length && !args[i + 1].StartsWith("--") ? args[i + 1] : "";
    }

    /// <summary>
    /// Relance le même exe (il hérite des mêmes droits et des mêmes variables), puis quitte proprement.
    /// La nouvelle instance attend la fin de celle-ci (--wait-pid) avant de prendre le verrou d'instance unique.
    /// </summary>
    private void Restart()
    {
        string? exe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe)) return;
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, $"--wait-pid {Environment.ProcessId} --show settings") { UseShellExecute = false });
        }
        catch (Exception ex)
        {
            ActionLog.Write("Redémarrage impossible", "Terminus", Environment.ProcessId, ex.Message);
            MessageWindow.Show(Loc.T("app.name"), Loc.T("failed.heading"), ex.Message);
            return;
        }
        ActionLog.Write("Redémarrage", "Terminus", Environment.ProcessId, "OK");
        Quit();
    }

    private void AnnounceUpdate()
    {
        var v = UpdateChecker.Available;
        if (v == null || v <= Updater.Current || _tray == null || _s.Settings.AnnouncedUpdate == v.ToString()) return;
        _s.Settings.AnnouncedUpdate = v.ToString();
        _s.Settings.Save();
        ActionLog.Write("Update announced", "Terminus", Environment.ProcessId, v.ToString() + (_suffix.Length > 0 ? " (test instance: no bubble)" : ""));
        if (_suffix.Length > 0) return;   // a test instance never shows a notification on the user's screen
        _tray.NotifyInfo("Terminus", Loc.T("upd.badge.new", v), () => { ShowMain(); VersionsWindow.Show(_s, _main); });
    }

    private void Quit()
    {
        if (_s.Exiting) return;
        _s.Exiting = true;
        try { _startupWatch?.Dispose(); } catch { }
        try { _s.Hook.Dispose(); } catch { }
        try { _s.Hotkey.Dispose(); } catch { }
        try { _tray?.Dispose(); } catch { }
        try { _s.Procs.Dispose(); } catch { }
        try { _s.History?.Dispose(); } catch { }
        try { _mutex?.ReleaseMutex(); } catch { }
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        base.OnExit(e);
        Environment.Exit(0); // termine aussi les threads restants
    }

    // ===================== Données (thread de collecte) =====================

    private void OnSnapshot(SystemSnapshot snap)
    {
        _rules.Process(snap);
        _s.Alerts.Process(snap);
        _s.History?.Offer(snap);

        if ((DateTime.Now - _lastTray).TotalSeconds >= 1)
        {
            _lastTray = DateTime.Now;
            Dispatcher.BeginInvoke(DispatcherPriority.Background, () => _tray?.UpdateTooltip(snap));
        }

        // Fenêtre visible : on met à jour l'interface, sans empiler les mises à jour si elle est occupée.
        if (_windowVisible && Interlocked.Exchange(ref _uiPending, 1) == 0)
            Dispatcher.BeginInvoke(DispatcherPriority.Background, () => { _uiPending = 0; _s.Vm.OnSnapshot(snap); });
    }

    // ===================== Clic droit global =====================

    /// <summary>Appelé sur un thread de travail (jamais dans le callback du hook).</summary>
    private void OnHookTriggered(int x, int y)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        string outcome = "?";
        string where = "";
        try
        {
            var hit = WindowService.HitTest(x, y);
            where = $"{hit.Kind} pid {hit.Pid} {WindowService.GetClass(hit.Window)}";
            System.Collections.Generic.List<ProcessSample> targets = new();
            IntPtr window = hit.Kind == WindowService.HitKind.Application ? hit.Window : IntPtr.Zero;

            switch (hit.Kind)
            {
                case WindowService.HitKind.Application:
                    var sample = _s.Procs.Probe(hit.Pid);
                    if (sample != null) targets.Add(sample);
                    break;
                case WindowService.HitKind.Taskbar:
                    var all = _s.Procs.Last?.Processes ?? new System.Collections.Generic.List<ProcessSample>();
                    targets = TaskbarInspector.Resolve(x, y, all, pid => _s.Procs.Probe(pid));
                    if (targets.Count == 0)
                    {
                        bool notRunning = TaskbarInspector.LastWasNotRunning;
                        outcome = (notRunning ? "application non ouverte" : "bouton non identifié") + " (" + TaskbarInspector.LastDiagnosis + ")";
                        Dispatcher.BeginInvoke(() => _tray?.Notify(Loc.T("app.name"), Loc.T(notRunning ? "taskbar.notrunning" : "taskbar.unknown")));
                        return;
                    }
                    break;
                default:
                    outcome = "rien à cet endroit";
                    return; // bureau ou rien : on ne fait rien
            }
            if (targets.Count == 0)
            {
                outcome = "processus introuvable";
                Dispatcher.BeginInvoke(() => _tray?.Notify(Loc.T("app.name"), Loc.T("hook.nothing")));
                return;
            }

            // Précharge nom lisible et icône sur ce thread de travail (le menu les lit ensuite dans le cache).
            var first = targets[0];
            if (!string.IsNullOrEmpty(first.Path))
            {
                try { FileMetadata.GetNow(first.Path); IconCache.GetNow(first.Path); } catch { }
            }

            outcome = "menu : " + string.Join(", ", targets.Select(t => t.Name + "#" + t.Pid).Take(4));
            Dispatcher.BeginInvoke(() =>
            {
                try
                {
                    var menu = _s.Menus.Build(targets, window);
                    MenuHost.ShowAt(menu, x, y, hit.Kind == WindowService.HitKind.Taskbar ? hit.Window : IntPtr.Zero);
                }
                catch (Exception ex) { HookTrace.Write("menu : " + ex.GetType().Name + " " + ex.Message); }
            });
        }
        catch (Exception ex)
        {
            outcome = "erreur " + ex.GetType().Name + " " + ex.Message;
            Dispatcher.BeginInvoke(() => _tray?.Notify(Loc.T("app.name"), Loc.T("hook.nothing")));
        }
        finally
        {
            HookTrace.Write($"clic ({x},{y}) | {where} | {outcome} | {clock.ElapsedMilliseconds} ms");
        }
    }

    /// <summary>"Switch off" in the notification about a new startup program.</summary>
    private void OnToastStartupOff(string key)
    {
        var app = StartupManager.GetAll(_s.Settings.StartupServicesOff).FirstOrDefault(a => a.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
        string? error = app == null ? "?" : StartupManager.SetEnabled(app, false);
        ActionLog.Write("Démarrage désactivé", app?.Name ?? key, 0, error ?? "OK");
        // Needs administrator rights, or gone: the page explains and offers what is possible.
        if (error != null) Dispatcher.BeginInvoke(() => ShowMain("startup"));
        else if (app!.ServiceName.Length > 0)
            Dispatcher.BeginInvoke(() => { if (!_s.Settings.StartupServicesOff.Contains(app.ServiceName)) _s.Settings.StartupServicesOff.Add(app.ServiceName); _s.Settings.Save(); });
    }

    private void OnToastClose(int pid, string name, long startTicks)
    {
        Dispatcher.BeginInvoke(async () =>
        {
            var sample = _s.Procs.Probe(pid);
            // On ne ferme que si c'est toujours le même processus (PID non réutilisé).
            if (sample != null && sample.StartTimeUtc.Ticks == startTicks && sample.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                await _s.Actions.CloseAsync(new[] { sample });
        });
    }
}

