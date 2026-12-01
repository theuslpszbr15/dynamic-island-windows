using System.Runtime.InteropServices;
using Xunit;

namespace DynamicIsland.Tests;

/// <summary>Windows asking the tray menu for its accessibility object (WM_GETOBJECT) never brings up .NET's error dialog.</summary>
public class TrayMenuTests
{
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);

    [Fact]
    public void MenusAnswerAccessibilityQuestionsWithoutThrowing()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                using var menu = new TrayIcon.SafeMenu();
                using var submenu = new TrayIcon.SafeDropDown();
                menu.Items.Add("Configurações");
                submenu.Items.Add("Pílula flutuante");
                // OBJID_CLIENT, what screen readers and UI Automation ask for
                SendMessage(menu.Handle, 0x003D, IntPtr.Zero, -4);
                SendMessage(submenu.Handle, 0x003D, IntPtr.Zero, -4);
            }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Null(failure);
    }
}
