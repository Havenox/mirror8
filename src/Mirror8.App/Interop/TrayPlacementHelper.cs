using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;

namespace Mirror8.App.Interop;

/// <summary>
/// Posiciona o Tray Flyout no canto inferior direito do monitor ativo (multi-monitor e DPI-aware).
/// </summary>
internal static partial class TrayPlacementHelper
{
    private const uint MonitorDefaultToNearest = 2;
    private const double TaskbarMarginDip = 12.0;

    public static void PositionNearTray(Window window, double desiredWidth, double desiredHeight)
    {
        DpiScale dpi = VisualTreeHelper.GetDpi(window);
        double scaleX = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
        double scaleY = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;

        if (!GetCursorPos(out NativePoint cursor))
        {
            Rect fallback = SystemParameters.WorkArea;
            window.Left = fallback.Right - desiredWidth - TaskbarMarginDip;
            window.Top = fallback.Bottom - desiredHeight - TaskbarMarginDip;
            return;
        }

        nint monitor = MonitorFromPoint(cursor, MonitorDefaultToNearest);
        MonitorInfo info = new()
        {
            Size = (uint)Marshal.SizeOf<MonitorInfo>(),
        };

        if (!GetMonitorInfoW(monitor, ref info))
        {
            Rect fallback = SystemParameters.WorkArea;
            window.Left = fallback.Right - desiredWidth - TaskbarMarginDip;
            window.Top = fallback.Bottom - desiredHeight - TaskbarMarginDip;
            return;
        }

        double workLeft = info.WorkArea.Left / scaleX;
        double workTop = info.WorkArea.Top / scaleY;
        double workRight = info.WorkArea.Right / scaleX;
        double workBottom = info.WorkArea.Bottom / scaleY;

        double targetLeft = workRight - desiredWidth - TaskbarMarginDip;
        double targetTop = workBottom - desiredHeight - TaskbarMarginDip;

        window.Left = Math.Max(workLeft + TaskbarMarginDip, targetLeft);
        window.Top = Math.Max(workTop + TaskbarMarginDip, targetTop);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public uint Size;
        public NativeRect Monitor;
        public NativeRect WorkArea;
        public uint Flags;
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetCursorPos(out NativePoint point);

    [LibraryImport("user32.dll")]
    private static partial nint MonitorFromPoint(NativePoint pt, uint dwFlags);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetMonitorInfoW(nint hMonitor, ref MonitorInfo lpmi);
}
