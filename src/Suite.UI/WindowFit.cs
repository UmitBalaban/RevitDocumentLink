using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace DocumentLink.UI;

/// <summary>
/// Sizes windows to the monitor they open on (the one Revit is on): resizable module windows take
/// <see cref="Share"/> of the work area (never less than their MinWidth/MinHeight, never more than the work area)
/// and are centred; fixed dialogs only get a maximum size so they never run off the screen.
/// </summary>
public static class WindowFit
{
    /// <summary>Part of the monitor's work area a module window takes.</summary>
    public const double Share = 0.85;

    /// <summary>Windows designed at least this wide are module windows.</summary>
    public const double ModuleWidth = 1000;

    public static void Register(Window window) => window.SourceInitialized += (_, _) => Fit(window);

    private static void Fit(Window w)
    {
        var handle = new WindowInteropHelper(w).Handle;
        var owner = new WindowInteropHelper(w).Owner;
        var monitor = MonitorFromWindow(owner != IntPtr.Zero ? owner : handle, MonitorDefaultToNearest);
        var info = new MonitorInfo { Size = Marshal.SizeOf(typeof(MonitorInfo)) };
        if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref info)) return;
        var dpi = VisualTreeHelper.GetDpi(w);
        var work = new Rect(info.Work.Left / dpi.DpiScaleX, info.Work.Top / dpi.DpiScaleY,
            (info.Work.Right - info.Work.Left) / dpi.DpiScaleX, (info.Work.Bottom - info.Work.Top) / dpi.DpiScaleY);

        w.MaxWidth = Math.Min(w.MaxWidth, work.Width);
        w.MaxHeight = Math.Min(w.MaxHeight, work.Height);
        // Module windows (designed 1000+ wide); reports, lists and dialogs keep their size, clamped to the screen.
        var module = w.ResizeMode is ResizeMode.CanResize or ResizeMode.CanResizeWithGrip && w.SizeToContent == SizeToContent.Manual && w.Width >= ModuleWidth;
        if (!module) { w.Width = Math.Min(w.Width, work.Width); w.Height = Math.Min(w.Height, work.Height); return; }

        w.MinWidth = Math.Min(w.MinWidth, work.Width);
        w.MinHeight = Math.Min(w.MinHeight, work.Height);
        w.Width = Math.Max(w.MinWidth, Math.Round(work.Width * Share));
        w.Height = Math.Max(w.MinHeight, Math.Round(work.Height * Share));
        w.WindowStartupLocation = WindowStartupLocation.Manual;
        w.Left = work.Left + (work.Width - w.Width) / 2;
        w.Top = work.Top + (work.Height - w.Height) / 2;
    }

    private const int MonitorDefaultToNearest = 2;

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public NativeRect Monitor;
        public NativeRect Work;
        public uint Flags;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, int flags);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
}
