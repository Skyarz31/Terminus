using Terminus.Core;

namespace Terminus.Tests;

[TestClass]
public class SuspicionTests
{
    private const string Win = @"C:\Windows";

    private static Suspicion Eval(string name, string path, Trust trust = Trust.Valid,
        bool window = false, int net = 0, bool anomalous = false)
        => SuspicionDetector.Evaluate(new SuspicionInput(name, path, trust, window, net, anomalous), Win);

    [TestMethod]
    public void Real_svchost_in_System32_is_fine()
        => Assert.IsFalse(Eval("svchost.exe", @"C:\Windows\System32\svchost.exe").IsSuspect);

    [TestMethod]
    public void Real_explorer_in_Windows_root_is_fine()
        => Assert.IsFalse(Eval("explorer.exe", @"C:\Windows\explorer.exe").IsSuspect);

    [TestMethod]
    public void Svchost_outside_Windows_is_flagged()
    {
        var s = Eval("svchost.exe", @"C:\Users\bob\AppData\Roaming\svchost.exe", Trust.Unsigned);
        Assert.IsTrue(s.IsSuspect);
        Assert.IsTrue(s.Findings.Any(f => f.Reason == SuspicionReason.Impersonates));
    }

    [TestMethod]
    public void Explorer_in_System32_is_flagged()
        => Assert.IsTrue(Eval("explorer.exe", @"C:\Windows\System32\explorer.exe").IsSuspect);

    [TestMethod]
    public void Lookalike_names_are_flagged_when_unsigned()
    {
        foreach (var name in new[] { "svch0st.exe", "scvhost.exe", "lsasss.exe", "csrsss.exe", "explorar.exe" })
            Assert.IsTrue(Eval(name, @"C:\Users\bob\AppData\Local\x\" + name, Trust.Unsigned).IsSuspect, name);
    }

    [TestMethod]
    public void Lookalike_is_ignored_when_signature_is_valid_or_unknown()
    {
        Assert.IsFalse(Eval("service.exe", @"C:\Program Files\Vendor\service.exe", Trust.Valid).IsSuspect);
        Assert.IsFalse(Eval("svch0st.exe", @"C:\x\svch0st.exe", Trust.Unknown).IsSuspect);
    }

    [TestMethod]
    public void Short_names_never_count_as_lookalikes()
        => Assert.IsFalse(Eval("dwn.exe", @"C:\x\dwn.exe", Trust.Unsigned).IsSuspect);

    [TestMethod]
    public void Unsigned_in_temp_is_flagged()
        => Assert.IsTrue(Eval("update.exe", @"C:\Users\bob\AppData\Local\Temp\update.exe", Trust.Unsigned).IsSuspect);

    [TestMethod]
    public void Signed_installer_in_temp_is_fine()
        => Assert.IsFalse(Eval("setup.exe", @"C:\Users\bob\AppData\Local\Temp\setup.exe", Trust.Valid).IsSuspect);

    [TestMethod]
    public void Unsigned_in_downloads_alone_is_not_enough()
        => Assert.IsFalse(Eval("tool.exe", @"C:\Users\bob\Downloads\tool.exe", Trust.Unsigned, window: true).IsSuspect);

    [TestMethod]
    public void Unsigned_in_downloads_without_window_and_with_network_is_flagged()
        => Assert.IsTrue(Eval("tool.exe", @"C:\Users\bob\Downloads\tool.exe", Trust.Unsigned, window: false, net: 3).IsSuspect);

    [TestMethod]
    public void Unsigned_program_in_Program_Files_is_not_flagged()
        => Assert.IsFalse(Eval("mytool.exe", @"C:\Program Files\MyTool\mytool.exe", Trust.Unsigned, net: 2).IsSuspect);

    [TestMethod]
    public void Invalid_signature_is_flagged()
        => Assert.IsTrue(Eval("app.exe", @"C:\Program Files\App\app.exe", Trust.Invalid).IsSuspect);

    [TestMethod]
    public void Fake_document_name_is_flagged()
        => Assert.IsTrue(Eval("facture.pdf.exe", @"C:\Users\bob\Documents\facture.pdf.exe", Trust.Unknown).IsSuspect);

    [TestMethod]
    public void Anomaly_alone_is_flagged()
    {
        var s = Eval("leaky.exe", @"C:\Program Files\Leaky\leaky.exe", anomalous: true);
        Assert.IsTrue(s.IsSuspect);
        Assert.AreEqual(SuspicionReason.Anomaly, s.Findings.Single().Reason);
    }

    [TestMethod]
    public void Process_without_path_is_not_judged_on_location()
        => Assert.IsFalse(Eval("svchost.exe", "", Trust.Unknown).IsSuspect);

    [TestMethod]
    public void Ordinary_process_is_clean()
        => Assert.AreEqual(0, Eval("chrome.exe", @"C:\Program Files\Google\Chrome\Application\chrome.exe", window: true, net: 20).Score);

    [TestMethod]
    public void AlmostEqual_covers_each_kind_of_typo()
    {
        Assert.IsTrue(SuspicionDetector.AlmostEqual("svchost", "svch0st"));   // remplacement
        Assert.IsTrue(SuspicionDetector.AlmostEqual("svchost", "svchosts"));  // ajout
        Assert.IsTrue(SuspicionDetector.AlmostEqual("svchost", "svhost"));    // retrait
        Assert.IsTrue(SuspicionDetector.AlmostEqual("svchost", "scvhost"));   // inversion
        Assert.IsFalse(SuspicionDetector.AlmostEqual("svchost", "svchost"));  // identique
        Assert.IsFalse(SuspicionDetector.AlmostEqual("svchost", "notepad"));
    }
}

[TestClass]
public class ProtectionByPathTests
{
    private const string Win = @"C:\Windows";

    [TestMethod]
    public void Real_svchost_in_System32_stays_protected()
        => Assert.IsTrue(ProtectedProcesses.IsProtected("svchost.exe", 900, selfPid: 1, path: @"C:\Windows\System32\svchost.exe", windowsDir: Win));

    [TestMethod]
    public void Fake_svchost_outside_Windows_can_be_closed()
        => Assert.IsFalse(ProtectedProcesses.IsProtected("svchost.exe", 900, selfPid: 1, path: @"C:\Users\bob\AppData\Roaming\svchost.exe", windowsDir: Win));

    [TestMethod]
    public void Unknown_path_stays_protected_by_prudence()
        => Assert.IsTrue(ProtectedProcesses.IsProtected("lsass.exe", 900, selfPid: 1, path: "", windowsDir: Win));

    [TestMethod]
    public void Kernel_critical_flag_always_protects_even_outside_Windows()
        => Assert.IsTrue(ProtectedProcesses.IsProtected("svchost.exe", 900, isCriticalFlag: true, selfPid: 1, path: @"D:\evil\svchost.exe", windowsDir: Win));

    [TestMethod]
    public void Only_the_real_Terminus_is_protected_not_a_namesake()
    {
        const string self = @"C:\Users\bob\Desktop\Terminus.exe";
        Assert.IsTrue(ProtectedProcesses.IsProtected("Terminus.exe", 900, selfPid: 1, path: self, windowsDir: Win, selfPath: self));
        Assert.IsTrue(ProtectedProcesses.IsProtected("Terminus.exe", 900, selfPid: 1, path: "", windowsDir: Win, selfPath: self), "unknown path: prudence");
        Assert.IsFalse(ProtectedProcesses.IsProtected("Terminus.exe", 900, selfPid: 1, path: @"D:\evil\Terminus.exe", windowsDir: Win, selfPath: self));
        const string installed = @"C:\Users\bob\AppData\Local\Programs\Terminus\TerminusTaskManager.exe";
        Assert.IsTrue(ProtectedProcesses.IsProtected("TerminusTaskManager.exe", 900, selfPid: 1, path: installed, windowsDir: Win, selfPath: installed));
        Assert.IsFalse(ProtectedProcesses.IsProtected("TerminusTaskManager.exe", 900, selfPid: 1, path: @"D:\evil\TerminusTaskManager.exe", windowsDir: Win, selfPath: installed));
    }

    [TestMethod]
    public void Kill_policy_lets_a_fake_svchost_through_with_confirmation()
    {
        var fake = new KillTarget(new ProcessIdentity(900, "svchost.exe", default), false, @"C:\Users\bob\AppData\Roaming\svchost.exe");
        Assert.AreEqual(KillVerdict.NeedsConfirm, KillPolicy.Decide(fake, forced: true));
    }

    [TestMethod]
    public void Kill_policy_still_denies_a_target_without_path()
    {
        var real = new KillTarget(new ProcessIdentity(900, "svchost.exe", default));
        Assert.AreEqual(KillVerdict.Denied, KillPolicy.Decide(real, forced: true));
    }
}
