using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace DocumentLink.UI;

/// <summary>Makes a modeless module window a child of Revit's main window.</summary>
public static class RevitOwner
{
    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    /// <summary>
    /// Sets Revit as owner and hands the focus back to Revit while the window closes. Without this Windows activates
    /// whatever window is next in z-order when an owned window closes, and Revit drops behind it (looks like it minimised).
    /// </summary>
    public static void Attach(Window window, IntPtr revitHandle)
    {
        new WindowInteropHelper(window) { Owner = revitHandle };
        window.Closing += (_, e) =>
        {
            if (!e.Cancel && revitHandle != IntPtr.Zero) SetForegroundWindow(revitHandle);
        };
    }
}
