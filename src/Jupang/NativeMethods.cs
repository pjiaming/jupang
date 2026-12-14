using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Jupang
{
    internal static class NativeMethods
    {
        private static readonly uint ProcessId = (uint)System.Diagnostics.Process.GetCurrentProcess().Id;
        internal static uint ResidentProcessId;
        internal const int GWL_EXSTYLE = -20, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;
        [StructLayout(LayoutKind.Sequential)] internal struct Point
        {
            public int X, Y;
            public Point(int x, int y) { X = x; Y = y; }
            public System.Windows.Point ToPoint() { return new System.Windows.Point(X, Y); }
        }
        [StructLayout(LayoutKind.Sequential)] internal struct Rect
        {
            public int Left, Top, Right, Bottom;
            public System.Windows.Point Center { get { return new System.Windows.Point((Left + Right) / 2.0, (Top + Bottom) / 2.0); } }
            public System.Windows.Rect ToRect() { return new System.Windows.Rect(Left, Top, Math.Max(0, Right - Left), Math.Max(0, Bottom - Top)); }
        }
        [StructLayout(LayoutKind.Sequential)] private struct MonitorInfo { public int Size; public Rect Monitor, Work; public uint Flags; }

        [DllImport("user32.dll")] internal static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] internal static extern bool SetForegroundWindow(IntPtr window);
        [DllImport("user32.dll")] internal static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
        [DllImport("user32.dll")] internal static extern IntPtr GetAncestor(IntPtr window, uint flags);
        [DllImport("user32.dll")] internal static extern IntPtr WindowFromPoint(Point point);
        [DllImport("user32.dll")] internal static extern bool GetWindowRect(IntPtr window, out Rect rect);
        [DllImport("user32.dll")] internal static extern IntPtr GetWindowLongPtr(IntPtr window, int index);
        [DllImport("user32.dll")] internal static extern IntPtr SetWindowLongPtr(IntPtr window, int index, IntPtr value);
        [DllImport("user32.dll")] internal static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
        [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(Point point, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
        [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint x, out uint y);
        [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

        internal static bool SupportsBackdrop { get { return Environment.OSVersion.Version.Build >= 22621; } }
        internal static bool ApplyMaterial(IntPtr handle, bool dark, bool glass, int borderColor)
        {
            int mode = dark ? 1 : 0;
            DwmSetWindowAttribute(handle, 20, ref mode, sizeof(int));
            // Use one native window contour; a second WPF outline leaves pale arcs around acrylic corners.
            DwmSetWindowAttribute(handle, 34, ref borderColor, sizeof(int));
            if (!SupportsBackdrop) return false;
            // DWMSBT_TRANSIENTWINDOW uses the compositor's desktop acrylic, not a blur of our own text.
            int backdrop = glass ? 3 : 1;
            return DwmSetWindowAttribute(handle, 38, ref backdrop, sizeof(int)) == 0 && glass;
        }

        internal static bool IsOurWindow(IntPtr window)
        {
            uint pid;
            GetWindowThreadProcessId(window, out pid);
            return pid == ProcessId || (ResidentProcessId != 0 && pid == ResidentProcessId);
        }
        internal static System.Windows.Rect WorkArea(System.Windows.Point point)
        {
            var info = new MonitorInfo { Size = Marshal.SizeOf(typeof(MonitorInfo)) };
            GetMonitorInfo(MonitorFromPoint(new Point((int)point.X, (int)point.Y), 2), ref info);
            return info.Work.ToRect();
        }
        internal static double MonitorScale(System.Windows.Point point)
        {
            uint x, y;
            return GetDpiForMonitor(MonitorFromPoint(new Point((int)point.X, (int)point.Y), 2), 0, out x, out y) == 0 ? x / 96.0 : 1;
        }
        internal static void StyleWindow(Window window, bool noActivate)
        {
            var handle = new WindowInteropHelper(window).Handle;
            long style = GetWindowLongPtr(handle, GWL_EXSTYLE).ToInt64();
            style = window.ShowInTaskbar ? style & ~WS_EX_TOOLWINDOW : style | WS_EX_TOOLWINDOW;
            style = noActivate ? style | WS_EX_NOACTIVATE : style & ~WS_EX_NOACTIVATE;
            SetWindowLongPtr(handle, GWL_EXSTYLE, new IntPtr(style));
            int rounded = 2;
            DwmSetWindowAttribute(handle, 33, ref rounded, sizeof(int));
        }
    }
}
