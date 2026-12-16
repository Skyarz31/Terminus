using System.Collections.Generic;
using Terminus.Core;

namespace Terminus.Tests;

[TestClass]
public class GpuEnginesTests
{
    [DataTestMethod]
    [DataRow("3D", "3d")]
    [DataRow("VideoEncode", "videoencode")]
    [DataRow("Compute_0", "compute")]
    [DataRow("Compute_12", "compute")]
    [DataRow("Security", "other")]
    [DataRow("LegacyOverlay", "other")]
    public void Engine_names_are_normalised(string raw, string expected) =>
        Assert.AreEqual(expected, GpuEngines.Normalize(raw));

    [TestMethod]
    public void Different_engines_do_not_add_up_to_a_peak_above_the_busiest_one()
    {
        var game = new Dictionary<string, double> { ["3d"] = 90 };
        var recorder = new Dictionary<string, double> { ["videoencode"] = 51, ["3d"] = 4 };
        var all = GpuEngines.Combine(new IReadOnlyDictionary<string, double>?[] { game, recorder });
        Assert.AreEqual(94, GpuEngines.Peak(all), 0.001);   // 3D : 90 + 4, pas 90 + 51
        Assert.AreEqual(51, all["videoencode"], 0.001);
    }

    [TestMethod]
    public void Each_engine_is_capped_at_100()
    {
        var a = new Dictionary<string, double> { ["3d"] = 80 };
        var all = GpuEngines.Combine(new IReadOnlyDictionary<string, double>?[] { a, a, null });
        Assert.AreEqual(100, GpuEngines.Peak(all), 0.001);
    }

    [TestMethod]
    public void Tip_lists_busy_engines_first_and_is_null_when_idle()
    {
        var engines = new Dictionary<string, double> { ["copy"] = 12, ["3d"] = 90, ["videodecode"] = 0.2 };
        string? tip = GpuEngines.Tip(engines, e => e.ToUpperInvariant(), "NOTE");
        Assert.IsNotNull(tip);
        StringAssert.StartsWith(tip, "3D");
        Assert.IsFalse(tip.Contains("VIDEODECODE"));
        StringAssert.EndsWith(tip, "NOTE");
        Assert.IsNull(GpuEngines.Tip(new Dictionary<string, double>(), e => e, "NOTE"));
    }
}
