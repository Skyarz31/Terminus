using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Terminus.Services;

/// <summary>Une version publiée de Terminus (versions stables uniquement : brouillons et préversions sont ignorés).</summary>
public sealed record ReleaseInfo(Version Version, string Tag, string Name, DateTime Published, string Body, string HtmlUrl,
    string? AssetUrl, long AssetSize, string? AssetDigest, string? ChecksumsUrl, string? NotesUrl)
{
    public bool HasAsset => AssetUrl != null && AssetSize > 0;
}

/// <summary>
/// Cherche les nouvelles versions et installe n'importe laquelle, les anciennes comprises (retour en arrière).
/// Règles de sécurité : versions stables du dépôt de Terminus uniquement ; toute adresse doit être en https chez GitHub ;
/// le fichier téléchargé doit avoir la taille et le SHA-256 publiés et annoncer la bonne version avant de remplacer quoi que ce soit ;
/// l'ancien exe est gardé sous Terminus.exe.old jusqu'au démarrage suivant. Aucune élévation de droits, jamais.
/// </summary>
public sealed class Updater
{
    public const string Repo = "Skyarz31/Terminus";
    public const string AssetName = "Terminus.exe";
    public const long MaxApiResponse = 4 * 1024 * 1024;
    public const long MaxNotes = 256 * 1024;
    private static readonly Regex TagRx = new(@"^v?(\d+)\.(\d+)\.(\d+)$", RegexOptions.Compiled);

    private readonly HttpClient _http;
    private readonly string _apiUrl;

    public Updater(HttpMessageHandler? handler = null, string? apiUrl = null)
    {
        _http = handler == null ? new HttpClient() : new HttpClient(handler, disposeHandler: false);
        _http.Timeout = TimeSpan.FromSeconds(30);
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("Terminus/" + Current);   // aucun identifiant de machine ni d'utilisateur
        _http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        _http.DefaultRequestHeaders.Add("X-GitHub-Api-Version", "2022-11-28");
        _apiUrl = apiUrl ?? $"https://api.github.com/repos/{Repo}/releases?per_page=100";
    }

    /// <summary>La version qui tourne (version d'information de l'assembly, sans les métadonnées de build).</summary>
    public static Version Current
    {
        get
        {
            string v = typeof(Updater).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
                .Cast<System.Reflection.AssemblyInformationalVersionAttribute>().FirstOrDefault()?.InformationalVersion ?? "0.0.0";
            int plus = v.IndexOf('+'); if (plus >= 0) v = v.Substring(0, plus);
            return Version.TryParse(v, out var r) ? r : new Version(0, 0, 0);
        }
    }

    public static bool IsAllowedUrl(Uri u) =>
        u.Scheme == Uri.UriSchemeHttps && (u.Host is "github.com" or "api.github.com" || u.Host.EndsWith(".githubusercontent.com") || u.Host.EndsWith(".github.com"));

    // ------------------------------------------------------------------------------------------------ versions

    public async Task<List<ReleaseInfo>> ListReleasesAsync(CancellationToken ct = default)
    {
        string? sample = null;
#if DEBUG
        // Captures d'écran et tests (build Debug uniquement) : un fichier JSON local au format de l'API GitHub.
        sample = Environment.GetEnvironmentVariable("TERMINUS_SAMPLE_RELEASES");
#endif
        string json = sample != null && File.Exists(sample) ? await File.ReadAllTextAsync(sample, ct) : await GetStringAsync(_apiUrl, MaxApiResponse, ct);
        var list = ParseReleases(json, AssetName);
        list.RemoveAll(UpdateChecker.IsOldNumbering);
        return list;
    }

    /// <summary>Versions stables à étiquette de version, la plus récente d'abord. Une version sans le fichier attendu est gardée (affichée comme indisponible).</summary>
    public static List<ReleaseInfo> ParseReleases(string json, string assetName)
    {
        var list = new List<ReleaseInfo>();
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) throw new InvalidDataException(Loc.T("upd.err.http", "?"));
        foreach (var r in doc.RootElement.EnumerateArray())
        {
            if (r.TryGetProperty("draft", out var d) && d.GetBoolean()) continue;
            if (r.TryGetProperty("prerelease", out var p) && p.GetBoolean()) continue;
            string tag = Str(r, "tag_name");
            var m = TagRx.Match(tag);
            if (!m.Success) continue;
            var version = new Version(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value));
            string? url = null, digest = null, sums = null, notes = null; long size = 0;
            if (r.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
                foreach (var a in assets.EnumerateArray())
                {
                    string name = Str(a, "name"), dl = Str(a, "browser_download_url");
                    if (dl.Length == 0 || !Uri.TryCreate(dl, UriKind.Absolute, out var u) || !IsAllowedUrl(u)) continue;
                    if (name.Equals(assetName, StringComparison.OrdinalIgnoreCase))
                    {
                        url = dl; size = a.TryGetProperty("size", out var sz) ? sz.GetInt64() : 0;
                        string dg = Str(a, "digest");
                        if (dg.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)) digest = dg.Substring(7).ToLowerInvariant();
                    }
                    else if (name.Equals("SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase)) sums = dl;
                    else if (name.Equals("release-notes.json", StringComparison.OrdinalIgnoreCase)) notes = dl;
                }
            DateTime.TryParse(Str(r, "published_at"), System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var when);
            list.Add(new ReleaseInfo(version, tag, Str(r, "name"), when.ToLocalTime(), Str(r, "body"), Str(r, "html_url"), url, size, digest, sums, notes));
        }
        list.Sort((a, b) => b.Version.CompareTo(a.Version));
        return list;
    }

    private static string Str(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    // ------------------------------------------------------------------------------------------------ notes

    /// <summary>
    /// Notes de version dans <paramref name="lang"/>. Chaque version publie un fichier <c>release-notes.json</c> ({"en": "...", "fr": "..."}) ;
    /// sans lui, ou sans cette langue, le texte anglais de la version est utilisé.
    /// </summary>
    public async Task<string> NotesAsync(ReleaseInfo r, string lang, CancellationToken ct = default)
    {
        if (r.NotesUrl != null && lang != "en")
        {
            try
            {
                string json = await GetStringAsync(r.NotesUrl, MaxNotes, ct);
                var dict = JsonSerializer.Deserialize<Dictionary<string, string>>(json);
                if (dict != null && dict.TryGetValue(lang, out var t) && t.Trim().Length > 0) return t;
            }
            catch (OperationCanceledException) { throw; }
            catch { /* repli sur l'anglais */ }
        }
        return r.Body;
    }

    // ------------------------------------------------------------------------------------------------ téléchargement

    /// <summary>
    /// Télécharge l'exe de <paramref name="r"/> à côté de <paramref name="targetExe"/> et le vérifie (taille, SHA-256, version).
    /// Retourne le chemin du fichier vérifié. Lève <see cref="InvalidDataException"/> avec un message lisible au moindre écart.
    /// </summary>
    public async Task<string> DownloadAsync(ReleaseInfo r, string targetExe, IProgress<(long Done, long Total)>? progress, CancellationToken ct)
    {
        if (!r.HasAsset) throw new InvalidDataException(Loc.T("upd.err.nofile"));
        string expected = r.AssetDigest ?? await ChecksumFromSumsAsync(r, ct)
            ?? throw new InvalidDataException(Loc.T("upd.err.nosum"));

        string tmp = targetExe + ".download";
        try { File.Delete(tmp); } catch { }
        using var resp = await _http.GetAsync(r.AssetUrl!, HttpCompletionOption.ResponseHeadersRead, ct);
        EnsureOk(resp);
        if (resp.RequestMessage?.RequestUri is { } final && !IsAllowedUrl(final)) throw new InvalidDataException(Loc.T("upd.err.host"));
        long total = resp.Content.Headers.ContentLength ?? r.AssetSize;
        if (total != r.AssetSize) throw new InvalidDataException(Loc.T("upd.err.size"));

        using var sha = SHA256.Create();
        try
        {
            await using (var src = await resp.Content.ReadAsStreamAsync(ct))
            await using (var dst = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, FileOptions.Asynchronous))
            {
                var buf = new byte[1 << 16];
                long done = 0; int n;
                while ((n = await src.ReadAsync(buf, ct)) > 0)
                {
                    done += n;
                    if (done > r.AssetSize) throw new InvalidDataException(Loc.T("upd.err.size"));
                    sha.TransformBlock(buf, 0, n, null, 0);
                    await dst.WriteAsync(buf.AsMemory(0, n), ct);
                    progress?.Report((done, total));
                }
                sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
                if (done != r.AssetSize) throw new InvalidDataException(Loc.T("upd.err.size"));
            }
            string actual = Convert.ToHexString(sha.Hash!).ToLowerInvariant();
            if (!actual.Equals(expected, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException(Loc.T("upd.err.hash"));
            VerifyExecutable(tmp, r.Version);
            return tmp;
        }
        catch { try { File.Delete(tmp); } catch { } throw; }
    }

    private async Task<string?> ChecksumFromSumsAsync(ReleaseInfo r, CancellationToken ct)
    {
        if (r.ChecksumsUrl == null) return null;
        string text = await GetStringAsync(r.ChecksumsUrl, 64 * 1024, ct);
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.Trim().Split(new[] { ' ', '\t', '*' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2 && parts[^1].Equals(AssetName, StringComparison.OrdinalIgnoreCase) && parts[0].Length == 64) return parts[0].ToLowerInvariant();
        }
        return null;
    }

    /// <summary>Un exécutable Windows dont la version de produit est celle annoncée. Refuse tout le reste.</summary>
    public static void VerifyExecutable(string path, Version expected)
    {
        using (var fs = File.OpenRead(path))
        {
            int a = fs.ReadByte(), b = fs.ReadByte();
            if (a != 'M' || b != 'Z') throw new InvalidDataException(Loc.T("upd.err.notexe"));
        }
        string? pv = FileVersionInfo.GetVersionInfo(path).ProductVersion;
        if (pv == null || !pv.StartsWith(expected.ToString(), StringComparison.Ordinal)) throw new InvalidDataException(Loc.T("upd.err.version", pv ?? "?"));
    }

    // ------------------------------------------------------------------------------------------------ installation

    /// <summary>Vrai quand Terminus peut remplacer son propre exe (le dossier est modifiable par l'utilisateur courant).</summary>
    public static bool CanWriteNextTo(string exePath)
    {
        try
        {
            string probe = exePath + ".probe";
            File.WriteAllText(probe, "");
            File.Delete(probe);
            return true;
        }
        catch { return false; }
    }

    /// <summary>
    /// Met en place le fichier vérifié : l'exe qui tourne est renommé en <c>.old</c> (Windows autorise de renommer un programme en cours),
    /// le nouveau prend son nom. Si la deuxième étape échoue, la première est annulée.
    /// </summary>
    public static void Install(string verifiedFile, string exePath)
    {
        string old = exePath + ".old";
        try { if (File.Exists(old)) File.Delete(old); } catch { }
        File.Move(exePath, old);
        try { File.Move(verifiedFile, exePath); }
        catch { try { File.Move(old, exePath); } catch { } throw; }
    }

    /// <summary>Supprime l'ancien exe laissé par une mise à jour, une fois le nouveau démarré.</summary>
    public static void CleanupOld(string exePath)
    {
        try { string old = exePath + ".old"; if (File.Exists(old)) File.Delete(old); } catch { }
        try { string part = exePath + ".download"; if (File.Exists(part)) File.Delete(part); } catch { }
    }

    /// <summary>Lance le nouvel exe, qui attend la fin de ce processus avant de prendre le verrou d'instance unique.</summary>
    public static void Relaunch(string exePath)
    {
        Process.Start(new ProcessStartInfo(exePath, $"--wait-pid {Environment.ProcessId} --updated") { UseShellExecute = false });
    }

    // ------------------------------------------------------------------------------------------------ réseau

    private async Task<string> GetStringAsync(string url, long max, CancellationToken ct)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || !IsAllowedUrl(u)) throw new InvalidDataException(Loc.T("upd.err.host"));
        using var resp = await _http.GetAsync(u, HttpCompletionOption.ResponseHeadersRead, ct);
        EnsureOk(resp);
        if (resp.Content.Headers.ContentLength > max) throw new InvalidDataException(Loc.T("upd.err.big"));
        await using var s = await resp.Content.ReadAsStreamAsync(ct);
        using var ms = new MemoryStream();
        var buf = new byte[16 * 1024]; int n;
        while ((n = await s.ReadAsync(buf, ct)) > 0)
        {
            ms.Write(buf, 0, n);
            if (ms.Length > max) throw new InvalidDataException(Loc.T("upd.err.big"));
        }
        return System.Text.Encoding.UTF8.GetString(ms.ToArray());
    }

    private static void EnsureOk(HttpResponseMessage resp)
    {
        if (resp.IsSuccessStatusCode) return;
        if ((int)resp.StatusCode == 404) throw new InvalidDataException(Loc.T("upd.err.404"));
        if ((int)resp.StatusCode is 403 or 429) throw new InvalidDataException(Loc.T("upd.err.limit"));
        throw new InvalidDataException(Loc.T("upd.err.http", (int)resp.StatusCode));
    }
}
