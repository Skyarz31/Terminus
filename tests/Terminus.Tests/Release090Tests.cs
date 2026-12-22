using Terminus.Core;
using Terminus.Native;
using Terminus.Services;

namespace Terminus.Tests;

[TestClass]
public class ProgramGroupsTests
{
    private static GroupMember M(int pid, int parent, string name, string path = "", bool window = false) => new(pid, parent, name, path, window);

    [TestMethod]
    public void Browser_helpers_are_part_of_the_browser()
        => Assert.IsFalse(ProgramGroups.HasOtherPrograms(new[]
        {
            M(1, 0, "chrome.exe", @"C:\P\Chrome\chrome.exe", true), M(2, 1, "chrome.exe", @"C:\P\Chrome\chrome.exe"),
            M(3, 1, "crashpad_handler.exe", @"C:\P\Other\crashpad_handler.exe"),
        }));

    [TestMethod]
    public void A_terminal_started_by_an_app_is_another_program()
        => Assert.IsTrue(ProgramGroups.HasOtherPrograms(new[]
        {
            M(1, 0, "claude.exe", @"C:\A\claude.exe", true), M(2, 1, "powershell.exe", @"C:\Windows\System32\powershell.exe"),
        }));

    [TestMethod]
    public void A_game_with_its_window_is_another_program_even_in_the_launchers_folder()
    {
        var steam = M(1, 0, "steam.exe", @"D:\Steam\steam.exe", true);
        Assert.IsTrue(ProgramGroups.HasOtherPrograms(new[] { steam, M(2, 1, "game.exe", @"D:\Steam\common\game.exe", true) }));
        Assert.IsFalse(ProgramGroups.HasOtherPrograms(new[] { steam, M(2, 1, "steamwebhelper.exe", @"D:\Steam\bin\steamwebhelper.exe") }));
    }

    [TestMethod]
    public void Summary_counts_identical_names()
    {
        var s = ProgramGroups.Summary(new[] { "a.exe", "b.exe", "A.exe" });
        Assert.AreEqual(2, s.Count);
        Assert.AreEqual(("a.exe", 2), s[0]);
    }
}

[TestClass]
public class SlowPcAdvisorTests
{
    private const long GB = 1L << 30;
    private static readonly ProgramLoad Small = new("Small", 0.05, GB / 10, 0, 0);

    private static PcLoad Pc(double cpu = 10, double mem = 40, double? disk = 5, double gpu = 5, long free = 200 * GB, params ProgramLoad[] programs)
        => new(cpu, mem, disk, gpu, free, 500 * GB, 16, programs.Length == 0 ? new[] { Small } : programs);

    [TestMethod]
    public void A_quiet_pc_is_fine()
        => Assert.AreEqual(new SlowVerdict(SlowCause.Nothing, -1), SlowPcAdvisor.Judge(Pc()));

    [TestMethod]
    public void Full_memory_names_the_biggest_program()
        => Assert.AreEqual(new SlowVerdict(SlowCause.Memory, 1),
            SlowPcAdvisor.Judge(Pc(mem: 95, programs: new[] { Small, new ProgramLoad("Big", 0, 6 * GB, 0, 0) })));

    [TestMethod]
    public void One_full_core_is_seen_although_the_pc_looks_idle()
        => Assert.AreEqual(new SlowVerdict(SlowCause.OneCore, 1),
            SlowPcAdvisor.Judge(Pc(cpu: 6, programs: new[] { Small, new ProgramLoad("Busy", 1.0, GB, 0, 0) })));

    [TestMethod]
    public void Busy_processor_without_a_culprit_accuses_nobody()
        => Assert.AreEqual(new SlowVerdict(SlowCause.Processor, -1), SlowPcAdvisor.Judge(Pc(cpu: 95)));

    [TestMethod]
    public void Disk_space_and_unmeasured_disk()
    {
        Assert.AreEqual(SlowCause.DiskSpace, SlowPcAdvisor.Judge(Pc(free: 2 * GB)).Cause);
        Assert.AreEqual(SlowCause.Nothing, SlowPcAdvisor.Judge(Pc(disk: null)).Cause);
        Assert.AreEqual(SlowCause.Disk, SlowPcAdvisor.Judge(Pc(disk: 97)).Cause);
    }
}

[TestClass]
public class StartupWatcherTests
{
    private static StartupApp App(string name, bool enabled = true, string command = "x.exe") =>
        new() { Name = name, Kind = @"HKCU\Run", Enabled = enabled, Command = command };

    [TestMethod]
    public void First_look_learns_without_announcing()
    {
        var (added, known) = StartupWatcher.Compare(new[] { App("A"), App("B") }, null);
        Assert.AreEqual(0, added.Count);
        Assert.AreEqual(2, known.Count);
    }

    [TestMethod]
    public void Only_a_new_enabled_program_is_announced_and_only_once()
    {
        var known = StartupWatcher.Compare(new[] { App("A") }, null).Known;
        var second = StartupWatcher.Compare(new[] { App("a", command: "updated.exe"), App("New"), App("Off", enabled: false), App("Terminus") }, known);
        CollectionAssert.AreEqual(new[] { "New" }, second.Added.Select(a => a.Name).ToArray());
        // Removed, then added again: still known.
        var third = StartupWatcher.Compare(Array.Empty<StartupApp>(), second.Known);
        Assert.AreEqual(0, StartupWatcher.Compare(new[] { App("New") }, third.Known).Added.Count);
    }
}

[TestClass]
public class AlertRulesTests
{
    private static readonly DateTime T0 = new(2026, 1, 1, 12, 0, 0);

    [TestMethod]
    public void Threshold_is_in_cores_and_never_above_the_pc()
    {
        Assert.AreEqual(0.9, AlertService.AlertCores(1, 16), 1e-9);
        Assert.AreEqual(1.8, AlertService.AlertCores(4, 2), 1e-9);
        Assert.AreEqual(14.4, AlertService.AlertCores(0, 16), 1e-9);
    }

    [TestMethod]
    public void Two_processes_of_one_program_give_one_alert()
    {
        var t = new AlertTracker { Threshold = 1, Seconds = 1 };
        t.Update("1", 2, T0, "app"); t.Update("2", 2, T0, "app");
        Assert.IsTrue(t.Update("1", 2, T0.AddSeconds(2), "app"));
        Assert.IsFalse(t.Update("2", 2, T0.AddSeconds(2), "app"));
    }

    [TestMethod]
    public void Coming_to_the_front_restarts_the_delay()
    {
        var t = new AlertTracker { Threshold = 1, Seconds = 60 };
        t.Update("1", 2, T0);
        t.Reset("1");
        Assert.IsFalse(t.Update("1", 2, T0.AddSeconds(70)));
    }
}

[TestClass]
public class DamagedFilesTests
{
    [TestMethod]
    public void A_damaged_history_is_set_aside_and_a_new_one_starts()
    {
        string file = Path.Combine(Path.GetTempPath(), "terminus-test-" + Guid.NewGuid() + ".db");
        File.WriteAllText(file, new string('x', 5000));
        try
        {
            using (var store = HistoryStore.Open(new AppSettings(), file)) Assert.IsTrue(store.Restarted);
            Assert.IsTrue(File.Exists(file + ".damaged"));
        }
        finally { foreach (var f in new[] { file, file + ".damaged", file + "-wal", file + "-shm" }) try { File.Delete(f); } catch { } }
    }
}

[TestClass]
public class FileLockTests
{
    [TestMethod]
    public void A_file_held_exclusively_is_reported_as_used_by_this_process()
    {
        string file = Path.GetTempFileName();
        try
        {
            using (new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                Assert.IsTrue(FileLockFinder.Find(file).Any(l => l.Pid == Environment.ProcessId));
            Assert.AreEqual(0, FileLockFinder.Find(file).Count);
        }
        finally { File.Delete(file); }
    }

    [TestMethod]
    public void A_missing_file_is_an_error_not_a_free_file()
        => Assert.ThrowsException<FileNotFoundException>(() => FileLockFinder.Find(@"C:\no-such-folder-terminus\x.txt"));
}

[TestClass]
public class BridgeAndImpostorTests
{
    [TestMethod]
    public void Only_the_file_explorer_may_call_the_bridge()
    {
        Assert.IsTrue(QuaiBridge.IsKnownCallerName(@"C:\Apps\Wander.exe"));
        Assert.IsTrue(QuaiBridge.IsKnownCallerName(@"C:\Apps\Quai-1.2.exe"));
        Assert.IsFalse(QuaiBridge.IsKnownCallerName(@"C:\Wander\evil.exe"));
        Assert.IsFalse(QuaiBridge.IsKnownCallerName(""));
    }

    [TestMethod]
    public void A_fake_system_process_is_never_described_as_the_real_one()
        => Assert.AreEqual(Safety.Caution, ProcessAdvice.Evaluate("lsass.exe", 4242, false, false, false, @"D:\evil\lsass.exe").Level);
}

[TestClass]
public class NumberingAndThemeTests
{
    private static ReleaseInfo R(string v, DateTime day) => new(Version.Parse(v), "v" + v, v, day, "", "", null, 0, null, null, null);

    [TestMethod]
    public void Releases_of_the_old_numbering_are_never_offered()
    {
        var before = new DateTime(2026, 12, 21, 2, 0, 0, DateTimeKind.Utc);
        var after = new DateTime(2027, 2, 1, 0, 0, 0, DateTimeKind.Utc);
        Assert.IsTrue(UpdateChecker.IsOldNumbering(R("1.8.1", before)));
        Assert.IsTrue(UpdateChecker.IsOldNumbering(R("1.0.0", before)));
        Assert.IsFalse(UpdateChecker.IsOldNumbering(R("1.0.0", after)), "the real 1.0.0");
        Assert.IsFalse(UpdateChecker.IsOldNumbering(R("0.9.0", after)));
    }

    [TestMethod]
    public void Old_colours_become_themes_and_old_versions_are_forgotten()
    {
        var s = new AppSettings { Theme = "auto", Palette = "vice", KnownLatest = "1.8.1", LastUpdateCheck = 5 };
        s.Repair();
        Assert.AreEqual("vice", s.Theme); Assert.IsNull(s.Palette);
        Assert.AreEqual("", s.KnownLatest); Assert.AreEqual(0, s.LastUpdateCheck);
        s = new AppSettings { Theme = "auto", Palette = "classic", KnownLatest = "0.9.1" };
        s.Repair();
        Assert.AreEqual("system", s.Theme); Assert.AreEqual("0.9.1", s.KnownLatest);
        s = new AppSettings { Theme = "dark", Palette = "classic" };
        s.Repair();
        Assert.AreEqual("dark", s.Theme);
    }
}

#if DEBUG
[TestClass]
public class TestLockTests
{
    [TestMethod]
    public void Only_programs_of_the_victims_folder_can_be_touched()
    {
        string? before = TestLock.Victims;
        try
        {
            TestLock.Victims = null;
            Assert.IsFalse(TestLock.IsVictim(@"C:\t\victims\v.exe"));
            TestLock.Victims = @"C:\t\victims";
            Assert.IsTrue(TestLock.IsVictim(@"C:\t\victims\v.exe"));
            Assert.IsFalse(TestLock.IsVictim(@"C:\t\victims2\v.exe"));
            Assert.IsFalse(TestLock.IsVictim(@"C:\t\victims\..\other\v.exe"));
            TestLock.Victims = @"C:\";
            Assert.IsFalse(TestLock.IsVictim(@"C:\t\v.exe"), "a whole drive is never a victims folder");
        }
        finally { TestLock.Victims = before; }
    }
}
#endif
