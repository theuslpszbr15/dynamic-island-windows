using System.Windows;
using System.Windows.Interop;
using Xunit;

namespace DynamicIsland.Tests;

/// <summary>Jarvis's prints leave the island out: Windows has to accept excluding our (transparent, layered) windows from
/// screen captures. Uses an invisible window off screen; nothing on the person's screen is captured.</summary>
public class CaptureTests
{
    [Fact]
    public void OurTransparentWindowsCanLeaveScreenCaptures()
    {
        bool excluded = false, restored = false;
        var thread = new Thread(() =>
        {
            var window = new Window
            {
                AllowsTransparency = true, WindowStyle = WindowStyle.None, Background = System.Windows.Media.Brushes.Transparent,
                Width = 40, Height = 40, Left = -4000, Top = -4000, ShowActivated = false, ShowInTaskbar = false, Topmost = true,
            };
            window.Show();
            var hwnd = new WindowInteropHelper(window).Handle;
            excluded = Native.SetWindowDisplayAffinity(hwnd, Native.WDA_EXCLUDEFROMCAPTURE);
            restored = Native.SetWindowDisplayAffinity(hwnd, 0);
            window.Close();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        // Windows 10 before 2004 refuses it for layered windows: the island then cloaks itself for the picture instead
        if (Environment.OSVersion.Version.Build < 19041) return;
        Assert.True(excluded);
        Assert.True(restored);
    }
}
