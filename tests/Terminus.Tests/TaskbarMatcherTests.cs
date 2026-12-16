using Terminus.Core;

namespace Terminus.Tests;

[TestClass]
public class TaskbarMatcherTests
{
    [DataTestMethod]
    [DataRow("Appid: Chrome", "Chrome")]
    [DataRow("Appid: C:\\Apps\\vodka.exe", "C:\\Apps\\vodka.exe")]
    [DataRow("StartButton", "")]
    [DataRow("", "")]
    public void App_id_is_read_from_the_automation_id(string automationId, string expected) =>
        Assert.AreEqual(expected, TaskbarMatcher.AppIdOf(automationId));

    [TestMethod]
    public void Explicit_window_id_must_equal_the_button_id()
    {
        Assert.IsTrue(TaskbarMatcher.Matches("Chrome", "chrome", @"C:\x\chrome.exe"));
        Assert.IsFalse(TaskbarMatcher.Matches("Chrome", "Discord", @"C:\x\chrome.exe"));
    }

    [TestMethod]
    public void Window_without_id_matches_by_program_path()
    {
        Assert.IsTrue(TaskbarMatcher.Matches(@"C:\Apps\vodka-launcher.exe", "", @"c:\apps\VODKA-launcher.exe"));
        Assert.IsFalse(TaskbarMatcher.Matches(@"C:\Apps\vodka-launcher.exe", "", @"C:\Apps\vodka.exe"));
    }

    [TestMethod]
    public void Empty_button_id_never_matches() =>
        Assert.IsFalse(TaskbarMatcher.Matches("", "", ""));

    [DataTestMethod]
    [DataRow("vodka.exe", "vodka")]
    [DataRow("Discord", "Discord")]
    public void Exe_suffix_is_removed(string label, string expected) =>
        Assert.AreEqual(expected, TaskbarMatcher.StripExe(label));
}
