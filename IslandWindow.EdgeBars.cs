using System.Windows;
using System.Windows.Media;
using DynamicIsland.Services;

namespace DynamicIsland;

// The two mini islands on the screen edges: Spotify's volume on the left, the monitor's brightness on the right.
public partial class IslandWindow
{
    EdgeBarWindow? _volumeBar, _brightBar;
    System.Windows.Threading.DispatcherTimer? _brightTimer;

    void StartEdgeBars()
    {
        _volumeBar = new EdgeBarWindow(EdgeBarWindow.Side.Left);
        _brightBar = new EdgeBarWindow(EdgeBarWindow.Side.Right);
        _volumeBar.UserSet += level => _spotifyVolume.Set((float)level);
        _volumeBar.UserToggle += () => _spotifyVolume.ToggleMute();
        _volumeBar.Revealed += _spotifyVolume.SampleNow;
        _brightBar.UserSet += level => WriteBrightness((int)Math.Round(level * 100));
        _brightBar.Revealed += SampleBrightness;
        ApplyEdgeLook(IslandThemes.Of(_settings.Theme));
        _volumeBar.Hidden = _brightBar.Hidden = _hiddenFullscreen;
        foreach (var bar in new[] { _volumeBar, _brightBar }) bar.Show();
        PlaceEdgeBars((_screen ?? System.Windows.Forms.Screen.PrimaryScreen!).Bounds);
        _brightTimer = MakeTimer(20, SampleBrightness);
        _brightTimer.Start();
        SampleBrightness();
    }

    void StopEdgeBars()
    {
        _brightTimer?.Stop();
        _volumeBar?.Close();
        _brightBar?.Close();
        _volumeBar = _brightBar = null;
    }

    void ApplyEdgeLook(Color ground)
    {
        _volumeBar?.SetGround(ground);
        _brightBar?.SetGround(ground);
    }

    void PlaceEdgeBars(System.Drawing.Rectangle bounds)
    {
        _volumeBar?.Place(bounds);
        _brightBar?.Place(bounds);
    }

    // The bars only come out on the shortcut (the same key puts them away) or briefly when a value changes elsewhere.
    void ToggleEdgeBars()
    {
        _volumeBar?.Toggle();
        _brightBar?.Toggle();
    }

    void HideEdgeBars(bool hide)
    {
        if (_volumeBar != null) _volumeBar.Hidden = hide;
        if (_brightBar != null) _brightBar.Hidden = hide;
    }
}
