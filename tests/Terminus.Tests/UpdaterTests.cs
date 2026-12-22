using System.Net;
using System.Security.Cryptography;
using System.Text;
using Terminus.Services;
using Terminus.Views;

namespace Terminus.Tests;

/// <summary>Le moteur de mise à jour : lecture des versions, liste blanche des hôtes, vérifications avant remplacement, échange des fichiers.</summary>
[TestClass]
public class UpdaterTests
{
    private const string Sums = "SHA256SUMS.txt";
    private const string Base = "https://github.com/Skyarz31/Terminus/releases/download/";

    [ClassInitialize]
    public static void Init(TestContext _) => Loc.Load("en");

    private sealed class TempDir : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "terminus-upd-" + Guid.NewGuid().ToString("N"));
        public TempDir() => Directory.CreateDirectory(Path);
        public string Combine(string name) => System.IO.Path.Combine(Path, name);
        public string Write(string name, string text) { string p = Combine(name); File.WriteAllText(p, text); return p; }
        public void Dispose() { try { Directory.Delete(Path, true); } catch { } }
    }

    private sealed class FakeHandler : HttpMessageHandler
    {
        public Dictionary<string, (HttpStatusCode Code, byte[] Body)> Routes { get; } = new();
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string url = request.RequestUri!.ToString();
            if (!Routes.TryGetValue(url, out var r)) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            return Task.FromResult(new HttpResponseMessage(r.Code) { Content = new ByteArrayContent(r.Body), RequestMessage = request });
        }
    }

    private static string Release(string tag, bool draft = false, bool pre = false, string assets = "", string body = "Notes") =>
        $"{{\"tag_name\":\"{tag}\",\"name\":\"{tag}\",\"draft\":{draft.ToString().ToLower()},\"prerelease\":{pre.ToString().ToLower()},\"published_at\":\"2027-03-01T10:00:00Z\",\"html_url\":\"https://github.com/Skyarz31/Terminus/releases/tag/{tag}\",\"body\":\"{body}\",\"assets\":[{assets}]}}";

    private static string Asset(string name, long size, string url, string? digest = null) =>
        $"{{\"name\":\"{name}\",\"size\":{size},\"browser_download_url\":\"{url}\"" + (digest != null ? $",\"digest\":\"sha256:{digest}\"" : "") + "}";

    [TestMethod]
    public void Releases_are_stable_only_sorted_newest_first()
    {
        string json = "[" + string.Join(",",
            Release("v0.2.0", assets: Asset("Terminus.exe", 100, Base + "v0.2.0/Terminus.exe")),
            Release("v0.10.0", assets: Asset("Terminus.exe", 100, Base + "v0.10.0/Terminus.exe")),
            Release("v0.9.0", pre: true), Release("v0.8.0", draft: true), Release("nightly"), Release("v0.3.0")) + "]";
        var list = Updater.ParseReleases(json, "Terminus.exe");
        CollectionAssert.AreEqual(new[] { "0.10.0", "0.3.0", "0.2.0" }, list.Select(r => r.Version.ToString()).ToArray());
        Assert.IsFalse(list[1].HasAsset);   // pas de fichier : gardée, affichée comme indisponible
        Assert.IsTrue(list[0].HasAsset);
        Assert.AreEqual(100, list[0].AssetSize);
    }

    [TestMethod]
    public void Assets_on_unknown_hosts_are_ignored_and_digest_is_read()
    {
        string json = "[" + Release("v1.0.0", assets: Asset("Terminus.exe", 10, "https://evil.example.com/Terminus.exe") + "," + Asset("Other.exe", 10, "https://github.com/x/Other.exe", "ABCD")) + "]";
        Assert.IsFalse(Updater.ParseReleases(json, "Terminus.exe")[0].HasAsset);
        var r = Updater.ParseReleases(json, "Other.exe")[0];
        Assert.IsTrue(r.HasAsset);
        Assert.AreEqual("abcd", r.AssetDigest);
    }

    [DataTestMethod]
    [DataRow("https://github.com/a/b", true)]
    [DataRow("https://api.github.com/repos/a/b/releases", true)]
    [DataRow("https://objects.githubusercontent.com/x", true)]
    [DataRow("https://release-assets.githubusercontent.com/x", true)]
    [DataRow("http://github.com/a/b", false)]
    [DataRow("https://github.com.evil.example/a", false)]
    [DataRow("https://example.com/github.com", false)]
    [DataRow("https://notgithubusercontent.com/x", false)]
    public void Host_allow_list(string url, bool ok) => Assert.AreEqual(ok, Updater.IsAllowedUrl(new Uri(url)));

    [TestMethod]
    public void Current_version_is_a_real_version() => Assert.IsTrue(Updater.Current >= new Version(0, 9, 0));

    private static (Updater Updater, ReleaseInfo Release) Setup(Func<byte[], byte[]>? tamper = null, long? sizeOverride = null, bool withDigest = true)
    {
        // La DLL de Terminus est un vrai fichier PE dont la version de produit est la version courante.
        byte[] exe = File.ReadAllBytes(typeof(Updater).Assembly.Location);
        string hash = Convert.ToHexString(SHA256.HashData(exe)).ToLowerInvariant();
        string url = Base + "v9.9.9/Terminus.exe";
        var h = new FakeHandler();
        h.Routes[url] = (HttpStatusCode.OK, tamper?.Invoke(exe) ?? exe);
        var rel = new ReleaseInfo(Updater.Current, "v" + Updater.Current, "x", DateTime.Now, "", "", url, sizeOverride ?? exe.Length,
            withDigest ? hash : null, withDigest ? null : Base + "v9.9.9/" + Sums, null);
        if (!withDigest) h.Routes[rel.ChecksumsUrl!] = (HttpStatusCode.OK, Encoding.UTF8.GetBytes($"{hash} *Terminus.exe\n{new string('0', 64)} *Other.exe\n"));
        return (new Updater(h), rel);
    }

    [TestMethod]
    public async Task A_verified_download_is_written_next_to_the_target()
    {
        using var t = new TempDir();
        var (u, rel) = Setup();
        string file = await u.DownloadAsync(rel, t.Combine("Terminus.exe"), null, default);
        Assert.IsTrue(File.Exists(file));
        Assert.AreEqual(new FileInfo(typeof(Updater).Assembly.Location).Length, new FileInfo(file).Length);
    }

    [TestMethod]
    public async Task The_checksum_can_come_from_SHA256SUMS()
    {
        using var t = new TempDir();
        var (u, rel) = Setup(withDigest: false);
        Assert.IsTrue(File.Exists(await u.DownloadAsync(rel, t.Combine("Terminus.exe"), null, default)));
    }

    [TestMethod]
    public async Task A_corrupted_download_is_refused_and_leaves_nothing_behind()
    {
        using var t = new TempDir();
        var (u, rel) = Setup(tamper: b => { var c = (byte[])b.Clone(); c[c.Length / 2] ^= 0xFF; return c; });
        await Assert.ThrowsExceptionAsync<InvalidDataException>(() => u.DownloadAsync(rel, t.Combine("Terminus.exe"), null, default));
        Assert.AreEqual(0, Directory.GetFiles(t.Path).Length);
    }

    [TestMethod]
    public async Task A_size_different_from_the_published_one_is_refused()
    {
        using var t = new TempDir();
        var (u, rel) = Setup(sizeOverride: 12345);
        await Assert.ThrowsExceptionAsync<InvalidDataException>(() => u.DownloadAsync(rel, t.Combine("Terminus.exe"), null, default));
        Assert.AreEqual(0, Directory.GetFiles(t.Path).Length);
    }

    [TestMethod]
    public async Task A_release_without_any_checksum_cannot_be_installed()
    {
        using var t = new TempDir();
        var (u, rel) = Setup();
        rel = rel with { AssetDigest = null, ChecksumsUrl = null };
        await Assert.ThrowsExceptionAsync<InvalidDataException>(() => u.DownloadAsync(rel, t.Combine("Terminus.exe"), null, default));
    }

    [TestMethod]
    public async Task A_program_reporting_another_version_is_refused()
    {
        using var t = new TempDir();
        var (u, rel) = Setup();
        rel = rel with { Version = new Version(9, 9, 9) };
        await Assert.ThrowsExceptionAsync<InvalidDataException>(() => u.DownloadAsync(rel, t.Combine("Terminus.exe"), null, default));
        Assert.AreEqual(0, Directory.GetFiles(t.Path).Length);
    }

    [TestMethod]
    public async Task A_download_redirected_to_a_foreign_host_is_refused()
    {
        using var t = new TempDir();
        var (_, rel) = Setup();
        var handler = new RedirectingHandler();
        var u = new Updater(handler);
        await Assert.ThrowsExceptionAsync<InvalidDataException>(() => u.DownloadAsync(rel, t.Combine("Terminus.exe"), null, default));
        Assert.AreEqual(0, Directory.GetFiles(t.Path).Length);
    }

    /// <summary>Répond comme si la requête avait fini sur un autre domaine (redirection suivie par HttpClient).</summary>
    private sealed class RedirectingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(new byte[10]),
                RequestMessage = new HttpRequestMessage(HttpMethod.Get, "https://evil.example.com/Terminus.exe"),
            });
    }

    [TestMethod]
    public void A_text_file_is_not_a_program()
    {
        using var t = new TempDir();
        string f = t.Write("fake.exe", "not a program");
        Assert.ThrowsException<InvalidDataException>(() => Updater.VerifyExecutable(f, Updater.Current));
    }

    [TestMethod]
    public async Task The_release_list_comes_from_the_api_and_notes_fall_back_to_English()
    {
        var h = new FakeHandler();
        string api = "https://api.github.com/repos/Skyarz31/Terminus/releases?per_page=100";
        string notesUrl = Base + "v1.0.0/release-notes.json";
        h.Routes[api] = (HttpStatusCode.OK, Encoding.UTF8.GetBytes("[" + Release("v1.0.0", assets: Asset("release-notes.json", 10, notesUrl), body: "English body") + "]"));
        h.Routes[notesUrl] = (HttpStatusCode.OK, Encoding.UTF8.GetBytes("{\"en\":\"English\",\"fr\":\"Français\"}"));
        var u = new Updater(h);
        var list = await u.ListReleasesAsync();
        Assert.AreEqual(1, list.Count);
        Assert.AreEqual("Français", await u.NotesAsync(list[0], "fr"));
        Assert.AreEqual("English body", await u.NotesAsync(list[0], "en"));
        Assert.AreEqual("English body", await u.NotesAsync(list[0], "de"));   // pas d'entrée allemande
    }

    [TestMethod]
    public async Task Rate_limits_and_missing_repositories_give_readable_errors()
    {
        var h = new FakeHandler();
        var u = new Updater(h);
        var ex = await Assert.ThrowsExceptionAsync<InvalidDataException>(() => u.ListReleasesAsync());
        StringAssert.Contains(ex.Message, "404");
        StringAssert.Contains(ex.Message, "private");
        h.Routes["https://api.github.com/repos/Skyarz31/Terminus/releases?per_page=100"] = (HttpStatusCode.Forbidden, Array.Empty<byte>());
        ex = await Assert.ThrowsExceptionAsync<InvalidDataException>(() => u.ListReleasesAsync());
        StringAssert.Contains(ex.Message, "limiting");
    }

    [TestMethod]
    public void Install_swaps_the_files_and_cleanup_removes_the_old_one()
    {
        using var t = new TempDir();
        string exe = t.Write("Terminus.exe", "old"), fresh = t.Write("Terminus.exe.download", "new");
        Updater.Install(fresh, exe);
        Assert.AreEqual("new", File.ReadAllText(exe));
        Assert.AreEqual("old", File.ReadAllText(exe + ".old"));
        Updater.CleanupOld(exe);
        Assert.IsFalse(File.Exists(exe + ".old"));
    }

    [TestMethod]
    public void Install_puts_the_old_exe_back_when_the_swap_fails()
    {
        using var t = new TempDir();
        string exe = t.Write("Terminus.exe", "old");
        Assert.ThrowsException<FileNotFoundException>(() => Updater.Install(t.Combine("missing.download"), exe));
        Assert.AreEqual("old", File.ReadAllText(exe));
    }

    [TestMethod]
    public void Writability_probe_leaves_no_trace()
    {
        using var t = new TempDir();
        Assert.IsTrue(Updater.CanWriteNextTo(t.Combine("Terminus.exe")));
        Assert.AreEqual(0, Directory.GetFiles(t.Path).Length);
        Assert.IsFalse(Updater.CanWriteNextTo(Path.Combine(t.Path, "no-such-folder", "Terminus.exe")));
    }

    [TestMethod]
    public void This_build_embeds_its_own_release_notes()
    {
        string? en = WhatsNew.EmbeddedNotes("en");
        Assert.IsNotNull(en);
        Assert.IsTrue(en.Length > 20);
        Assert.AreNotEqual(en, WhatsNew.EmbeddedNotes("fr"));
        Assert.AreEqual(en, WhatsNew.EmbeddedNotes("de"));   // pas de notes allemandes : repli sur l'anglais
    }

    [TestMethod]
    public void Update_settings_default_to_a_quiet_check()
    {
        var s = new Terminus.Core.AppSettings();
        Assert.IsTrue(s.CheckUpdates);
        Assert.AreEqual("", s.LastRunVersion);
        Assert.AreEqual("", s.KnownLatest);
    }
}
