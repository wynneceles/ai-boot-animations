// GPT 开机动画 · Windows 版 —— 外置浮层小程序
// 检测 ChatGPT 桌面端启动 → 盖在它的主窗口上播放开屏动画 → 进入循环帧后半透明、点击穿透，作为循环背景一直播放。
// 不修改 ChatGPT 的任何文件。用系统自带的 .NET Framework 4.x 编译器编译（C# 5 语法），不需要装任何 SDK。
//
// Copyright (C) 2026 wynneceles
// 本程序以 GNU GPL v3 发布，见仓库根目录 LICENSE。
// This program is free software under the GNU General Public License v3.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using WF = System.Windows.Forms;
using SD = System.Drawing;

[assembly: System.Reflection.AssemblyFileVersion(GPTBootAnimation.AppInfo.Version)]
[assembly: System.Reflection.AssemblyInformationalVersion(GPTBootAnimation.AppInfo.Version)]

namespace GPTBootAnimation
{
    /// 版本号：发版时改这里，要和发布的 tag（gpt-v1.2.3 里的 1.2.3）一致，release.sh 会核对。托盘「检查更新」拿它和 GitHub 上的最新版比
    public static class AppInfo { public const string Version = "1.6.0"; }

    // ───────────────────────── 配置 ─────────────────────────

    public class Subtitle
    {
        public string Text; public double Start; public double End;
        public Subtitle(string t, double s, double e) { Text = t; Start = s; End = e; }
    }

    public class Config
    {
        public bool PlayIntro = true;            // ChatGPT 启动时播放开屏动画
        public bool LoopBackground = true;       // 开屏后保留半透明循环背景
        public bool StaticBackground = false;    // 静态背景：开屏放完后停在开屏最后一帧，不放循环视频（播放器全关，不解码）
        public double FadeStartSeconds = 11.4;   // 成片里进入循环帧的时间点：甩牌落定后第 342 帧
        public double FadeDurationSeconds = 1.2; // 从不透明淡到半透明用多久
        public double ResidualAlpha = 0.25;      // 循环背景不透明度
        public double IntroVolume = 1.0;         // 开屏音量（再乘系统音量）
        public bool ShowSubtitles = true;
        public bool AutoCheckUpdates = true;     // 托盘「自动检查更新」：每天看一次 GitHub 上有没有新版本，有就在托盘图标上加红点
        public double SubtitleFadeSeconds = 0.5;
        public double SubtitleWidthRatio = 0.6;  // 第一句字幕约占窗口宽度的比例
        public List<Subtitle> Subtitles = new List<Subtitle> {
            new Subtitle("Every answer... is already in my hand.", 3.2, 7.2),
            new Subtitle("All I lack... is your question.", 8.65, 11.6),
        };
        /// 播哪一套动画："tarot" = 龙娘塔罗（原版），"sword" = 龙娘拔剑
        public string Animation = "tarot";
        /// 循环背景用哪一套，和开屏分开选
        public string LoopAnimation = "tarot";
        /// 拔剑版：最后 1 秒反光从剑格扫到剑尖（9.4–10.35s），浮层跟着反光一起淡出、露出界面
        public double SwordFadeStartSeconds = 9.4;
        public double SwordFadeDurationSeconds = 0.95;
        public List<Subtitle> SwordSubtitles = new List<Subtitle> {
            new Subtitle("The storm has passed...", 5.1, 6.6),
            new Subtitle("Now, I'm listening.", 7.0, 8.3),
        };
        public static readonly string[] AnimationKeys = { "tarot", "sword" };
        public static readonly string[] AnimationTitles = { "龙娘塔罗", "龙娘拔剑" };
        public static string AnimationTitle(string k) { int i = Array.IndexOf(AnimationKeys, k); return i >= 0 ? AnimationTitles[i] : k; }
        static bool HasAsset(string n) { return File.Exists(Path.Combine(App.AssetsDir, n)); }
        // 包里没有拔剑素材（比如换了自己的动画）就整套按塔罗来：素材、字幕、淡出时间一起退回
        public static bool Available(string key, bool loop)
        {
            if (key != "sword") return true;
            return loop ? HasAsset("loop_sword-x2.mp4") || HasAsset("loop_sword.mp4") : HasAsset("intro_sword.mp4");
        }
        public bool IsSword { get { return Animation == "sword" && Available("sword", false); } }
        public bool IsSwordLoop { get { return LoopAnimation == "sword" && Available("sword", true); } }
        // 实际在用的那套（选了拔剑但素材不在 = 塔罗），菜单和设置窗口按这个显示
        public string EffectiveAnimation { get { return IsSword ? "sword" : "tarot"; } }
        public string EffectiveLoopAnimation { get { return IsSwordLoop ? "sword" : "tarot"; } }
        public static string IntroFileFor(bool sword) { return sword ? "intro_sword.mp4" : "intro.mp4"; }
        public static string StillFileFor(bool sword) { return sword ? "intro_sword-last.png" : "intro-last.png"; }

        public static string Dir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GPTBootAnimation"); } }
        public static string FilePath { get { return Path.Combine(Dir, "config.json"); } }

        static double D(Dictionary<string, object> d, string k, double def)
        {
            object v; if (d.TryGetValue(k, out v) && v != null) { try { return Convert.ToDouble(v, CultureInfo.InvariantCulture); } catch { } }
            return def;
        }
        static bool B(Dictionary<string, object> d, string k, bool def)
        {
            object v; if (d.TryGetValue(k, out v) && v is bool) return (bool)v;
            return def;
        }
        static string A(Dictionary<string, object> d, string k, string def)
        {
            object v; if (d.TryGetValue(k, out v) && v is string && Array.IndexOf(AnimationKeys, (string)v) >= 0) return (string)v;
            return def;
        }
        static List<Subtitle> Subs(Dictionary<string, object> d, string k, List<Subtitle> def)
        {
            object subs;
            if (!d.TryGetValue(k, out subs) || !(subs is object[])) return def;
            var list = new List<Subtitle>();
            foreach (var o in (object[])subs)
            {
                var s = o as Dictionary<string, object>;
                if (s == null || !s.ContainsKey("text")) continue;
                list.Add(new Subtitle(Convert.ToString(s["text"]), D(s, "start", 0), D(s, "end", 0)));
            }
            return list;
        }

        public static Config Load()
        {
            var c = new Config();
            try
            {
                if (File.Exists(FilePath))
                {
                    var d = new JavaScriptSerializer().DeserializeObject(File.ReadAllText(FilePath, Encoding.UTF8)) as Dictionary<string, object>;
                    if (d != null)
                    {
                        c.PlayIntro = B(d, "playIntro", c.PlayIntro);
                        c.LoopBackground = B(d, "loopBackground", c.LoopBackground);
                        c.StaticBackground = B(d, "staticBackground", c.StaticBackground);
                        c.FadeStartSeconds = D(d, "fadeStartSeconds", c.FadeStartSeconds);
                        c.FadeDurationSeconds = D(d, "fadeDurationSeconds", c.FadeDurationSeconds);
                        c.ResidualAlpha = D(d, "residualAlpha", c.ResidualAlpha);
                        c.IntroVolume = D(d, "introVolume", c.IntroVolume);
                        c.ShowSubtitles = B(d, "showSubtitles", c.ShowSubtitles);
                        c.AutoCheckUpdates = B(d, "autoCheckUpdates", c.AutoCheckUpdates);
                        c.SubtitleFadeSeconds = D(d, "subtitleFadeSeconds", c.SubtitleFadeSeconds);
                        c.SubtitleWidthRatio = D(d, "subtitleWidthRatio", c.SubtitleWidthRatio);
                        c.Subtitles = Subs(d, "subtitles", c.Subtitles);
                        c.Animation = A(d, "animation", c.Animation);
                        c.LoopAnimation = A(d, "loopAnimation", c.Animation); // 老设置没有这一项：循环跟开屏同一套
                        // 手改坏了（负数、NaN、Infinity、太大）就用默认值：Infinity 会让淡出永远走不完
                        double fs = D(d, "swordFadeStartSeconds", c.SwordFadeStartSeconds), fd = D(d, "swordFadeDurationSeconds", c.SwordFadeDurationSeconds);
                        if (fs >= 0 && fs <= 60) c.SwordFadeStartSeconds = fs;
                        if (fd >= 0.05 && fd <= 10) c.SwordFadeDurationSeconds = fd;
                        c.SwordSubtitles = Subs(d, "swordSubtitles", c.SwordSubtitles);
                    }
                }
            }
            catch (Exception e) { Log.W("设置文件读不了，用默认值：" + e.Message); }
            c.Save(); // 补齐新字段
            return c;
        }

        static string N(double v) { return v.ToString("0.###", CultureInfo.InvariantCulture); }
        static string L(bool v) { return v ? "true" : "false"; }

        static void AppendSubs(StringBuilder sb, JavaScriptSerializer js, string key, List<Subtitle> list)
        {
            sb.Append("  \"" + key + "\" : [\n");
            for (int i = 0; i < list.Count; i++)
            {
                var s = list[i];
                sb.Append("    {\n      \"end\" : " + N(s.End) + ",\n      \"start\" : " + N(s.Start) + ",\n      \"text\" : " + js.Serialize(s.Text) + "\n    }");
                sb.Append(i < list.Count - 1 ? ",\n" : "\n");
            }
            sb.Append("  ]");
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Dir);
                var js = new JavaScriptSerializer();
                var sb = new StringBuilder();
                sb.Append("{\n");
                sb.Append("  \"animation\" : " + js.Serialize(Animation) + ",\n");
                sb.Append("  \"autoCheckUpdates\" : " + L(AutoCheckUpdates) + ",\n");
                sb.Append("  \"fadeDurationSeconds\" : " + N(FadeDurationSeconds) + ",\n");
                sb.Append("  \"fadeStartSeconds\" : " + N(FadeStartSeconds) + ",\n");
                sb.Append("  \"introVolume\" : " + N(IntroVolume) + ",\n");
                sb.Append("  \"loopAnimation\" : " + js.Serialize(LoopAnimation) + ",\n");
                sb.Append("  \"loopBackground\" : " + L(LoopBackground) + ",\n");
                sb.Append("  \"playIntro\" : " + L(PlayIntro) + ",\n");
                sb.Append("  \"residualAlpha\" : " + N(ResidualAlpha) + ",\n");
                sb.Append("  \"showSubtitles\" : " + L(ShowSubtitles) + ",\n");
                sb.Append("  \"staticBackground\" : " + L(StaticBackground) + ",\n");
                sb.Append("  \"subtitleFadeSeconds\" : " + N(SubtitleFadeSeconds) + ",\n");
                sb.Append("  \"subtitleWidthRatio\" : " + N(SubtitleWidthRatio) + ",\n");
                AppendSubs(sb, js, "subtitles", Subtitles); sb.Append(",\n");
                sb.Append("  \"swordFadeDurationSeconds\" : " + N(SwordFadeDurationSeconds) + ",\n");
                sb.Append("  \"swordFadeStartSeconds\" : " + N(SwordFadeStartSeconds) + ",\n");
                AppendSubs(sb, js, "swordSubtitles", SwordSubtitles); sb.Append("\n}\n");
                File.WriteAllText(FilePath, sb.ToString(), new UTF8Encoding(false));
            }
            catch (Exception e) { Log.W("设置文件写不了：" + e.Message); }
        }
    }

    // ───────────────────────── 日志 ─────────────────────────

    /// 双显卡笔记本上 Windows 默认让新程序用核显，播 4K 视频会掉帧。
    /// 现在默认不替用户选（让 Windows 决定）；旧版自动写的「高性能」会清掉一次，用户自己选过的不动。
    /// 用户自己在那里选过（不管选了什么）就不再动；只有一块显卡什么都不做。卸载时 uninstall.ps1 会删掉这一项。
    /// 双显卡机器差别很大（有的屏幕接在核显上，独显画完还要再搬一道，反而更费 CPU，#9），
    /// 所以托盘菜单和设置窗口里可以自己选「让 Windows 决定 / 省电 / 高性能」，选完自动重启小程序生效。
    public static class GpuPref
    {
        const string Key = @"Software\Microsoft\DirectX\UserGpuPreferences";
        public static void Ensure()
        {
            try
            {
                string exe = Process.GetCurrentProcess().MainModule.FileName;
                using (var k = Registry.CurrentUser.CreateSubKey(Key))
                {
                    if (k == null) return;
                    var cur = k.GetValue(exe) as string;
                    // 以前检测到两块显卡就自动设成「高性能（独显）」。可很多游戏本的笔记本屏接在核显上，独显画完每一帧还要搬给核显，
                    // 反而更卡（开屏一顿一顿、目标程序一忙就掉帧）；视频只有 1080p，核显完全播得动。现在默认交给 Windows 决定。
                    // 旧版自动写的那条「独显」清掉一次（用户自己在菜单里选过的不动；选过的记号由 Set 写）
                    string done = Path.Combine(Config.Dir, "gpu-default-windows"), chosen = Path.Combine(Config.Dir, "gpu-user-chosen");
                    if (!File.Exists(done))
                    {
                        if (cur == "GpuPreference=2;" && !File.Exists(chosen))
                        {
                            k.DeleteValue(exe, false); cur = null;
                            Log.W("旧版自动设成了独显渲染，改回让 Windows 决定（想用独显可以在菜单「渲染显卡」里选）");
                        }
                        try { Directory.CreateDirectory(Config.Dir); File.WriteAllText(done, "1"); } catch { }
                    }
                    Log.W("渲染显卡：" + (cur == null ? "让 Windows 决定（默认）" : cur));
                }
            }
            catch (Exception ex) { Log.W("独显设置失败：" + ex.Message); }
        }

        /// 用户手动选的渲染显卡：0 = 让 Windows 决定，1 = 省电（核显），2 = 高性能（独显）；-1 = 还没设过
        public static int Current()
        {
            try
            {
                string exe = Process.GetCurrentProcess().MainModule.FileName;
                using (var k = Registry.CurrentUser.OpenSubKey(Key))
                {
                    var cur = k == null ? null : k.GetValue(exe) as string;
                    if (cur == null) return 0;   // 没设过 = 让 Windows 决定
                    var m = System.Text.RegularExpressions.Regex.Match(cur, @"GpuPreference=(\d)");
                    return m.Success ? int.Parse(m.Groups[1].Value) : -1;
                }
            }
            catch { return -1; }
        }

        /// 写进「设置 → 系统 → 显示 → 图形」里本程序的那一项（和用户在系统设置里手动选一样），下次启动生效
        public static bool Set(int pref)
        {
            try
            {
                string exe = Process.GetCurrentProcess().MainModule.FileName;
                using (var k = Registry.CurrentUser.CreateSubKey(Key))
                {
                    if (k == null) return false;
                    k.SetValue(exe, "GpuPreference=" + pref + ";", RegistryValueKind.String);
                }
                try { Directory.CreateDirectory(Config.Dir); File.WriteAllText(Path.Combine(Config.Dir, "gpu-user-chosen"), "1"); } catch { } // 用户自己选过，以后不替用户改
                Log.W("渲染显卡改为：" + Name(pref));
                return true;
            }
            catch (Exception ex) { Log.W("渲染显卡设置失败：" + ex.Message); return false; }
        }

        public static readonly string[] Names = { "让 Windows 决定", "省电（核显）", "高性能（独显）" };
        public static string Name(int pref) { return pref >= 0 && pref < Names.Length ? Names[pref] : "未设置"; }

        /// 有两块以上真实显卡才显示切换项（只有一块时选什么都一样）
        static List<string> gpus;
        public static bool HasChoice()
        {
            try { if (gpus == null) gpus = ListGpus(); } catch { gpus = new List<string>(); }
            return gpus.Count >= 2;
        }

        /// 列出真实显卡（排除远程桌面、虚拟显示器这类假适配器）
        static List<string> ListGpus()
        {
            var list = new List<string>();
            using (var q = new System.Management.ManagementObjectSearcher("SELECT Name FROM Win32_VideoController"))
            {
                foreach (System.Management.ManagementBaseObject o in q.Get())
                {
                    var name = (o["Name"] as string ?? "").Trim();
                    if (System.Text.RegularExpressions.Regex.IsMatch(name, "NVIDIA|GeForce|Quadro|RTX|AMD|Radeon|Intel|Arc", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                        list.Add(name);
                }
            }
            return list;
        }
    }

    public static class Log
    {
        public static string FilePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GPTBootAnimation", "log.txt");
        static readonly object Lock = new object();
        public static void W(string msg)
        {
            try
            {
                lock (Lock)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                    var fi = new FileInfo(FilePath);
                    if (fi.Exists && fi.Length > 2 * 1024 * 1024) fi.Delete();
                    File.AppendAllText(FilePath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " " + msg + "\r\n", Encoding.UTF8);
                }
            }
            catch { }
        }
    }

    // ───────────────────────── Win32 ─────────────────────────

    public static class Native
    {
        public delegate bool EnumProc(IntPtr h, IntPtr l);
        [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }

        [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr l);
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr h);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr h, StringBuilder sb, int n);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder sb, int n);
        [DllImport("user32.dll")] public static extern int GetWindowTextLength(IntPtr h);
        [DllImport("user32.dll")] public static extern IntPtr GetWindow(IntPtr h, uint cmd);
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport("user32.dll")] public static extern bool SetLayeredWindowAttributes(IntPtr h, uint key, byte alpha, uint flags);
        [DllImport("user32.dll")] public static extern bool GetLayeredWindowAttributes(IntPtr h, out uint key, out byte alpha, out uint flags);
        public delegate void WinEventProc(IntPtr hook, uint ev, IntPtr h, int idObject, int idChild, uint thread, uint time);
        [DllImport("user32.dll")] public static extern IntPtr SetWinEventHook(uint evMin, uint evMax, IntPtr mod, WinEventProc proc, uint pid, uint tid, uint flags);
        [DllImport("user32.dll")] public static extern bool UnhookWinEvent(IntPtr hook);
        [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr ctx);
        [DllImport("shcore.dll")] static extern int SetProcessDpiAwareness(int v);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
        public delegate bool MonitorEnumProc(IntPtr mon, IntPtr dc, IntPtr rect, IntPtr data);
        [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MonitorEnumProc cb, IntPtr data);
        [StructLayout(LayoutKind.Sequential)] struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public int dwFlags; }
        [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr mon, ref MONITORINFO mi);

        /// 每块屏单独按自己的缩放算坐标（Per-Monitor V2）。只认登录时缩放（SetProcessDPIAware）的话，
        /// 目标窗口在缩放不同的副屏上、或改了缩放没注销时，读到的窗口位置和摆浮层用的坐标对不上，浮层会缩小、错位（#7）。
        /// 老系统没有新接口就一级级往回退
        public static string UseDpiAwareness()
        {
            string before = "";
            try { before = "（之前=" + GetAwarenessFromDpiAwarenessContext(GetThreadDpiAwarenessContext()) + "）"; } catch { }
            try { if (SetProcessDpiAwarenessContext(new IntPtr(-4))) return "每块屏单独缩放 V2" + before; } catch { }
            try { if (SetProcessDpiAwareness(2) == 0) return "每块屏单独缩放" + before; } catch { }
            try { SetProcessDPIAware(); } catch { }
            return "只认登录时缩放" + before;
        }
        [DllImport("user32.dll")] static extern IntPtr GetThreadDpiAwarenessContext();
        [DllImport("user32.dll")] static extern int GetAwarenessFromDpiAwarenessContext(IntPtr ctx);

        /// 窗口所在显示器的整块屏幕矩形，物理像素
        public static bool MonitorRect(IntPtr h, out RECT r)
        {
            r = new RECT();
            IntPtr mon = MonitorFromWindow(h, 2 /*MONITOR_DEFAULTTONEAREST*/);
            if (mon == IntPtr.Zero) return false;
            var mi = new MONITORINFO { cbSize = Marshal.SizeOf(typeof(MONITORINFO)) };
            if (!GetMonitorInfo(mon, ref mi)) return false;
            r = mi.rcMonitor; return true;
        }
        // 多屏幕可视整合
        public static bool AllMonitorRects(List<RECT> rects)
        {
            bool ok = EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, delegate (IntPtr mon, IntPtr dc, IntPtr rect, IntPtr data)
            {
                var mi = new MONITORINFO { cbSize = Marshal.SizeOf(typeof(MONITORINFO)) };
                if (!GetMonitorInfo(mon, ref mi)) return false;
                if (mi.rcMonitor.Right > mi.rcMonitor.Left && mi.rcMonitor.Bottom > mi.rcMonitor.Top)
                    rects.Add(mi.rcMonitor);
                return true;
            }, IntPtr.Zero);
            return ok && rects.Count > 0;
        }
        [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
        [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(POINT p);
        [DllImport("user32.dll")] public static extern IntPtr GetDC(IntPtr h);
        [DllImport("user32.dll")] public static extern int ReleaseDC(IntPtr h, IntPtr dc);
        [DllImport("gdi32.dll")] public static extern bool BitBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, int rop);
        [DllImport("user32.dll")] public static extern IntPtr GetAncestor(IntPtr h, uint flags);
        [DllImport("user32.dll", EntryPoint = "GetWindowLong")] static extern int GetWindowLong32(IntPtr h, int i);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtr")] static extern IntPtr GetWindowLongPtr64(IntPtr h, int i);
        [DllImport("user32.dll", EntryPoint = "SetWindowLong")] static extern int SetWindowLong32(IntPtr h, int i, int v);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtr")] static extern IntPtr SetWindowLongPtr64(IntPtr h, int i, IntPtr v);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int attr, out RECT r, int size);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int attr, out int v, int size);
        [DllImport("user32.dll")] public static extern IntPtr RegisterPowerSettingNotification(IntPtr h, ref Guid g, int flags);
        [DllImport("user32.dll")] public static extern bool UnregisterPowerSettingNotification(IntPtr h);
        /// 显示器亮 / 灭 / 变暗的通知
        public static readonly Guid GUID_CONSOLE_DISPLAY_STATE = new Guid("6FE69556-704A-47A0-8F24-C28D936FDA47");

        public const int GWL_EXSTYLE = -20, GWLP_HWNDPARENT = -8;
        public const long WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80, WS_EX_LAYERED = 0x80000, WS_EX_NOACTIVATE = 0x8000000, WS_EX_APPWINDOW = 0x40000;
        public const uint SWP_NOSIZE = 1, SWP_NOMOVE = 2, SWP_NOZORDER = 4, SWP_NOACTIVATE = 0x10, SWP_SHOWWINDOW = 0x40, SWP_NOOWNERZORDER = 0x200;
        // GW_HWNDPREV
        // 传给GetWindow，获取当前窗口上方的
        public const uint LWA_ALPHA = 2, GW_OWNER = 4, GW_HWNDPREV = 3;
        public const long WS_EX_TOPMOST = 0x8;
        [StructLayout(LayoutKind.Sequential)] struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }
        [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LASTINPUTINFO li);
        [StructLayout(LayoutKind.Sequential)] struct SYSTEM_POWER_STATUS { public byte ACLineStatus, BatteryFlag, BatteryLifePercent, SystemStatusFlag; public int BatteryLifeTime, BatteryFullLifeTime; }
        [DllImport("kernel32.dll")] static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS s);
        [DllImport("powrprof.dll")] static extern uint PowerGetActiveScheme(IntPtr root, out IntPtr scheme);
        [DllImport("powrprof.dll")] static extern uint PowerReadACValueIndex(IntPtr root, IntPtr scheme, ref Guid sub, ref Guid setting, out uint v);
        [DllImport("powrprof.dll")] static extern uint PowerReadDCValueIndex(IntPtr root, IntPtr scheme, ref Guid sub, ref Guid setting, out uint v);
        [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr p);
        static readonly Guid GUID_VIDEO_SUBGROUP = new Guid("7516B95F-F776-4464-8C53-06167F40CC99");
        static readonly Guid GUID_VIDEO_POWERDOWN_TIMEOUT = new Guid("3C0BC021-C8A8-4E07-A973-6B14CBCB2B7E");

        /// 用户多久没碰键盘鼠标了，毫秒
        public static long IdleMs()
        {
            var li = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf(typeof(LASTINPUTINFO)) };
            if (!GetLastInputInfo(ref li)) return -1;   // 读不到：调用方当作不知道，不暂停也不恢复
            return unchecked((uint)Environment.TickCount - li.dwTime);
        }

        /// 当前电源计划里「多久不操作就关显示器」（插电 / 用电池分开），秒；设成「从不」或读不到返回 0
        public static int DisplayOffAfterSec()
        {
            IntPtr scheme = IntPtr.Zero;
            try
            {
                if (PowerGetActiveScheme(IntPtr.Zero, out scheme) != 0) return 0;
                Guid sub = GUID_VIDEO_SUBGROUP, set = GUID_VIDEO_POWERDOWN_TIMEOUT; uint v;
                SYSTEM_POWER_STATUS ps;
                bool battery = GetSystemPowerStatus(out ps) && ps.ACLineStatus == 0;
                uint r = battery ? PowerReadDCValueIndex(IntPtr.Zero, scheme, ref sub, ref set, out v)
                                 : PowerReadACValueIndex(IntPtr.Zero, scheme, ref sub, ref set, out v);
                return r == 0 && v > 0 ? (int)Math.Min(v, 86400u) : 0;
            }
            catch { return 0; }
            finally { if (scheme != IntPtr.Zero) LocalFree(scheme); }
        }

        public static long GetLong(IntPtr h, int i) { return IntPtr.Size == 8 ? GetWindowLongPtr64(h, i).ToInt64() : GetWindowLong32(h, i); }
        // 判断一个窗口是否为全透明
        // 目前没想好如何判断部分穿透的窗口
        public static bool FullyTransparent(IntPtr h)
        {
            long ex = GetLong(h, GWL_EXSTYLE);
            if ((ex & WS_EX_LAYERED) == 0) return false;
            // 分层 + 鼠标穿透（WS_EX_TRANSPARENT）的窗口当作透明：透明壁纸、桌面挂件这类铺满全屏的
            // 装饰浮层（如 ChatGPT-Sun-Wallpaper，ex=0x080800A0），算成遮挡会让动画一开就停、永远不放
            if ((ex & WS_EX_TRANSPARENT) != 0) return true;
            // 这里内联了在我电脑上编译失败
            uint key, flags;
            byte alpha;
            return GetLayeredWindowAttributes(h, out key, out alpha, out flags)
                && (flags & LWA_ALPHA) != 0
                && alpha == 0;
        }
        public static void SetLong(IntPtr h, int i, long v)
        {
            if (IntPtr.Size == 8) SetWindowLongPtr64(h, i, new IntPtr(v)); else SetWindowLong32(h, i, (int)v);
        }

        /// 窗口在屏幕上实际占的矩形（去掉 Windows 10/11 看不见的阴影边框），物理像素
        public static bool Bounds(IntPtr h, out RECT r)
        {
            if (DwmGetWindowAttribute(h, 9 /*DWMWA_EXTENDED_FRAME_BOUNDS*/, out r, Marshal.SizeOf(typeof(RECT))) == 0 && r.Right > r.Left) return true;
            return GetWindowRect(h, out r);
        }
        public static bool Cloaked(IntPtr h)
        {
            int v; return DwmGetWindowAttribute(h, 14 /*DWMWA_CLOAKED*/, out v, 4) == 0 && v != 0;
        }
        public static string ClassOf(IntPtr h) { var sb = new StringBuilder(256); GetClassName(h, sb, 256); return sb.ToString(); }
        public static string TitleOf(IntPtr h) { var sb = new StringBuilder(512); GetWindowText(h, sb, 512); return sb.ToString(); }
    }

    // ───────────────────────── 找 ChatGPT 的主窗口 ─────────────────────────

    public struct Target { public IntPtr Hwnd; public uint Pid; public bool Valid { get { return Hwnd != IntPtr.Zero; } } }

    public static class Finder
    {
        /// 测试用：按窗口标题找（比如记事本），不找 ChatGPT
        public static string TestTitle;
        static readonly Dictionary<uint, string> NameCache = new Dictionary<uint, string>();

        static string ProcName(uint pid)
        {
            string n;
            if (NameCache.TryGetValue(pid, out n)) return n;
            try { n = Process.GetProcessById((int)pid).ProcessName; } catch { n = ""; }
            if (NameCache.Count > 500) NameCache.Clear();
            NameCache[pid] = n;
            return n;
        }

        /// 找 ChatGPT 最大的那个可见主窗口。ChatGPT 是 Electron 程序，会有好几个进程和隐藏窗口，只挑看得见、够大的顶层窗口
        public static Target Find()
        {
            Target best = new Target(); long bestArea = 0;
            uint self = (uint)Process.GetCurrentProcess().Id;
            Native.EnumWindows(delegate (IntPtr h, IntPtr l)
            {
                if (!Native.IsWindowVisible(h) || Native.IsIconic(h) || Native.Cloaked(h)) return true;
                if (Native.GetWindow(h, Native.GW_OWNER) != IntPtr.Zero) return true;
                uint pid; Native.GetWindowThreadProcessId(h, out pid);
                if (pid == self) return true;
                if (TestTitle != null)
                {
                    if (Native.TitleOf(h).IndexOf(TestTitle, StringComparison.OrdinalIgnoreCase) < 0) return true;
                }
                else
                {
                    // ChatGPT 桌面端（Windows 上和 Codex 是同一个应用，包名 OpenAI.Codex，窗口进程 ChatGPT.exe）；单独装的 Codex 窗口进程可能叫 Codex.exe
                    string pn = ProcName(pid);
                    if (!string.Equals(pn, "chatgpt", StringComparison.OrdinalIgnoreCase) && !string.Equals(pn, "codex", StringComparison.OrdinalIgnoreCase)) return true;
                    if (Native.GetWindowTextLength(h) == 0) return true;
                }
                Native.RECT r; if (!Native.Bounds(h, out r)) return true;
                int w = r.Right - r.Left, ht = r.Bottom - r.Top;
                if (w < 400 || ht < 300) return true;
                long area = (long)w * ht;
                if (area > bestArea) { bestArea = area; best.Hwnd = h; best.Pid = pid; }
                return true;
            }, IntPtr.Zero);
            return best;
        }

        public static bool ProcessAlive(uint pid)
        {
            try { return !Process.GetProcessById((int)pid).HasExited; } catch { return false; }
        }
    }

    // ───────────────────────── 字幕 ─────────────────────────

    /// 英文花体字幕：Libre Bodoni 斜体，白字 + 黑色描边 + 柔和阴影
    public class SubtitleElement : FrameworkElement
    {
        public static FontFamily Font = new FontFamily("Georgia");
        string text;
        public double WidthRatio = 0.6;
        public string RefText = "Under the moonlight... the blade awakens.";

        public SubtitleElement() { IsHitTestVisible = false; Opacity = 0; }
        public void SetText(string t) { text = t; InvalidateVisual(); }

        FormattedText Make(string s, double size)
        {
#pragma warning disable 618
            return new FormattedText(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface(Font, FontStyles.Italic, FontWeights.Normal, FontStretches.Normal), size, Brushes.White);
#pragma warning restore 618
        }

        protected override void OnRender(DrawingContext dc)
        {
            if (string.IsNullOrEmpty(text) || ActualWidth < 10) return;
            double W = ActualWidth, H = ActualHeight;
            // 字号：让第一句约占窗口宽度的 WidthRatio；窗口特别扁时按高度限一下
            double refW = Make(RefText, 100).WidthIncludingTrailingWhitespace;
            double size = refW > 0 ? W * WidthRatio * 100 / refW : 24;
            size = Math.Max(18, Math.Min(size, H * 0.09));
            var ft = Make(text, size);
            double x = (W - ft.Width) / 2, y = H * 0.85 - ft.Height / 2; // 字的中线在离底边 15% 处
            var geo = ft.BuildGeometry(new Point(x, y));
            var pen = new Pen(new SolidColorBrush(Color.FromArgb(230, 0, 0, 0)), size * 0.1) { LineJoin = PenLineJoin.Round };
            dc.DrawGeometry(null, pen, geo);
            dc.DrawGeometry(Brushes.White, null, geo);
            Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = size * 0.25, ShadowDepth = 0, Opacity = 0.75 };
        }
    }

    // ───────────────────────── 开发用参数（排查循环背景卡住）─────────────────────────

    public static class Dev
    {
        public static double LoopCutSec = 0;    // --loop-cut 秒：循环段放到这里就提前换播放器，接缝次数成倍增加，几分钟跑完平时几小时的接缝
        public static double StallTestSec = 0;  // --stall-test 秒：每隔这么久故意把正在放的播放器暂停，看自愈能不能接回来
        public static int StallMs = 3000;       // 画面多久没动算卡住
        public static int StandbyFailEvery = 0; // --standby-fail-test N：每第 N 次换待命播放器时故意给个不存在的文件，测换失败时画面不受影响（#7）
        public static int RecycleEvery = 10;    // --recycle-every 圈：每放这么多圈，把后台待命的播放器换成新的（0 = 不换）
        public static double HeartbeatSec = 600; // --heartbeat 秒：循环背景每隔多久往日志里报一次平安
        public static double PerfSec = 0;       // --perf-log 秒：每隔这么久往日志里记一次 CPU / 内存（测性能用）
        // --overlay-mode：浮层怎么做。hosted = 系统分层外壳窗口 + 里面嵌 WPF 画面（默认）；
        // perpixel = 老的 WPF 逐像素透明窗口（只为对比性能）；opaque = 完全不透明（只为测性能下限，画面不对）
        public static string OverlayMode = "hosted";
        public static bool PerPixel { get { return OverlayMode == "perpixel"; } }
        public static bool Hosted { get { return OverlayMode == "hosted"; } }
    }

    /// 本进程 CPU 占用：两次采样之间用掉的 CPU 时间 ÷ 经过的时间 ÷ 核数，跟任务管理器「CPU」那一列同一个算法
    public static class Perf
    {
        static TimeSpan lastCpu; static DateTime lastWall;
        public static string Sample()
        {
            try
            {
                using (var p = Process.GetCurrentProcess())
                {
                    var cpu = p.TotalProcessorTime; var now = DateTime.UtcNow;
                    string pct = "";
                    if (lastWall != DateTime.MinValue)
                    {
                        double wall = (now - lastWall).TotalMilliseconds;
                        if (wall > 0) pct = (100.0 * (cpu - lastCpu).TotalMilliseconds / wall / Environment.ProcessorCount).ToString("0.0", CultureInfo.InvariantCulture) + "%";
                    }
                    lastCpu = cpu; lastWall = now;
                    return "CPU " + (pct == "" ? "（首次采样）" : pct) + "，内存 " + (p.WorkingSet64 / 1048576) + "MB（私有 " + (p.PrivateMemorySize64 / 1048576) + "MB），句柄 " + p.HandleCount;
                }
            }
            catch (Exception ex) { return "性能采样失败：" + ex.Message; }
        }
    }

    // ───────────────────────── 一次播放 ─────────────────────────

    /// 浮层的外壳：系统自己的分层窗口，整窗透明度用 SetLayeredWindowAttributes 交给桌面合成器在显卡上混合；
    /// WPF 画面嵌在里面当子窗口，照常用显卡画。
    /// 不直接用 WPF 窗口：WPF 的窗口要半透明只能开逐像素透明（每帧把整块画面拷回内存、CPU 混合，#9 的 CPU 20%+ 就是它），
    /// 自己给 WPF 窗口加分层样式又会被 WPF 当场拿掉
    public class HostForm : WF.Form
    {
        public bool ClickThrough;
        public delegate IntPtr MsgHook(IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled);
        public MsgHook OnMsg;
        public HostForm(string title)
        {
            FormBorderStyle = WF.FormBorderStyle.None; ShowInTaskbar = false; BackColor = SD.Color.Black;
            StartPosition = WF.FormStartPosition.Manual; Location = new SD.Point(-32000, -32000); Size = new SD.Size(10, 10); Text = title;
        }
        protected override bool ShowWithoutActivation { get { return true; } }
        protected override WF.CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.Style = unchecked((int)0x80000000) | 0x02000000;   // WS_POPUP | WS_CLIPCHILDREN
                cp.ExStyle = (cp.ExStyle | 0x80000 /*LAYERED*/ | 0x80 /*TOOLWINDOW*/ | 0x8000000 /*NOACTIVATE*/ | (ClickThrough ? 0x20 : 0)) & ~0x40000 /*APPWINDOW*/;
                return cp;
            }
        }
        protected override void WndProc(ref WF.Message m)
        {
            if (OnMsg != null)
            {
                bool handled = false;
                try { OnMsg(m.HWnd, m.Msg, m.WParam, m.LParam, ref handled); } catch (Exception ex) { Log.W("浮层消息处理出错：" + ex.Message); }
            }
            base.WndProc(ref m);
        }
    }

    public class Show
    {
        enum Phase { Intro, Revealed, Ending, Done }
        Phase phase = Phase.Intro;

        public readonly Target Target;
        Config config;
        readonly bool withIntro;
        readonly Action onDone;

        Window overlay, top;
        IntPtr overlayH, topH;
        HostForm host; HwndSource childSrc; IntPtr childH;   // hosted 模式：外壳窗口和里面的 WPF 画面
        Grid grid, root;
        int styleFixes;
        MediaElement intro, loopA, loopB, activeLoop;
        // 换播放器时：新的那个真正出帧之前，旧的一直盖在上面（不然机器忙的时候会闪黑）
        MediaElement swapFrom, swapTo; DateTime swapT0; bool swapKicked;
        // 重叠交接：loop-x2.mp4 是循环段连放两遍，前后两半画面一模一样。
        // 正在放的播放器走到中点（第二遍开头）时，另一个从头开始放，两个同时放着同样的画面；
        // 新的稳稳走起来后再换到上面、旧的倒回开头待命。谁都放不到文件末尾，也就没有「放完再接」那一下闪。
        public static bool ForceLegacyLoop;   // 测试用：--legacy-loop 强制老办法
        bool overlapLoop;
        string loopFile = "loop.mp4";
        // 这一场用哪套动画：开屏一开场就定了（中途换只影响下次）；循环可以中途换（SwitchLoop）
        readonly bool sword;
        readonly string introFile, stillFile;
        bool loopSword;
        bool styleRetire;            // 这次撤旧画面是换循环样式：新画面走 0.5 秒就开始 0.5 秒叠化
        long styleReadyMs = -1;      // 换样式的新播放器打开（停在第一帧可画）的时间；暂停中叠化按它计时
        MediaElement fadingOut;      // 正在淡出的旧画面（淡完才释放；中途又换样式 / 收场时直接释放）
        bool loopStale;              // 静态背景期间换了循环样式，还没关掉的旧播放器是旧样式
        bool alphaEaseIn;            // 拔剑版透出：先慢后快（跟着剑光）
        MediaElement handFrom, handTo; DateTime handT0;
        double handLead;                      // 新播放器起步慢多少秒，下次提前这么多开播（自动学）
        int handoffs;

        // ── 循环背景自愈 ──
        // 循环靠「放完 → 换另一个播放器接着放」一环扣一环，任何一环断了（没收到放完通知、新播放器没动起来、
        // 锁屏 / 睡眠 / 显示器休眠后画面冻住）以前都会永远停在一帧。现在每 0.25 秒看一眼进度，卡住就重建播放器。
        readonly Stopwatch clock = Stopwatch.StartNew();
        long nextSampleMs, lastSampleMs, lastMoveMs, lastRecoverMs = -1, nextBeatMs, nextStallTestMs, pendingAt;
        double lastPos = -1;
        int laps, recoveries, failStreak, missedEnds;
        bool verifying;
        string pendingWhy;
        MediaElement retiring; long retireT0;   // 重建时旧画面先盖着，新播放器动起来再撤
        Dispatcher disp;
        SessionSwitchEventHandler onSession;
        EventHandler onDisplay;
        IntPtr powerNotify;
        int displayState = -1;

        SubtitleElement sub;
        Border skipBtn;
        DispatcherTimer tick;
        int currentSub = -1;
        bool introGone, hidden;
        Native.RECT lastRect;

        // 整窗透明度的渐变
        double alpha, alphaFrom, alphaTo; DateTime alphaT0; double alphaDur = -1; Action alphaThen;
        bool clickThrough;
        // 开屏音量渐变
        double volFrom, volTo; DateTime volT0; double volDur = -1;

        // ── 静态背景：开屏放完后盖一张开屏最后一帧（assets\intro-last.png），循环播放器全部关掉，不再解码 ──
        Image still;                 // 盖在视频上面的静态图
        Image stillGone;             // 正在淡出撤掉的静态图（这时又打开静态背景就把它接回来）
        bool isStatic, stillLeaving; // stillLeaving：关掉静态背景后，新播放器稳稳动起来之前静态图先盖着
        bool introClosing;           // 开屏播放器已经在淡出 / 已经关掉
        // ── 开屏起步：先静音打开、停在第一帧，解码器准备好了再出声、淡入（以前一开始就淡到黑底，画面没出来时只有声音、黑两秒）──
        bool introPrimed;            // 开屏已经正式开始放（出声、淡入）
        bool introShown;             // 开屏真的起播过（有画面可以盖着）
        long introOpenedMs = -1, introDeadlineMs;
        // 开屏时循环播放器晚点再建：一启动就同时打开三个视频，正赶上目标程序自己也在启动，最容易卡、黑屏
        public const double LoopCreateAfterSec = 2.0;
        int staticToken;
        bool stillMissingLogged;

        static string Asset(string name) { return Path.Combine(App.AssetsDir, name); }

        /// 有 loop-x2.mp4（循环段连放两遍）就用「重叠交接」；
        /// 用户放了自己的 loop.mp4（比 loop-x2.mp4 新）或只有 loop.mp4，就用老办法，免得换的视频被无视。拔剑那套是 loop_sword(-x2).mp4
        void PickLoopFile()
        {
            string b = loopSword ? "loop_sword" : "loop";
            string x2 = Asset(b + "-x2.mp4"), single = Asset(b + ".mp4");
            overlapLoop = !ForceLegacyLoop && File.Exists(x2)
                && !(File.Exists(single) && File.GetLastWriteTimeUtc(single) > File.GetLastWriteTimeUtc(x2).AddSeconds(2));
            loopFile = overlapLoop ? b + "-x2.mp4" : b + ".mp4";
            Log.W(overlapLoop ? "循环段：重叠交接（" + loopFile + "）" : "循环段：放完再接（" + loopFile + "）");
        }

        List<Subtitle> Subs { get { return sword ? config.SwordSubtitles : config.Subtitles; } }
        bool KeepsBg() { return config.LoopBackground || (config.StaticBackground && StillUsable(stillFile, introFile)); }

        public Show(Target t, Config c, bool withIntro, Action onDone)
        {
            Target = t; config = c; this.withIntro = withIntro; this.onDone = onDone;
            sword = c.IsSword; introFile = Config.IntroFileFor(sword); stillFile = Config.StillFileFor(sword); loopSword = c.IsSwordLoop;

            grid = new Grid { Background = withIntro ? Brushes.Black : Brushes.Transparent, ClipToBounds = true };
            if (withIntro) Log.W("开屏：" + introFile);
            PickLoopFile();
            // 直接开背景 + 静态背景：根本不建循环播放器，直接盖最后一帧
            BitmapSource startStill = !withIntro && config.StaticBackground ? LoadStill() : null;
            if (startStill == null && !withIntro) CreateLoops(); // 有开屏时循环播放器等开屏放稳了再建（EnsureLoops）

            if (withIntro)
            {
                intro = MakePlayer(introFile, false);
                intro.Volume = config.IntroVolume;
                intro.IsMuted = true; intro.ScrubbingEnabled = true; // 先静音打开、停在第一帧（StartIntro 再出声）
                intro.MediaOpened += delegate
                {
                    if (introPrimed || introOpenedMs >= 0) return;
                    try { intro.Pause(); intro.Position = TimeSpan.Zero; introOpenedMs = clock.ElapsedMilliseconds; }
                    catch (Exception ex) { Log.W("开屏停第一帧失败：" + ex.Message); introOpenedMs = clock.ElapsedMilliseconds; }
                };
                intro.MediaFailed += delegate { if (!introGone) disp.BeginInvoke(new Action(delegate { IntroBroken("开屏视频播不了"); })); };
                Panel.SetZIndex(intro, 2);
                grid.Children.Add(intro);
                intro.MediaEnded += delegate { IntroEnded(); };
                intro.MediaFailed += delegate (object s, ExceptionRoutedEventArgs e) { Log.W("开屏视频播不了：" + e.ErrorException.Message); };
            }
            else introGone = true;

            // 一个窗口三层：最下面视频（整体调透明度做半透明背景），上面字幕和「跳过」（不跟着变淡）
            root = new Grid { Background = Brushes.Transparent, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top }; // 位置大小由 PlaceContent 按 ChatGPT 窗口定
            root.Children.Add(grid);
            clickThrough = !withIntro;
            alpha = 0; // 开屏也从透明淡入（0.3 秒），不再一出现就整块黑屏盖上去
            grid.Opacity = Dev.PerPixel ? alpha : 1;
            waitFrame = !withIntro && !Dev.PerPixel; // 直接开循环背景时，等视频出了第一帧再淡入（外壳窗口是黑底，没出帧时是黑的）
            disp = Dispatcher.CurrentDispatcher;
            if (Dev.Hosted)
            {
                host = new HostForm("GPT Boot Animation") { ClickThrough = clickThrough };
                host.OnMsg = WndProc;
                overlayH = host.Handle;          // 这一步建出窗口
                ApplyAlpha(true);                // 分层窗口建好后先设成全透明，不然在设之前是看不见也点不到的状态
                InitOverlayHandle();
                childSrc = new HwndSource(new HwndSourceParameters("GPT Boot Animation")
                {
                    ParentWindow = overlayH, WindowStyle = 0x50000000 /*WS_CHILD | WS_VISIBLE*/, PositionX = 0, PositionY = 0, Width = 10, Height = 10
                });
                childSrc.CompositionTarget.BackgroundColor = Colors.Black;
                childSrc.RootVisual = root;
                childH = childSrc.Handle;
            }
            else
            {
                overlay = new Window
                {
                    WindowStyle = WindowStyle.None, AllowsTransparency = Dev.PerPixel, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false,
                    ShowActivated = false, Background = Dev.PerPixel ? Brushes.Transparent : Brushes.Black, Content = root,
                    Left = -32000, Top = -32000, Width = 10, Height = 10, Title = "GPT Boot Animation"
                };
                overlay.SourceInitialized += delegate
                {
                    overlayH = new WindowInteropHelper(overlay).Handle;
                    EnsureOverlayStyle(true);
                    var hs = HwndSource.FromHwnd(overlayH);
                    if (hs != null) hs.AddHook(WndProc);
                    InitOverlayHandle();
                };
            }

            if (withIntro)
            {
                var topGrid = root;
                sub = new SubtitleElement { WidthRatio = config.SubtitleWidthRatio };
                if (Subs.Count > 0) sub.RefText = Subs[0].Text;
                topGrid.Children.Add(sub);
                skipBtn = new Border
                {
                    Width = 72, Height = 28, CornerRadius = new CornerRadius(14),
                    Background = new SolidColorBrush(Color.FromArgb(115, 0, 0, 0)),
                    BorderBrush = new SolidColorBrush(Color.FromArgb(90, 255, 255, 255)), BorderThickness = new Thickness(1),
                    HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(0, 44, 18, 0), Cursor = Cursors.Hand,
                    Child = new TextBlock
                    {
                        Text = "跳过 ›", Foreground = Brushes.White, FontSize = 13, FontWeight = FontWeights.Medium,
                        FontFamily = new FontFamily("Microsoft YaHei UI"),
                        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
                    }
                };
                skipBtn.MouseLeftButtonUp += delegate { SkipIntro(); };
                topGrid.Children.Add(skipBtn);
            }

            if (host != null) host.Show(); else overlay.Show();
            EnsureOverlayStyle(true); // WPF 显示窗口时会重写扩展样式，显示后再补一次
            if (top != null) top.Show();
            Follow(true);
            StackAboveTarget(); // #16：刚显示出来的浮层在所有普通窗口最上面，挪回目标窗口正上方
            long st = Native.GetLong(overlayH, Native.GWL_EXSTYLE);
            Log.W("浮层样式 0x" + st.ToString("X") + " layered=" + ((st & Native.WS_EX_LAYERED) != 0 ? 1 : 0) + " mode=" + Dev.OverlayMode);

            if (withIntro)
            {
                intro.Play(); // 静音打开，打开后停在第一帧；Tick 里等第一帧准备好再 StartIntro
                introDeadlineMs = clock.ElapsedMilliseconds + 4000;
                Log.W("打开开屏动画，窗口 " + Target.Hwnd + " " + RectStr(lastRect));
            }
            else
            {
                phase = Phase.Revealed;
                if (startStill != null) EnterStatic(startStill, 0, 0);
                else loopA.Play();
                RampAlpha(config.ResidualAlpha, config.FadeDurationSeconds, null);
                Log.W("直接开启循环背景" + (startStill != null ? "（静态背景）" : "") + "，窗口 " + Target.Hwnd);
            }

            // 解锁、远程桌面切回、换显示器 / 改分辨率之后，重建一次播放器
            disp = Dispatcher.CurrentDispatcher;
            onSession = delegate (object s, SessionSwitchEventArgs e)
            {
                var r = e.Reason;
                if (r == SessionSwitchReason.SessionUnlock || r == SessionSwitchReason.ConsoleConnect || r == SessionSwitchReason.RemoteConnect)
                    disp.BeginInvoke(new Action(delegate { LaterRebuild("解锁 / 切回桌面（" + r + "）"); }));
            };
            onDisplay = delegate { disp.BeginInvoke(new Action(delegate { LaterRebuild("显示器设置变了"); })); };
            try { SystemEvents.SessionSwitch += onSession; SystemEvents.DisplaySettingsChanged += onDisplay; }
            catch (Exception ex) { Log.W("系统事件订阅失败：" + ex.Message); }
            nextBeatMs = (long)(Dev.HeartbeatSec * 1000);
            nextStallTestMs = (long)(Dev.StallTestSec * 1000);

            // 跟窗口：不再每 15 毫秒去问一次窗口在哪，改成让系统在目标窗口移动、缩放、最小化、隐藏时通知我们，马上跟上
            winEvent = OnWinEvent;
            foreach (var rng in new[] { new uint[] { 0x0016, 0x0017 } /*最小化开始/结束*/, new uint[] { 0x8002, 0x8003 } /*显示/隐藏*/,
                                      new uint[] { 0x800B, 0x800B } /*位置变了*/, new uint[] { 0x8017, 0x8018 } /*被系统藏起/放出*/ })
            {
                IntPtr hk = Native.SetWinEventHook(rng[0], rng[1], IntPtr.Zero, winEvent, Target.Pid, 0, 0 /*WINEVENT_OUTOFCONTEXT*/);
                if (hk != IntPtr.Zero) hooks.Add(hk);
            }
            if (hooks.Count < 4) Log.W("窗口事件通知只挂上 " + hooks.Count + "/4 个，靠定时检查兜底");

            // 定时器只做杂事（交接、自愈、渐变、字幕）：要掐时间的时候 15 毫秒一次，平时 100 毫秒一次
            tick = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(15) };
            tick.Tick += delegate { Tick(); };
            tick.Start();
        }

        readonly List<IntPtr> hooks = new List<IntPtr>();
        Native.WinEventProc winEvent;   // 留着引用，不然被回收后系统回调会崩
        bool waitFrame;

        void OnWinEvent(IntPtr hook, uint ev, IntPtr h, int idObject, int idChild, uint thread, uint time)
        {
            if (h != Target.Hwnd || idObject != 0 /*OBJID_WINDOW*/ || idChild != 0 || phase == Phase.Done) return;
            try { Follow(false); } catch (Exception ex) { Log.W("跟随窗口出错：" + ex.Message); }
        }

        /// 现在是不是要掐时间：开屏、渐变、接缝、交接快到点、重建中——这些时候定时器跑快档
        bool Busy()
        {
            if (!introGone || alphaDur >= 0 || volDur >= 0 || swapFrom != null || handTo != null || retiring != null || (pendingAt > 0 && !paused && !hidden) || waitFrame) return true;
            if (overlapLoop && activeLoop != null && !paused && !hidden && activeLoop.NaturalDuration.HasTimeSpan)
            {
                double half = activeLoop.NaturalDuration.TimeSpan.TotalSeconds / 2, pos = activeLoop.Position.TotalSeconds;
                if (pos >= half - handLead - 0.3) return true;
            }
            if (!overlapLoop && activeLoop != null && !paused && !hidden && activeLoop.NaturalDuration.HasTimeSpan
                && activeLoop.Position.TotalSeconds >= activeLoop.NaturalDuration.TimeSpan.TotalSeconds - 0.3) return true;
            return Dev.LoopCutSec > 0;
        }

        /// 浮层窗口建好后：收系统的睡眠唤醒、显示器亮灭通知（这两种之后视频画面最容易冻住），
        /// 并设成目标窗口的「附属窗口」：系统自动让它一直在目标窗口上面，目标窗口被别的窗口挡住时它也一起被挡住
        void InitOverlayHandle()
        {
            try { Guid g = Native.GUID_CONSOLE_DISPLAY_STATE; powerNotify = Native.RegisterPowerSettingNotification(overlayH, ref g, 0); }
            catch (Exception ex) { Log.W("显示器亮灭通知注册失败：" + ex.Message); }
            Native.SetLong(overlayH, Native.GWLP_HWNDPARENT, Target.Hwnd.ToInt64());
        }

        IntPtr WndProc(IntPtr h, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == 0x02E0 /*WM_DPICHANGED*/)
            {
                // 浮层换到另一块缩放不同的屏（#7：主屏 150%、副屏 125%）：WPF 可能按系统建议改掉浮层大小，
                // 等它处理完，再按新缩放把浮层铺回整块屏、把视频摆回窗口位置，免得背景变小或错位到窗口再动一下才好
                int dpi = (int)(wParam.ToInt64() & 0xFFFF);
                Log.W("浮层换到缩放 " + (dpi * 100 / 96) + "% 的屏，重新摆放");
                disp.BeginInvoke(new Action(delegate { if (phase != Phase.Done) Follow(true); }));
                return IntPtr.Zero;
            }
            if (msg != 0x218 /*WM_POWERBROADCAST*/) return IntPtr.Zero;
            try
            {
                long ev = wParam.ToInt64();
                if (ev == 0x7 /*PBT_APMRESUMESUSPEND*/ || ev == 0x12 /*PBT_APMRESUMEAUTOMATIC*/) LaterRebuild("电脑从睡眠中唤醒");
                else if (ev == 0x8013 /*PBT_POWERSETTINGCHANGE*/ && lParam != IntPtr.Zero)
                {
                    // POWERBROADCAST_SETTING：16 字节 GUID + 4 字节长度 + 数据（0 灭、1 亮、2 变暗）
                    var g = (Guid)Marshal.PtrToStructure(lParam, typeof(Guid));
                    if (g == Native.GUID_CONSOLE_DISPLAY_STATE)
                    {
                        int state = Marshal.ReadInt32(lParam, 20);
                        // 刚注册时系统会先报一次当前状态，那次不算；只有从灭 / 暗变成亮才重建
                        if (state == 1 && displayState >= 0 && displayState != 1) LaterRebuild("显示器重新亮起");
                        if (state != displayState && displayState >= 0) Log.W("显示器状态 " + displayState + " → " + state);
                        displayState = state;
                    }
                }
            }
            catch (Exception ex) { Log.W("电源通知处理出错：" + ex.Message); }
            return IntPtr.Zero;
        }

        static string RectStr(Native.RECT r) { return "(" + r.Left + "," + r.Top + " " + (r.Right - r.Left) + "x" + (r.Bottom - r.Top) + ")"; }

        MediaElement MakePlayer(string file, bool muted)
        {
            var m = new MediaElement
            {
                LoadedBehavior = MediaState.Manual, UnloadedBehavior = MediaState.Manual,
                Stretch = Stretch.UniformToFill, IsMuted = muted, ScrubbingEnabled = muted,
                Source = new Uri(Asset(file), UriKind.Absolute)
            };
            if (muted)
            {
                // 预先停在第一帧，轮到它时立刻接上，不会黑一下
                bool primed = false;
                m.MediaOpened += delegate
                {
                    if (primed) return; primed = true;
                    if ((m != activeLoop && m != handTo) || phase == Phase.Intro || !introGone || paused) { m.Pause(); m.Position = TimeSpan.Zero; }
                };
                m.Play();
            }
            return m;
        }

        MediaElement MakeLoopPlayer()
        {
            var m = MakePlayer(loopFile, true);
            m.MediaEnded += OnLoopEnded;
            m.MediaFailed += OnLoopFailed;
            return m;
        }

        MediaElement OtherLoop(MediaElement m) { return m == loopA ? loopB : loopA; }

        /// 建两个循环播放器，loopA 上场（MakePlayer 里已经 Play 了；activeLoop 是它，打开后不会被停在第一帧）
        void CreateLoops()
        {
            loopA = MakeLoopPlayer();
            loopB = MakeLoopPlayer();
            Panel.SetZIndex(loopA, 1); Panel.SetZIndex(loopB, 0);
            grid.Children.Add(loopA); grid.Children.Add(loopB);
            activeLoop = loopA;
        }

        /// 循环播放器还没建就建（开屏放稳后、开屏放完、点跳过时）
        void EnsureLoops()
        {
            if (loopA == null && phase != Phase.Done) CreateLoops();
        }

        /// 开屏第一帧准备好了（或等太久）：出声、从头放、淡入
        void StartIntro(string how)
        {
            if (introPrimed || intro == null) return;
            introPrimed = true;
            if (introGone || (phase != Phase.Intro && phase != Phase.Revealed)) return; // 已经跳过 / 正在收掉
            intro.IsMuted = false; intro.Volume = config.IntroVolume;
            intro.Play();
            introShown = true;
            RampAlpha(1, 0.3, null);
            Log.W("开始播放开屏动画（" + how + "）");
        }

        /// 开屏播不了：不再盖着黑底干等，按设置直接进背景（静态 / 循环）或收掉，跟点了「跳过」一样
        void IntroBroken(string why)
        {
            if (introGone || introClosing) return;
            if (phase == Phase.Intro) { Log.W(why + "，跳过开屏"); SkipIntro(); }
            else if (phase == Phase.Revealed) { Log.W(why + "（已透出），当作开屏放完"); IntroEnded(); } // 开屏尾巴坏了：按放完处理，进静态 / 循环或淡出
        }

        /// 开着静态背景且最后一帧图能用（真解一次，成功的记住）。用来决定：要不要建循环播放器、关了循环背景时还留不留背景
        static bool StillUsable(string pngName, string mp4Name)
        {
            string png = Asset(pngName), mp4 = Asset(mp4Name);
            try
            {
                if (!File.Exists(png) || (File.Exists(mp4) && File.GetLastWriteTimeUtc(mp4) > File.GetLastWriteTimeUtc(png).AddSeconds(2))) return false;
                // 文件在、时间对还不够，坏图解不出来也算用不了；解一次按「路径 + 修改时间」记住，不重复解
                string key = png + "|" + File.GetLastWriteTimeUtc(png).Ticks;
                lock (stillChecked)
                {
                    DateTime failedAt;
                    if (stillChecked.TryGetValue(key, out failedAt))
                    {
                        if (failedAt == DateTime.MinValue) return true;                    // 解成功过
                        if ((DateTime.UtcNow - failedAt).TotalSeconds < 10) return false; // 刚失败过（比如被别的程序占着），过会儿再试
                    }
                    bool ok;
                    try
                    {
                        var b = new BitmapImage();
                        b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
                        b.UriSource = new Uri(png, UriKind.Absolute); b.EndInit();
                        ok = b.PixelWidth > 0;
                    }
                    catch { ok = false; }
                    stillChecked[key] = ok ? DateTime.MinValue : DateTime.UtcNow;
                    return ok;
                }
            }
            catch { return false; }
        }

        static readonly Dictionary<string, DateTime> stillChecked = new Dictionary<string, DateTime>(); // MinValue = 解成功；其余 = 上次失败时间

        /// 开屏之后还留不留背景：开着循环背景，或者开着静态背景且图能用（#关了循环、只开静态背景的人以前开屏完就什么都没了）
        public static bool KeepsBackground(Config c) { return c.LoopBackground || (c.StaticBackground && StillUsable(Config.StillFileFor(c.IsSword), Config.IntroFileFor(c.IsSword))); }

        // ── 静态背景 ──

        /// 开屏最后一帧：发布包里跟视频一起带的 intro-last.png（release.sh 用 ffmpeg 从 intro.mp4 抽出来）。
        /// 用户换了自己的 intro.mp4（比图片新）就不用这张图，免得停在对不上的画面上，照常放循环
        BitmapSource LoadStill()
        {
            string png = Asset(stillFile), mp4 = Asset(introFile);
            string why = null;
            try
            {
                if (!File.Exists(png)) why = "没有 " + stillFile;
                else if (File.Exists(mp4) && File.GetLastWriteTimeUtc(mp4) > File.GetLastWriteTimeUtc(png).AddSeconds(2)) why = introFile + " 比 " + stillFile + " 新（换过开屏视频）";
                else
                {
                    var b = new BitmapImage();
                    b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.CreateOptions = BitmapCreateOptions.IgnoreImageCache; b.UriSource = new Uri(png, UriKind.Absolute); b.EndInit();
                    b.Freeze();
                    return b;
                }
            }
            catch (Exception ex) { why = stillFile + " 读不了：" + ex.Message; }
            if (!stillMissingLogged) { stillMissingLogged = true; Log.W(why + "，静态背景用不了，照常放循环"); }
            return null;
        }

        /// 按设置切换：开着静态背景且开屏已放完 → 盖上最后一帧；关掉 → 恢复循环。重复调用没关系（拖滑块时什么都不做）
        void UpdateStatic(double fade)
        {
            if (phase != Phase.Revealed) return;
            if (config.StaticBackground && !isStatic)
            {
                // 开屏尾巴还在放：等它放完自然定格。被「暂停」停在半路的话等不到放完，直接定格到最后一帧
                if (!introGone && !paused) return;
                var img = LoadStill();
                if (img == null) return;
                if (!introGone) { introGone = true; HideSubtitles(); CloseTop(); }
                EnterStatic(img, fade, fade);
            }
            else if (!config.StaticBackground && isStatic)
            {
                if (config.LoopBackground) LeaveStatic();
                else { Log.W("静态背景关掉，循环背景也关着，淡出"); Finish(false); }
            }
        }

        /// 盖上最后一帧（fade 秒淡入），stopAfter 秒后把所有播放器停掉关掉——不只是暂停，解码器都释放
        void EnterStatic(BitmapSource img, double fade, double stopAfter)
        {
            isStatic = true;
            styleRetire = false;
            int token = ++staticToken;
            paused = false; userPaused = false; // 静态背景本来就不动，「暂停」用不上；关掉静态背景后循环照常放
            pendingAt = 0;               // 排着的重建作废
            waitFrame = false;           // 不等视频出帧了
            stillLeaving = false;
            if (still == null && stillGone != null) { still = stillGone; stillGone = null; } // 刚关掉又打开：接回正在淡出的那张
            if (still == null)
            {
                still = new Image { Source = img, Stretch = Stretch.UniformToFill, Opacity = fade > 0 ? 0 : 1 }; // 跟视频一样铺满裁切
                RenderOptions.SetBitmapScalingMode(still, BitmapScalingMode.HighQuality);
                Panel.SetZIndex(still, 5);
                grid.Children.Add(still);
            }
            // 从它现在的透明度接着淡入（还盖着的就不会先变透明再淡回来）
            if (fade > 0) still.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, TimeSpan.FromSeconds(fade)));
            else { still.BeginAnimation(UIElement.OpacityProperty, null); still.Opacity = 1; }
            Action stop = delegate
            {
                if (!isStatic || token != staticToken || phase == Phase.Done) return;
                DropCandidate();
                swapFrom = null; swapTo = null; handFrom = null; handTo = null;
                foreach (var m in new[] { loopA, loopB, retiring }) DisposePlayer(m);
                loopA = null; loopB = null; activeLoop = null; retiring = null;
                if (intro != null) { introClosing = true; try { intro.Visibility = Visibility.Collapsed; intro.Stop(); intro.Close(); } catch { } }
                Log.W("静态背景：停在开屏最后一帧，播放器已全部关掉");
            };
            if (stopAfter <= 0) { stop(); return; }
            var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(stopAfter) };
            t.Tick += delegate { t.Stop(); stop(); };
            t.Start();
        }

        /// 关掉静态背景：重新建播放器从循环开头放（循环片头接的就是开屏片尾），新播放器稳稳走起来后再撤静态图
        void LeaveStatic()
        {
            isStatic = false;
            ++staticToken;
            Log.W("静态背景关掉，恢复循环背景");
            // 静态背景期间停掉了遮挡和空闲检查，清掉可能过期的原因（保留 AutoHidden 和手动「继续」豁免），下一轮立刻重查；
            // 已经消失的原因会在重查时连同豁免一起清掉，仍成立的继续沿用豁免
            autoWhy &= ~(AutoCovered | AutoIdle);
            nextCheckCoverTime = 0; nextIdleCheckMs = 0;
            if (loopA != null && loopStale)
            {
                // 静态图还没盖稳、旧播放器没来得及关时换过循环样式：按新样式重建（静态图盖着看不见）
                swapFrom = null; swapTo = null; handFrom = null; handTo = null;
                DropCandidate();
                foreach (var m in new[] { loopA, loopB, retiring }) DisposePlayer(m);
                loopA = null; loopB = null; activeLoop = null; retiring = null;
            }
            loopStale = false;
            if (loopA == null) CreateLoops();   // 播放器已经关掉了就重建
            else if (activeLoop != null) activeLoop.Play(); // 还在淡入、没来得及关：接着放（进静态前若暂停过，这里恢复）
            if (intro != null && !introClosing)
            {
                // 开屏播放器还没关（开屏尾巴暂停在半路时开了又马上关）：它垫在静态图下面、盖在循环上面，淡出关掉
                introClosing = true;
                var iv = intro;
                var f = new DoubleAnimation(0, TimeSpan.FromSeconds(0.25));
                f.Completed += delegate { iv.Visibility = Visibility.Collapsed; try { iv.Stop(); iv.Close(); } catch { } };
                iv.BeginAnimation(UIElement.OpacityProperty, f);
            }
            lastMoveMs = clock.ElapsedMilliseconds; lastPos = -1; // 卡住检测从现在重新算
            if (still != null) stillLeaving = true;
        }

        /// 新播放器稳稳走过 1 秒才撤静态图，0.25 秒淡出（跟 CheckRetire 同样的经验：刚开始那零点几秒画面还可能黑一两帧）。
        /// 一直不动就一直盖着静态图，不按时间硬撤（不然露出黑底）；播放器卡住由 Watchdog 照常重建，新的动起来再撤
        void CheckStillLeave(long now)
        {
            if (!stillLeaving || still == null || hidden) return;
            if (activeLoop == null) return;
            // 走过 1 秒（循环片本身不到 2 秒的话走过一半）才撤；这期间被「暂停」了，画面出来了就撤（暂停时进度不会再走）
            double need = activeLoop.NaturalDuration.HasTimeSpan ? Math.Min(1.0, activeLoop.NaturalDuration.TimeSpan.TotalSeconds / 2) : 1.0;
            if (paused) need = 0.1;
            if (activeLoop.Position.TotalSeconds < need) return;
            stillLeaving = false;
            var s = still; still = null; stillGone = s;
            var fade = new DoubleAnimation(0, TimeSpan.FromSeconds(0.25));
            fade.Completed += delegate { if (stillGone == s) { stillGone = null; grid.Children.Remove(s); } };
            s.BeginAnimation(UIElement.OpacityProperty, fade);
        }

        void OnLoopEnded(object s, RoutedEventArgs e)
        {
            var m = s as MediaElement;
            if (m == null || m != activeLoop || phase == Phase.Done) return; // 已经换下去的、或已经重建掉的旧播放器，不理它
            if (paused) return; // 暂停期间迟到的放完通知不接棒；继续播放后看门狗发现停在最后一帧会手动接上
            SwapLoop(m, OtherLoop(m));
        }

        void OnLoopFailed(object s, ExceptionRoutedEventArgs e)
        {
            if (s != loopA && s != loopB) return;
            var m = (MediaElement)s;
            bool onStage = m == activeLoop || m == handTo || m == swapTo || m == swapFrom;
            Log.W("循环背景播放器报错（" + (onStage ? "正在放的" : "待命的") + "）：" + ErrStr(e));
            // 正在放的坏了才整个重建；待命的坏了只换待命的，正在放的不受影响（#7：以前待命的一报错就重建，画面会停一下或消失几秒）
            if (onStage) LaterRebuild("播放器报错", 500);
            else disp.BeginInvoke(new Action(delegate { if (phase != Phase.Done && !isStatic && (m == loopA || m == loopB) && m != activeLoop && m != handTo) ReplaceStandby(m); }));
        }

        static string ErrStr(ExceptionRoutedEventArgs e)
        {
            var x = e.ErrorException;
            if (x == null) return "未知";
            return x.GetType().Name + " 0x" + x.HResult.ToString("X8") + " " + x.Message;
        }

        /// 关掉一个播放器并从画面里拿走
        void DisposePlayer(MediaElement m)
        {
            if (m == null) return;
            m.MediaEnded -= OnLoopEnded;
            m.MediaFailed -= OnLoopFailed;
            try { m.Stop(); m.Close(); } catch { }
            grid.Children.Remove(m);
        }

        /// 两个播放器轮流放循环段：一个放完，另一个已经停在第一帧，马上接上
        void SwapLoop(MediaElement done, MediaElement next)
        {
            if (phase == Phase.Done) return;
            handFrom = null; handTo = null; // 重叠交接没赶上、退回老办法时，交接状态作废
            next.Play();
            activeLoop = next;
            BeginSwap(done, next); // done 停在最后一帧盖着，等 next 动起来再换上去
        }

        void BeginSwap(MediaElement from, MediaElement to)
        {
            if (swapFrom != null && swapFrom != from) FinishSwap();
            swapFrom = from; swapTo = to; swapT0 = DateTime.Now; swapKicked = false;
        }

        // 每帧检查：新播放器的进度走起来了（画面已经出来），才把旧的撤掉。
        // 以前等 1.5 秒没动也照样换上去——换上去的是个没在放的播放器，它永远不会「放完」，循环就此停住。
        // 现在没动就再催一次 Play，旧画面继续盖着；还不动交给自愈去重建。
        void CheckSwap()
        {
            if (swapFrom == null) return;
            if (paused) { swapT0 = DateTime.Now; return; } // 暂停着进度不会走，别催也别撤，继续后重新计时
            if (swapTo.Position.TotalSeconds > (swapFrom == intro ? 0.15 : 0.06)) { FinishSwap(); return; }
            if (!swapKicked && (DateTime.Now - swapT0).TotalSeconds > 1.5)
            {
                swapKicked = true;
                Log.W("接缝：新播放器 1.5 秒还没动，再催一次（第 " + laps + " 圈）");
                swapTo.Play();
            }
        }

        void FinishSwap()
        {
            var from = swapFrom; var to = swapTo;
            swapFrom = null; swapTo = null;
            if (from == intro)
            {
                // 开屏 0.25 秒淡出再关（跟重建时撤旧画面一样）。以前一下子收掉，云端录屏偶尔在这一刻漏出一帧黑
                var iv = intro;
                introClosing = true;
                var fade = new DoubleAnimation(0, TimeSpan.FromSeconds(0.25));
                fade.Completed += delegate { iv.Visibility = Visibility.Collapsed; try { iv.Stop(); iv.Close(); } catch { } }; // 开屏打不开时关它也可能报错
                iv.BeginAnimation(UIElement.OpacityProperty, fade);
                return;
            }
            Promote(from, to);
        }

        /// to 换到上面成为正在放的，from 退回第一帧待命（每隔几圈换成新的）
        void Promote(MediaElement from, MediaElement to)
        {
            Panel.SetZIndex(to, 1); Panel.SetZIndex(from, 0);
            activeLoop = to;
            laps++;
            if (Dev.RecycleEvery > 0 && laps % Dev.RecycleEvery == 0) ReplaceStandby(from);
            else { from.Pause(); from.Position = TimeSpan.Zero; } // 退回第一帧备用（ScrubbingEnabled 让它暂停时也解出这一帧）
        }

        // 每帧检查重叠交接（只在有 loop-x2.mp4 时）
        void CheckHandoff()
        {
            if (paused || isStatic || !overlapLoop || phase == Phase.Done || !introGone || swapFrom != null || activeLoop == null) return; // 静态背景淡入期间不再开新的交接
            if (handFrom != null && handFrom != activeLoop) { handFrom = null; handTo = null; } // 被重建 / 老办法接走了
            var cur = activeLoop;
            if (!cur.NaturalDuration.HasTimeSpan) return;
            double dur = cur.NaturalDuration.TimeSpan.TotalSeconds, half = dur / 2;
            double pos = cur.Position.TotalSeconds;

            if (handTo == null)
            {
                if (pos < 0.05 || pos < half - handLead) return;
                var next = OtherLoop(cur);
                next.Position = TimeSpan.Zero;
                next.Play();
                handFrom = cur; handTo = next; handT0 = DateTime.Now;
                return;
            }

            // 新的走过 0.8 秒（画面肯定已经稳了），旧的还在第二遍里，此时两边画面相同，换上去看不出来。
            // 新的一直没走起来就不换，旧的放到头会走「放完再接」的老路，那时新的已经在放了
            double toPos = handTo.Position.TotalSeconds;
            if (toPos < 0.8) return;
            double fromPos = handFrom.Position.TotalSeconds;
            double offset = (fromPos - half) - toPos;   // 正数 = 新的比旧的慢
            handLead = Math.Max(0, Math.Min(0.5, handLead + offset));
            var from = handFrom; var to = handTo;
            handFrom = null; handTo = null;
            Promote(from, to);
            handoffs++;
            if (handoffs <= 5 || handoffs % 200 == 0)
                Log.W("循环交接（第 " + handoffs + " 次）：错位 " + Math.Round(offset * 1000) + "ms，下次提前 " + Math.Round(handLead * 1000) + "ms");
        }

        /// 后台待命的那个播放器定期换成新的：同一个播放器暂停、倒回、再放成百上千次，不让它一直用下去。
        /// 它此刻垫在下面看不见，换掉不影响画面；新的自己会停在第一帧等着
        // #7：新播放器偶尔打不开（报「找不到媒体文件」）。以前是先换上去再说，它一报错就整个重建，画面停一下或消失几秒。
        // 现在旧的照常留着待命，新的打开成功才顶替它；打不开就扔掉新的，旧的继续用，画面完全不受影响
        MediaElement candidate, candidateFor;   // 正在打开、还没顶上去的新待命播放器，和它要顶替的那个
        int standbyReplaces, standbyFails;

        void ReplaceStandby(MediaElement old)
        {
            DropCandidate();
            standbyReplaces++;
            bool inject = Dev.StandbyFailEvery > 0 && standbyReplaces % Dev.StandbyFailEvery == 0;
            var fresh = MakePlayer(inject ? "__standby-fail-test__.mp4" : loopFile, true);
            fresh.MediaOpened += OnCandidateOpened;
            fresh.MediaFailed += OnCandidateFailed;
            Panel.SetZIndex(fresh, -1);
            grid.Children.Add(fresh);
            candidate = fresh; candidateFor = old;
            try { old.Pause(); old.Position = TimeSpan.Zero; } catch { } // 旧的先照常退回第一帧待命
        }

        void OnCandidateOpened(object s, RoutedEventArgs e)
        {
            var fresh = s as MediaElement;
            if (fresh == null || fresh != candidate) return;
            var old = candidateFor;
            candidate = null; candidateFor = null;
            fresh.MediaOpened -= OnCandidateOpened; fresh.MediaFailed -= OnCandidateFailed;
            // 旧的这会儿已经上场（正在放、正在交接）或已经被重建换掉：不顶替了，扔掉新的，下次再换
            if (phase == Phase.Done || (old != loopA && old != loopB) || old == activeLoop || old == handTo || old == swapTo || old == swapFrom || old == retiring)
            { DisposePlayer(fresh); return; }
            fresh.MediaEnded += OnLoopEnded; fresh.MediaFailed += OnLoopFailed;
            Panel.SetZIndex(fresh, 0);
            if (old == loopA) loopA = fresh; else loopB = fresh;
            DisposePlayer(old);
            standbyFails = 0;
        }

        void OnCandidateFailed(object s, ExceptionRoutedEventArgs e)
        {
            var fresh = s as MediaElement;
            if (fresh == null || fresh != candidate) return;
            candidate = null; candidateFor = null;
            fresh.MediaOpened -= OnCandidateOpened; fresh.MediaFailed -= OnCandidateFailed;
            standbyFails++;
            Log.W("待命播放器没换成（" + ErrStr(e) + "），旧的继续用，画面不受影响（连续第 " + standbyFails + " 次，已循环 " + laps + " 圈）");
            disp.BeginInvoke(new Action(delegate { DisposePlayer(fresh); }));
        }

        void DropCandidate()
        {
            if (candidate == null) return;
            var c = candidate; candidate = null; candidateFor = null;
            c.MediaOpened -= OnCandidateOpened; c.MediaFailed -= OnCandidateFailed;
            DisposePlayer(c);
        }

        // ── 自愈 ──

        /// 过一会儿再重建（系统刚唤醒、刚解锁时显卡可能还没缓过来）。连着来好几次只算最后一次
        void LaterRebuild(string why) { LaterRebuild(why, 2000); }
        void LaterRebuild(string why, int delayMs)
        {
            if (phase == Phase.Done || isStatic) return; // 静态背景没有播放器，不用重建
            pendingWhy = why;
            pendingAt = clock.ElapsedMilliseconds + delayMs;
        }

        /// 把两个循环播放器都换成新的。旧的正在显示的那个先盖着，新的动起来再撤，不闪黑
        /// 不管是谁要求的重建（卡住、报错、解锁唤醒），都走这同一道门：连着修不好就放慢，
        /// 前三次隔 8 秒，之后隔 1 分钟（比如显示器关着、或者这台电脑根本解不了这个视频），返回 false 表示这次先不重建
        bool RebuildLoops(string why)
        {
            if (phase == Phase.Done || phase == Phase.Ending || isStatic) return true;
            long now = clock.ElapsedMilliseconds;
            long gap = failStreak < 3 ? 8000 : 60000;
            if (lastRecoverMs >= 0 && now - lastRecoverMs < gap) return false;
            DropCandidate();
            failStreak++;
            recoveries++; lastRecoverMs = now;
            double p = -1;
            try { if (activeLoop != null) p = activeLoop.Position.TotalSeconds; } catch { }
            Log.W("循环背景自动恢复（" + why + "）：第 " + recoveries + " 次，已循环 " + laps + " 圈，当时进度 " + p.ToString("0.00", CultureInfo.InvariantCulture) + " 秒");
            styleRetire = false; // 普通重建：旧画面按原来的 1 秒 + 0.25 秒撤
            ReplaceLoops(now);
            verifying = true;
            return true;
        }

        /// 换一对新的循环播放器：屏幕上正看到的旧画面先盖在最上面，新的动起来后 CheckRetire 再淡掉它
        void ReplaceLoops(long now)
        {
            if (fadingOut != null) { var f = fadingOut; fadingOut = null; f.BeginAnimation(UIElement.OpacityProperty, null); DisposePlayer(f); }
            // 正在接缝的话，屏幕上看到的是还盖着的旧播放器，留它盖着；
            // 上一次重建的新播放器还没动起来、旧画面还盖着的话，屏幕上看到的是那个旧画面，继续让它盖着
            var old = retiring != null ? retiring : swapFrom != null ? swapFrom : activeLoop;
            swapFrom = null; swapTo = null; handFrom = null; handTo = null;
            if (retiring != null && retiring != old) DisposePlayer(retiring);
            retiring = null;
            if (loopA != old) DisposePlayer(loopA);
            if (loopB != old) DisposePlayer(loopB);
            if (old != null)
            {
                if (old == intro) introClosing = true; // 开屏还盖着：让它当旧画面继续盖，新循环动起来再淡出关掉
                old.MediaEnded -= OnLoopEnded; old.MediaFailed -= OnLoopFailed;
                Panel.SetZIndex(old, 3);
                retiring = old; retireT0 = now;
            }
            loopA = MakeLoopPlayer();
            loopB = MakeLoopPlayer();
            Panel.SetZIndex(loopA, 1); Panel.SetZIndex(loopB, 0);
            grid.Children.Add(loopA); grid.Children.Add(loopB);
            activeLoop = loopA; // MakePlayer 里已经 Play 了；activeLoop 是它，打开后不会被停在第一帧
            lastMoveMs = now; lastPos = -1;
        }

        /// 换循环样式（菜单 / 设置窗口里换了）：正在放循环背景就马上叠化过去。新播放器在下面先放，
        /// 走过 0.5 秒（刚开头那零点几秒可能黑一两帧）后旧画面 0.5 秒淡出（同 Mac 版和 AI Wallpaper 的叠化）。
        /// 开屏还盖着时直接换掉看不见的循环播放器；静态背景盖着时只记下，关掉静态背景后用新样式
        public void SwitchLoop(bool toSword)
        {
            if (toSword == loopSword) return;
            loopSword = toSword;
            DropFailRebuild();   // 旧播放器报错排着的重建作废：马上就换成新的了（唤醒类的保留）
            PickLoopFile();
            if (phase == Phase.Done || phase == Phase.Ending) return;
            if (loopA == null) { Log.W("[loop-switch-intro] 循环样式换成 " + loopFile + "（循环播放器还没建，建的时候直接用）"); return; }
            if (isStatic) { loopStale = true; Log.W("静态背景盖着，循环样式记成 " + loopFile + "，关掉静态背景后生效"); return; }
            DropCandidate();
            if (!introGone)
            {
                // 开屏还盖在上面，循环播放器看不见：直接换成新样式的
                swapFrom = null; swapTo = null; handFrom = null; handTo = null;
                if (retiring != null) { DisposePlayer(retiring); retiring = null; }
                DisposePlayer(loopA); DisposePlayer(loopB);
                loopA = null; loopB = null; activeLoop = null;
                CreateLoops();
                Log.W("[loop-switch-intro] 开屏还没放完，循环样式直接换成 " + loopFile);
                return;
            }
            Log.W("[loop-switch] 换循环样式 → " + loopFile + "，新画面动起来后 0.5 秒叠化");
            styleRetire = true;
            ReplaceLoops(clock.ElapsedMilliseconds);
            WatchStyleReady();
        }

        void DropFailRebuild() { if (pendingAt > 0 && pendingWhy == "播放器报错") pendingAt = 0; }

        void WatchStyleReady()
        {
            styleReadyMs = -1;
            var na = loopA;
            if (na == null) return;
            na.MediaOpened += delegate { if (loopA == na && styleRetire) styleReadyMs = clock.ElapsedMilliseconds; };
        }

        void CheckRetire(long now)
        {
            if (retiring == null) return;
            if (paused)
            {
                // 暂停着换了循环样式：新播放器打开后停在第一帧（ScrubbingEnabled 会画出来），照样 0.5 秒叠化过去，不等「继续」
                if (!styleRetire) return;
                if (styleReadyMs < 0)
                {
                    if (now - retireT0 > 6000 && RebuildLoops("暂停中换循环样式，新播放器 6 秒没打开"))
                    {
                        styleRetire = true; WatchStyleReady();   // 重建出来的还是新样式，照样叠化
                        DropFailRebuild();
                    }
                    return;
                }
                if (now - styleReadyMs < 300) return;   // 刚打开、定位到第一帧还要一点时间才画出来
                var pr = retiring; retiring = null; styleRetire = false; fadingOut = pr;
                Log.W("[loop-fade] 暂停中换循环样式：新样式第一帧已就绪，0.5 秒叠化");
                var pf = new DoubleAnimation(0, TimeSpan.FromSeconds(0.5));
                pf.Completed += delegate { if (fadingOut == pr) fadingOut = null; DisposePlayer(pr); };
                pf.Completed += delegate { Log.W("[loop-fade-done] 旧样式淡出完成"); };
                pr.BeginAnimation(UIElement.OpacityProperty, pf);
                return;
            }
            // 新播放器稳稳走过 1 秒才撤旧画面，而且 0.25 秒淡出、不是一下拿掉。
            // 云端实测：新播放器进度刚过 0.3 秒时画面还会黑一两帧，那时撤掉旧画面就闪黑；以前 2.5 秒没动也照撤，撤完是一块空白
            // 换循环样式时新画面走 0.5 秒就开始叠化、0.5 秒淡完，整个淡入淡出不超过 0.5 秒
            if (activeLoop.Position.TotalSeconds < (styleRetire ? 0.5 : 1.0) && now - retireT0 < 20000) return;
            var r = retiring; retiring = null;
            var fade = new DoubleAnimation(0, TimeSpan.FromSeconds(styleRetire ? 0.5 : 0.25));
            bool styled = styleRetire;
            if (styled) Log.W("[loop-fade] 新循环样式动起来了，0.5 秒叠化");
            styleRetire = false;
            fadingOut = r;
            fade.Completed += delegate
            {
                if (fadingOut == r) fadingOut = null;
                DisposePlayer(r);
                if (styled) Log.W("[loop-fade-done] 旧样式淡出完成");
            };
            r.BeginAnimation(UIElement.OpacityProperty, fade);
        }

        /// 每 0.25 秒看一眼正在放的循环段进度有没有往前走
        void Watchdog(long now)
        {
            if (now < nextSampleMs) return;
            nextSampleMs = now + 250;
            bool timerGap = lastSampleMs > 0 && now - lastSampleMs > 2000; // 电脑睡眠、整个程序卡住时计时器没跑，那段不算画面卡住
            lastSampleMs = now;
            if (timerGap || paused || isStatic || phase != Phase.Revealed || !introGone || hidden || activeLoop == null)
            {
                lastMoveMs = now; lastPos = -1; // 藏着、暂停着、还在开屏时不算；回来后重新计时
                return;
            }
            double p = activeLoop.Position.TotalSeconds;
            if (now >= nextBeatMs)
            {
                nextBeatMs = now + (long)(Math.Max(1, Dev.HeartbeatSec) * 1000);
                Log.W("循环背景运行中：已循环 " + laps + " 圈，自动恢复 " + recoveries + " 次，进度 " + p.ToString("0.00", CultureInfo.InvariantCulture) + " 秒，" + Perf.Sample());
            }
            if (Math.Abs(p - lastPos) > 0.0005)
            {
                lastPos = p; lastMoveMs = now;
                if (verifying && p > 0.3) { verifying = false; failStreak = 0; Log.W("恢复成功：循环背景又动起来了"); }
                return;
            }
            long stuck = now - lastMoveMs;
            // 停在最后一帧却没收到「放完」通知：直接手动接到另一个播放器，跟正常接缝一样无缝
            if (stuck >= 400 && swapFrom == null && activeLoop.NaturalDuration.HasTimeSpan
                && p >= activeLoop.NaturalDuration.TimeSpan.TotalSeconds - 0.08)
            {
                missedEnds++;
                if (missedEnds <= 20 || missedEnds % 100 == 0) Log.W("循环段放到头没收到放完通知，手动接上（第 " + missedEnds + " 次）");
                SwapLoop(activeLoop, OtherLoop(activeLoop));
                lastMoveMs = now; lastPos = -1;
                return;
            }
            if (stuck < Dev.StallMs) return;
            RebuildLoops("画面 " + (stuck / 1000.0).ToString("0.0", CultureInfo.InvariantCulture) + " 秒没动");
        }

        /// 开发用：提前换播放器（--loop-cut）、故意制造卡住（--stall-test）
        void DevHooks(long now)
        {
            if (paused || phase != Phase.Revealed || !introGone || activeLoop == null) return;
            if (Dev.LoopCutSec > 0 && !overlapLoop && swapFrom == null && activeLoop.Position.TotalSeconds >= Dev.LoopCutSec)
                SwapLoop(activeLoop, OtherLoop(activeLoop));
            if (Dev.StallTestSec > 0 && now >= nextStallTestMs)
            {
                nextStallTestMs = now + (long)(Dev.StallTestSec * 1000);
                Log.W("测试：故意把正在放的循环播放器暂停，等自愈接回来");
                activeLoop.Pause();
            }
        }

        void IntroEnded()
        {
            if (introGone || phase == Phase.Done || phase == Phase.Ending) return;
            introGone = true;
            // 静态背景：不接循环段，最后一帧原样停住，静态图盖上去（和开屏最后一帧是同一张画面，看不出切换）
            BitmapSource img = config.StaticBackground && (phase == Phase.Intro || phase == Phase.Revealed) ? LoadStill() : null;
            if (img != null)
            {
                Log.W("开屏放完，停在最后一帧（静态背景）");
                if (phase == Phase.Intro) Reveal(false);
                EnterStatic(img, 0, 0.3); // 静态图先盖上，0.3 秒后再关开屏和循环播放器
                CloseTop();
                return;
            }
            if (!config.LoopBackground)
            {
                Log.W("开屏放完，循环背景关着、静态背景用不了，淡出");
                if (phase == Phase.Intro) Reveal(false); else Finish(false);
                return;
            }
            Log.W("开屏放完，接循环段");
            EnsureLoops();
            loopA.Play();
            activeLoop = loopA;
            BeginSwap(intro, loopA); // 开屏停在最后一帧盖着，循环段动起来再撤
            if (phase == Phase.Intro) Reveal(false);
            CloseTop();
        }

        void CloseTop()
        {
            if (skipBtn != null) skipBtn.Visibility = Visibility.Collapsed;
        }

        // ── 每 15ms：跟随窗口、字幕、渐变 ──
        void Tick()
        {
            if (phase == Phase.Done) return;
            Follow(false);
            if (phase == Phase.Done) return;
            EnsureOverlayStyle(false);
            CheckSwap();
            CheckHandoff();
            long now = clock.ElapsedMilliseconds;
            // 一个小型计时器，每过1000ms检查一次，防止检查太频繁
            if (now >= nextCheckCoverTime)
            {
                nextCheckCoverTime = now + 1000;
                CheckCover();
            }
            CheckRetire(now);
            CheckStillLeave(now);
            DevHooks(now);
            CheckIdle(now);
            if (StartPaused && phase == Phase.Revealed && introGone && !waitFrame) { StartPaused = false; Log.W("切换显卡前是手动暂停：恢复成手动暂停"); SetPaused(true); }
            ApplyPause(false); // 两种原因都登记完再统一决定停不停；被时机保护推迟的自动暂停也在这里尽快补上
            if (pendingAt > 0 && now >= pendingAt && !hidden && !paused && phase == Phase.Revealed && introGone) // 暂停时先不重建，继续播放后再补
            {
                pendingAt = RebuildLoops(pendingWhy) ? 0 : now + 1000; // 被退避挡住就过一秒再问
            }
            Watchdog(now);

            if (!introPrimed && intro != null && !introGone)
            {
                if (introOpenedMs >= 0 && now - introOpenedMs >= 120) StartIntro("第一帧已就绪");
                else if (introOpenedMs < 0 && now >= introDeadlineMs) IntroBroken("开屏视频 4 秒还没打开");
            }
            if (!introGone && intro != null)
            {
                double t = intro.Position.TotalSeconds;
                // 开屏放稳了再建循环播放器；开着静态背景（图能用）就不建，开屏放完直接定格
                if (loopA == null && introPrimed && t >= LoopCreateAfterSec && config.LoopBackground && (phase == Phase.Intro || phase == Phase.Revealed)
                    && !isStatic && !(config.StaticBackground && StillUsable(stillFile, introFile))) EnsureLoops();
                if (introPrimed && phase == Phase.Intro && t >= (sword ? config.SwordFadeStartSeconds : config.FadeStartSeconds)) Reveal(false); // 正式起播前不透出（fadeStartSeconds 设成 0 也不会卡在预热）
                if (introPrimed) UpdateSubtitle(t);
            }
            if (waitFrame)
            {
                // 视频还没出第一帧：保持全透明、渐变先不开始计时
                if (activeLoop != null && activeLoop.Position.TotalSeconds > 0.05) { waitFrame = false; alphaT0 = DateTime.Now; }
                else alphaT0 = DateTime.Now;
            }
            if (alphaDur >= 0 && !waitFrame)
            {
                double k = alphaDur <= 0 ? 1 : Math.Min(1, (DateTime.Now - alphaT0).TotalSeconds / alphaDur);
                k = alphaEaseIn ? k * k * k : k * k * (3 - 2 * k);
                SetAlpha(alphaFrom + (alphaTo - alphaFrom) * k);
                if (k >= 1) { alphaDur = -1; var then = alphaThen; alphaThen = null; if (then != null) then(); }
            }
            if (volDur >= 0 && intro != null)
            {
                double k = volDur <= 0 ? 1 : Math.Min(1, (DateTime.Now - volT0).TotalSeconds / volDur);
                intro.Volume = volFrom + (volTo - volFrom) * k;
                if (k >= 1) volDur = -1;
            }
            if (phase == Phase.Done) return;
            var want = TimeSpan.FromMilliseconds(Busy() ? 15 : 100);
            if (tick.Interval != want) tick.Interval = want;
        }

        /// 跟着 ChatGPT 窗口移动、缩放；ChatGPT 最小化或藏到托盘时一起藏起来；ChatGPT 关了就收工
        void Follow(bool force)
        {
            if (!Native.IsWindow(Target.Hwnd))
            {
                Log.W("ChatGPT 窗口没了，收工");
                Teardown(); return;
            }
            bool vis = Native.IsWindowVisible(Target.Hwnd) && !Native.IsIconic(Target.Hwnd) && !Native.Cloaked(Target.Hwnd);
            if (!vis)
            {
                if (!hidden) { hidden = true; ShowAll(false); SetAutoReason(AutoHidden, true, "目标窗口看不见了（最小化 / 藏到托盘 / 在别的桌面），循环背景跟着停"); } // 停不停由 Tick 里的 ApplyPause 统一决定
                return;
            }
            if (hidden)
            {
                hidden = false; ShowAll(true); force = true;
                SetAutoReason(AutoHidden, false, "目标窗口又看得见了");
                nextCheckCoverTime = 0; // 这一轮就重量遮挡：露出来但其实被盖着时，不先放一下再停
                // 循环背景阶段：先透明再 0.35 秒淡回去，盖住 Claude 还原动画和视频层刚恢复时的那一下
                if (phase == Phase.Revealed && alphaDur < 0) { SetAlpha(0); RampAlpha(config.ResidualAlpha, 0.35, null); }
            }
            Native.RECT r;
            if (!Native.Bounds(Target.Hwnd, out r)) return;
            // 浮层被改了大小（换到缩放不同的屏时 WPF 可能按系统建议改它），或浮层所在屏的缩放变了：强制重摆一次（#7）。
            // 不只靠 WM_DPICHANGED：实测单屏改缩放时那条消息没到我们这里
            if (!force && overlayH != IntPtr.Zero && overlayBox.Right > overlayBox.Left && SameRect(r, lastRect))
            {
                Native.RECT cur;
                double sc = CurrentScale();
                bool moved = Native.GetWindowRect(overlayH, out cur) && !SameRect(cur, overlayBox);
                if (moved || Math.Abs(sc - placedScale) > 0.001)
                {
                    Log.W("浮层" + (moved ? "大小被改动" : "所在屏缩放变了") + "，按 " + Math.Round(100 / sc) + "% 重新摆放");
                    force = true;
                }
            }
            if (!force && SameRect(r, lastRect)) return;
            lastRect = r;
            // 浮层就是目标窗口那么大、摆在同一个位置。
            // 测试版曾让浮层铺满整块屏来躲还原时的闪黑（#6），但一块屏那么大的窗口会被 Windows 当成「有程序在全屏」：
            // 任务栏被压到下面、通知区图标一闪一闪，拖到另一块屏时还要整块重建，背景会停住或消失几秒（#7）。
            // 现在浮层不是逐像素透明窗口了，改大小不再整块重画，跟着窗口一起改就行
            Native.RECT box = r;
            if (force || !SameRect(box, overlayBox))
            {
                overlayBox = box;
                uint f = Native.SWP_NOZORDER | Native.SWP_NOACTIVATE | Native.SWP_NOOWNERZORDER;
                if (overlayH != IntPtr.Zero) Native.SetWindowPos(overlayH, IntPtr.Zero, box.Left, box.Top, box.Right - box.Left, box.Bottom - box.Top, f);
                if (childH != IntPtr.Zero) Native.SetWindowPos(childH, IntPtr.Zero, 0, 0, box.Right - box.Left, box.Bottom - box.Top, f);
                if (topH != IntPtr.Zero) Native.SetWindowPos(topH, IntPtr.Zero, box.Left, box.Top, box.Right - box.Left, box.Bottom - box.Top, f);
            }
            PlaceContent(r, box);
        }

        Native.RECT overlayBox;
        PresentationSource Src() { return childSrc != null ? (PresentationSource)childSrc : PresentationSource.FromVisual(overlay); }
        double placedScale = 1;
        double CurrentScale()
        {
            var src = Src();
            return src != null && src.CompositionTarget != null ? src.CompositionTarget.TransformFromDevice.M11 : 1;
        }
        static bool SameRect(Native.RECT a, Native.RECT b) { return a.Left == b.Left && a.Top == b.Top && a.Right == b.Right && a.Bottom == b.Bottom; }

        /// 把视频、字幕、「跳过」那一层摆到 ChatGPT 窗口在浮层里的位置（物理像素换成 WPF 的逻辑单位）
        void PlaceContent(Native.RECT r, Native.RECT box)
        {
            var src = Src();
            Matrix m = src != null && src.CompositionTarget != null ? src.CompositionTarget.TransformFromDevice : Matrix.Identity;
            placedScale = m.M11;
            root.Margin = new Thickness((r.Left - box.Left) * m.M11, (r.Top - box.Top) * m.M22, 0, 0);
            root.Width = Math.Max(1, (r.Right - r.Left) * m.M11);
            root.Height = Math.Max(1, (r.Bottom - r.Top) * m.M22);
        }

        void ShowAll(bool show)
        {
            int cmd = show ? 4 /*SW_SHOWNOACTIVATE*/ : 0 /*SW_HIDE*/;
            if (overlayH != IntPtr.Zero) Native.ShowWindow(overlayH, cmd);
            if (topH != IntPtr.Zero) Native.ShowWindow(topH, cmd);
            if (show) StackAboveTarget(); // #16：重新显示也会被放到最上面
        }

        /// 把浮层挪到目标窗口正上方（只改前后顺序，不动位置、不抢焦点）。
        /// #16：浮层新建或重新显示时，Windows 会把它放到所有普通窗口的最上面。设成附属窗口只保证它在目标窗口之上、不保证紧挨着，
        /// 所以目标窗口被别的窗口（比如另一个开机动画的目标窗口）压着时，浮层会盖到那个窗口上面，直到点一下窗口、系统重排才回去
        void StackAboveTarget()
        {
            if (overlayH == IntPtr.Zero || !Native.IsWindow(Target.Hwnd)) return;
            IntPtr prev = Native.GetWindow(Target.Hwnd, Native.GW_HWNDPREV);   // 紧挨在目标窗口上面的那个窗口
            if (prev == overlayH) return;                                       // 已经紧贴着
            // 上面是置顶窗口（目标自己不是）：目标就是普通窗口里最上面的，浮层放到普通窗口最上面即可；插到置顶窗口后面会把浮层也变成置顶
            if (prev != IntPtr.Zero && (Native.GetLong(prev, Native.GWL_EXSTYLE) & Native.WS_EX_TOPMOST) != 0
                && (Native.GetLong(Target.Hwnd, Native.GWL_EXSTYLE) & Native.WS_EX_TOPMOST) == 0) prev = IntPtr.Zero;
            // 插到 prev 后面 = 紧贴在目标窗口上面；prev 为 0 时就是 HWND_TOP。不带 NOOWNERZORDER 的话目标窗口会被一起拽上来
            Native.SetWindowPos(overlayH, prev, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | Native.SWP_NOOWNERZORDER);
        }

        // 覆盖检查计时器时间，每次触发就+1000ms，等时间匹配
        long nextCheckCoverTime;

        /// 每秒估算浮层被更上层窗口盖住的面积；多个窗口重叠的部分只算一次
        void CheckCover()
        {
            // 静态背景 || overlay隐藏 || overlay未识别到 || 未进入循环动画
            // 开屏动画不会进行暂停检测，只会检测循环
            if (isStatic || hidden || overlayH == IntPtr.Zero || phase != Phase.Revealed || !introGone) return;
            // 保存当前overlay的位置和大小
            Native.RECT box;
            // 如果读取失败或者读取数值有问题就退出
            if (!Native.Bounds(overlayH, out box) || box.Right <= box.Left || box.Bottom <= box.Top) return;
            // 获取所有显示屏并加入
            var monitors = new List<Native.RECT>();
            if (!Native.AllMonitorRects(monitors)) return;

            // 从整个浮层开始，只保留各显示器内的区域；屏幕外和多屏之间的空隙都算不可见
            using (var visible = new SD.Region(new SD.Rectangle(box.Left, box.Top, box.Right - box.Left, box.Bottom - box.Top)))
            {
                using (var screenArea = new SD.Region())
                {
                    screenArea.MakeEmpty();
                    foreach (var screen in monitors)
                        screenArea.Union(new SD.Rectangle(screen.Left, screen.Top, screen.Right - screen.Left, screen.Bottom - screen.Top));
                    visible.Intersect(screenArea);
                }
                // 已检查的窗口
                var seen = new HashSet<IntPtr>();
                // 获取overlay上方的窗口，用GW_HWNDPREV
                IntPtr h = Native.GetWindow(overlayH, Native.GW_HWNDPREV);
                while (h != IntPtr.Zero && seen.Add(h))
                {
                    // 窗口可见 && 不是最小化 && 未被隐藏 && 不是整窗全透明
                    if (Native.IsWindowVisible(h) && !Native.IsIconic(h) && !Native.Cloaked(h) && !Native.FullyTransparent(h))
                    {
                        // 获取符合条件的窗口，取窗口和overlay重叠区域，从visible扣了
                        Native.RECT r;
                        if (Native.Bounds(h, out r))
                        {
                            int left = Math.Max(box.Left, r.Left), top = Math.Max(box.Top, r.Top);
                            int right = Math.Min(box.Right, r.Right), bottom = Math.Min(box.Bottom, r.Bottom);
                            if (right > left && bottom > top)
                                visible.Exclude(new SD.Rectangle(left, top, right - left, bottom - top));
                        }
                    }
                    // 取下一个窗口
                    h = Native.GetWindow(h, Native.GW_HWNDPREV);
                }

                // overlay可视面积，将剩余的部分累加
                double remaining = 0;
                // 将最后剩余的内容切成多个矩形，计算面积并相加
                using (var transform = new SD.Drawing2D.Matrix())
                    foreach (var r in visible.GetRegionScans(transform)) remaining += r.Width * r.Height;
                // 剩余的部分小于10%，也就是遮住90%以上
                bool covered = remaining <= (double)(box.Right - box.Left) * (box.Bottom - box.Top) * 0.1;
                // 这里只登记「被遮挡」这个原因；停不停、什么时候接着放由 ApplyPause 统一决定（用户手动的优先）
                SetAutoReason(AutoCovered, covered, covered ? "浮层被上层窗口盖住九成以上" : "浮层露出来了");
                // 已暂停时可能刚切到新播放器，每秒重新确认它也停住了。
                // 只在真的停着时才补：用户手动点了「继续」时，盖着也照样放
                if (paused)
                    foreach (var m in new[] { intro, loopA, loopB })
                        if (m != null) { try { m.Pause(); } catch { } }
            }
        }

        /// 分层（整窗半透明）+ 不出现在任务栏 + 不抢焦点；透出后再加点击穿透。被冲掉就补回来
        void EnsureOverlayStyle(bool force)
        {
            if (overlayH == IntPtr.Zero) return;
            long ex = Native.GetLong(overlayH, Native.GWL_EXSTYLE);
            long want = (ex | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE) & ~Native.WS_EX_APPWINDOW;
            if (Dev.Hosted) want |= Native.WS_EX_LAYERED;
            if (clickThrough) want |= Native.WS_EX_TRANSPARENT;
            if (want != ex && (styleFixes < 20 || (Dev.Hosted && (ex & Native.WS_EX_LAYERED) == 0)))
            {
                if (!force) { styleFixes++; if (styleFixes <= 20) Log.W("浮层样式被改过，已补回 0x" + ex.ToString("X") + " → 0x" + want.ToString("X")); }
                Native.SetLong(overlayH, Native.GWL_EXSTYLE, want);
                if (Dev.Hosted && (ex & Native.WS_EX_LAYERED) == 0) ApplyAlpha(true); // 分层样式被拿掉又补上后，透明度要重新告诉系统，不然整个窗口看不见
            }
        }

        void SetAlpha(double a)
        {
            alpha = Math.Max(0, Math.Min(1, a));
            ApplyAlpha();
        }

        int appliedAlpha = -1; // -1 = 还没设过
        void ApplyAlpha() { ApplyAlpha(false); }
        void ApplyAlpha(bool always)
        {
            if (Dev.PerPixel) { grid.Opacity = alpha; return; }
            if (!Dev.Hosted || overlayH == IntPtr.Zero) return;   // opaque 模式只测性能，不做透明
            int b = (int)Math.Round((waitFrame ? 0 : alpha) * 255);
            if (b == appliedAlpha && !always) return;
            appliedAlpha = b;
            Native.SetLayeredWindowAttributes(overlayH, 0, (byte)b, Native.LWA_ALPHA);
        }

        void RampAlpha(double to, double seconds, Action then)
        {
            alphaFrom = alpha; alphaTo = to; alphaT0 = DateTime.Now; alphaDur = Math.Max(0, seconds); alphaThen = then; alphaEaseIn = false;
        }

        void RampVolume(double to, double seconds)
        {
            if (intro == null) return;
            volFrom = intro.Volume; volTo = to; volT0 = DateTime.Now; volDur = seconds;
        }

        void SetClickThrough(IntPtr h)
        {
            if (h == IntPtr.Zero) return;
            Native.SetLong(h, Native.GWL_EXSTYLE, Native.GetLong(h, Native.GWL_EXSTYLE) | Native.WS_EX_TRANSPARENT);
        }

        // 字幕：按播放时间算透明度，入场、出场各渐变 SubtitleFadeSeconds
        void UpdateSubtitle(double t)
        {
            if (sub == null || !config.ShowSubtitles) return;
            double fade = Math.Max(0.01, config.SubtitleFadeSeconds);
            int idx = -1;
            var subs = Subs;
            for (int i = 0; i < subs.Count; i++)
                if (t >= subs[i].Start && t <= subs[i].End) { idx = i; break; }
            if (idx < 0)
            {
                if (currentSub >= 0 && sub.Opacity > 0) Log.W("字幕 " + (currentSub + 1) + " 消失，视频时间 " + t.ToString("0.000"));
                sub.Opacity = 0; currentSub = idx >= 0 ? idx : currentSub;
                if (currentSub == subs.Count - 1 && phase != Phase.Intro) CloseTop(); // 最后一句放完，字幕层收掉
                return;
            }
            var s = subs[idx];
            if (idx != currentSub) { currentSub = idx; sub.SetText(s.Text); Log.W("字幕 " + (idx + 1) + " 出现，视频时间 " + t.ToString("0.000")); }
            sub.Opacity = Math.Max(0, Math.Min(1, Math.Min((t - s.Start) / fade, (s.End - t) / fade)));
        }

        void HideSubtitles()
        {
            if (sub == null) return;
            sub.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, TimeSpan.FromSeconds(0.4)));
            sub = null;
        }

        /// 进入循环帧：透出 ChatGPT 界面，点击穿透
        void Reveal(bool quick)
        {
            if (phase != Phase.Intro) return;
            phase = Phase.Revealed;
            clickThrough = true; EnsureOverlayStyle(true);
            SetClickThrough(topH);
            grid.Background = Brushes.Transparent;
            if (skipBtn != null) skipBtn.Visibility = Visibility.Collapsed; // 进入循环背景后不再显示「跳过」
            bool swordEase = sword && !quick;   // 拔剑版跟着剑光淡出：先慢后快，不是匀速
            if (!KeepsBg())
            {
                Log.W("进入循环帧，循环背景已关，淡出");
                if (swordEase) Finish(false, config.SwordFadeDurationSeconds, true); else Finish(false);
                return;
            }
            Log.W("进入循环帧，透出界面");
            RampAlpha(config.ResidualAlpha, quick ? 0.9 : sword ? config.SwordFadeDurationSeconds : config.FadeDurationSeconds, null);
            alphaEaseIn = swordEase;
        }

        /// 点「跳过」：开着循环背景就淡出开屏、接到循环段，否则整个关掉
        public void SkipIntro()
        {
            if (phase != Phase.Intro) return;
            Log.W("点了跳过开屏");
            if (!KeepsBg()) { Finish(true); return; }
            introPrimed = true; // 还在等第一帧时点了跳过：不再起播
            HideSubtitles();
            BitmapSource img = config.StaticBackground ? LoadStill() : null;
            if (img != null)
            {
                // 静态背景：不接循环段。最后一帧垫在开屏下面，开屏淡出后露出它，0.9 秒后关掉所有播放器
                Panel.SetZIndex(intro, 6);
                EnterStatic(img, 0, 0.9);
            }
            else if (loopA == null)
            {
                // 开屏头两秒就点了跳过，循环播放器还没建：现建，开屏先盖着（声音照样淡出），循环段动起来再撤开屏，不露空
                EnsureLoops(); loopA.Play(); activeLoop = loopA;
                introGone = true;
                // 开屏一帧都没放出来（打不开 / 还在等第一帧）：没有画面可盖，外壳是黑底，等循环出了帧再淡入
                if (!introShown && !Dev.PerPixel) { waitFrame = true; ApplyAlpha(true); }
                RampVolume(0, 0.9);
                BeginSwap(intro, loopA);
                Reveal(true);
                CloseTop();
                return;
            }
            else { loopA.Play(); activeLoop = loopA; }
            introGone = true;
            var fade = new DoubleAnimation(0, TimeSpan.FromSeconds(0.9)) { EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
            var iv = intro;
            introClosing = true;
            fade.Completed += delegate { iv.Visibility = Visibility.Collapsed; try { iv.Stop(); iv.Close(); } catch { } }; // 开屏打不开时关它也可能报错
            intro.BeginAnimation(UIElement.OpacityProperty, fade);
            RampVolume(0, 0.9); // 开屏音效随画面一起淡出
            Reveal(true);
            var closeTop = new DispatcherTimer { Interval = TimeSpan.FromSeconds(0.5) };
            closeTop.Tick += delegate { closeTop.Stop(); CloseTop(); };
            closeTop.Start();
        }

        /// 菜单、设置窗口里拖滑块时实时生效
        public void Apply(Config c)
        {
            config = c;
            if (phase == Phase.Ending || phase == Phase.Done) return;
            if (phase == Phase.Revealed && alphaDur < 0) SetAlpha(c.ResidualAlpha);
            if (intro != null && !introGone) { volDur = -1; intro.Volume = c.IntroVolume; }
            UpdateStatic(0.5); // 菜单 / 设置窗口里开关静态背景时马上切换
        }

        public void Finish(bool fast) { Finish(fast, -1, false); }

        public void Finish(bool fast, double duration, bool easeIn)
        {
            if (phase == Phase.Ending || phase == Phase.Done) return;
            phase = Phase.Ending;
            clickThrough = true; EnsureOverlayStyle(true);
            double d = duration > 0 ? duration : fast ? 0.4 : 1.2;
            Log.W(fast ? "关闭（跳过）" : "淡出");
            if (skipBtn != null) skipBtn.Visibility = Visibility.Collapsed;
            HideSubtitles();
            RampVolume(0, d);
            RampAlpha(0, d, Teardown);
            alphaEaseIn = easeIn;
        }

        public void Teardown()
        {
            if (phase == Phase.Done) return;
            phase = Phase.Done;
            if (tick != null) tick.Stop();
            foreach (var hk in hooks) { try { Native.UnhookWinEvent(hk); } catch { } }
            hooks.Clear();
            try { SystemEvents.SessionSwitch -= onSession; SystemEvents.DisplaySettingsChanged -= onDisplay; } catch { }
            if (powerNotify != IntPtr.Zero) { try { Native.UnregisterPowerSettingNotification(powerNotify); } catch { } powerNotify = IntPtr.Zero; }
            foreach (var m in new[] { intro, loopA, loopB, retiring, candidate, fadingOut })
                if (m != null) { try { m.Stop(); m.Close(); } catch { } }
            CloseTop();
            try
            {
                if (childSrc != null) { childSrc.RootVisual = null; childSrc.Dispose(); childSrc = null; }
                if (host != null) { host.Close(); host.Dispose(); }
                if (overlay != null) overlay.Close();
            }
            catch (Exception ex) { Log.W("关浮层出错：" + ex.Message); }
            Log.W("播放结束");
            if (onDone != null) onDone();
        }

        public bool Active { get { return phase != Phase.Done; } }
        /// 正在放开屏或循环背景（不算正在淡出关掉）
        public bool Playing { get { return phase == Phase.Intro || phase == Phase.Revealed; } }
        public bool InIntro { get { return phase == Phase.Intro; } }
        public bool CanPause { get { return phase == Phase.Revealed && !isStatic; } } // 静态背景时没有在放的视频
        public bool IsStatic { get { return isStatic; } }

        // ── #7：没人用电脑时暂停循环背景，不挡显示器熄屏 ──
        // WPF 的视频播放器（底层是 Windows Media Player）放视频时会一直告诉系统「有人在看视频」，显示器到点也不熄。
        // 循环背景只是装饰：没人操作够久就自动暂停（画面停在当前帧），播放器不放了系统才按电源设置熄屏；一碰键盘鼠标马上接着放。
        // 用户自己点的暂停不受影响，回来也不会被自动接着放
        public static int IdlePauseLeadSec = 15;   // 离「关显示器时间」还剩这么多秒没人操作就暂停；熄屏时间不到 1 分钟时改为过一半就暂停
        long nextIdleCheckMs, nextPowerReadMs;
        int displayOffSec;

        void CheckIdle(long now)
        {
            if (isStatic) return;
            if (now < nextIdleCheckMs) return;
            nextIdleCheckMs = now + 1000;
            if (now >= nextPowerReadMs) { displayOffSec = Native.DisplayOffAfterSec(); nextPowerReadMs = now + 60000; }
            long idle = Native.IdleMs();
            if (idle < 0) return;   // 读不到：不知道有没有人，原因保持原样
            long limit = displayOffSec >= 60 ? (displayOffSec - IdlePauseLeadSec) * 1000L : displayOffSec * 500L;
            bool away = displayOffSec > 0 && idle >= limit;
            SetAutoReason(AutoIdle, away, away ? "已 " + (idle / 1000) + " 秒没人操作（系统 " + displayOffSec + " 秒不操作关显示器），不挡熄屏"
                                               : displayOffSec > 0 ? "有人操作了" : "关显示器改成了「从不」");
        }

        // ── 暂停循环背景：画面停在当前这一帧，背景照样盖着；再点继续 ──
        // 画面被遮挡足够部分时也暂停
        // 暂停有两种来历，合起来算一个结果：
        //   用户手动暂停（userPaused）：自动逻辑永远不替他接着放；
        //   自动暂停原因（autoWhy）：没人操作（#7）、被上层窗口遮挡（#17），可以同时成立；任一成立就停，全部消失才自动接着放。
        // 用户在自动暂停期间手动点「继续」：当时成立的原因记进 autoMuted 先不管，等这个原因消失一次、再出现时才重新生效
        // （比如先露出来再被盖住），不会再「点了继续一秒后又被停掉」。
        // 托盘菜单只显示用户手动的暂停（Paused），自动暂停不显示
        const int AutoIdle = 1, AutoCovered = 2, AutoHidden = 4;   // AutoHidden：目标窗口最小化、藏到托盘、切到别的桌面，浮层跟着藏起来的时候
        bool paused;        // 播放器现在实际停着没有
        bool userPaused;
        public bool StartPaused;   // 切换显卡重启前用户是手动暂停：出了第一帧后恢复成手动暂停
        int autoWhy, autoMuted;
        public bool Paused { get { return userPaused; } }

        /// 用户在托盘菜单里点「暂停 / 继续」
        public void SetPaused(bool p)
        {
            if (phase != Phase.Revealed || isStatic) return;
            if (p && paused && !userPaused) Log.W("自动暂停期间用户点了暂停：转成手动暂停，之后不会自动接着放");
            userPaused = p;
            if (!p) CheckCover(); // 先重新量一次遮挡：刚被盖住、每秒检查还没轮到时，也算在这次「继续」里，不会下一秒又被停掉
            int active = autoWhy & ~autoMuted;
            if (!p && active != 0)
            {
                Log.W("用户手动继续：" + AutoWhyText(active) + "这个原因先不管，等它消失后再出现才重新自动暂停");
                autoMuted |= active & ~AutoHidden;   // 「窗口看不见」不让手动继续压掉：看不见时在后台放也白放
            }
            ApplyPause(true);
        }

        /// 自动暂停原因成立 / 消失；CheckIdle、CheckCover 每秒各调一次。读不到情况时调用方不要调，原因保持原样。
        /// 这里只登记，停不停由 Tick 里随后的 ApplyPause 统一决定（同一轮一个原因消失、另一个出现时不会先放一下再停）
        void SetAutoReason(int why, bool on, string log)
        {
            bool was = (autoWhy & why) != 0;
            if (on) autoWhy |= why;
            else { autoWhy &= ~why; autoMuted &= ~why; }   // 原因消失：用户对它点过的「继续」也作废，下次再出现照常暂停
            if (on != was) Log.W(log);
        }

        static string AutoWhyText(int why)
        {
            var parts = new List<string>();
            if ((why & AutoIdle) != 0) parts.Add("没人操作");
            if ((why & AutoCovered) != 0) parts.Add("被遮挡");
            if ((why & AutoHidden) != 0) parts.Add("窗口看不见");
            return string.Join("、", parts.ToArray());
        }

        /// 按「手动暂停 + 自动原因」算出该不该停，跟现在不一样才动播放器
        void ApplyPause(bool byUser)
        {
            if (phase != Phase.Revealed || isStatic) return;
            int active = autoWhy & ~autoMuted;
            // 时机保护（窗口可见时）：
            //   自动暂停：开屏还没走完、还没出第一帧、静态图还没交接完、正在重建 / 接缝时先不暂停，等稳了再按最新原因停；
            //   手动暂停：还没出第一帧、静态图还没交接完时也先让播放器跑出画面再停，免得把静态图或全透明卡死。
            // 窗口隐藏（AutoHidden）优先决定暂停，绕过开屏尾段 / 首帧 / 静态交接 / 重建等待；恢复可见后再走现有交接逻辑
            bool autoHidden = (active & AutoHidden) != 0;
            bool handoffPending = !hidden && (waitFrame || stillLeaving);
            bool autoDefer = !introGone || (retiring != null && !(paused && styleRetire)) || swapFrom != null || handoffPending;
            bool want = autoHidden || (userPaused && !handoffPending) || (active != 0 && !autoDefer);
            if (want == paused) return;
            if (want)
            {
                if (swapFrom != null && swapFrom != intro) FinishSwap();   // 正在接缝：先接完（开屏还盖着等循环出帧时留它盖着，继续后再撤）
                if (handTo != null) { handTo.Pause(); handTo.Position = TimeSpan.Zero; handFrom = null; handTo = null; } // 正在重叠交接：新的退回待命
                foreach (var m in new[] { intro, loopA, loopB, retiring, fadingOut }) // retiring：重建时还盖在最上面的旧画面（只有手动暂停会赶上它，自动暂停等重建完）
                    if (m != null) { try { m.Pause(); } catch { } }
                paused = true;
            }
            else
            {
                paused = false;
                if (!introGone && intro != null) intro.Play();
                else if (activeLoop != null) activeLoop.Play();
                lastMoveMs = clock.ElapsedMilliseconds; lastPos = -1; // 卡住检测从现在重新算
            }
            bool manual = byUser || (want && userPaused);
            Log.W((want ? "暂停循环背景" : "继续播放循环背景")
                + (manual ? "（手动）" : want ? "（自动：" + AutoWhyText(active) + "）" : "（自动）"));
            if (want) UpdateStatic(0.5); // 开着静态背景、开屏尾巴还没放完就暂停：等不到放完，直接定格到最后一帧
        }

        /// 测试用：把 ChatGPT 窗口那块屏幕截下来
        public void Snapshot(string path)
        {
            Native.RECT r = lastRect;
            int w = r.Right - r.Left, h = r.Bottom - r.Top;
            if (w <= 0 || h <= 0) return;
            using (var bmp = new SD.Bitmap(w, h))
            {
                using (var g = SD.Graphics.FromImage(bmp))
                {
                    IntPtr dst = g.GetHdc(), src = Native.GetDC(IntPtr.Zero);
                    Native.BitBlt(dst, 0, 0, w, h, src, r.Left, r.Top, 0x00CC0020 | 0x40000000); // SRCCOPY | CAPTUREBLT：分层窗口也拍进去
                    Native.ReleaseDC(IntPtr.Zero, src); g.ReleaseHdc(dst);
                }
                bmp.Save(path, SD.Imaging.ImageFormat.Png);
            }
            // 点击穿透检查：窗口中心这一点，鼠标点下去会落到哪个窗口
            IntPtr hit = Native.WindowFromPoint(new Native.POINT { X = r.Left + w / 2, Y = r.Top + h / 2 });
            IntPtr root = Native.GetAncestor(hit, 2 /*GA_ROOT*/);
            string who = root == overlayH ? "浮层" : root == Target.Hwnd ? "目标窗口" : root == topH ? "字幕层" : ("其他 " + Native.ClassOf(root));
            Log.W("截图 " + path + "  播放阶段=" + phase + " 透明度=" + alpha.ToString("0.00") + " 样式=0x" + Native.GetLong(overlayH, Native.GWL_EXSTYLE).ToString("X") + " 中心点击落到=" + who + " hit=" + (root == Target.Hwnd ? "target" : root == overlayH ? "overlay" : "other"));
        }
    }

    // ───────────────────────── 设置窗口 ─────────────────────────

    public class SettingsWindow : Window
    {
        readonly App app;
        CheckBox introBox, loopBox, staticBox;
        ComboBox gpuBox, introAnimBox, loopAnimBox;
        Slider alphaSlider, volSlider;
        TextBlock alphaVal, volVal;
        bool loading;

        public SettingsWindow(App app)
        {
            this.app = app;
            Title = "GPT 开机动画 · 设置";
            Width = 420; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            FontFamily = new FontFamily("Microsoft YaHei UI"); FontSize = 13;
            var sp = new StackPanel { Margin = new Thickness(22, 18, 22, 20) };

            sp.Children.Add(Header("打开 ChatGPT 时"));
            introBox = new CheckBox { Content = "播放开屏动画", Margin = new Thickness(0, 6, 0, 4) };
            loopBox = new CheckBox { Content = "保留循环背景（半透明，点击穿透）", Margin = new Thickness(0, 4, 0, 4) };
            staticBox = new CheckBox { Content = "背景停在开屏最后一帧（不放循环视频，省电）", Margin = new Thickness(0, 4, 0, 4) };
            introBox.Click += delegate { Changed(); };
            loopBox.Click += delegate { Changed(); };
            staticBox.Click += delegate { Changed(); };
            sp.Children.Add(introBox);
            introAnimBox = AnimBox(sp, "开屏：", false);
            sp.Children.Add(loopBox);
            loopAnimBox = AnimBox(sp, "循环：", true);
            sp.Children.Add(staticBox);
            sp.Children.Add(new TextBlock { Text = "两个都不勾 = 原装 ChatGPT", Foreground = Brushes.Gray, FontSize = 12, Margin = new Thickness(0, 0, 0, 10) });

            alphaSlider = MakeSlider(sp, "背景不透明度", 0.8, out alphaVal);
            volSlider = MakeSlider(sp, "开屏音量（再乘系统音量，系统静音就没声）", 1, out volVal);

            sp.Children.Add(Header("现在，在 ChatGPT 窗口上"));
            var row = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
            row.Children.Add(Btn("播放一次开屏动画", delegate { app.PreviewIntro(); }));
            row.Children.Add(Btn("开启循环背景", delegate { app.PreviewLoop(); }));
            row.Children.Add(Btn("关掉", delegate { app.StopShow(); }));
            sp.Children.Add(row);
            if (GpuPref.HasChoice())
            {
                sp.Children.Add(Header("渲染显卡"));
                gpuBox = new ComboBox { Margin = new Thickness(0, 8, 0, 2), Width = 200, HorizontalAlignment = HorizontalAlignment.Left };
                foreach (var n in GpuPref.Names) gpuBox.Items.Add(n);
                gpuBox.SelectionChanged += delegate { if (!loading && gpuBox.SelectedIndex >= 0) app.SetGpu(gpuBox.SelectedIndex); };
                sp.Children.Add(gpuBox);
                sp.Children.Add(new TextBlock { Text = "双显卡电脑上哪个更省电、更流畅因机器而异，换完会自动重启小程序", Foreground = Brushes.Gray, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 6) });
            }
            var row2 = new WrapPanel { Margin = new Thickness(0, 14, 0, 0) };
            row2.Children.Add(Btn("打开设置文件…", delegate { app.OpenConfig(); }));
            row2.Children.Add(Btn("卸载…", delegate { app.Uninstall(); }));
            sp.Children.Add(row2);
            var updateButton = new Button { HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(10,4,10,4) };
            app.AttachUpdateButton(updateButton);
            sp.Children.Add(updateButton);
            MaxHeight = SystemParameters.WorkArea.Height - 16;
            Content = new ScrollViewer { Content = sp, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            Refresh();
        }

        ComboBox AnimBox(StackPanel sp, string label, bool loop)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(22, 0, 0, 4) };
            row.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Width = 44 });
            var b = new ComboBox { Width = 140 };
            foreach (var t in Config.AnimationTitles) b.Items.Add(new ComboBoxItem { Content = t });
            b.Tag = loop;
            b.SelectionChanged += delegate
            {
                if (loading || b.SelectedIndex < 0) return;
                app.ChooseAnimation(Config.AnimationKeys[b.SelectedIndex], loop);
            };
            row.Children.Add(b);
            sp.Children.Add(row);
            return b;
        }

        static TextBlock Header(string t) { return new TextBlock { Text = t, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 6, 0, 0) }; }
        static Button Btn(string t, RoutedEventHandler h)
        {
            var b = new Button { Content = t, Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 8, 6) };
            b.Click += h; return b;
        }
        Slider MakeSlider(StackPanel sp, string title, double max, out TextBlock val)
        {
            var g = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
            var v = new TextBlock { Width = 44, TextAlignment = TextAlignment.Right };
            DockPanel.SetDock(v, Dock.Right);
            g.Children.Add(v);
            g.Children.Add(new TextBlock { Text = title });
            sp.Children.Add(g);
            var s = new Slider { Minimum = 0, Maximum = max, Margin = new Thickness(0, 4, 0, 8), IsMoveToPointEnabled = true };
            s.ValueChanged += delegate { v.Text = Math.Round(s.Value * 100) + "%"; if (!loading) Changed(); };
            sp.Children.Add(s);
            val = v;
            return s;
        }

        public void Refresh()
        {
            loading = true;
            var c = app.Config;
            introBox.IsChecked = c.PlayIntro; loopBox.IsChecked = c.LoopBackground; staticBox.IsChecked = c.StaticBackground;
            foreach (var b in new[] { introAnimBox, loopAnimBox })
                for (int i = 0; i < Config.AnimationKeys.Length; i++)
                {
                    bool ok = Config.Available(Config.AnimationKeys[i], (bool)b.Tag);
                    var ci = (ComboBoxItem)b.Items[i];
                    ci.IsEnabled = ok; ci.Content = Config.AnimationTitles[i] + (ok ? "" : "（没有素材）");
                }
            introAnimBox.SelectedIndex = Array.IndexOf(Config.AnimationKeys, c.EffectiveAnimation);
            loopAnimBox.SelectedIndex = Array.IndexOf(Config.AnimationKeys, c.EffectiveLoopAnimation);
            alphaSlider.Value = c.ResidualAlpha; volSlider.Value = c.IntroVolume;
            if (gpuBox != null) gpuBox.SelectedIndex = GpuPref.Current();
            alphaVal.Text = Math.Round(c.ResidualAlpha * 100) + "%"; volVal.Text = Math.Round(c.IntroVolume * 100) + "%";
            loading = false;
        }

        void Changed()
        {
            if (loading) return;
            app.Update(delegate (Config c)
            {
                c.PlayIntro = introBox.IsChecked == true; c.LoopBackground = loopBox.IsChecked == true;
                c.StaticBackground = staticBox.IsChecked == true;
                c.ResidualAlpha = alphaSlider.Value; c.IntroVolume = volSlider.Value;
            }, this);
        }
    }

    // ───────────────────────── 主程序 ─────────────────────────

    public class App : Application
    {
        public static string AssetsDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "assets");
        public Config Config;
        Show show;
        WF.NotifyIcon tray;
        WF.ToolStripMenuItem introItem, loopItem, staticItem, loopNowItem, pauseItem, gpuItem, introToggle, loopToggle;
        readonly List<WF.ToolStripMenuItem> animItems = new List<WF.ToolStripMenuItem>();
        WF.ToolStripLabel alphaLabel, volLabel;
        WF.TrackBar alphaBar, volBar;
        SettingsWindow settings;
        BootAnimationUpdate.UpdateController updater;
        public void AttachUpdateButton(Button button)
        {
            if (updater != null) updater.Attach(button);
            else button.Content = "v" + AppInfo.Version + "   ·   检查更新";
        }
        readonly HashSet<uint> seenPids = new HashSet<uint>();
        DispatcherTimer watch;
        readonly string[] args;
        bool testMode;
        bool menuLoading;

        public App(string[] args) { this.args = args; ShutdownMode = ShutdownMode.OnExplicitShutdown; }

        string Arg(string name)
        {
            int i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        }
        bool Has(string name) { return Array.IndexOf(args, name) >= 0; }
        double ArgD(string name, double def)
        {
            double v; var s = Arg(name);
            return s != null && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : def;
        }

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            Show.ForceLegacyLoop = Has("--legacy-loop");
            Config = Config.Load();
            LoadFont();
            Finder.TestTitle = Arg("--target-title");
            testMode = Finder.TestTitle != null || Has("--bench"); // --bench：对着真正的目标程序跑一遍测试流程（测性能用），不找记事本
            Dev.LoopCutSec = ArgD("--loop-cut", Dev.LoopCutSec);
            Dev.StallTestSec = ArgD("--stall-test", Dev.StallTestSec);
            Dev.RecycleEvery = (int)ArgD("--recycle-every", Dev.RecycleEvery);
            Dev.StandbyFailEvery = (int)ArgD("--standby-fail-test", Dev.StandbyFailEvery);
            Dev.HeartbeatSec = ArgD("--heartbeat", Dev.HeartbeatSec);
            Dev.PerfSec = ArgD("--perf-log", Dev.PerfSec);
            var om = Arg("--overlay-mode");
            if (om == "perpixel" || om == "hosted" || om == "opaque") Dev.OverlayMode = om;
            Log.W("启动 " + string.Join(" ", args) + "  版本 " + AppInfo.Version + "  程序目录 " + AppDomain.CurrentDomain.BaseDirectory + "  缩放模式 " + Program.DpiMode
                + "  显卡渲染等级 " + (RenderCapability.Tier >> 16) + "  浮层 " + Dev.OverlayMode);
            if (Dev.PerfSec > 0)
            {
                Perf.Sample();
                var perf = new DispatcherTimer { Interval = TimeSpan.FromSeconds(Dev.PerfSec) };
                perf.Tick += delegate { Log.W("性能：" + Perf.Sample()); };
                perf.Start();
            }

            if (Arg("--render-subtitle") != null) { RenderSubtitleTest(); return; }
#if UPDATE_CI
            if (Arg("--update-selftest") != null) { UpdateSelfTest(Arg("--update-selftest")); return; }
#endif

            SetupTray();
            if (Has("--settings")) OpenSettings();

            // 开机时 ChatGPT 已经开着：不补播
            var t0 = Finder.Find();
            if (t0.Valid && !testMode) seenPids.Add(t0.Pid);
            string resumeTarget = Arg("--resume-target");
            if (!testMode && Has("--resume-loop") && resumeTarget != null)
            {
                string[] parts = resumeTarget.Split(':');
                long handle; uint want, actual;
                t0 = new Target();
                if (parts.Length == 2 && uint.TryParse(parts[0], out want) && long.TryParse(parts[1], out handle)
                    && (IntPtr.Size == 8 || (handle >= int.MinValue && handle <= int.MaxValue)))
                {
                    var h = new IntPtr(handle);
                    if (Native.IsWindow(h) && Native.GetWindowThreadProcessId(h, out actual) != 0 && actual == want)
                    { t0 = new Target { Hwnd = h, Pid = want }; seenPids.Add(want); }
                }
            }
            if (t0.Valid && !testMode && Has("--resume-loop")) { Start(t0, false); if (show != null && Has("--paused")) show.StartPaused = true; } // 切换显卡重启前正在放：接着放循环背景

            watch = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
            watch.Tick += delegate { Watch(); };
            watch.Start();

            if (testMode) RunTest();
            else
            {
                updater.Start(Arg("--updated-to"));
                var promote = new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
                promote.Tick += delegate { promote.Stop(); PromoteTrayIcon(); };
                promote.Start();
            }
        }

        void LoadFont()
        {
            try
            {
                if (File.Exists(Path.Combine(AssetsDir, "LibreBodoni-Italic.ttf")))
                    SubtitleElement.Font = new FontFamily(new Uri(AssetsDir.TrimEnd('\\') + "\\"), "./#Libre Bodoni");
            }
            catch (Exception ex) { Log.W("字体载入失败，用 Georgia：" + ex.Message); }
        }

        // 每 0.4 秒看一眼：ChatGPT 有没有新开（新的进程号 = 新启动）
        void Watch()
        {
            var t = Finder.Find();
            if (!t.Valid || seenPids.Contains(t.Pid)) return;
            seenPids.Add(t.Pid);
            if (testMode) return;
            Config = Config.Load();
            Log.W("检测到 ChatGPT 启动 pid=" + t.Pid + "，开屏=" + Config.PlayIntro + " 循环背景=" + Config.LoopBackground);
            if (!Config.PlayIntro && !Show.KeepsBackground(Config)) return; // 只开了静态背景也算要背景
            Start(t, Config.PlayIntro);
        }

        void Start(Target t, bool withIntro)
        {
            if (show != null) show.Teardown();
            Show s = null;
            s = new Show(t, Config, withIntro, delegate { if (show == s) show = null; RefreshMenu(); });
            show = s;
            RefreshMenu();
        }

        bool StartOnCurrent(bool withIntro)
        {
            var t = Finder.Find();
            if (!t.Valid)
            {
                if (tray != null) BootAnimationUpdate.UpdateController.ShowTip(tray, 3000, "GPT 开机动画", "没找到 ChatGPT 窗口，先把 ChatGPT 打开吧。", WF.ToolTipIcon.Info);
                return false;
            }
            seenPids.Add(t.Pid);
            Start(t, withIntro);
            return true;
        }

        public void PreviewIntro() { StartOnCurrent(true); }
        public void PreviewLoop() { StartOnCurrent(false); }
        public void StopShow() { if (show != null) show.Finish(true); }
        public void ToggleLoopNow() { if (show != null && show.Playing) show.Finish(true); else PreviewLoop(); }
        public void OpenConfig() { Config.Save(); try { Process.Start("notepad.exe", "\"" + Config.FilePath + "\""); } catch { } }

        public void Update(Action<Config> change, object from)
        {
            change(Config);
            Config.Save();
            if (show != null) { show.Apply(Config); show.SwitchLoop(Config.IsSwordLoop); } // 换循环样式：正在放就马上叠化过去
            if (from != settings && settings != null) settings.Refresh();
            if (from != tray) RefreshMenu();
        }

        public void OpenSettings()
        {
            Config = Config.Load();
            if (settings == null)
            {
                settings = new SettingsWindow(this);
                settings.Closed += delegate { settings = null; };
            }
            settings.Refresh();
            settings.Show();
            if (settings.WindowState == WindowState.Minimized) settings.WindowState = WindowState.Normal;
            settings.Activate();
        }

        public void Uninstall()
        {
            if (updater != null && updater.BlockChange()) return;
            var r = MessageBox.Show("会删除这个小程序、开机自启、设置和日志。ChatGPT 本身没有被改过，卸载后就是原装的样子。",
                "卸载 GPT 开机动画？", MessageBoxButton.OKCancel, MessageBoxImage.Question);
            if (r != MessageBoxResult.OK) return;
            if (show != null) show.Teardown();
            string script = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "uninstall.ps1");
            if (File.Exists(script))
            {
                Process.Start(new ProcessStartInfo("powershell.exe",
                    "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"" + script + "\" -Quiet")
                { UseShellExecute = false, CreateNoWindow = true });
            }
            Quit();
        }

        /// 换渲染显卡：显卡是程序启动时定下的，所以写好设置后重启小程序。正在放的循环背景重启后接着放
        public void SetGpu(int pref)
        {
            if (updater != null && updater.BlockChange()) return;
            if (pref == GpuPref.Current()) return;
            var r = MessageBox.Show("改成「" + GpuPref.Name(pref) + "」需要重启这个小程序（一两秒），正在放的循环背景会接着放。\n\n"
                + "哪个更省电、更流畅因电脑而异：换完可以在任务管理器里看看 CPU 占用，不合适再换回来。",
                "切换渲染显卡", MessageBoxButton.OKCancel, MessageBoxImage.Question);
            if (r != MessageBoxResult.OK) { if (settings != null) settings.Refresh(); return; }
            if (!GpuPref.Set(pref)) { MessageBox.Show("没改成，详情见日志。", "切换渲染显卡"); return; }
            bool resume = show != null && show.Playing;
            string a = "--restart-after " + Process.GetCurrentProcess().Id + (resume ? " --resume-loop" + (show.Paused ? " --paused" : "") : "") + (settings != null && settings.IsVisible ? " --settings" : "");
            try
            {
                Process.Start(new ProcessStartInfo(Process.GetCurrentProcess().MainModule.FileName, a) { UseShellExecute = false });
            }
            catch (Exception ex) { Log.W("重启失败：" + ex.Message); MessageBox.Show("设置已保存，下次启动生效。", "切换渲染显卡"); return; }
            Log.W("为切换渲染显卡重启 " + a);
            if (show != null) show.Teardown();
            Quit();
        }

        void Quit()
        {
            if (updater != null && updater.BlockChange()) return;
            if (updater != null) updater.Dispose();
            if (tray != null) { tray.Visible = false; tray.Dispose(); }
            Shutdown();
        }

        void SetupTray()
        {
            // 编译时将icon作为exe的图标，运行时托盘图标和菜单直接读取自身的icon加载
            tray = new WF.NotifyIcon { Icon = SD.Icon.ExtractAssociatedIcon(WF.Application.ExecutablePath), Text = "GPT 开机动画", Visible = true };
            var m = new WF.ContextMenuStrip();
            m.Items.Add(new WF.ToolStripLabel("打开 ChatGPT 时") { Enabled = false });
            // 开屏、循环各一个右侧子菜单：第一项是开关，下面选用哪套动画（开屏换了下次打开生效，循环换了马上叠化）
            introItem = ChoiceItem("播放开屏动画", false, out introToggle, delegate { Update(delegate (Config c) { c.PlayIntro = !c.PlayIntro; }, null); });
            loopItem = ChoiceItem("保留循环背景", true, out loopToggle, delegate { Update(delegate (Config c) { c.LoopBackground = !c.LoopBackground; }, null); });
            staticItem = new WF.ToolStripMenuItem("背景停在开屏最后一帧");
            staticItem.Click += delegate { Update(delegate (Config c) { c.StaticBackground = !c.StaticBackground; }, null); };
            m.Items.Add(introItem); m.Items.Add(loopItem); m.Items.Add(staticItem);
            m.Items.Add(new WF.ToolStripSeparator());

            alphaLabel = new WF.ToolStripLabel("背景不透明度");
            alphaBar = MakeBar(80);
            alphaBar.ValueChanged += delegate
            {
                alphaLabel.Text = "背景不透明度  " + alphaBar.Value + "%";
                if (!menuLoading) Update(delegate (Config c) { c.ResidualAlpha = alphaBar.Value / 100.0; }, tray);
            };
            volLabel = new WF.ToolStripLabel("开屏音量");
            volBar = MakeBar(100);
            volBar.ValueChanged += delegate
            {
                volLabel.Text = "开屏音量  " + volBar.Value + "%";
                if (!menuLoading) Update(delegate (Config c) { c.IntroVolume = volBar.Value / 100.0; }, tray);
            };
            m.Items.Add(alphaLabel); m.Items.Add(new WF.ToolStripControlHost(alphaBar));
            m.Items.Add(volLabel); m.Items.Add(new WF.ToolStripControlHost(volBar));
            m.Items.Add(new WF.ToolStripSeparator());

            m.Items.Add(new WF.ToolStripLabel("现在，在 ChatGPT 窗口上") { Enabled = false });
            m.Items.Add("播放一次开屏动画", null, delegate { PreviewIntro(); });
            // 一个键开关：开着背景时是「关掉循环背景」，没开时是「开启循环背景」（文字在 RefreshMenu 里换）
            loopNowItem = new WF.ToolStripMenuItem("开启循环背景");
            loopNowItem.Click += delegate { ToggleLoopNow(); };
            m.Items.Add(loopNowItem);
            pauseItem = new WF.ToolStripMenuItem("暂停循环背景");
            pauseItem.Click += delegate { if (show != null) show.SetPaused(!show.Paused); };
            m.Items.Add(pauseItem);
            m.Items.Add(new WF.ToolStripSeparator());
            if (GpuPref.HasChoice())
            {
                gpuItem = new WF.ToolStripMenuItem("渲染显卡");
                for (int i = 0; i < GpuPref.Names.Length; i++)
                {
                    int pref = i;
                    gpuItem.DropDownItems.Add(new WF.ToolStripMenuItem(GpuPref.Names[i], null, delegate { SetGpu(pref); }));
                }
                gpuItem.DropDownOpening += delegate
                {
                    int cur = GpuPref.Current();
                    for (int i = 0; i < gpuItem.DropDownItems.Count; i++) ((WF.ToolStripMenuItem)gpuItem.DropDownItems[i]).Checked = i == cur;
                };
                m.Items.Add(gpuItem);
            }
            m.Items.Add("设置窗口…", null, delegate { OpenSettings(); });
            m.Items.Add("打开设置文件…", null, delegate { OpenConfig(); });
            m.Items.Add("卸载 GPT 开机动画…", null, delegate { Uninstall(); });
            m.Items.Add(new WF.ToolStripSeparator());
            updater = MakeUpdater();
            updater.AddMenuItems(m.Items);
            m.Opening += delegate { Config = Config.Load(); RefreshMenu(); updater.Refresh(); };
            tray.ContextMenuStrip = m;
            tray.MouseClick += delegate (object s, WF.MouseEventArgs ev) { if (ev.Button == WF.MouseButtons.Left) OpenSettings(); };
            RefreshMenu();
        }

        WF.ToolStripMenuItem ChoiceItem(string title, bool loop, out WF.ToolStripMenuItem toggle, EventHandler onToggle)
        {
            var parent = new WF.ToolStripMenuItem(title);
            toggle = new WF.ToolStripMenuItem(title);
            toggle.Click += onToggle;
            parent.DropDownItems.Add(toggle);
            parent.DropDownItems.Add(new WF.ToolStripSeparator());
            for (int i = 0; i < Config.AnimationKeys.Length; i++)
            {
                string key = Config.AnimationKeys[i];
                var it = new WF.ToolStripMenuItem(Config.AnimationTitles[i]) { Tag = (loop ? "loop:" : "intro:") + key };
                it.Click += delegate { ChooseAnimation(key, loop); };
                parent.DropDownItems.Add(it); animItems.Add(it);
            }
            return parent;
        }

        /// 选动画：开屏的只存起来（下次打开 ChatGPT 用）；循环的存起来并且正在放就马上叠化过去
        public void ChooseAnimation(string key, bool loop)
        {
            Update(delegate (Config c) { if (loop) c.LoopAnimation = key; else c.Animation = key; }, null);
            Log.W((loop ? "循环背景" : "开屏动画") + "选了 " + key);
        }

        static string Short(string k) { var t = Config.AnimationTitle(k); return t.Length > 2 ? t.Substring(2) : t; }

        BootAnimationUpdate.UpdateController MakeUpdater()
        {
            var o = new BootAnimationUpdate.UpdateOptions
            {
                AppName = "GPTBootAnimation", DisplayName = "GPT 开机动画", TagPrefix = "gpt-v", Version = AppInfo.Version,
                StateDir = Config.Dir, Log = Log.W
            };
            var u = new BootAnimationUpdate.UpdateController(o, tray,
                delegate { return Config.AutoCheckUpdates; },
                delegate (bool v) { Config.AutoCheckUpdates = v; Config.Save(); },
                // 更新完重启：循环背景正在显示（或开屏正在放、而且设了保留循环背景）就接回来，手动暂停的仍是暂停
                delegate
                {
                    if (show == null || !show.Playing || (show.InIntro && !Show.KeepsBackground(Config))) return "";
                    return "--resume-loop --resume-target " + show.Target.Pid + ":" + show.Target.Hwnd.ToInt64() + (show.Paused ? " --paused" : "");
                },
                delegate { if (show != null) show.Teardown(); Quit(); });
            u.ShowSettings = OpenSettings;
#if UPDATE_CI
            u.FeedFile = Arg("--update-feed");
            u.AutoYes = Has("--update-yes");
#endif
            return u;
        }

        /// 检查更新的自测（不联网）：版本号、发布说明、选版本、zip 越界路径。结果写日志，退出码 0 = 全过
        void UpdateSelfTest(string dir)
        {
            var o = new BootAnimationUpdate.UpdateOptions { AppName = "GPTBootAnimation", DisplayName = "GPT 开机动画", TagPrefix = "gpt-v", Version = AppInfo.Version, StateDir = dir, Log = Log.W };
            var bad = BootAnimationUpdate.UpdateCore.SelfTest(o, dir);
            Log.W(bad.Count == 0 ? "更新自测通过" : "更新自测失败：" + string.Join("；", bad.ToArray()));
            Shutdown(bad.Count == 0 ? 0 : 1);
        }

        static WF.TrackBar MakeBar(int max)
        {
            return new WF.TrackBar { Minimum = 0, Maximum = max, TickStyle = WF.TickStyle.None, Width = 200, AutoSize = false, Height = 28, SmallChange = 1, LargeChange = 5 };
        }

        void RefreshMenu()
        {
            if (tray == null) return;
            menuLoading = true;
            introItem.Text = "播放开屏动画：" + Short(Config.EffectiveAnimation);
            loopItem.Text = "保留循环背景：" + Short(Config.EffectiveLoopAnimation);
            introItem.Checked = introToggle.Checked = Config.PlayIntro;
            loopItem.Checked = loopToggle.Checked = Config.LoopBackground;
            foreach (var it in animItems)
            {
                string r = (string)it.Tag;
                // 素材在不在每次打开菜单重算（运行中补回或移走素材也对得上）
                string k = r.Substring(r.IndexOf(':') + 1); bool lp = r.StartsWith("loop:");
                it.Enabled = Config.Available(k, lp);
                it.Text = Config.AnimationTitle(k) + (it.Enabled ? "" : "（没有素材）");
                it.Checked = r == "intro:" + Config.EffectiveAnimation || r == "loop:" + Config.EffectiveLoopAnimation;
            }
            staticItem.Checked = Config.StaticBackground;
            bool playing = show != null && show.Playing;
            loopNowItem.Text = !playing ? "开启循环背景" : show.InIntro ? "关掉开屏动画" : "关掉循环背景";
            pauseItem.Text = playing && show.Paused ? "继续播放循环背景" : "暂停循环背景";
            pauseItem.Enabled = playing && show.CanPause;
            alphaBar.Value = Math.Max(0, Math.Min(80, (int)Math.Round(Config.ResidualAlpha * 100)));
            volBar.Value = Math.Max(0, Math.Min(100, (int)Math.Round(Config.IntroVolume * 100)));
            alphaLabel.Text = "背景不透明度  " + alphaBar.Value + "%";
            volLabel.Text = "开屏音量  " + volBar.Value + "%";
            menuLoading = false;
        }

        /// Windows 11 默认把新托盘图标收进「^」里。第一次运行时把自己的图标设为常显（用户以后手动藏起来就不再动它）
        void PromoteTrayIcon()
        {
            try
            {
                string exe = Process.GetCurrentProcess().MainModule.FileName;
                using (var root = Registry.CurrentUser.OpenSubKey(@"Control Panel\NotifyIconSettings"))
                {
                    if (root == null) return;
                    foreach (var name in root.GetSubKeyNames())
                    {
                        using (var k = Registry.CurrentUser.OpenSubKey(@"Control Panel\NotifyIconSettings\" + name, true))
                        {
                            if (k == null) continue;
                            var path = k.GetValue("ExecutablePath") as string;
                            if (path == null || !string.Equals(path, exe, StringComparison.OrdinalIgnoreCase)) continue;
                            if (k.GetValue("IsPromoted") == null) { k.SetValue("IsPromoted", 1, RegistryValueKind.DWord); Log.W("托盘图标设为常显"); }
                        }
                    }
                }
            }
            catch (Exception ex) { Log.W("托盘图标常显设置失败：" + ex.Message); }
        }

        // ── 测试 ──
        void RunTest()
        {
            string mode = Arg("--play") ?? "intro";
            double exitAfter = double.Parse(Arg("--exit-after") ?? "30", CultureInfo.InvariantCulture);
            string shotDir = Arg("--shot-dir");
            string shots = Arg("--shot-at");
            string skip = Arg("--test-skip");
            // --anim sword：这次测试用拔剑那套（只改内存里的设置）；--switch-loop-at 秒数：到点换循环样式（测叠化），可以逗号隔开换几次
            string anim = Arg("--anim");
            if (anim != null) { Config.Animation = anim; Config.LoopAnimation = anim; }
            var switches = new List<double>();
            string sw = Arg("--switch-loop-at");
            if (sw != null) foreach (var x in sw.Split(',')) switches.Add(double.Parse(x, CultureInfo.InvariantCulture));
            var startAt = DateTime.Now;
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
            bool started = false, skipped = false;
            var pending = new List<double>();
            if (shots != null) foreach (var s in shots.Split(',')) pending.Add(double.Parse(s, CultureInfo.InvariantCulture));
            DateTime showStart = DateTime.Now;
            timer.Tick += delegate
            {
                if (!started)
                {
                    if (StartOnCurrent(mode != "loop")) { started = true; showStart = DateTime.Now; }
                    else if ((DateTime.Now - startAt).TotalSeconds > 15) { Log.W("测试：找不到目标窗口"); Quit(); }
                    return;
                }
                double el = (DateTime.Now - showStart).TotalSeconds;
                if (skip != null && !skipped && el >= double.Parse(skip, CultureInfo.InvariantCulture) && show != null) { skipped = true; show.SkipIntro(); }
                if (switches.Count > 0 && el >= switches[0])
                {
                    switches.RemoveAt(0);
                    string next = Config.LoopAnimation == "sword" ? "tarot" : "sword";
                    Log.W("测试：切到 " + next);
                    Config.LoopAnimation = next;
                    if (show != null) show.SwitchLoop(Config.IsSwordLoop);
                }
                for (int i = pending.Count - 1; i >= 0; i--)
                    if (el >= pending[i] && show != null && shotDir != null)
                    {
                        double at = pending[i]; pending.RemoveAt(i);
                        try
                        {
                            Directory.CreateDirectory(shotDir);
                            show.Snapshot(Path.Combine(shotDir, "shot_" + at.ToString("00.0", CultureInfo.InvariantCulture) + ".png"));
                        }
                        catch (Exception ex) { Log.W("截图失败：" + ex.Message); }
                    }
                if (el >= exitAfter) { timer.Stop(); if (show != null) show.Teardown(); Log.W("测试结束"); Quit(); }
            };
            timer.Start();
        }

        /// 离屏渲染字幕到图片（不需要显示器），测字体、大小、描边
        void RenderSubtitleTest()
        {
            try
            {
                string bg = Arg("--render-subtitle");
                string outPath = args[Array.IndexOf(args, "--render-subtitle") + 2];
                int idx = args.Length > Array.IndexOf(args, "--render-subtitle") + 3 ? int.Parse(args[Array.IndexOf(args, "--render-subtitle") + 3]) : 1;
                var img = new BitmapImage(new Uri(Path.GetFullPath(bg)));
                int W = img.PixelWidth, H = img.PixelHeight;
                var g = new Grid { Width = W, Height = H };
                g.Children.Add(new Image { Source = img, Stretch = Stretch.Fill });
                var s = new SubtitleElement { WidthRatio = Config.SubtitleWidthRatio, Opacity = 1 };
                s.RefText = Config.Subtitles[0].Text;
                s.SetText(Config.Subtitles[Math.Max(0, Math.Min(Config.Subtitles.Count - 1, idx - 1))].Text);
                g.Children.Add(s);
                g.Measure(new Size(W, H)); g.Arrange(new Rect(0, 0, W, H)); g.UpdateLayout();
                var rtb = new RenderTargetBitmap(W, H, 96, 96, PixelFormats.Pbgra32);
                rtb.Render(g);
                var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(rtb));
                using (var f = File.Create(outPath)) enc.Save(f);
                Log.W("字幕渲染到 " + outPath + "  字体=" + SubtitleElement.Font.Source);
            }
            catch (Exception ex) { Log.W("字幕渲染失败：" + ex); }
            Shutdown();
        }
    }

    public static class Program
    {
        public static string DpiMode = "";
        [STAThread]
        public static int Main(string[] args)
        {
            // 缩放模式必须在最前面、在任何 WPF 类型被碰到之前定下来：
            // 系统准备一个函数时会先把它用到的类型都加载好，WPF 一加载就把进程定成「只认登录时缩放」，之后再设就被拒了。
            // 所以这里只做这一件事，其余的放到单独的 Run 里
            DpiMode = Native.UseDpiAwareness();
            return Run(args);
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static int Run(string[] args)
        {
            if (args.Length == 1 && (args[0] == "--apply-update" || args[0] == "--recover-update"))
                return BootAnimationUpdate.UpdateWorker.Run("GPTBootAnimation", args[0] == "--apply-update");
            GpuPref.Ensure();   // 要在 WPF 建立显卡渲染之前设好
            bool test = Array.IndexOf(args, "--target-title") >= 0 || Array.IndexOf(args, "--render-subtitle") >= 0 || Array.IndexOf(args, "--bench") >= 0;
#if UPDATE_CI
            test = test || Array.IndexOf(args, "--update-selftest") >= 0;
#endif
            Mutex mutex = null;
            EventWaitHandle showEvent = null;
            int ri = Array.IndexOf(args, "--restart-after");
            if (ri >= 0 && ri + 1 < args.Length)
            {
                // 切换渲染显卡后的重启：等旧的那个完全退出（单实例锁放掉）再往下走
                int oldPid;
                if (int.TryParse(args[ri + 1], out oldPid))
                    try { using (var old = Process.GetProcessById(oldPid)) old.WaitForExit(8000); } catch { }
            }
            if (!test)
            {
                bool created;
                mutex = new Mutex(true, @"Local\io.github.celestewynne0506-pixel.gpt-boot-animation", out created);
                showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\io.github.celestewynne0506-pixel.gpt-boot-animation.show");
                if (!created)
                {
                    // 已经在运行：再打开一次 = 弹出设置窗口
                    showEvent.Set();
                    return 0;
                }
            }
            AppDomain.CurrentDomain.UnhandledException += delegate (object s, UnhandledExceptionEventArgs e) { Log.W("崩溃：" + e.ExceptionObject); };
            var app = new App(args);
            app.DispatcherUnhandledException += delegate (object s, DispatcherUnhandledExceptionEventArgs e) { Log.W("出错：" + e.Exception); e.Handled = true; };
            if (showEvent != null)
            {
                var ev = showEvent;
                var th = new Thread(delegate ()
                {
                    while (true) { ev.WaitOne(); app.Dispatcher.BeginInvoke(new Action(delegate { app.OpenSettings(); })); }
                }) { IsBackground = true };
                th.Start();
            }
            int code = app.Run();
            GC.KeepAlive(mutex);
            return code;
        }
    }
}
