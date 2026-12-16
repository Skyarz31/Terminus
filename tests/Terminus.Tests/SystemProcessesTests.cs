using Terminus.Core;

namespace Terminus.Tests;

[TestClass]
public class SystemProcessesTests
{
    private const string Win = @"C:\Windows";

    private static bool Genuine(string name, string path, int pid = 1234, Trust trust = Trust.Valid, string company = "Microsoft Corporation",
        bool denied = false, bool critical = false) =>
        SystemProcesses.IsGenuine(name, pid, critical, path, denied, trust, company, selfPid: 99999, windowsDir: Win);

    [TestMethod]
    public void Real_windows_program_is_system() =>
        Assert.IsTrue(Genuine("svchost.exe", @"C:\Windows\System32\svchost.exe"));

    [TestMethod]
    public void Same_name_elsewhere_is_not_system() =>
        Assert.IsFalse(Genuine("svchost.exe", @"C:\Users\bob\AppData\Local\Temp\svchost.exe"));

    [TestMethod]
    public void Program_in_windows_folder_but_not_system32_is_not_system() =>
        Assert.IsFalse(Genuine("evil.exe", @"C:\Windows\Temp\evil.exe"));

    [DataTestMethod]
    [DataRow(Trust.Unsigned)]
    [DataRow(Trust.Invalid)]
    public void Unsigned_or_broken_signature_is_not_system(Trust trust) =>
        Assert.IsFalse(Genuine("lsass.exe", @"C:\Windows\System32\lsass.exe", trust: trust));

    [TestMethod]
    public void Signed_by_someone_else_is_not_system() =>
        Assert.IsFalse(Genuine("vendor.exe", @"C:\Windows\System32\vendor.exe", company: "Acme Inc."));

    [TestMethod]
    public void Signature_not_checked_yet_is_accepted_for_now() =>
        Assert.IsTrue(Genuine("services.exe", @"C:\Windows\System32\services.exe", trust: Trust.Unknown, company: ""));

    [TestMethod]
    public void Terminus_itself_is_never_system() =>
        Assert.IsFalse(SystemProcesses.IsGenuine("Terminus.exe", 99999, false, @"C:\Windows\System32\Terminus.exe", false, Trust.Valid, "Microsoft", selfPid: 99999, windowsDir: Win));

    [TestMethod]
    public void Unreadable_protected_process_is_system_only_when_access_is_denied()
    {
        Assert.IsTrue(Genuine("Registry", "", pid: 120, denied: true));
        Assert.IsFalse(Genuine("Registry", "", pid: 120, denied: false));
        Assert.IsFalse(Genuine("notepad.exe", "", pid: 5000, denied: true));
    }
}
