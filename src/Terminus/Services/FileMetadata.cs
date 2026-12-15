using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using Terminus.Native;

namespace Terminus.Services;

public enum SignatureState { Unknown, Valid, Invalid, Unsigned }

/// <summary>Informations sur un fichier exécutable, calculées en arrière-plan puis mises en cache.</summary>
public sealed record FileInfoData(string Description, string Company, string Product, SignatureState Signature, string Publisher);

public static class FileMetadata
{
    private static readonly ConcurrentDictionary<string, FileInfoData> Cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, bool> Pending = new(StringComparer.OrdinalIgnoreCase);
    private static readonly BlockingQueueWorker Worker = new();

    /// <summary>Levé (sur un thread de fond) quand les infos d'un chemin viennent d'être calculées.</summary>
    public static event Action<string>? Loaded;

    private static readonly FileInfoData Empty = new("", "", "", SignatureState.Unknown, "");

    /// <summary>Retourne les infos en cache, ou des valeurs vides en lançant le calcul en arrière-plan.</summary>
    public static FileInfoData Get(string path)
    {
        if (string.IsNullOrEmpty(path)) return Empty;
        if (Cache.TryGetValue(path, out var data)) return data;
        if (Pending.TryAdd(path, true)) Worker.Enqueue(() => Compute(path));
        return Empty;
    }

    /// <summary>Version synchrone (fenêtre « Infos du processus »).</summary>
    public static FileInfoData GetNow(string path)
    {
        if (string.IsNullOrEmpty(path)) return Empty;
        if (Cache.TryGetValue(path, out var data)) return data;
        return Compute(path);
    }

    private static FileInfoData Compute(string path)
    {
        string description = "", company = "", product = "";
        try
        {
            var vi = FileVersionInfo.GetVersionInfo(path);
            // Certains éditeurs écrivent des entités HTML (&apos;) dans la description du fichier.
            description = System.Net.WebUtility.HtmlDecode(vi.FileDescription ?? "");
            company = vi.CompanyName ?? "";
            product = vi.ProductName ?? "";
        }
        catch { }

        var (state, publisher) = SignatureChecker.Check(path);
        var data = new FileInfoData(description.Trim(), company.Trim(), product.Trim(), state, publisher);
        Cache[path] = data;
        Pending.TryRemove(path, out _);
        Loaded?.Invoke(path);
        return data;
    }

    /// <summary>File d'attente à un seul thread, à priorité basse : n'alourdit jamais l'interface.</summary>
    private sealed class BlockingQueueWorker
    {
        private readonly BlockingCollectionLite _queue = new();
        public BlockingQueueWorker()
        {
            var t = new Thread(Run) { IsBackground = true, Name = "Terminus.FileMetadata", Priority = ThreadPriority.BelowNormal };
            t.Start();
        }
        public void Enqueue(Action a) => _queue.Add(a);
        private void Run()
        {
            while (true)
            {
                var a = _queue.Take();
                try { a(); } catch { }
            }
        }
    }

    private sealed class BlockingCollectionLite
    {
        private readonly System.Collections.Concurrent.BlockingCollection<Action> _c = new();
        public void Add(Action a) => _c.Add(a);
        public Action Take() => _c.Take();
    }
}

/// <summary>Icônes d'exécutables, chargées en arrière-plan et mises en cache (images figées, utilisables partout).</summary>
public static class IconCache
{
    private static readonly ConcurrentDictionary<string, BitmapSource?> Cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, bool> Pending = new(StringComparer.OrdinalIgnoreCase);

    public static event Action<string>? Loaded;

    /// <summary>Icône en cache, ou null pendant son chargement.</summary>
    public static BitmapSource? Get(string path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        if (Cache.TryGetValue(path, out var icon)) return icon;
        if (Pending.TryAdd(path, true))
            ThreadPool.QueueUserWorkItem(state =>
            {
                var img = Load(path);
                Cache[path] = img;
                Pending.TryRemove(path, out _);
                Loaded?.Invoke(path);
            });
        return null;
    }

    public static BitmapSource? GetNow(string path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        return Cache.GetOrAdd(path, p => Load(p));
    }

    private static BitmapSource? Load(string path)
    {
        try
        {
            var info = new NativeMethods.SHFILEINFO();
            NativeMethods.SHGetFileInfo(path, 0, ref info, (uint)Marshal.SizeOf<NativeMethods.SHFILEINFO>(),
                NativeMethods.SHGFI_ICON | NativeMethods.SHGFI_LARGEICON);
            if (info.hIcon == IntPtr.Zero) return null;
            try
            {
                var src = Imaging.CreateBitmapSourceFromHIcon(info.hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                src.Freeze();
                return src;
            }
            finally { NativeMethods.DestroyIcon(info.hIcon); }
        }
        catch { return null; }
    }
}

/// <summary>Vérification de signature numérique (WinVerifyTrust), signature intégrée puis catalogue Windows.</summary>
public static class SignatureChecker
{
    private static readonly Guid GenericVerifyV2 = new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");

    private const uint TRUST_E_NOSIGNATURE = 0x800B0100;
    private const uint TRUST_E_PROVIDER_UNKNOWN = 0x800B0001;
    private const uint TRUST_E_SUBJECT_FORM_UNKNOWN = 0x800B0003;
    private const uint TRUST_E_SUBJECT_NOT_TRUSTED = 0x800B0004;

    [StructLayout(LayoutKind.Sequential)]
    private struct WINTRUST_FILE_INFO
    {
        public uint cbStruct;
        public IntPtr pcwszFilePath;
        public IntPtr hFile;
        public IntPtr pgKnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WINTRUST_CATALOG_INFO
    {
        public uint cbStruct;
        public uint dwCatalogVersion;
        public IntPtr pcwszCatalogFilePath;
        public IntPtr pcwszMemberTag;
        public IntPtr pcwszMemberFilePath;
        public IntPtr hMemberFile;
        public IntPtr pbCalculatedFileHash;
        public uint cbCalculatedFileHash;
        public IntPtr pcCatalogContext;
        public IntPtr hCatAdmin;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WINTRUST_DATA
    {
        public uint cbStruct;
        public IntPtr pPolicyCallbackData;
        public IntPtr pSIPClientData;
        public uint dwUIChoice;
        public uint fdwRevocationChecks;
        public uint dwUnionChoice;
        public IntPtr pInfo;
        public uint dwStateAction;
        public IntPtr hWVTStateData;
        public IntPtr pwszURLReference;
        public uint dwProvFlags;
        public uint dwUIContext;
        public IntPtr pSignatureSettings;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct CATALOG_INFO
    {
        public uint cbStruct;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string wszCatalogFile;
    }

    [DllImport("wintrust.dll", CharSet = CharSet.Unicode)]
    private static extern uint WinVerifyTrust(IntPtr hwnd, ref Guid action, ref WINTRUST_DATA data);
    [DllImport("wintrust.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CryptCATAdminAcquireContext2(out IntPtr hCatAdmin, IntPtr subsystem, string? hashAlgorithm, IntPtr policy, uint flags);
    [DllImport("wintrust.dll", SetLastError = true)]
    private static extern bool CryptCATAdminCalcHashFromFileHandle2(IntPtr hCatAdmin, IntPtr hFile, ref uint cbHash, byte[]? hash, uint flags);
    [DllImport("wintrust.dll", SetLastError = true)]
    private static extern IntPtr CryptCATAdminEnumCatalogFromHash(IntPtr hCatAdmin, byte[] hash, uint cbHash, uint flags, ref IntPtr prev);
    [DllImport("wintrust.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CryptCATCatalogInfoFromContext(IntPtr hCatInfo, ref CATALOG_INFO info, uint flags);
    [DllImport("wintrust.dll")]
    private static extern bool CryptCATAdminReleaseCatalogContext(IntPtr hCatAdmin, IntPtr hCatInfo, uint flags);
    [DllImport("wintrust.dll")]
    private static extern bool CryptCATAdminReleaseContext(IntPtr hCatAdmin, uint flags);

    // Pas d'accès réseau : on ne vérifie pas la révocation et on n'interroge que le cache.
    private const uint WTD_REVOKE_NONE = 0;
    private const uint WTD_CACHE_ONLY_URL_RETRIEVAL = 0x1000;
    private const uint WTD_REVOCATION_CHECK_NONE = 0x10;

    public static (SignatureState State, string Publisher) Check(string path)
    {
        try
        {
            uint r = VerifyFile(path);
            if (r == 0) return (SignatureState.Valid, PublisherOf(path));

            if (r == TRUST_E_NOSIGNATURE || r == TRUST_E_PROVIDER_UNKNOWN || r == TRUST_E_SUBJECT_FORM_UNKNOWN)
            {
                // Beaucoup de fichiers Windows sont signés via un catalogue, pas dans le fichier lui-même.
                string? catalog = VerifyCatalog(path, out uint cr);
                if (catalog != null && cr == 0) return (SignatureState.Valid, PublisherOf(catalog));
                return (SignatureState.Unsigned, "");
            }
            return (SignatureState.Invalid, PublisherOf(path));
        }
        catch { return (SignatureState.Unknown, ""); }
    }

    private static uint VerifyFile(string path)
    {
        IntPtr pPath = Marshal.StringToHGlobalUni(path);
        IntPtr pFile = IntPtr.Zero;
        try
        {
            var file = new WINTRUST_FILE_INFO { cbStruct = (uint)Marshal.SizeOf<WINTRUST_FILE_INFO>(), pcwszFilePath = pPath };
            pFile = Marshal.AllocHGlobal(Marshal.SizeOf<WINTRUST_FILE_INFO>());
            Marshal.StructureToPtr(file, pFile, false);
            var data = new WINTRUST_DATA
            {
                cbStruct = (uint)Marshal.SizeOf<WINTRUST_DATA>(),
                dwUIChoice = 2, // WTD_UI_NONE
                fdwRevocationChecks = WTD_REVOKE_NONE,
                dwUnionChoice = 1, // WTD_CHOICE_FILE
                pInfo = pFile,
                dwProvFlags = WTD_CACHE_ONLY_URL_RETRIEVAL | WTD_REVOCATION_CHECK_NONE,
            };
            Guid action = GenericVerifyV2;
            return WinVerifyTrust(new IntPtr(-1), ref action, ref data);
        }
        finally
        {
            Marshal.FreeHGlobal(pPath);
            if (pFile != IntPtr.Zero) Marshal.FreeHGlobal(pFile);
        }
    }

    /// <summary>Cherche le catalogue Windows qui signe ce fichier. Retourne son chemin et le résultat de vérification.</summary>
    private static string? VerifyCatalog(string path, out uint result)
    {
        result = TRUST_E_NOSIGNATURE;
        foreach (string? alg in new string?[] { "SHA256", null })
        {
            if (!CryptCATAdminAcquireContext2(out IntPtr admin, IntPtr.Zero, alg, IntPtr.Zero, 0)) continue;
            try
            {
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                uint cb = 0;
                CryptCATAdminCalcHashFromFileHandle2(admin, fs.SafeFileHandle.DangerousGetHandle(), ref cb, null, 0);
                if (cb == 0) continue;
                var hash = new byte[cb];
                if (!CryptCATAdminCalcHashFromFileHandle2(admin, fs.SafeFileHandle.DangerousGetHandle(), ref cb, hash, 0)) continue;

                IntPtr prev = IntPtr.Zero;
                IntPtr cat = CryptCATAdminEnumCatalogFromHash(admin, hash, cb, 0, ref prev);
                if (cat == IntPtr.Zero) continue;

                var info = new CATALOG_INFO { cbStruct = (uint)Marshal.SizeOf<CATALOG_INFO>() };
                bool ok = CryptCATCatalogInfoFromContext(cat, ref info, 0);
                CryptCATAdminReleaseCatalogContext(admin, cat, 0);
                if (!ok) continue;

                result = VerifyAgainstCatalog(path, info.wszCatalogFile, hash);
                return info.wszCatalogFile;
            }
            catch { }
            finally { CryptCATAdminReleaseContext(admin, 0); }
        }
        return null;
    }

    private static uint VerifyAgainstCatalog(string filePath, string catalogPath, byte[] hash)
    {
        string tag = Convert.ToHexString(hash);
        IntPtr pCat = Marshal.StringToHGlobalUni(catalogPath);
        IntPtr pTag = Marshal.StringToHGlobalUni(tag);
        IntPtr pFileName = Marshal.StringToHGlobalUni(filePath);
        IntPtr pHash = Marshal.AllocHGlobal(hash.Length);
        IntPtr pInfo = IntPtr.Zero;
        try
        {
            Marshal.Copy(hash, 0, pHash, hash.Length);
            var cat = new WINTRUST_CATALOG_INFO
            {
                cbStruct = (uint)Marshal.SizeOf<WINTRUST_CATALOG_INFO>(),
                pcwszCatalogFilePath = pCat,
                pcwszMemberTag = pTag,
                pcwszMemberFilePath = pFileName,
                pbCalculatedFileHash = pHash,
                cbCalculatedFileHash = (uint)hash.Length,
            };
            pInfo = Marshal.AllocHGlobal(Marshal.SizeOf<WINTRUST_CATALOG_INFO>());
            Marshal.StructureToPtr(cat, pInfo, false);
            var data = new WINTRUST_DATA
            {
                cbStruct = (uint)Marshal.SizeOf<WINTRUST_DATA>(),
                dwUIChoice = 2,
                dwUnionChoice = 2, // WTD_CHOICE_CATALOG
                pInfo = pInfo,
                dwProvFlags = WTD_CACHE_ONLY_URL_RETRIEVAL | WTD_REVOCATION_CHECK_NONE,
            };
            Guid action = GenericVerifyV2;
            return WinVerifyTrust(new IntPtr(-1), ref action, ref data);
        }
        finally
        {
            Marshal.FreeHGlobal(pCat); Marshal.FreeHGlobal(pTag); Marshal.FreeHGlobal(pFileName); Marshal.FreeHGlobal(pHash);
            if (pInfo != IntPtr.Zero) Marshal.FreeHGlobal(pInfo);
        }
    }

    /// <summary>Nom de l'éditeur lu dans le certificat de signature (fichier ou catalogue).</summary>
    private static string PublisherOf(string signedFile)
    {
        try
        {
            using var cert = new X509Certificate2(X509Certificate.CreateFromSignedFile(signedFile));
            return cert.GetNameInfo(X509NameType.SimpleName, false);
        }
        catch { return ""; }
    }
}
