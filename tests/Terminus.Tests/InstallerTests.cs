using Terminus.Services;

namespace Terminus.Tests;

[TestClass]
public class InstallerTests
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "terminus-install-" + Guid.NewGuid().ToString("N"));
    private static readonly string Downloads = Path.Combine(Root, "Downloads");

    private static bool Offer(string exe, string installed = "", string declined = "", bool firstRun = false) =>
        Installer.ShouldOffer(exe, installed, declined, firstRun, new[] { Downloads });

    [TestMethod]
    public void Offered_on_the_first_run_and_from_downloads_only()
    {
        string downloaded = Path.Combine(Downloads, "Terminus.exe"), kept = Path.Combine(Root, "Apps", "Terminus.exe");
        Assert.IsTrue(Offer(kept, firstRun: true));
        Assert.IsTrue(Offer(downloaded));
        Assert.IsFalse(Offer(kept));
        Assert.IsFalse(Offer(Path.Combine(Root, "Downloads2", "Terminus.exe")));
        Assert.IsFalse(Offer(kept, installed: kept, firstRun: true), "already installed");
        Assert.IsFalse(Offer(downloaded, declined: downloaded), "the user said no");
    }

    [TestMethod]
    public void The_copy_survives_the_deletion_of_the_download()
    {
        Directory.CreateDirectory(Downloads);
        string source = Path.Combine(Downloads, "Terminus (1).exe"), folder = Path.Combine(Root, "Programs", "Terminus");
        try
        {
            File.WriteAllText(source, "new");
            string target = Installer.CopyTo(source, folder);
            Installer.CopyTo(source, folder);   // over an older copy
            File.Delete(source);
            Assert.AreEqual(Path.Combine(folder, "Terminus.exe"), target);
            Assert.AreEqual("new", File.ReadAllText(target));
            Assert.AreEqual(1, Directory.GetFiles(folder).Length);
            Assert.ThrowsException<DirectoryNotFoundException>(() => Installer.CopyTo(target, "relative"));
        }
        finally { Directory.Delete(Root, true); }
    }
}
