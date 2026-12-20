using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Terminus.Tests;

[TestClass]
public class RestartTests
{
    [TestMethod]
    public void ShowArgument_ParsesPageOrNothing()
    {
        Assert.IsNull(App.ShowArgument(new[] { "--background" }));
        Assert.AreEqual("", App.ShowArgument(new[] { "--show" }));
        Assert.AreEqual("", App.ShowArgument(new[] { "--show", "--wait-pid", "12" }));
        Assert.AreEqual("settings", App.ShowArgument(new[] { "--wait-pid", "12", "--show", "settings" }));
    }

    [TestMethod]
    public void OfferRestart_RaisesAndDismissClears()
    {
        var s = new AppServices();
        int raised = 0;
        s.RestartPendingChanged += () => raised++;
        Assert.IsFalse(s.RestartPending);
        s.OfferRestart();
        Assert.IsTrue(s.RestartPending);
        s.DismissRestart();
        Assert.IsFalse(s.RestartPending);
        Assert.AreEqual(2, raised);
    }
}

[TestClass]
public class ShutdownTests
{
    [TestMethod]
    public void ProcessService_PokeAfterDispose_DoesNotThrow()
    {
        var p = new Terminus.Services.ProcessService();
        p.Dispose();
        p.Poke();
        p.RequestRefresh();
    }
}
