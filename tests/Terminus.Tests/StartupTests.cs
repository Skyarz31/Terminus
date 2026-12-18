using System;
using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Terminus.Services;

namespace Terminus.Tests;

[TestClass]
public class StartupTests
{
    [ClassInitialize]
    public static void Init(TestContext _) => Loc.Load("en");

    [TestMethod]
    public void CleanTaskName_RemovesUserSid()
    {
        Assert.AreEqual("OneDrive Startup Task", StartupManager.CleanTaskName("OneDrive Startup Task-S-1-5-21-453312902-714665962-1757625887-1001"));
        Assert.AreEqual("NordVPN scheduled start", StartupManager.CleanTaskName("NordVPN scheduled start"));
    }

    [TestMethod]
    public void CommandTarget_QuotedAndPlain()
    {
        Assert.AreEqual(@"C:\Program Files\A B\a.exe", StartupManager.CommandTarget("\"C:\\Program Files\\A B\\a.exe\" --background"));
        Assert.AreEqual(@"C:\x\y.exe", StartupManager.CommandTarget(@"C:\x\y.exe --silent"));
        Assert.IsNull(StartupManager.CommandTarget("   "));
    }

    [TestMethod]
    public void CommandTarget_UnquotedPathWithSpaces_UsesExistingFile()
    {
        string dir = Path.Combine(Path.GetTempPath(), "term test " + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string exe = Path.Combine(dir, "app.exe");
        File.WriteAllText(exe, "x");
        try { Assert.AreEqual(exe, StartupManager.CommandTarget(exe + " --flag")); }
        finally { Directory.Delete(dir, true); }
    }

    [TestMethod]
    public void GetAll_NeverThrows_AndTasksAreMarked()
    {
        var all = StartupManager.GetAll();
        foreach (var a in all)
            Console.WriteLine($"{a.Location} | {a.Name} | {(a.Enabled ? "on" : "off")} | admin={a.NeedsAdmin} | {a.Command}");
        foreach (var a in all)
            if (a.Location == Loc.T("startup.task")) Assert.IsFalse(string.IsNullOrWhiteSpace(a.Command), a.Name);
    }
}

[TestClass]
public class StartupSourcesTests
{
    [TestMethod]
    public void PackageDisplayName_IsReadable()
    {
        Assert.AreEqual("Windows Terminal", StartupManager.PackageDisplayName("Microsoft.WindowsTerminal_8wekyb3d8bbwe", "StartTerminalOnLoginTask", false));
        Assert.AreEqual("Ear Trumpet", StartupManager.PackageDisplayName("40459File-New-Project.EarTrumpet_1sdd7yawvg6ne", "EarTrumpet", false));
        Assert.AreEqual("Local Send", StartupManager.PackageDisplayName("LocalSend.App_jmy6vbphemg6y", "localsend", false));
        Assert.AreEqual("M365Companions – CalendarStartupId", StartupManager.PackageDisplayName("Microsoft.M365Companions_8wekyb3d8bbwe", "CalendarStartupId", true));
    }

    [DataTestMethod]
    [DataRow(@"C:\Windows\system32\svchost.exe -k netsvcs", true)]
    [DataRow(@"%SystemRoot%\system32\svchost.exe -k LocalService", true)]
    [DataRow(@"\SystemRoot\System32\drivers\x.sys", true)]
    [DataRow(@"""C:\ProgramData\Microsoft\Windows Defender\Platform\4.18\MsMpEng.exe""", true)]
    [DataRow(@"""C:\Program Files\NordVPN\nordvpn-service.exe""", false)]
    [DataRow(@"C:\Program Files\MySQL\bin\mysqld.exe --defaults-file=x MySQL80", false)]
    public void IsWindowsOwned_FiltersWindowsServicesOnly(string image, bool expected)
        => Assert.AreEqual(expected, StartupManager.IsWindowsOwned(image, @"C:\Windows"));

    [TestMethod]
    public void GetAll_ListsEverySource_AndKeepsRememberedServices()
    {
        Loc.Load("en");
        var all = StartupManager.GetAll(new[] { "nordvpn-service" });
        foreach (var a in all) Console.WriteLine($"{a.Location} | {a.Name} | {(a.Enabled ? "on" : "off")}");
        Assert.IsTrue(all.Count > 0);
        Assert.IsTrue(all.TrueForAll(a => a.Name.Length > 0 && a.Command.Length > 0), "every row needs a name and a command");
    }
}
