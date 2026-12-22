using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Microsoft.Data.Sqlite;
using Terminus.Core;

namespace Terminus.Services;

public sealed record SystemPoint(DateTime Time, double Cpu, double RamPercent, double DiskBps, double NetBps);
public sealed record ProcessPoint(DateTime Time, string Name, int Pid, double Cpu, long Ram, double DiskBps);

/// <summary>
/// Historique 100 % local (SQLite, mode WAL : robuste en cas de plantage).
/// Une ligne système toutes les 5 s + les processus les plus actifs. Rétention et taille plafonnées.
/// </summary>
public sealed class HistoryStore : IDisposable
{
    // 30 jours d'historique restent légers : un point système toutes les 10 s, les 5 plus actifs chaque minute.
    private const int SampleEverySeconds = 10;
    private const int ProcessEverySeconds = 60;
    private const int TopProcesses = 5;

    private readonly string _path;
    private readonly AppSettings _settings;
    private readonly SqliteConnection _db;
    private readonly BlockingCollection<SystemSnapshot> _queue = new(boundedCapacity: 4);
    private readonly Thread _writer;
    private DateTime _lastSample = DateTime.MinValue;
    private DateTime _lastProcSample = DateTime.MinValue;
    private DateTime _lastPurge = DateTime.MinValue;

    /// <summary>True when the previous file was damaged and a new history was started.</summary>
    public bool Restarted { get; private init; }

    /// <summary>Opens the history. A damaged file is set aside (".damaged") and a new history starts, instead of having none for ever.</summary>
    public static HistoryStore Open(AppSettings settings, string? path = null)
    {
        try { return new HistoryStore(settings, path); }
        catch (SqliteException ex) when (ex.SqliteErrorCode is 11 or 26)   // SQLITE_CORRUPT, SQLITE_NOTADB
        {
            string file = path ?? Path.Combine(AppSettings.DataFolder, "terminus-history.db");
            File.Move(file, file + ".damaged", overwrite: true);
            foreach (string side in new[] { "-wal", "-shm" }) if (File.Exists(file + side)) File.Delete(file + side);
            ActionLog.Write("Historique endommagé", "Terminus", Environment.ProcessId, "Nouveau fichier créé");
            return new HistoryStore(settings, path) { Restarted = true };
        }
    }

    public HistoryStore(AppSettings settings, string? path = null)
    {
        _settings = settings;
        _path = path ?? Path.Combine(AppSettings.DataFolder, "terminus-history.db");
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        _db = new SqliteConnection($"Data Source={_path};Pooling=False");
        try { CreateTables(); }
        catch { _db.Dispose(); throw; }   // the file must not stay locked: Open() renames it
        _writer = new Thread(WriterLoop) { IsBackground = true, Name = "Terminus.History", Priority = ThreadPriority.BelowNormal };
        _writer.Start();
    }

    private void CreateTables()
    {
        _db.Open();
        Exec("PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL;");
        Exec(@"CREATE TABLE IF NOT EXISTS sys(ts INTEGER PRIMARY KEY, cpu REAL, ram REAL, disk REAL, net REAL);
               CREATE TABLE IF NOT EXISTS proc(ts INTEGER, name TEXT, pid INTEGER, cpu REAL, ram INTEGER, disk REAL);
               CREATE INDEX IF NOT EXISTS ix_proc_ts ON proc(ts);
               CREATE INDEX IF NOT EXISTS ix_proc_name ON proc(name, ts);");
    }

    private void Exec(string sql)
    {
        using var cmd = _db.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    /// <summary>Appelé à chaque collecte ; ne garde qu'un échantillon toutes les 5 s et ne bloque jamais l'appelant.</summary>
    public void Offer(SystemSnapshot snap)
    {
        if (!_settings.HistoryEnabled) return;
        if ((snap.Time - _lastSample).TotalSeconds < SampleEverySeconds) return;
        _lastSample = snap.Time;
        bool withProcesses = (snap.Time - _lastProcSample).TotalSeconds >= ProcessEverySeconds;
        if (withProcesses) _lastProcSample = snap.Time;
        _queue.TryAdd(withProcesses ? snap : new SystemSnapshot { Time = snap.Time, Cpu = snap.Cpu, RamUsed = snap.RamUsed, RamTotal = snap.RamTotal, DiskBps = snap.DiskBps, NetBps = snap.NetBps });
    }

    private void WriterLoop()
    {
        foreach (var snap in _queue.GetConsumingEnumerable())
        {
            try
            {
                Write(snap);
                if ((DateTime.UtcNow - _lastPurge).TotalMinutes > 10) { Purge(); _lastPurge = DateTime.UtcNow; }
            }
            catch { /* l'historique ne doit jamais perturber l'appli */ }
        }
    }

    private static long Ts(DateTime t) => new DateTimeOffset(t).ToUnixTimeSeconds();

    private void Write(SystemSnapshot s)
    {
        long ts = Ts(s.Time);
        lock (_db) WriteLocked(s, ts);
    }

    private void WriteLocked(SystemSnapshot s, long ts)
    {
        using var tx = _db.BeginTransaction();
        using (var cmd = _db.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "INSERT OR REPLACE INTO sys(ts,cpu,ram,disk,net) VALUES($t,$c,$r,$d,$n)";
            cmd.Parameters.AddWithValue("$t", ts);
            cmd.Parameters.AddWithValue("$c", s.Cpu);
            cmd.Parameters.AddWithValue("$r", s.RamTotal > 0 ? s.RamUsed * 100.0 / s.RamTotal : 0);
            cmd.Parameters.AddWithValue("$d", s.DiskBps);
            cmd.Parameters.AddWithValue("$n", s.NetBps);
            cmd.ExecuteNonQuery();
        }
        // Les plus actifs : CPU d'abord, puis RAM.
        foreach (var p in s.Processes.OrderByDescending(p => p.Cpu).ThenByDescending(p => p.WorkingSet).Take(TopProcesses))
        {
            using var cmd = _db.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "INSERT INTO proc(ts,name,pid,cpu,ram,disk) VALUES($t,$n,$p,$c,$r,$d)";
            cmd.Parameters.AddWithValue("$t", ts);
            cmd.Parameters.AddWithValue("$n", p.Name);
            cmd.Parameters.AddWithValue("$p", p.Pid);
            cmd.Parameters.AddWithValue("$c", p.Cpu);
            cmd.Parameters.AddWithValue("$r", p.WorkingSet);
            cmd.Parameters.AddWithValue("$d", p.DiskBps);
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
    }

    /// <summary>Supprime les données trop anciennes, puis les plus vieilles si le fichier dépasse le plafond.</summary>
    public void Purge()
    {
        long cutoff = Ts(DateTime.Now.AddDays(-Math.Max(1, _settings.HistoryRetentionDays)));
        lock (_db)
        {
            Exec($"DELETE FROM proc WHERE ts < {cutoff}; DELETE FROM sys WHERE ts < {cutoff};");
            long max = Math.Max(10, _settings.HistoryMaxMegabytes) * 1024L * 1024L;
            for (int i = 0; i < 20 && SizeOnDisk() > max; i++)
            {
                // Enlève les 10 % de lignes les plus anciennes.
                Exec(@"DELETE FROM proc WHERE ts <= (SELECT ts FROM sys ORDER BY ts LIMIT 1 OFFSET (SELECT COUNT(*)/10 FROM sys));
                       DELETE FROM sys WHERE ts <= (SELECT ts FROM sys ORDER BY ts LIMIT 1 OFFSET (SELECT COUNT(*)/10 FROM sys));");
                Exec("PRAGMA wal_checkpoint(TRUNCATE); VACUUM;");
            }
        }
    }

    public long SizeOnDisk()
    {
        long size = 0;
        foreach (string f in new[] { _path, _path + "-wal" })
            if (File.Exists(f)) size += new FileInfo(f).Length;
        return size;
    }

    // ---------- Lecture ----------

    public List<SystemPoint> GetSystem(DateTime from, DateTime to)
    {
        var list = new List<SystemPoint>();
        lock (_db)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = "SELECT ts,cpu,ram,disk,net FROM sys WHERE ts BETWEEN $a AND $b ORDER BY ts";
            cmd.Parameters.AddWithValue("$a", Ts(from));
            cmd.Parameters.AddWithValue("$b", Ts(to));
            using var r = cmd.ExecuteReader();
            while (r.Read())
                list.Add(new SystemPoint(DateTimeOffset.FromUnixTimeSeconds(r.GetInt64(0)).LocalDateTime,
                    r.GetDouble(1), r.GetDouble(2), r.GetDouble(3), r.GetDouble(4)));
        }
        return list;
    }

    /// <summary>Les processus les plus actifs au moment le plus proche de t.</summary>
    public List<ProcessPoint> GetTopAt(DateTime t)
    {
        var list = new List<ProcessPoint>();
        lock (_db)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = @"SELECT ts,name,pid,cpu,ram,disk FROM proc
                                WHERE ts = (SELECT ts FROM proc ORDER BY ABS(ts - $t) LIMIT 1)
                                ORDER BY cpu DESC, ram DESC";
            cmd.Parameters.AddWithValue("$t", Ts(t));
            using var r = cmd.ExecuteReader();
            while (r.Read())
                list.Add(new ProcessPoint(DateTimeOffset.FromUnixTimeSeconds(r.GetInt64(0)).LocalDateTime,
                    r.GetString(1), r.GetInt32(2), r.GetDouble(3), r.GetInt64(4), r.GetDouble(5)));
        }
        return list;
    }

    /// <summary>Historique d'un programme précis (parmi ceux qui ont figuré dans le top).</summary>
    public List<ProcessPoint> GetProcess(string name, DateTime from, DateTime to)
    {
        var list = new List<ProcessPoint>();
        lock (_db)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = @"SELECT ts,name,SUM(cpu),SUM(ram),SUM(disk),MIN(pid) FROM proc
                                WHERE name LIKE $n AND ts BETWEEN $a AND $b GROUP BY ts ORDER BY ts";
            cmd.Parameters.AddWithValue("$n", name.Contains('.') ? name : name + "%");
            cmd.Parameters.AddWithValue("$a", Ts(from));
            cmd.Parameters.AddWithValue("$b", Ts(to));
            using var r = cmd.ExecuteReader();
            while (r.Read())
                list.Add(new ProcessPoint(DateTimeOffset.FromUnixTimeSeconds(r.GetInt64(0)).LocalDateTime,
                    r.GetString(1), r.GetInt32(5), r.GetDouble(2), r.GetInt64(3), r.GetDouble(4)));
        }
        return list;
    }

    /// <summary>Écrit tout l'historique conservé en CSV (valeurs avec point décimal, heure ISO) pour un rapport de diagnostic.</summary>
    public void ExportCsv(TextWriter sys, TextWriter proc)
    {
        static string F(double d) => d.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
        static string T(long ts) => DateTimeOffset.FromUnixTimeSeconds(ts).LocalDateTime.ToString("yyyy-MM-dd HH:mm:ss");
        lock (_db)
        {
            sys.WriteLine("time,cpu_percent,ram_percent,disk_bytes_per_s,net_bytes_per_s");
            using (var c = _db.CreateCommand())
            {
                c.CommandText = "SELECT ts,cpu,ram,disk,net FROM sys ORDER BY ts";
                using var r = c.ExecuteReader();
                while (r.Read()) sys.WriteLine($"{T(r.GetInt64(0))},{F(r.GetDouble(1))},{F(r.GetDouble(2))},{F(r.GetDouble(3))},{F(r.GetDouble(4))}");
            }
            proc.WriteLine("time,process,pid,cpu_percent,ram_bytes,disk_bytes_per_s");
            using (var c = _db.CreateCommand())
            {
                c.CommandText = "SELECT ts,name,pid,cpu,ram,disk FROM proc ORDER BY ts, cpu DESC";
                using var r = c.ExecuteReader();
                while (r.Read())
                    proc.WriteLine($"{T(r.GetInt64(0))},\"{r.GetString(1).Replace("\"", "\"\"")}\",{r.GetInt32(2)},{F(r.GetDouble(3))},{r.GetInt64(4)},{F(r.GetDouble(5))}");
            }
        }
    }

    public void Clear()
    {
        lock (_db) { Exec("DELETE FROM proc; DELETE FROM sys; PRAGMA wal_checkpoint(TRUNCATE); VACUUM;"); }
    }

    public void Dispose()
    {
        _queue.CompleteAdding();
        _writer.Join(1500);
        lock (_db) { _db.Dispose(); }
    }
}
