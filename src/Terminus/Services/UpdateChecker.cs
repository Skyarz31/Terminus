using System;
using System.Linq;
using Terminus.Core;

namespace Terminus.Services;

/// <summary>
/// Vérification au démarrage puis toutes les heures tant que Terminus tourne (GitHub est interrogé au plus toutes les 12 h) : enregistre seulement s'il existe une version stable plus récente.
/// Rien n'est téléchargé ni installé sans le clic de l'utilisateur.
/// </summary>
public static class UpdateChecker
{
    /// <summary>Version plus récente connue (null si on est à jour ou si on ne sait pas). Lue par le badge.</summary>
    public static Version? Available { get; private set; }
    public static event Action? AvailabilityChanged;

    /// <summary>Instance de test (build Debug avec suffixe) : aucune requête réseau automatique.</summary>
    public static bool Disabled { get; set; }

    // The first releases were numbered 1.0.0 to 1.8.1, too high for a program that is not finished: the numbering restarted at 0.9.0.
    private static readonly Version OldFirst = new(1, 0, 0), OldLast = new(1, 8, 1);
    private static readonly DateTime Restart = new(2026, 12, 22, 0, 0, 0, DateTimeKind.Utc);

    public static bool IsOldNumber(Version v) => v >= OldFirst && v <= OldLast;

    /// <summary>A release of the old numbering: never offered as an update. The real 1.0.0, published later, is not one of them.</summary>
    public static bool IsOldNumbering(ReleaseInfo r) => IsOldNumber(r.Version) && r.Published != default && r.Published.ToUniversalTime() < Restart;

    public static async void CheckInBackground(AppSettings s)
    {
#if DEBUG
        // Tests only (Debug build): pretend a newer version is out, nothing is downloaded
        if (Environment.GetEnvironmentVariable("TERMINUS_FAKE_UPDATE") is { } fake && Version.TryParse(fake, out var fv)) { SetAvailable(fv); return; }
#endif
        if (!s.CheckUpdates || Disabled) return;
        if (s.KnownLatest.Length > 0 && Version.TryParse(s.KnownLatest, out var known) && known > Updater.Current) SetAvailable(known);
        if ((DateTime.UtcNow - new DateTime(Math.Clamp(s.LastUpdateCheck, DateTime.MinValue.Ticks, DateTime.MaxValue.Ticks), DateTimeKind.Utc)).TotalHours < 12) return;
        try
        {
            var list = await new Updater().ListReleasesAsync();
            Record(s, list);
        }
        catch { /* hors ligne ou limite de requêtes : nouvel essai au prochain démarrage */ }
    }

    /// <summary>Mémorise le résultat d'une vérification (automatique ou manuelle).</summary>
    public static void Record(AppSettings s, System.Collections.Generic.List<ReleaseInfo> list)
    {
        s.LastUpdateCheck = DateTime.UtcNow.Ticks;
        var latest = list.FirstOrDefault(r => r.HasAsset);
        s.KnownLatest = latest?.Version.ToString() ?? "";
        s.Save();
        SetAvailable(latest != null && latest.Version > Updater.Current ? latest.Version : null);
    }

    private static void SetAvailable(Version? v)
    {
        if (Available == v) return;
        Available = v;
        AvailabilityChanged?.Invoke();
    }
}
