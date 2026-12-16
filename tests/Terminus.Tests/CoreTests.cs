using Terminus.Core;

namespace Terminus.Tests;

[TestClass]
public class ProtectedProcessesTests
{
    [DataTestMethod]
    [DataRow("System", 4)]
    [DataRow("smss.exe", 300)]
    [DataRow("csrss.exe", 500)]
    [DataRow("wininit.exe", 600)]
    [DataRow("winlogon.exe", 700)]
    [DataRow("services.exe", 800)]
    [DataRow("LSASS.EXE", 900)]
    [DataRow("dwm.exe", 1000)]
    [DataRow("fontdrvhost.exe", 1100)]
    [DataRow("svchost.exe", 1200)]
    [DataRow("Registry", 100)]
    public void Protected_system_processes_are_refused(string name, int pid)
    {
        Assert.IsTrue(ProtectedProcesses.IsProtected(name, pid, selfPid: 99999));
    }

    [TestMethod]
    public void Ordinary_application_is_not_protected()
    {
        Assert.IsFalse(ProtectedProcesses.IsProtected("notepad.exe", 4242, selfPid: 99999));
    }

    [TestMethod]
    public void Terminus_itself_is_protected_by_pid_and_by_name()
    {
        Assert.IsTrue(ProtectedProcesses.IsProtected("whatever.exe", 777, selfPid: 777));
        Assert.IsTrue(ProtectedProcesses.IsProtected("Terminus.exe", 5000, selfPid: 1));
    }

    [TestMethod]
    public void Critical_flag_from_windows_protects_any_process()
    {
        Assert.IsTrue(ProtectedProcesses.IsProtected("weird.exe", 5000, isCriticalFlag: true, selfPid: 1));
    }

    [TestMethod]
    public void Idle_and_system_pids_are_protected()
    {
        Assert.IsTrue(ProtectedProcesses.IsProtected("x.exe", 0, selfPid: 1));
        Assert.IsTrue(ProtectedProcesses.IsProtected("x.exe", 4, selfPid: 1));
    }

    [TestMethod]
    public void Explorer_is_detected_with_or_without_extension()
    {
        Assert.IsTrue(ProtectedProcesses.IsExplorer("explorer.exe"));
        Assert.IsTrue(ProtectedProcesses.IsExplorer("Explorer"));
        Assert.IsFalse(ProtectedProcesses.IsExplorer("notepad.exe"));
    }
}

[TestClass]
public class ProcessIdentityTests
{
    private static readonly DateTime Start = new(2026, 1, 1, 10, 0, 0, DateTimeKind.Utc);

    [TestMethod]
    public void Unknown_start_time_compares_name_only()
    {
        var id = new ProcessIdentity(10, "chrome.exe", default);
        Assert.IsTrue(id.Matches("chrome", Start));
        Assert.IsFalse(id.Matches("firefox", Start));
    }

    [TestMethod]
    public void Same_name_and_start_time_matches()
    {
        var id = new ProcessIdentity(10, "chrome.exe", Start);
        Assert.IsTrue(id.Matches("CHROME", Start.AddMilliseconds(300)));
    }

    [TestMethod]
    public void Reused_pid_with_other_name_does_not_match()
    {
        var id = new ProcessIdentity(10, "chrome.exe", Start);
        Assert.IsFalse(id.Matches("notepad.exe", Start));
    }

    [TestMethod]
    public void Reused_pid_with_same_name_but_later_start_does_not_match()
    {
        var id = new ProcessIdentity(10, "chrome.exe", Start);
        Assert.IsFalse(id.Matches("chrome.exe", Start.AddMinutes(5)));
    }

    [TestMethod]
    public void Normalize_strips_exe_only_at_the_end()
    {
        Assert.AreEqual("a.exe.b", ProcessIdentity.NormalizeName("a.exe.b"));
        Assert.AreEqual("a", ProcessIdentity.NormalizeName("a.EXE"));
    }
}

[TestClass]
public class KillPolicyTests
{
    private static KillTarget T(string name, int pid = 4242, bool critical = false) =>
        new(new ProcessIdentity(pid, name, DateTime.UtcNow), critical);

    [TestMethod]
    public void Protected_is_denied_even_when_forced()
    {
        Assert.AreEqual(KillVerdict.Denied, KillPolicy.Decide(T("lsass.exe", 900), forced: true));
    }

    [TestMethod]
    public void Graceful_close_needs_no_confirmation()
    {
        Assert.AreEqual(KillVerdict.AllowedNoConfirm, KillPolicy.Decide(T("notepad.exe"), forced: false));
    }

    [TestMethod]
    public void Forced_kill_needs_confirmation()
    {
        Assert.AreEqual(KillVerdict.NeedsConfirm, KillPolicy.Decide(T("notepad.exe"), forced: true));
    }

    [TestMethod]
    public void Forced_kill_always_needs_confirmation_for_every_ordinary_program()
    {
        foreach (var name in new[] { "notepad.exe", "chrome.exe", "weird.exe", "svchost.exe" })
            Assert.AreEqual(KillVerdict.NeedsConfirm,
                KillPolicy.Decide(new KillTarget(new ProcessIdentity(4242, name, DateTime.UtcNow), false, @"C:\Users\bob\x\" + name), forced: true), name);
    }

    [TestMethod]
    public void Explorer_always_needs_confirmation()
    {
        Assert.AreEqual(KillVerdict.NeedsConfirmExplorer, KillPolicy.Decide(T("explorer.exe"), forced: false));
        Assert.AreEqual(KillVerdict.NeedsConfirmExplorer, KillPolicy.Decide(T("explorer.exe"), forced: true));
    }

    [TestMethod]
    public void Plan_groups_a_batch_into_one_confirmation()
    {
        var plan = KillPlan.Build(new[] { T("a.exe", 1001), T("b.exe", 1002), T("csrss.exe", 500) }, forced: true);
        Assert.AreEqual(2, plan.Allowed.Count);
        Assert.AreEqual(1, plan.Denied.Count);
        Assert.IsTrue(plan.NeedsConfirmation);
        Assert.IsFalse(plan.ContainsExplorer);
    }

    [TestMethod]
    public void Forced_plan_never_lets_a_process_through_without_confirmation()
    {
        var plan = KillPlan.Build(new[] { T("Notepad.exe") }, forced: true);
        Assert.IsTrue(plan.NeedsConfirmation);
        Assert.AreEqual(1, plan.Allowed.Count);
    }

    [TestMethod]
    public void Plan_flags_explorer()
    {
        var plan = KillPlan.Build(new[] { T("explorer.exe", 2000) }, forced: false);
        Assert.IsTrue(plan.ContainsExplorer);
        Assert.IsTrue(plan.NeedsConfirmation);
    }

    [TestMethod]
    public void Empty_plan_when_everything_is_protected()
    {
        var plan = KillPlan.Build(new[] { T("lsass.exe", 900), T("smss.exe", 300) }, forced: false);
        Assert.IsTrue(plan.IsEmpty);
        Assert.IsFalse(plan.NeedsConfirmation);
    }
}

[TestClass]
public class RuleMatcherTests
{
    [TestMethod]
    public void Finds_enabled_rule_ignoring_case_and_extension()
    {
        var rules = new List<ProgramRule> { new() { ProgramName = "Chrome.exe", Priority = PriorityLevel.BelowNormal } };
        Assert.IsNotNull(RuleMatcher.Find(rules, "chrome"));
        Assert.IsNotNull(RuleMatcher.Find(rules, "CHROME.EXE"));
    }

    [TestMethod]
    public void Ignores_disabled_rules()
    {
        var rules = new List<ProgramRule> { new() { ProgramName = "chrome", Enabled = false } };
        Assert.IsNull(RuleMatcher.Find(rules, "chrome.exe"));
    }

    [TestMethod]
    public void Returns_null_when_nothing_matches_or_name_is_blank()
    {
        var rules = new List<ProgramRule> { new() { ProgramName = "  " }, new() { ProgramName = "edge" } };
        Assert.IsNull(RuleMatcher.Find(rules, "chrome.exe"));
    }
}

[TestClass]
public class AlertTrackerTests
{
    private static readonly DateTime T0 = new(2026, 1, 1, 12, 0, 0);

    [TestMethod]
    public void Fires_only_after_the_delay()
    {
        var t = new AlertTracker { ThresholdPercent = 90, Seconds = 30 };
        Assert.IsFalse(t.Update("p", 95, T0));
        Assert.IsFalse(t.Update("p", 96, T0.AddSeconds(29)));
        Assert.IsTrue(t.Update("p", 97, T0.AddSeconds(30)));
    }

    [TestMethod]
    public void Dropping_below_threshold_resets_the_timer()
    {
        var t = new AlertTracker { ThresholdPercent = 90, Seconds = 30 };
        t.Update("p", 95, T0);
        t.Update("p", 10, T0.AddSeconds(20));
        Assert.IsFalse(t.Update("p", 95, T0.AddSeconds(40)));
        Assert.IsTrue(t.Update("p", 95, T0.AddSeconds(71)));
    }

    [TestMethod]
    public void Cooldown_prevents_repeated_alerts()
    {
        var t = new AlertTracker { ThresholdPercent = 90, Seconds = 1, Cooldown = TimeSpan.FromMinutes(5) };
        t.Update("p", 99, T0);
        Assert.IsTrue(t.Update("p", 99, T0.AddSeconds(2)));
        Assert.IsFalse(t.Update("p", 99, T0.AddSeconds(60)));
        Assert.IsTrue(t.Update("p", 99, T0.AddMinutes(6)));
    }
}

[TestClass]
public class AnomalyDetectorTests
{
    [TestMethod]
    public void Steadily_growing_handles_are_flagged()
    {
        var d = new AnomalyDetector { Window = 10, MinHandleGrowth = 100 };
        bool flagged = false;
        for (int i = 0; i < 10; i++) flagged = d.Update("p", 100 + i * 20, 1);
        Assert.IsTrue(flagged);
    }

    [TestMethod]
    public void A_single_drop_clears_the_suspicion()
    {
        var d = new AnomalyDetector { Window = 10, MinHandleGrowth = 100 };
        bool flagged = false;
        for (int i = 0; i < 10; i++) flagged = d.Update("p", i == 5 ? 50 : 100 + i * 20, 1);
        Assert.IsFalse(flagged);
    }

    [TestMethod]
    public void Stable_process_is_never_flagged()
    {
        var d = new AnomalyDetector { Window = 10 };
        bool flagged = false;
        for (int i = 0; i < 30; i++) flagged = d.Update("p", 300, 2);
        Assert.IsFalse(flagged);
    }

    [TestMethod]
    public void Growing_child_count_is_flagged()
    {
        var d = new AnomalyDetector { Window = 10, MinChildGrowth = 5 };
        bool flagged = false;
        for (int i = 0; i < 10; i++) flagged = d.Update("p", 300, i);
        Assert.IsTrue(flagged);
    }

    [TestMethod]
    public void Not_enough_samples_means_no_flag()
    {
        var d = new AnomalyDetector { Window = 10, MinHandleGrowth = 1 };
        Assert.IsFalse(d.Update("p", 1, 0));
        Assert.IsFalse(d.Update("p", 5000, 0));
    }
}

[TestClass]
public class ProcessAdviceTests
{
    [TestMethod]
    public void Protected_process_is_critical()
    {
        Assert.AreEqual(Safety.Critical, ProcessAdvice.Evaluate("lsass.exe", 900, false, false, true).Level);
    }

    [TestMethod]
    public void Unknown_app_with_window_is_safe()
    {
        Assert.AreEqual(Safety.Safe, ProcessAdvice.Evaluate("mygame.exe", 4242, false, true, false).Level);
    }

    [TestMethod]
    public void Unknown_background_process_requires_caution()
    {
        Assert.AreEqual(Safety.Caution, ProcessAdvice.Evaluate("helper.exe", 4242, false, false, false).Level);
    }

    [TestMethod]
    public void Known_windows_process_has_its_own_explanation()
    {
        Assert.AreEqual("adv.explorer", ProcessAdvice.Evaluate("explorer.exe", 4242, false, true, true).Key);
    }
}

[TestClass]
public class FormatTests
{
    [TestMethod]
    public void Bytes_are_scaled()
    {
        StringAssert.Contains(Format.Bytes(1024 * 1024 * 5), "Mo");
        StringAssert.Contains(Format.Bytes(512), "o");
        StringAssert.Contains(Format.Bytes(3L * 1024 * 1024 * 1024), "Go");
    }
}

[TestClass]
public class ImpostorTests
{
    private const string Win = @"C:\Windows";

    [TestMethod]
    public void Genuine_system_file_in_System32_is_protected()
    {
        Assert.IsTrue(ProtectedProcesses.IsProtected("lsass.exe", 900, selfPid: 1, path: @"C:\Windows\System32\lsass.exe",
            windowsDir: Win, trustOf: _ => Trust.Valid));
    }

    [DataTestMethod]
    [DataRow(@"C:\Users\bob\AppData\Local\Temp\lsass.exe")]
    [DataRow(@"C:\Windows\Temp\csrss.exe")]          // dans C:\Windows mais pas dans System32
    [DataRow(@"D:\Downloads\svchost.exe")]
    public void Impostor_in_wrong_place_is_not_protected(string path)
    {
        string name = System.IO.Path.GetFileName(path);
        Assert.IsFalse(ProtectedProcesses.IsProtected(name, 4321, selfPid: 1, path: path, windowsDir: Win, trustOf: _ => Trust.Valid));
    }

    [DataTestMethod]
    [DataRow(Trust.Unsigned)]
    [DataRow(Trust.Invalid)]
    public void Right_place_but_not_signed_is_an_impostor(Trust trust)
    {
        Assert.IsFalse(ProtectedProcesses.IsProtected("winlogon.exe", 4321, selfPid: 1, path: @"C:\Windows\System32\winlogon.exe",
            windowsDir: Win, trustOf: _ => trust));
    }

    [TestMethod]
    public void Unknown_path_stays_protected_out_of_caution()
    {
        Assert.IsTrue(ProtectedProcesses.IsProtected("lsass.exe", 900, selfPid: 1, path: null, windowsDir: Win));
    }

    [TestMethod]
    public void Windows_critical_flag_always_protects_even_an_impostor()
    {
        Assert.IsTrue(ProtectedProcesses.IsProtected("lsass.exe", 4321, isCriticalFlag: true, selfPid: 1,
            path: @"C:\Temp\lsass.exe", windowsDir: Win));
    }

    [DataTestMethod]
    [DataRow("systemd", "/usr/lib/systemd/systemd", true)]
    [DataRow("init", "/sbin/init", true)]
    [DataRow("systemd", "/tmp/systemd", false)]
    [DataRow("dbus-daemon", "/home/bob/.cache/dbus-daemon", false)]
    public void Linux_critical_processes_follow_the_same_rule(string name, string path, bool expected)
    {
        Assert.AreEqual(expected, ProtectedProcesses.IsProtected(name, 500, selfPid: 1, path: path, platform: ProtectedProcesses.Platform.Linux));
    }

    [TestMethod]
    public void Linux_pid_1_and_2_are_always_protected()
    {
        Assert.IsTrue(ProtectedProcesses.IsProtected("anything", 1, selfPid: 99999, platform: ProtectedProcesses.Platform.Linux));
        Assert.IsTrue(ProtectedProcesses.IsProtected("anything", 2, selfPid: 99999, platform: ProtectedProcesses.Platform.Linux));
    }

    [TestMethod]
    public void MacOS_launchd_outside_its_folder_is_an_impostor()
    {
        Assert.IsTrue(ProtectedProcesses.IsProtected("launchd", 500, selfPid: 1, path: "/sbin/launchd", platform: ProtectedProcesses.Platform.MacOS));
        Assert.IsFalse(ProtectedProcesses.IsProtected("launchd", 500, selfPid: 1, path: "/Users/bob/launchd", platform: ProtectedProcesses.Platform.MacOS));
    }
}

[TestClass]
public class HistoryExportTests
{
    [TestMethod]
    public void Csv_export_contains_header_and_points()
    {
        string file = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "terminus-test-" + Guid.NewGuid() + ".db");
        var settings = new AppSettings { HistoryEnabled = true };
        using (var store = new Terminus.Services.HistoryStore(settings, file))
        {
            store.Offer(new Terminus.Services.SystemSnapshot { Time = DateTime.Now, Cpu = 12.5, RamUsed = 50, RamTotal = 100 });
            System.Threading.Thread.Sleep(600);
            var sys = new System.IO.StringWriter(); var proc = new System.IO.StringWriter();
            store.ExportCsv(sys, proc);
            StringAssert.StartsWith(sys.ToString(), "time,cpu_percent,ram_percent");
            StringAssert.Contains(sys.ToString(), ",12.5,50,");
            StringAssert.StartsWith(proc.ToString(), "time,process,pid");
        }
        foreach (var f in new[] { file, file + "-wal", file + "-shm" }) try { System.IO.File.Delete(f); } catch { }
    }

    [TestMethod]
    public void Default_retention_is_30_days()
        => Assert.AreEqual(30, new AppSettings().HistoryRetentionDays);
}
