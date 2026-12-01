using DynamicIsland.Services;

namespace DynamicIsland;

// Jarvis's pictures of the screen (tirar_print, ver_tela, computer use) are of the person's screen, never of the island:
// every window of ours (the island, its cards, the mascots on the desktop, the side bars) leaves the capture meanwhile.
public partial class IslandWindow
{
    sealed class Restore(Action undo) : IDisposable
    {
        public void Dispose() => undo();
    }

    /// <summary>Takes our windows out of screen captures until disposed: excluded from capture where Windows allows it
    /// (nothing changes on screen), else cloaked for the moment of the picture.</summary>
    async Task<IDisposable> HideFromCaptureAsync()
    {
        var hidden = new List<(IntPtr Hwnd, bool Cloaked)>();
        foreach (var hwnd in Native.TopLevelWindows(Environment.ProcessId))
        {
            if (Native.SetWindowDisplayAffinity(hwnd, Native.WDA_EXCLUDEFROMCAPTURE)) hidden.Add((hwnd, false));
            else if (Native.SetCloaked(hwnd, true)) hidden.Add((hwnd, true));
            else Log.Warn("Capture", $"window {hwnd} could not be hidden from the picture");
        }
        Native.Flush();
        await Task.Delay(80);
        Native.Flush();
        return new Restore(() =>
        {
            foreach (var (hwnd, cloaked) in hidden)
            {
                if (cloaked) Native.SetCloaked(hwnd, false);
                // the glass theme and computer use keep the island out of captures on purpose
                else Native.SetWindowDisplayAffinity(hwnd, hwnd == _hwnd && (Glass || ComputerBusy) ? Native.WDA_EXCLUDEFROMCAPTURE : 0);
            }
        });
    }
}
