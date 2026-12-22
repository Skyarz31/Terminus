using System;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Interop;

namespace Terminus.Native;

/// <summary>Debug builds with TERMINUS_TEST_SECONDARY=1: every window opens on the second screen and never takes the focus.</summary>
internal static class TestScreen
{
    [Conditional("DEBUG")]
    public static void Place(Window w, int width = 0, int height = 0)
    {
        if (Environment.GetEnvironmentVariable("TERMINUS_TEST_SECONDARY") != "1") return;
        var other = System.Windows.Forms.Screen.AllScreens.FirstOrDefault(s => !s.Primary);
        if (other == null) return;
        if (Environment.GetEnvironmentVariable("TERMINUS_TEST_SIZE")?.Split('x') is { Length: 2 } size && width > 0
            && int.TryParse(size[0], out int tw) && int.TryParse(size[1], out int th)) { width = tw; height = th; }
        w.ShowActivated = false;
        if (width == 0) w.WindowStartupLocation = WindowStartupLocation.Manual;
        w.SourceInitialized += (_, _) => NativeMethods.SetWindowPos(new WindowInteropHelper(w).Handle, IntPtr.Zero,
            other.Bounds.X + (width == 0 ? 420 : 60), other.Bounds.Y + (width == 0 ? 220 : 60), width, height,
            0x0010u | 0x0004u | (width == 0 ? 0x0001u : 0u));   // no activation, no z-order change, size kept when none is given
    }
}
