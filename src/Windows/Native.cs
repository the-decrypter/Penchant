using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace Penchant.Windows
{
    static class Native
    {
        [StructLayout(LayoutKind.Sequential)] public struct Point { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] public struct Rect { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] struct Margins { public int Left, Right, Top, Bottom; }

        [DllImport("user32.dll")] public static extern bool GetCursorPos(out Point p);

        [StructLayout(LayoutKind.Sequential)] struct CursorInfo { public int Size, Flags; public IntPtr Handle; public Point At; }
        [DllImport("user32.dll")] static extern bool GetCursorInfo(ref CursorInfo info);

        /// <summary>Games hide the cursor while you play and show it in menus.</summary>
        public static bool CursorShown()
        {
            var i = new CursorInfo { Size = Marshal.SizeOf(typeof(CursorInfo)) };
            return !GetCursorInfo(ref i) || (i.Flags & 1) != 0 && i.Handle != IntPtr.Zero;
        }
        [DllImport("user32.dll")] public static extern uint GetClipboardSequenceNumber();
        [DllImport("user32.dll")] public static extern int GetSystemMetrics(int index);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern bool AllowSetForegroundWindow(int process);
        [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hgt, uint flags);
        [DllImport("user32.dll")] public static extern IntPtr MonitorFromPoint(Point p, uint flags);
        [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr h);
        [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint x, out uint y);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr GetWindowLongPtr(IntPtr h, int index);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] static extern IntPtr SetWindowLongPtr(IntPtr h, int index, IntPtr value);
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attribute, ref int value, int size);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder name, ref int size);
        [DllImport("advapi32.dll")] static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
        [DllImport("advapi32.dll")] static extern bool GetTokenInformation(IntPtr token, int info, out int value, int size, out int needed);

        /// <summary>Size of the monitor's pixels: 1.25 at 125% scaling.</summary>
        public static double ScaleAt(int x, int y)
        {
            uint dx, dy;
            return GetDpiForMonitor(MonitorFromPoint(new Point { X = x, Y = y }, 2), 0, out dx, out dy) == 0 ? dx / 96.0 : 1;
        }

        /// <summary>Never takes focus, doesn't show in Alt+Tab.</summary>
        public static void MakeOverlay(IntPtr h, bool clickable)
        {
            long style = 0x08000000L | 0x00000080 | 0x00000008 | (clickable ? 0L : 0x00000020L);
            SetWindowLongPtr(h, -20, new IntPtr(GetWindowLongPtr(h, -20).ToInt64() | style));
        }

        public static void SetDark(IntPtr h, bool dark) { int v = dark ? 1 : 0; DwmSetWindowAttribute(h, 20, ref v, 4); }
        public static void RoundCorners(IntPtr h) { int v = 2; DwmSetWindowAttribute(h, 33, ref v, 4); }
        /// <summary>2 is Mica, 3 is acrylic. Returns false on Windows versions without them.</summary>
        public static bool SetBackdrop(IntPtr h, int kind) { return DwmSetWindowAttribute(h, 38, ref kind, 4) == 0; }

        public class ForegroundApp { public string Name; public bool Elevated; }

        public static ForegroundApp GetForegroundApp()
        {
            uint pid;
            GetWindowThreadProcessId(GetForegroundWindow(), out pid);
            if (pid == 0) return null;
            IntPtr process = OpenProcess(0x1000, false, pid);
            if (process == IntPtr.Zero) return null;
            try
            {
                var path = new StringBuilder(1024);
                int size = path.Capacity;
                if (!QueryFullProcessImageName(process, 0, path, ref size)) return null;
                var app = new ForegroundApp { Name = System.IO.Path.GetFileNameWithoutExtension(path.ToString()) };
                IntPtr token;
                if (OpenProcessToken(process, 8, out token))
                {
                    int elevated, needed;
                    app.Elevated = GetTokenInformation(token, 20, out elevated, 4, out needed) && elevated != 0;
                    CloseHandle(token);
                }
                else app.Elevated = true;     // Windows refuses only when the other app outranks us
                return app;
            }
            finally { CloseHandle(process); }
        }
    }
}
