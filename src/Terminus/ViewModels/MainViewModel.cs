using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using Terminus.Core;
using Terminus.Services;
using Terminus.Views;

namespace Terminus.ViewModels;

/// <summary>Série CPU/RAM des dernières minutes d'un processus (tampon circulaire) pour le mini-graphique.</summary>
public sealed class Series
{
    public const int Length = 300; // 5 minutes à 1 s
    private readonly double[] _cpu = new double[Length];
    private readonly double[] _ram = new double[Length];
    private int _head, _count;

    public void Add(double cpu, double ram)
    {
        _cpu[_head] = cpu; _ram[_head] = ram;
        _head = (_head + 1) % Length;
        if (_count < Length) _count++;
    }

    public (double[] Cpu, double[] Ram) ToArrays()
    {
        var c = new double[_count]; var r = new double[_count];
        int start = (_head - _count + Length) % Length;
        for (int i = 0; i < _count; i++) { c[i] = _cpu[(start + i) % Length]; r[i] = _ram[(start + i) % Length]; }
        return (c, r);
    }
}

/// <summary>
/// État de la liste des processus : transforme un SystemSnapshot en lignes (sections, groupes, arbre),
/// gère recherche, tri, expansion. Aucun accès Windows ici : tout vient du snapshot.
/// </summary>
public sealed class MainViewModel : INotifyPropertyChanged
{
    private enum Category { App, Background, Windows }

    private static readonly HashSet<string> ShellHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer", "services", "svchost", "wininit", "winlogon", "system", "smss", "csrss", "userinit", "sihost",
        "runtimebroker", "taskhostw", "dllhost", "conhost", "terminus", "terminustaskmanager",
        // They start programs on behalf of others: what they start does not belong to them.
        "wmiprvse", "applicationframehost", "shellexperiencehost", "startmenuexperiencehost", "searchhost", "openwith",
    };

    private readonly AppSettings _settings;
    private readonly AlertService _alerts;
    private readonly Dictionary<string, RowItem> _cache = new();
    private readonly HashSet<string> _expanded = new();
    private readonly Dictionary<(int, long), Series> _series = new();
    private SystemSnapshot? _snap;
    private string _search = "";

    public ObservableCollection<RowItem> Rows { get; } = new();
    /// <summary>Dernière mesure reçue (pour les capacités affichées dans l'en-tête).</summary>
    public SystemSnapshot? Snapshot => _snap;
    public string SortColumn { get; private set; } = "name";
    public bool SortDescending { get; private set; }
    public event PropertyChangedEventHandler? PropertyChanged;
    /// <summary>Levé après chaque reconstruction de la liste.</summary>
    public event Action? Rebuilt;

    public MainViewModel(AppSettings settings, AlertService alerts)
    {
        _settings = settings;
        _alerts = alerts;
    }

    private void Set<T>(ref T field, T value, [CallerMemberName] string? prop = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(prop));
    }

    // ---------------- Entrées ----------------
    public string Search
    {
        get => _search;
        set { if (_search == value) return; _search = value; Rebuild(); }
    }

    public void SetSort(string column)
    {
        if (SortColumn == column) SortDescending = !SortDescending;
        else { SortColumn = column; SortDescending = column is "cpu" or "gpu" or "ram" or "disk" or "net"; }
        Rebuild();
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SortColumn)));
    }

    public void OnSnapshot(SystemSnapshot snap)
    {
        _snap = snap;
        UpdateSeries(snap);
        Rebuild();
    }

    public void ToggleExpand(RowItem row)
    {
        if (row.Kind == RowKind.Section)
        {
            string id = row.Key["sec:".Length..];
            if (!_settings.CollapsedSections.Remove(id)) _settings.CollapsedSections.Add(id);
            _settings.Save();
        }
        else if (row.CanExpand)
        {
            if (!_expanded.Remove(row.Key)) _expanded.Add(row.Key);
        }
        Rebuild();
    }

    public void ExpandAll(bool expand)
    {
        if (_snap == null) return;
        _expanded.Clear();
        if (expand)
            foreach (var p in _snap.Processes)
            {
                _expanded.Add($"g:{p.Pid}:{p.StartTimeUtc.Ticks}");
                _expanded.Add($"p:{p.Pid}:{p.StartTimeUtc.Ticks}");
            }
        _settings.CollapsedSections.Clear();
        Rebuild();
    }

    public (double[] Cpu, double[] Ram)? GetSeries(ProcessSample p) =>
        _series.TryGetValue((p.Pid, p.StartTimeUtc.Ticks), out var s) ? s.ToArrays() : null;

    private void UpdateSeries(SystemSnapshot snap)
    {
        var alive = new HashSet<(int, long)>();
        foreach (var p in snap.Processes)
        {
            var key = (p.Pid, p.StartTimeUtc.Ticks);
            alive.Add(key);
            if (!_series.TryGetValue(key, out var s)) _series[key] = s = new Series();
            s.Add(p.Cpu, p.WorkingSet);
        }
        foreach (var k in _series.Keys.Where(k => !alive.Contains(k)).ToList()) _series.Remove(k);
    }

    // ---------------- Construction de la liste ----------------

    private sealed class Group
    {
        public ProcessSample Root = null!;
        public List<ProcessSample> Members = new();
        public Category Category;
        /// <summary>What the row shows and acts on: the whole group, or only the matches during a search.</summary>
        public List<ProcessSample> Shown = new();
    }

    /// <summary>The programs as the list groups them (a program and everything it started), whatever the current view.</summary>
    public static List<(ProcessSample Root, List<ProcessSample> Members)> AppGroups(SystemSnapshot snap)
    {
        var byPid = new Dictionary<int, ProcessSample>(snap.Processes.Count);
        foreach (var p in snap.Processes) byPid[p.Pid] = p;
        var memo = new Dictionary<int, bool>();
        bool isSystem(ProcessSample p) => memo.TryGetValue(p.Pid, out bool v) ? v : memo[p.Pid] = IsSystem(p);
        return snap.Processes.GroupBy(p => RootOf(p, byPid, isSystem).Pid)
            .Select(g => (byPid[g.Key], g.ToList())).ToList();
    }

    public void Rebuild()
    {
        var snap = _snap;
        if (snap == null) return;

        var byPid = new Dictionary<int, ProcessSample>(snap.Processes.Count);
        foreach (var p in snap.Processes) byPid[p.Pid] = p;
        var services = snap.Services.Where(s => s.Pid > 0).GroupBy(s => s.Pid).ToDictionary(g => g.Key, g => g.ToList());
        string q = _search.Trim().ToLowerInvariant();
        var ctx = new Ctx(snap, services, _alerts.AnomalousPids);
        var rows = new List<RowItem>(snap.Processes.Count + 8);
        var used = new HashSet<string>();

        if (_settings.View == ViewMode.Tree && !_settings.EffectiveSimple)
            BuildTree(snap, byPid, ctx, q, rows, used);
        else
            BuildSections(snap, byPid, ctx, q, rows, used);

        foreach (var k in _cache.Keys.Where(k => !used.Contains(k)).ToList()) _cache.Remove(k);
        Sync(Rows, rows);
        Rebuilt?.Invoke();
    }

    private sealed record Ctx(SystemSnapshot Snap, Dictionary<int, List<ServiceEntry>> Services, HashSet<int> Anomalous);

    private static bool IsValidParent(ProcessSample child, ProcessSample parent) =>
        parent.Pid != child.Pid
        && (parent.StartTimeUtc == default || child.StartTimeUtc == default || child.StartTimeUtc >= parent.StartTimeUtc);

    private static ProcessSample RootOf(ProcessSample s, Dictionary<int, ProcessSample> byPid, Func<ProcessSample, bool> isSystem)
    {
        // Terminus ne se range jamais sous le programme qui l'a lancé (navigateur, éditeur…) : fermer celui-ci ne doit pas le toucher.
        if (s.Pid == Environment.ProcessId) return s;
        for (int guard = 0; guard < 64; guard++)
        {
            if (!byPid.TryGetValue(s.ParentPid, out var parent) || !IsValidParent(s, parent)) break;
            if (ShellHosts.Contains(ProcessIdentity.NormalizeName(parent.Name))) break;
            // Un programme lancé par un service Windows n'entre pas dans le groupe « Système » : seul du vrai système y reste.
            if (isSystem(parent) && !isSystem(s)) break;
            s = parent;
        }
        return s;
    }

    private bool Matches(ProcessSample p, string q)
    {
        if (p.Name.ToLowerInvariant().Contains(q) || p.Pid.ToString() == q || p.WindowTitle.ToLowerInvariant().Contains(q)
            || p.Path.ToLowerInvariant().Contains(q)) return true;
        var meta = FileMetadata.Get(p.Path);
        return meta.Description.ToLowerInvariant().Contains(q) || meta.Publisher.ToLowerInvariant().Contains(q)
            || meta.Company.ToLowerInvariant().Contains(q);
    }

    /// <summary>Vrai si le processus est réellement un processus système de Windows (règle stricte : voir SystemProcesses).</summary>
    private static bool IsSystem(ProcessSample p)
    {
        var meta = FileMetadata.Get(p.Path);
        var trust = meta.Signature switch
        {
            SignatureState.Valid => Trust.Valid, SignatureState.Invalid => Trust.Invalid,
            SignatureState.Unsigned => Trust.Unsigned, _ => Trust.Unknown,
        };
        return SystemProcesses.IsGenuine(p.Name, p.Pid, p.IsCritical, p.Path, p.AccessDenied, trust, meta.Company);
    }

    private static Category Classify(Group g, Func<ProcessSample, bool> isSystem)
    {
        if (g.Members.Any(m => m.HasWindow)) return Category.App;
        return isSystem(g.Root) ? Category.Windows : Category.Background;
    }

    private void BuildSections(SystemSnapshot snap, Dictionary<int, ProcessSample> byPid, Ctx ctx, string q,
        List<RowItem> rows, HashSet<string> used)
    {
        // Une seule évaluation « système ou non » par processus et par reconstruction.
        var systemMemo = new Dictionary<int, bool>();
        bool isSystem(ProcessSample p) => systemMemo.TryGetValue(p.Pid, out bool v) ? v : systemMemo[p.Pid] = IsSystem(p);

        // 1. Regrouper selon la vue.
        var groups = new List<Group>();
        if (_settings.View == ViewMode.Flat && !_settings.EffectiveSimple)
            foreach (var p in snap.Processes) groups.Add(new Group { Root = p, Members = { p } });
        else
        {
            var byRoot = new Dictionary<int, Group>();
            foreach (var p in snap.Processes)
            {
                var root = RootOf(p, byPid, isSystem);
                if (!byRoot.TryGetValue(root.Pid, out var g)) byRoot[root.Pid] = g = new Group { Root = root };
                g.Members.Add(p);
            }
            groups.AddRange(byRoot.Values);
        }
        foreach (var g in groups) g.Category = Classify(g, isSystem);

        // 2. Sections.
        // « Applications », « En arrière-plan », puis « Système » (uniquement ce qui est authentiquement Windows).
        var sections = new[] { (Category.App, "app"), (Category.Background, "bg"), (Category.Windows, "win") };

        foreach (var (cat, id) in sections)
        {
            // During a search a row stands for the matches only: "Close" must never reach a program the search left out.
            var inSection = new List<Group>();
            foreach (var g in groups.Where(g => g.Category == cat))
            {
                g.Shown = q.Length == 0 ? g.Members : g.Members.Where(m => Matches(m, q)).ToList();
                if (g.Shown.Count > 0) inSection.Add(g);
            }
            if (inSection.Count == 0 && q.Length > 0) continue;

            RowItem? sectionRow = null;
            bool collapsed = _settings.CollapsedSections.Contains(id);
            sectionRow = GetRow("sec:" + id, RowKind.Section, used);
            FillSection(sectionRow, Loc.T("section." + id), inSection, ctx, collapsed);
            rows.Add(sectionRow);
            if (collapsed) continue;

            var rowsOfGroups = new List<(RowItem Row, Group G)>();
            foreach (var g in inSection)
            {
                var row = GetRow($"g:{g.Root.Pid}:{g.Root.StartTimeUtc.Ticks}", RowKind.Process, used);
                FillGroup(row, g, ctx);
                row.Section = sectionRow;
                rowsOfGroups.Add((row, g));
            }
            rowsOfGroups.Sort((a, b) => Compare(a.Row, b.Row));

            foreach (var (row, g) in rowsOfGroups)
            {
                rows.Add(row);
                bool searching = q.Length > 0;
                var children = g.Shown.Where(m => m.Pid != g.Root.Pid).ToList();
                bool expanded = _expanded.Contains(row.Key) || (searching && children.Count > 0);
                row.IsExpanded = expanded && row.CanExpand;
                row.Chevron = row.CanExpand ? (row.IsExpanded ? "" : "") : "";
                if (!row.IsExpanded) continue;

                // Services hébergés (svchost) puis processus enfants.
                AddServiceRows(row, g.Root, ctx, rows, used, 1);
                var childRows = new List<RowItem>();
                foreach (var c in children)
                {
                    var cr = GetRow($"p:{c.Pid}:{c.StartTimeUtc.Ticks}", RowKind.Process, used);
                    FillProcess(cr, c, ctx, isGroup: false);
                    cr.Depth = 1; cr.Section = sectionRow; cr.CanExpand = false; cr.Chevron = "";
                    childRows.Add(cr);
                }
                childRows.Sort(Compare);
                rows.AddRange(childRows);
            }
        }
    }

    private void BuildTree(SystemSnapshot snap, Dictionary<int, ProcessSample> byPid, Ctx ctx, string q,
        List<RowItem> rows, HashSet<string> used)
    {
        var children = new Dictionary<int, List<ProcessSample>>();
        var roots = new List<ProcessSample>();
        foreach (var p in snap.Processes)
        {
            if (byPid.TryGetValue(p.ParentPid, out var parent) && IsValidParent(p, parent))
            {
                if (!children.TryGetValue(parent.Pid, out var list)) children[parent.Pid] = list = new List<ProcessSample>();
                list.Add(p);
            }
            else roots.Add(p);
        }

        if (q.Length > 0) // en recherche, on affiche à plat uniquement les correspondances
        {
            var flat = snap.Processes.Where(p => Matches(p, q)).Select(p => MakeProcessRow(p, ctx, used, 0, hasKids: false)).ToList();
            flat.Sort(Compare);
            rows.AddRange(flat);
            return;
        }

        void Add(ProcessSample p, int depth)
        {
            children.TryGetValue(p.Pid, out var kids);
            bool hasSvc = ctx.Services.ContainsKey(p.Pid);
            var row = MakeProcessRow(p, ctx, used, depth, (kids?.Count ?? 0) > 0 || hasSvc);
            rows.Add(row);
            if (!row.IsExpanded) return;
            AddServiceRows(row, p, ctx, rows, used, depth + 1);
            if (kids == null) return;
            var kidRows = kids.Select(k => (k, Row: MakeProcessRow(k, ctx, used, depth + 1, false))).ToList();
            kidRows.Sort((a, b) => Compare(a.Row, b.Row));
            foreach (var (k, _) in kidRows) Add(k, depth + 1);
        }

        var rootRows = roots.Select(r => (r, Row: MakeProcessRow(r, ctx, used, 0, false))).ToList();
        rootRows.Sort((a, b) => Compare(a.Row, b.Row));
        foreach (var (r, _) in rootRows) Add(r, 0);
    }

    private RowItem MakeProcessRow(ProcessSample p, Ctx ctx, HashSet<string> used, int depth, bool hasKids)
    {
        var row = GetRow($"p:{p.Pid}:{p.StartTimeUtc.Ticks}", RowKind.Process, used);
        FillProcess(row, p, ctx, isGroup: false);
        row.Depth = depth;
        row.CanExpand = hasKids;
        row.IsExpanded = hasKids && _expanded.Contains(row.Key);
        row.Chevron = hasKids ? (row.IsExpanded ? "" : "") : "";
        return row;
    }

    private void AddServiceRows(RowItem parent, ProcessSample host, Ctx ctx, List<RowItem> rows, HashSet<string> used, int depth)
    {
        if (!ctx.Services.TryGetValue(host.Pid, out var list)) return;
        foreach (var svc in list.OrderBy(s => s.DisplayName, StringComparer.CurrentCultureIgnoreCase))
        {
            var r = GetRow($"svc:{host.Pid}:{svc.Name}", RowKind.Service, used);
            r.Service = svc;
            r.Depth = depth;
            r.Section = parent.Section;
            r.Name = svc.DisplayName;
            r.Secondary = svc.Description;
            r.PidText = ""; r.CpuText = ""; r.RamText = "";
            rows.Add(r);
        }
    }

    // ---------------- Remplissage des lignes ----------------

    private RowItem GetRow(string key, RowKind kind, HashSet<string> used)
    {
        used.Add(key);
        if (!_cache.TryGetValue(key, out var row) || row.Kind != kind)
            _cache[key] = row = new RowItem { Key = key, Kind = kind };
        return row;
    }

    private static string Friendly(ProcessSample p, Ctx ctx)
    {
        string exe = ProcessIdentity.NormalizeName(p.Name);
        if (exe.Equals("svchost", StringComparison.OrdinalIgnoreCase) && ctx.Services.TryGetValue(p.Pid, out var svcs) && svcs.Count > 0)
            return Loc.T("svchost.name", svcs[0].DisplayName + (svcs.Count > 1 ? $" (+{svcs.Count - 1})" : ""));
        string desc = FileMetadata.Get(p.Path).Description;
        return desc.Length > 0 ? desc : exe;
    }

    private void FillSection(RowItem row, string title, List<Group> groups, Ctx ctx, bool collapsed)
    {
        row.Name = $"{title}  ({groups.Count})";   // programs, as the user counts them, not processes
        row.Cpu = groups.Sum(g => g.Shown.Sum(m => m.Cpu));
        var gpuEngines = GpuEngines.Combine(groups.SelectMany(g => g.Shown).Select(m => m.GpuEngines));
        row.Gpu = GpuEngines.Peak(gpuEngines);
        row.Ram = groups.Sum(g => g.Shown.Sum(m => m.WorkingSet));
        row.DiskBps = groups.Sum(g => g.Shown.Sum(m => m.DiskBps));
        row.NetConnections = groups.Sum(g => g.Shown.Sum(m => m.NetConnections));
        row.CpuText = Format.Percent(row.Cpu);
        row.GpuText = GpuText(row.Gpu, ctx);
        row.GpuTip = GpuTip(gpuEngines);
        row.RamText = Format.Bytes(row.Ram);
        row.DiskText = Format.Rate(row.DiskBps);
        row.NetText = row.NetConnections > 0 ? Loc.T("net.count", row.NetConnections) : "";
        row.CpuHeat = HeatBrushes.For(row.Cpu / 100.0);
        row.GpuHeat = HeatBrushes.For(row.Gpu / 100.0);
        row.RamHeat = HeatBrushes.For(ctx.Snap.RamTotal > 0 ? row.Ram / (ctx.Snap.RamTotal * 0.5) : 0);
        row.DiskHeat = HeatBrushes.For(row.DiskBps / (80 * 1024 * 1024.0));
        row.NetHeat = Brushes_Transparent;
        row.IsExpanded = !collapsed;
        row.CanExpand = true;
        row.Chevron = collapsed ? "" : "";
        row.Depth = 0;
        row.Sample = null;
        row.Members = groups.SelectMany(g => g.Shown).ToList();
    }

    /// <summary>« — » quand Windows ne mesure pas le GPU sur ce PC (au lieu d'un faux 0 %).</summary>
    private static string? GpuTip(Dictionary<string, double> engines) =>
        GpuEngines.Tip(engines, e => Loc.T("gpu.eng." + e), Loc.T("gpu.tip.note"));

    private static string GpuText(double gpu, Ctx ctx) => ctx.Snap.HasGpu ? Format.Percent(gpu) : "—";

    private static readonly System.Windows.Media.Brush Brushes_Transparent = System.Windows.Media.Brushes.Transparent;

    private void FillGroup(RowItem row, Group g, Ctx ctx)
    {
        FillProcess(row, g.Root, ctx, isGroup: g.Members.Count > 1, members: g.Shown);
        row.IsPartial = g.Shown.Count < g.Members.Count;
        row.Depth = 0;
        bool hasSvc = ctx.Services.ContainsKey(g.Root.Pid);
        row.CanExpand = g.Members.Count > 1 || hasSvc;
        row.IsExpanded = row.CanExpand && _expanded.Contains(row.Key);
        row.Chevron = row.CanExpand ? (row.IsExpanded ? "" : "") : "";
    }

    private void FillProcess(RowItem row, ProcessSample rep, Ctx ctx, bool isGroup, List<ProcessSample>? members = null)
    {
        members ??= new List<ProcessSample> { rep };
        row.IsPartial = false;
        row.Sample = rep;
        row.Members = members;

        row.Cpu = members.Sum(m => m.Cpu);
        var gpuEngines = GpuEngines.Combine(members.Select(m => m.GpuEngines));
        row.Gpu = GpuEngines.Peak(gpuEngines);
        row.Ram = members.Sum(m => m.WorkingSet);
        row.DiskBps = members.Sum(m => m.DiskBps);
        row.NetConnections = members.Sum(m => m.NetConnections);

        string friendly = Friendly(rep, ctx);
        row.Name = isGroup ? $"{friendly} ({members.Count})" : friendly;
        row.Secondary = !isGroup && rep.HasWindow && rep.WindowTitle != friendly ? rep.WindowTitle
            : isGroup && rep.HasWindow ? rep.WindowTitle : "";
        row.Icon = IconCache.Get(rep.Path);
        row.PidText = rep.Pid.ToString();
        row.CpuText = Format.Percent(row.Cpu);
        row.GpuText = GpuText(row.Gpu, ctx);
        row.GpuTip = GpuTip(gpuEngines);
        // Windows gives nothing about these processes: "—" is true, "0 MB" is not.
        bool unreadable = members.All(m => m.AccessDenied);
        if (unreadable) row.CpuText = "—";
        row.RamText = unreadable ? "—" : Format.Bytes(row.Ram);
        row.DiskText = unreadable ? "—" : row.DiskBps >= 1024 ? Format.Rate(row.DiskBps) : "0";
        row.NetText = row.NetConnections > 0 ? Loc.T("net.count", row.NetConnections) : "";
        row.CpuHeat = HeatBrushes.For(row.Cpu / CpuHot);
        row.GpuHeat = HeatBrushes.For(row.Gpu / 50.0);
        row.RamHeat = HeatBrushes.For(ctx.Snap.RamTotal > 0 ? row.Ram / (ctx.Snap.RamTotal * 0.25) : 0);
        row.DiskHeat = HeatBrushes.For(row.DiskBps / (40 * 1024 * 1024.0));
        row.NetHeat = HeatBrushes.For(row.NetConnections / 40.0);

        var meta = FileMetadata.Get(rep.Path);
        row.PublisherText = meta.Publisher.Length > 0 ? meta.Publisher : meta.Company;
        row.SignatureText = meta.Signature switch
        {
            SignatureState.Valid => Loc.T("sig.valid"),
            SignatureState.Invalid => Loc.T("sig.invalid"),
            SignatureState.Unsigned => Loc.T("sig.unsigned"),
            _ => rep.Path.Length == 0 ? "" : "…",
        };
        row.StartedText = rep.StartTimeUtc == default ? "" : rep.StartTimeUtc.ToLocalTime().ToString("g");
        row.PathText = rep.Path;

        var (level, key) = ProcessAdvice.Evaluate(rep.Name, rep.Pid, rep.IsCritical, rep.HasWindow, rep.InWindowsFolder, rep.Path);
        row.Level = level;
        row.BadgeText = Badges.Label(level);
        row.BadgeBackground = Badges.Background(level);
        row.BadgeForeground = Badges.Foreground(level);
        row.IsAnomalous = members.Any(m => ctx.Anomalous.Contains(m.Pid));

        // Indispensable à Windows (cadenas) et « chelou » (bandeau « À vérifier »).
        row.IsProtected = ProtectedProcesses.IsProtected(rep.Name, rep.Pid, rep.IsCritical, path: rep.Path);
        var suspicion = Judge(members, ctx);
        row.IsSuspect = suspicion.IsSuspect;
        row.Advice = Loc.T(key);
        if (suspicion.IsSuspect)
        {
            // One opinion only: "Check this" next to "Safe to close" would contradict itself.
            row.Level = Safety.Caution;
            row.BadgeText = Loc.T("sus.label");
            row.BadgeBackground = Badges.SuspectBg;
            row.BadgeForeground = Badges.SuspectFg;
            row.Advice = Describe(suspicion);
        }

        string tip = (suspicion.IsSuspect ? "" : Loc.T(key)) + (rep.Path.Length > 0 ? "\n" + rep.Path : "");
        if (row.IsProtected && rep.Pid != Environment.ProcessId) tip += "\n\n" + Loc.T("row.protected");
        if (suspicion.IsSuspect) tip += "\n\n" + Describe(suspicion);
        row.Tooltip = tip.Trim();
    }

    /// <summary>
    /// % de CPU (de la machine entière) qui colore une ligne en rouge franc : l'équivalent de deux cœurs saturés.
    /// Un processus qui sature un seul cœur est donc déjà orange, quel que soit le nombre de cœurs du PC.
    /// </summary>
    private static readonly double CpuHot = 200.0 / Math.Max(1, Environment.ProcessorCount);

    private static readonly string WindowsDir =Environment.GetFolderPath(Environment.SpecialFolder.Windows);

    private static Trust ToTrust(SignatureState s) => s switch
    {
        SignatureState.Valid => Trust.Valid,
        SignatureState.Invalid => Trust.Invalid,
        SignatureState.Unsigned => Trust.Unsigned,
        _ => Trust.Unknown,
    };

    /// <summary>Le membre le plus louche du groupe décide (un enfant suspect dans un groupe replié doit se voir).</summary>
    private static Suspicion Judge(List<ProcessSample> members, Ctx ctx)
    {
        Suspicion worst = Suspicion.None;
        foreach (var m in members)
        {
            var input = new SuspicionInput(m.Name, m.Path, ToTrust(FileMetadata.Get(m.Path).Signature),
                m.HasWindow, m.NetConnections, ctx.Anomalous.Contains(m.Pid));
            var s = SuspicionDetector.Evaluate(input, WindowsDir);
            if (s.Score > worst.Score) worst = s;
        }
        return worst;
    }

    private static string Describe(Suspicion s)
    {
        var lines = s.Findings.Select(f => "• " + f.Reason switch
        {
            SuspicionReason.Impersonates => Loc.T("sus.impersonate", f.Detail ?? ""),
            SuspicionReason.Lookalike => Loc.T("sus.lookalike", f.Detail ?? ""),
            SuspicionReason.BadSignature => Loc.T("sus.badsig"),
            SuspicionReason.UnsignedTemp => Loc.T("sus.unsignedtemp"),
            SuspicionReason.UnsignedDownloads => Loc.T("sus.unsigneddl"),
            SuspicionReason.HiddenNetwork => Loc.T("sus.hiddennet"),
            SuspicionReason.DoubleExtension => Loc.T("sus.doubleext"),
            _ => Loc.T("sus.anomaly"),
        });
        return "⚠ " + Loc.T("sus.title") + "\n" + string.Join("\n", lines) + "\n" + Loc.T("sus.footer");
    }

    // ---------------- Tri et synchronisation ----------------

    private int Compare(RowItem a, RowItem b)
    {
        int c = SortColumn switch
        {
            "cpu" => a.Cpu.CompareTo(b.Cpu),
            "gpu" => a.Gpu.CompareTo(b.Gpu),
            "ram" => a.Ram.CompareTo(b.Ram),
            "disk" => a.DiskBps.CompareTo(b.DiskBps),
            "net" => a.NetConnections.CompareTo(b.NetConnections),
            "pid" => (a.Sample?.Pid ?? 0).CompareTo(b.Sample?.Pid ?? 0),
            "publisher" => string.Compare(a.PublisherText, b.PublisherText, StringComparison.CurrentCultureIgnoreCase),
            "signature" => string.Compare(a.SignatureText, b.SignatureText, StringComparison.CurrentCultureIgnoreCase),
            "badge" => a.Level.CompareTo(b.Level),
            "started" => (a.Sample?.StartTimeUtc ?? default).CompareTo(b.Sample?.StartTimeUtc ?? default),
            "path" => string.Compare(a.PathText, b.PathText, StringComparison.CurrentCultureIgnoreCase),
            _ => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase),
        };
        if (c == 0) c = string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase);
        return SortDescending ? -c : c;
    }

    /// <summary>Met à jour la collection en place (sans la vider) pour garder défilement et sélection.</summary>
    private static void Sync(ObservableCollection<RowItem> target, List<RowItem> desired)
    {
        for (int i = 0; i < desired.Count; i++)
        {
            if (i < target.Count && ReferenceEquals(target[i], desired[i])) continue;
            int found = -1;
            for (int j = i + 1; j < target.Count; j++)
                if (ReferenceEquals(target[j], desired[i])) { found = j; break; }
            if (found >= 0) target.Move(found, i);
            else target.Insert(i, desired[i]);
        }
        while (target.Count > desired.Count) target.RemoveAt(target.Count - 1);
    }

    /// <summary>Appelé quand une icône ou des métadonnées viennent d'arriver : rafraîchit les textes sans attendre.</summary>
    public void RefreshLoaded()
    {
        foreach (var r in _cache.Values) r.RefreshIcon();
        Rebuild();
    }
}
