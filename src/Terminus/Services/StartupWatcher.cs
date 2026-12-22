using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using Terminus.Core;

namespace Terminus.Services;

/// <summary>
/// Notices a program that adds itself to the Windows startup, and says so once. The first look only learns what is already there.
/// Nothing is ever switched off without a click.
/// </summary>
public sealed class StartupWatcher : IDisposable
{
    private readonly AppSettings _settings;
    private readonly Timer _timer;
    private int _busy;

    /// <summary>Raised on a worker thread for each program that is new in the startup list.</summary>
    public event Action<StartupApp>? Added;

    private static string FilePath => Path.Combine(AppSettings.DataFolder, "known-startup.json");

    public StartupWatcher(AppSettings settings)
    {
        _settings = settings;
        // Reading the list takes a fraction of a second: every 5 minutes is plenty, and unnoticeable.
        _timer = new Timer(_ => Look(), null, TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(5));
    }

    public void Look()
    {
        if (!_settings.StartupWatch || Interlocked.Exchange(ref _busy, 1) == 1) return;
        try
        {
            var known = Load();
            var (added, all) = Compare(StartupManager.GetAll(_settings.StartupServicesOff), known);
            if (all.Count != (known?.Count ?? -1)) Save(all);
            foreach (var app in added) Added?.Invoke(app);
        }
        catch (Exception ex) { ActionLog.Write("Startup watch", "Terminus", Environment.ProcessId, ex.Message); }
        finally { Volatile.Write(ref _busy, 0); }
    }

    /// <summary>What is new and switched on, and everything known from now on. Nothing is new the first time (known = null).</summary>
    internal static (List<StartupApp> Added, HashSet<string> Known) Compare(IEnumerable<StartupApp> now, HashSet<string>? known)
    {
        // A program once known stays known: some remove and re-add their entry at every start.
        var all = new HashSet<string>(known ?? new(), StringComparer.OrdinalIgnoreCase);
        var added = new List<StartupApp>();
        foreach (var app in now)
            if (all.Add(app.Key) && known != null && app.Enabled && !app.IsTerminus) added.Add(app);
        return (added, all);
    }

    private static HashSet<string>? Load()
    {
        try
        {
            if (File.Exists(FilePath) && JsonSerializer.Deserialize<List<string>>(File.ReadAllText(FilePath)) is { } list)
                return new HashSet<string>(list, StringComparer.OrdinalIgnoreCase);
        }
        catch { /* damaged: learn again, without announcing anything */ }
        return null;
    }

    private static void Save(HashSet<string> keys)
    {
        Directory.CreateDirectory(AppSettings.DataFolder);
        string tmp = FilePath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase)));
        File.Move(tmp, FilePath, overwrite: true);
    }

    public void Dispose() => _timer.Dispose();
}
