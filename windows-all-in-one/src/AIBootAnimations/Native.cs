using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace AIBootAnimations
{
    // ───────────────────────── Win32 ─────────────────────────
    public static class Native
    {
        public delegate bool EnumProc(IntPtr h, IntPtr l);

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [DllImport("user32.dll")]
        public static extern bool EnumWindows(EnumProc cb, IntPtr l);

        [DllImport("user32.dll")]
        public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);

        [DllImport("user32.dll")]
        public static extern bool IsWindowVisible(IntPtr h);

        [DllImport("user32.dll")]
        public static extern bool IsIconic(IntPtr h);

        [DllImport("user32.dll")]
        public static extern bool IsWindow(IntPtr h);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern int GetClassName(IntPtr h, StringBuilder sb, int n);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern int GetWindowText(IntPtr h, StringBuilder sb, int n);

        [DllImport("user32.dll")]
        public static extern int GetWindowTextLength(IntPtr h);

        [DllImport("user32.dll")]
        public static extern IntPtr GetWindow(IntPtr h, uint cmd);

        [DllImport("user32.dll")]
        public static extern bool GetWindowRect(IntPtr h, out RECT r);

        [DllImport("user32.dll")]
        public static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);

        [DllImport("user32.dll")]
        public static extern bool ShowWindow(IntPtr h, int cmd);

        [DllImport("user32.dll")]
        public static extern bool SetLayeredWindowAttributes(IntPtr h, uint key, byte alpha, uint flags);

        [DllImport("user32.dll")]
        public static extern bool GetLayeredWindowAttributes(IntPtr h, out uint key, out byte alpha, out uint flags);

        public delegate void WinEventProc(IntPtr hook, uint ev, IntPtr h, int idObject, int idChild, uint thread, uint time);

        [DllImport("user32.dll")]
        public static extern IntPtr SetWinEventHook(uint evMin, uint evMax, IntPtr mod, WinEventProc proc, uint pid, uint tid, uint flags);

        [DllImport("user32.dll")]
        public static extern bool UnhookWinEvent(IntPtr hook);

        [DllImport("user32.dll")]
        public static extern bool SetProcessDPIAware();

        [DllImport("user32.dll")]
        static extern bool SetProcessDpiAwarenessContext(IntPtr ctx);

        [DllImport("shcore.dll")]
        static extern int SetProcessDpiAwareness(int v);

        [DllImport("user32.dll")]
        static extern IntPtr GetThreadDpiAwarenessContext();

        [DllImport("user32.dll")]
        static extern int GetAwarenessFromDpiAwarenessContext(IntPtr ctx);

        [DllImport("user32.dll")]
        static extern bool AreDpiAwarenessContextsEqual(IntPtr a, IntPtr b);

        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int v, int size);

        /// 按每块屏幕各自的 DPI 工作（PerMonitorV2）：取到的窗口位置和摆放浮层用的坐标都是真实像素，
        /// 缩放不同的几块屏幕之间切换时浮层不会错位。清单里已经声明过，这里是清单没生效时的保险
        public static void EnablePerMonitorDpi()
        {
            try { if (SetProcessDpiAwarenessContext(new IntPtr(-4))) return; } catch { } // PerMonitorV2（Win10 1703+）
            try { if (SetProcessDpiAwareness(2) == 0) return; } catch { } // PerMonitor（Win8.1+）
            try { SetProcessDPIAware(); } catch { }
        }

        public static string DpiModeName()
        {
            try
            {
                var ctx = GetThreadDpiAwarenessContext();
                if (AreDpiAwarenessContextsEqual(ctx, new IntPtr(-4))) return "PerMonitorV2";
                int a = GetAwarenessFromDpiAwarenessContext(ctx);
                return a == 2 ? "PerMonitor" : a == 1 ? "System" : "Unaware";
            }
            catch
            {
                return "未知";
            }
        }

        /// Windows 11：窗口用圆角
        public static void RoundCorners(IntPtr h)
        {
            try
            {
                int v = 2 /*DWMWCP_ROUND*/;
                DwmSetWindowAttribute(h, 33 /*DWMWA_WINDOW_CORNER_PREFERENCE*/, ref v, 4);
            }
            catch
            {
            }
        }

        [DllImport("user32.dll")]
        public static extern bool GetCursorPos(out POINT p);

        [DllImport("user32.dll")]
        public static extern bool SetForegroundWindow(IntPtr h);

        [DllImport("user32.dll")]
        static extern IntPtr MonitorFromPoint(POINT p, uint flags);

        [StructLayout(LayoutKind.Sequential)]
        struct MONITORINFO
        {
            public int cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public uint dwFlags;
        }

        [DllImport("user32.dll")]
        static extern bool GetMonitorInfo(IntPtr h, ref MONITORINFO mi);

        [DllImport("shcore.dll")]
        static extern int GetDpiForMonitor(IntPtr h, int type, out uint x, out uint y);

        public delegate bool MonitorEnumProc(IntPtr mon, IntPtr dc, IntPtr rect, IntPtr data);

        [DllImport("user32.dll")]
        static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MonitorEnumProc cb, IntPtr data);

        /// 所有显示器的整块区域（真实像素），算浮层还有多少露在屏幕上用
        public static bool AllMonitorRects(List<RECT> rects)
        {
            bool ok = EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, delegate (IntPtr mon, IntPtr dc, IntPtr rect, IntPtr data)
            {
                var mi = new MONITORINFO
                {
                    cbSize = Marshal.SizeOf(typeof(MONITORINFO))
                };
                if (!GetMonitorInfo(mon, ref mi)) return false;
                if (mi.rcMonitor.Right > mi.rcMonitor.Left && mi.rcMonitor.Bottom > mi.rcMonitor.Top) rects.Add(mi.rcMonitor);
                return true;
            }, IntPtr.Zero);
            return ok && rects.Count > 0;
        }

        /// 某一点所在屏幕的工作区（去掉任务栏），真实像素
        public static RECT WorkAreaAt(POINT p)
        {
            var mi = new MONITORINFO
            {
                cbSize = Marshal.SizeOf(typeof(MONITORINFO))
            };
            GetMonitorInfo(MonitorFromPoint(p, 2 /*MONITOR_DEFAULTTONEAREST*/), ref mi);
            return mi.rcWork;
        }

        /// 某一点所在屏幕的缩放（1.0 = 100%）
        public static double ScaleAt(POINT p)
        {
            try
            {
                uint x;
                uint y;
                if (GetDpiForMonitor(MonitorFromPoint(p, 2), 0, out x, out y) == 0) return x / 96.0;
            }
            catch
            {
            }

            return 1.0;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct POINT
        {
            public int X;
            public int Y;
        }

        [DllImport("user32.dll")]
        public static extern IntPtr WindowFromPoint(POINT p);

        [DllImport("user32.dll")]
        public static extern IntPtr GetDC(IntPtr h);

        [DllImport("user32.dll")]
        public static extern int ReleaseDC(IntPtr h, IntPtr dc);

        [DllImport("gdi32.dll")]
        public static extern bool BitBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, int rop);

        [DllImport("user32.dll")]
        public static extern IntPtr GetAncestor(IntPtr h, uint flags);

        [DllImport("user32.dll", EntryPoint = "GetWindowLong")]
        static extern int GetWindowLong32(IntPtr h, int i);

        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtr")]
        static extern IntPtr GetWindowLongPtr64(IntPtr h, int i);

        [DllImport("user32.dll", EntryPoint = "SetWindowLong")]
        static extern int SetWindowLong32(IntPtr h, int i, int v);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtr")]
        static extern IntPtr SetWindowLongPtr64(IntPtr h, int i, IntPtr v);

        [DllImport("dwmapi.dll")]
        static extern int DwmGetWindowAttribute(IntPtr h, int attr, out RECT r, int size);

        [DllImport("dwmapi.dll")]
        static extern int DwmGetWindowAttribute(IntPtr h, int attr, out int v, int size);

        [DllImport("user32.dll")]
        public static extern IntPtr RegisterPowerSettingNotification(IntPtr h, ref Guid g, int flags);

        [DllImport("user32.dll")]
        public static extern bool UnregisterPowerSettingNotification(IntPtr h);

        /// 显示器亮 / 灭 / 变暗的通知
        public static readonly Guid GUID_CONSOLE_DISPLAY_STATE = new Guid("6FE69556-704A-47A0-8F24-C28D936FDA47");

        public const int GWL_EXSTYLE = -20;
        public const int GWLP_HWNDPARENT = -8;
        public const long WS_EX_TRANSPARENT = 0x20;
        public const long WS_EX_TOOLWINDOW = 0x80;
        public const long WS_EX_LAYERED = 0x80000;
        public const long WS_EX_NOACTIVATE = 0x8000000;
        public const long WS_EX_APPWINDOW = 0x40000;
        public const uint SWP_NOSIZE = 1;
        public const uint SWP_NOMOVE = 2;
        public const uint SWP_NOZORDER = 4;
        public const uint SWP_NOACTIVATE = 0x10;
        public const uint SWP_SHOWWINDOW = 0x40;
        public const uint SWP_NOOWNERZORDER = 0x200;
        public const uint LWA_ALPHA = 2;
        public const uint GW_OWNER = 4;
        public const uint GW_HWNDPREV = 3; // GW_HWNDPREV：叠放顺序里紧挨在上面的那个窗口
        public const long WS_EX_TOPMOST = 0x8;

        [StructLayout(LayoutKind.Sequential)]
        struct LASTINPUTINFO
        {
            public uint cbSize;
            public uint dwTime;
        }

        [DllImport("user32.dll")]
        static extern bool GetLastInputInfo(ref LASTINPUTINFO li);

        [StructLayout(LayoutKind.Sequential)]
        struct SYSTEM_POWER_STATUS
        {
            public byte ACLineStatus;
            public byte BatteryFlag;
            public byte BatteryLifePercent;
            public byte SystemStatusFlag;
            public int BatteryLifeTime;
            public int BatteryFullLifeTime;
        }

        [DllImport("kernel32.dll")]
        static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS s);

        [DllImport("powrprof.dll")]
        static extern uint PowerGetActiveScheme(IntPtr root, out IntPtr scheme);

        [DllImport("powrprof.dll")]
        static extern uint PowerReadACValueIndex(IntPtr root, IntPtr scheme, ref Guid sub, ref Guid setting, out uint v);

        [DllImport("powrprof.dll")]
        static extern uint PowerReadDCValueIndex(IntPtr root, IntPtr scheme, ref Guid sub, ref Guid setting, out uint v);

        [DllImport("kernel32.dll")]
        static extern IntPtr LocalFree(IntPtr p);
        static readonly Guid GUID_VIDEO_SUBGROUP = new Guid("7516B95F-F776-4464-8C53-06167F40CC99");
        static readonly Guid GUID_VIDEO_POWERDOWN_TIMEOUT = new Guid("3C0BC021-C8A8-4E07-A973-6B14CBCB2B7E");

        /// 用户多久没碰键盘鼠标了，毫秒
        public static long IdleMs()
        {
            var li = new LASTINPUTINFO
            {
                cbSize = (uint)Marshal.SizeOf(typeof(LASTINPUTINFO))
            };
            if (!GetLastInputInfo(ref li)) return -1; // 读不到：调用方当作不知道，不暂停也不恢复
            return unchecked((uint)Environment.TickCount - li.dwTime);
        }

        /// 当前电源计划里「多久不操作就关显示器」（插电 / 用电池分开），秒；设成「从不」或读不到返回 0
        public static int DisplayOffAfterSec()
        {
            IntPtr scheme = IntPtr.Zero;
            try
            {
                if (PowerGetActiveScheme(IntPtr.Zero, out scheme) != 0) return 0;
                Guid sub = GUID_VIDEO_SUBGROUP;
                Guid set = GUID_VIDEO_POWERDOWN_TIMEOUT;
                uint v;
                SYSTEM_POWER_STATUS ps;
                bool battery = GetSystemPowerStatus(out ps) && ps.ACLineStatus == 0;
                uint r = battery ? PowerReadDCValueIndex(IntPtr.Zero, scheme, ref sub, ref set, out v)
                    : PowerReadACValueIndex(IntPtr.Zero, scheme, ref sub, ref set, out v);
                return r == 0 && v > 0 ? (int)Math.Min(v, 86400u) : 0;
            }
            catch
            {
                return 0;
            }
            finally
            {
                if (scheme != IntPtr.Zero) LocalFree(scheme);
            }
        }

        public static long GetLong(IntPtr h, int i)
        { return IntPtr.Size == 8 ? GetWindowLongPtr64(h, i).ToInt64() : GetWindowLong32(h, i); }

        /// 整窗透明、不挡视线的窗口：分层 + 鼠标穿透（透明壁纸、桌面挂件这类铺满全屏的装饰浮层，
        /// 如 ChatGPT-Sun-Wallpaper，ex=0x080800A0，算成遮挡会让动画一开就停、永远不放），或分层且透明度为 0
        public static bool FullyTransparent(IntPtr h)
        {
            long ex = GetLong(h, GWL_EXSTYLE);
            if ((ex & WS_EX_LAYERED) == 0) return false;
            if ((ex & WS_EX_TRANSPARENT) != 0) return true;
            uint key;
            uint flags;
            byte alpha;
            return GetLayeredWindowAttributes(h, out key, out alpha, out flags)
                && (flags & LWA_ALPHA) != 0
                && alpha == 0;
        }

        public static void SetLong(IntPtr h, int i, long v)
        {
            if (IntPtr.Size == 8) SetWindowLongPtr64(h, i, new IntPtr(v));
            else SetWindowLong32(h, i, (int)v);
        }

        /// 窗口在屏幕上实际占的矩形（去掉 Windows 10/11 看不见的阴影边框），物理像素
        public static bool Bounds(IntPtr h, out RECT r)
        {
            if (DwmGetWindowAttribute(h, 9 /*DWMWA_EXTENDED_FRAME_BOUNDS*/, out r, Marshal.SizeOf(typeof(RECT))) == 0 && r.Right > r.Left) return true;
            return GetWindowRect(h, out r);
        }

        public static bool Cloaked(IntPtr h)
        {
            int v;
            return DwmGetWindowAttribute(h, 14 /*DWMWA_CLOAKED*/, out v, 4) == 0 && v != 0;
        }

        public static string ClassOf(IntPtr h)
        {
            var sb = new StringBuilder(256);
            GetClassName(h, sb, 256);
            return sb.ToString();
        }

        public static string TitleOf(IntPtr h)
        {
            var sb = new StringBuilder(512);
            GetWindowText(h, sb, 512);
            return sb.ToString();
        }
    }
}
