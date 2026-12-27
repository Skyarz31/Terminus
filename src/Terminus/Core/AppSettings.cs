using Terminus.Services;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Terminus.Core;

[Flags]
public enum ModifierKeys2 { None = 0, Alt = 1, Ctrl = 2, Shift = 4, Win = 8 }

public enum ViewMode { ByApp, Tree, Flat }

/// <summary>Réglages de l'utilisateur, stockés en JSON dans %LocalAppData%\Terminus\settings.json.</summary>
public sealed class AppSettings
{
    // ---- Clic droit global ----
    public bool GlobalRightClickEnabled { get; set; } = true;
    public ModifierKeys2 RightClickModifiers { get; set; } = ModifierKeys2.Ctrl | ModifierKeys2.Shift;

    // ---- Raccourci global afficher/masquer ----
    public ModifierKeys2 HotkeyModifiers { get; set; } = ModifierKeys2.Ctrl | ModifierKeys2.Alt;
    /// <summary>Code de touche virtuelle Windows (27 = Échap).</summary>
    public int HotkeyVirtualKey { get; set; } = 0x1B;

    // ---- Affichage ----
    public string Theme { get; set; } = "vice";      // vice | light | dark | system
    /// <summary>Only read from the settings of older versions (vice | classic): the colours are part of the theme now.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Palette { get; set; }
    public string Language { get; set; } = Loc.Detect();  // code de langue (voir Loc.Languages) ; au premier lancement : celle de Windows
    public ViewMode View { get; set; } = ViewMode.ByApp;
    public bool SimpleMode { get; set; } = false;
    /// <summary>Affiche les détails techniques (PID, connexions, historique, services…). Désactivé par défaut.</summary>
    public bool ExpertMode { get; set; } = false;
    /// <summary>Sans mode expert, l'affichage est toujours le mode « Simple » (liste claire, bouton Fermer).</summary>
    [JsonIgnore] public bool EffectiveSimple => SimpleMode || !ExpertMode;
    public int RefreshMs { get; set; } = 1000;       // 0 = pause
    public List<string> Columns { get; set; } = new() { "cpu", "gpu", "ram", "disk", "net", "pid", "publisher" };
    public List<string> CollapsedSections { get; set; } = new();
    /// <summary>Services passés en démarrage manuel depuis la page Démarrage : on les garde affichés pour pouvoir les réactiver.</summary>
    public List<string> StartupServicesOff { get; set; } = new();

    // ---- Comportement ----
    public bool LaunchAtStartup { get; set; } = false;
    public bool FirstRunDone { get; set; } = false;
    public bool StartHidden { get; set; } = false;
    /// <summary>Where Terminus installed itself (empty: never installed, the exe runs from where the user put it).</summary>
    public string InstalledExe { get; set; } = "";
    /// <summary>The exe left under its old name by a renaming, to delete at the next start (empty: none).</summary>
    public string ReplacedExe { get; set; } = "";
    /// <summary>The exe the user chose to keep where it is: the installation is not offered again for it.</summary>
    public string InstallDeclinedFor { get; set; } = "";

    // ---- Historique ----
    public bool HistoryEnabled { get; set; } = true;
    public int HistoryRetentionDays { get; set; } = 30;
    public int HistoryMaxMegabytes { get; set; } = 200;
    /// <summary>Vrai une fois le passage de la conservation par défaut de 7 à 30 jours effectué (une seule fois).</summary>
    public bool HistoryDefault30Done { get; set; } = false;
    public bool GpuColumnDone { get; set; } = false;
    public bool SystemSectionDone { get; set; } = false;

    // ---- Mises à jour ----
    /// <summary>Chercher les nouvelles versions au démarrage (au plus toutes les 12 h, une requête anonyme vers GitHub). Rien n'est installé sans clic.</summary>
    public bool CheckUpdates { get; set; } = true;
    public long LastUpdateCheck { get; set; } = 0;
    public string KnownLatest { get; set; } = "";
    /// <summary>Newer version already announced by a notification (each new version is announced once).</summary>
    public string AnnouncedUpdate { get; set; } = "";
    /// <summary>Dernière version lancée : sert à n'afficher les nouveautés qu'une fois, après une mise à jour.</summary>
    public string LastRunVersion { get; set; } = "";

    // ---- Diagnostic ----
    /// <summary>Crée un rapport .zip (journal, réglages, historique) quand une erreur inattendue survient.</summary>
    public bool AutoReportOnError { get; set; } = true;
    /// <summary>Crée en plus un rapport par jour (les 10 derniers sont conservés).</summary>
    public bool AutoReportDaily { get; set; } = false;

    // ---- Alertes ----
    public bool AlertsEnabled { get; set; } = true;
    /// <summary>Cores kept busy by one background program (1 = one full core, 0 = the whole processor).</summary>
    public double AlertCores { get; set; } = 1;
    public int AlertSeconds { get; set; } = 120;
    /// <summary>True once the old threshold (a share of the whole processor, never reached on a modern PC) was replaced by cores.</summary>
    public bool AlertCoresDone { get; set; } = false;
    public bool MemoryAlertsEnabled { get; set; } = true;
    public double AlertMemoryPercent { get; set; } = 90;
    /// <summary>Say when a program adds itself to the Windows startup.</summary>
    public bool StartupWatch { get; set; } = true;

    // ---- Règles par programme ----
    public bool RulesEnabled { get; set; } = true;
    public List<ProgramRule> Rules { get; set; } = new();

    // ------------------------------------------------------------------

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string DataFolder { get; set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Terminus");

    /// <summary>Déclenché après chaque enregistrement réussi (sert à l'indicateur « Enregistré »).</summary>
    public static event Action? Saved;

    public static string FilePath => Path.Combine(DataFolder, "settings.json");

    /// <summary>Set when the settings file was unreadable: where the damaged copy was kept (the user is told once).</summary>
    public static string? DamagedCopy { get; private set; }

    /// <summary>Lists emptied by hand ("Rules": null) and impossible values must not break a page later on.</summary>
    internal void Repair()
    {
        Columns ??= new(); CollapsedSections ??= new(); StartupServicesOff ??= new(); Rules ??= new();
        Rules.RemoveAll(r => r == null);
        if (Palette != null) { Theme = Palette == "classic" ? Theme ?? "system" : "vice"; Palette = null; }
        if (Theme is not ("vice" or "light" or "dark")) Theme = "system";
        // The numbering restarted at 0.9.0: forget the "1.8.1 is available" of the old one.
        if (Version.TryParse(KnownLatest, out var k) && Services.UpdateChecker.IsOldNumber(k)) { KnownLatest = ""; AnnouncedUpdate = ""; LastUpdateCheck = 0; }
        Language ??= Loc.Detect();
        KnownLatest ??= ""; AnnouncedUpdate ??= ""; LastRunVersion ??= ""; InstalledExe ??= ""; ReplacedExe ??= ""; InstallDeclinedFor ??= "";
        if (RefreshMs != 0) RefreshMs = Math.Clamp(RefreshMs, 250, 60000);
        AlertSeconds = Math.Clamp(AlertSeconds, 5, 3600);
        AlertMemoryPercent = Math.Clamp(AlertMemoryPercent, 50, 99);
        HistoryRetentionDays = Math.Clamp(HistoryRetentionDays, 1, 365);
    }

    public static AppSettings Load()
    {
        DamagedCopy = null;
        try
        {
            if (File.Exists(FilePath))
            {
                var loaded = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), Json) ?? new AppSettings();
                loaded.Repair();
                if (!loaded.AlertCoresDone)
                {
                    if (loaded.AlertSeconds < 60) loaded.AlertSeconds = 120;
                    loaded.AlertCoresDone = true;
                }
                // Ancienne valeur par défaut (7 jours) : on passe à 30 jours une seule fois ; un autre choix est respecté.
                if (!loaded.HistoryDefault30Done)
                {
                    if (loaded.HistoryRetentionDays == 7) loaded.HistoryRetentionDays = 30;
                    loaded.HistoryDefault30Done = true;
                }
                // La colonne GPU est nouvelle : on l'ajoute une seule fois aux colonnes déjà choisies (elle reste retirable).
                if (!loaded.GpuColumnDone)
                {
                    int at = loaded.Columns.IndexOf("cpu");
                    if (!loaded.Columns.Contains("gpu")) loaded.Columns.Insert(at >= 0 ? at + 1 : 0, "gpu");
                    loaded.GpuColumnDone = true;
                }
                // La section « Système » est nouvelle pour tout le monde : repliée par défaut (une seule fois), un clic suffit pour la déplier.
                if (!loaded.SystemSectionDone)
                {
                    if (!loaded.CollapsedSections.Contains("win")) loaded.CollapsedSections.Add("win");
                    loaded.SystemSectionDone = true;
                }
                return loaded;
            }
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            // Unreadable file: keep a copy (it may be repaired by hand), start again from the defaults, and tell the user.
            try
            {
                string copy = Path.Combine(DataFolder, $"settings.damaged-{DateTime.Now:yyyyMMdd-HHmmss}.json");
                File.Move(FilePath, copy);
                DamagedCopy = copy;
            }
            catch { }
        }
        catch { /* fichier inaccessible : valeurs par défaut */ }
        // Première utilisation : les nouveautés sont déjà dans les valeurs par défaut, aucune migration à faire plus tard.
        return new AppSettings
        {
            HistoryDefault30Done = true, GpuColumnDone = true, SystemSectionDone = true, AlertCoresDone = true,
            CollapsedSections = new() { "win" },
        };
    }

    /// <summary>Écriture atomique : fichier temporaire puis remplacement, pour survivre à un plantage.</summary>
    public void Save()
    {
        try
        {
            Directory.CreateDirectory(DataFolder);
            string tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
            if (File.Exists(FilePath)) File.Replace(tmp, FilePath, null);
            else File.Move(tmp, FilePath);
            Saved?.Invoke();
        }
        catch { /* réglages non critiques */ }
    }
}
