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
