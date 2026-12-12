using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace AIBootAnimations
{
    // ───────────────────────── 找目标应用的主窗口 ─────────────────────────
    public struct Target
    {
        public IntPtr Hwnd;
        public uint Pid;

        public bool Valid
        {
            get { return Hwnd != IntPtr.Zero; }
        }
    }

    public static class Finder
    {
        /// 测试用：按窗口标题找（比如记事本），不找目标应用
        public static string TestTitle;
        static readonly Dictionary<uint, string> NameCache = new Dictionary<uint, string>();
        static readonly uint Self = (uint)Process.GetCurrentProcess().Id;

        static string ProcName(uint pid)
        {
            string n;
            if (NameCache.TryGetValue(pid, out n)) return n;
            try
            {
                using (var process = Process.GetProcessById((int)pid))
                {
                    n = process.ProcessName;
                }
            }
            catch
            {
                n = "";
            }

            if (NameCache.Count > 500) NameCache.Clear();
            NameCache[pid] = n;
            return n;
        }

        /// 找某个应用最大的那个可见主窗口。目标都是 Electron 程序，会有好几个进程和隐藏窗口，只挑看得见、够大的顶层窗口
        public static Target Find(Profile p)
        {
            Target best = new Target();
            long bestArea = 0;
            Native.EnumWindows(delegate (IntPtr h, IntPtr l)
            {
                if (!Native.IsWindowVisible(h) || Native.IsIconic(h) || Native.Cloaked(h)) return true;
                if (Native.GetWindow(h, Native.GW_OWNER) != IntPtr.Zero) return true;
                uint pid;
                Native.GetWindowThreadProcessId(h, out pid);
                if (pid == Self) return true;
                if (TestTitle != null)
                {
                    if (Native.TitleOf(h).IndexOf(TestTitle, StringComparison.OrdinalIgnoreCase) < 0) return true;
                }
                else
                {
                    if (p.RequireChromeClass && Native.ClassOf(h) != "Chrome_WidgetWin_1") return true;
                    if (!p.MatchesProcess(ProcName(pid))) return true;
                    if (Native.GetWindowTextLength(h) == 0) return true;
                }

                Native.RECT r;
                if (!Native.Bounds(h, out r)) return true;
                int w = r.Right - r.Left;
                int ht = r.Bottom - r.Top;
                if (w < 400 || ht < 300) return true;
                long area = (long)w * ht;
                if (area > bestArea)
                {
                    bestArea = area;
                    best.Hwnd = h;
                    best.Pid = pid;
                }

                return true;
            }, IntPtr.Zero);
            return best;
        }

        public static bool ProcessAlive(uint pid)
        {
            try
            {
                return !Process.GetProcessById((int)pid).HasExited;
            }
            catch
            {
                return false;
            }
        }
    }
}
