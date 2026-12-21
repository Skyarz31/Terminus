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
    public string Theme { get; set; } = "auto";      // auto (système) | light | dark
    public string Palette { get; set; } = "vice";    // vice (bleu et rose, défaut) | classic (bleu)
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
    public double AlertCpuPercent { get; set; } = 90;
    public int AlertSeconds { get; set; } = 30;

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

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var loaded = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), Json) ?? new AppSettings();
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
        catch { /* fichier corrompu : on repart des valeurs par défaut */ }
        // Première utilisation : les nouveautés sont déjà dans les valeurs par défaut, aucune migration à faire plus tard.
        return new AppSettings
        {
            HistoryDefault30Done = true, GpuColumnDone = true, SystemSectionDone = true,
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
