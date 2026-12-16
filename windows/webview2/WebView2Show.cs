// WebView2 实验播放器（Antigravity / Codex 可选后端，用 -WebView2 编译、--overlay-mode webview2 启动）
//
// Copyright (C) 2026 shadowdrop122
// 本程序以 GNU GPL v3 发布，见仓库根目录 LICENSE。
// This program is free software under the GNU General Public License v3.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;

#if CODEX
namespace GPTBootAnimation
#else
namespace AntigravityBootAnimation
#endif
{
    public interface IPlayback
    {
        bool Playing { get; }
        bool InIntro { get; }
        bool CanPause { get; }
        bool Paused { get; }
        bool StartPaused { get; set; }
        void Apply(Config value);
#if CODEX
        void SwitchLoop(bool toSword);
#endif
        void SkipIntro();
        void SetPaused(bool value);
        void Finish(bool fast);
        void Snapshot(string path);
        void Teardown();
    }

    sealed class VideoWindow : Form
    {
        protected override bool ShowWithoutActivation
        {
            get {
                return true;
            }
        }
        protected override CreateParams CreateParams
        {
            get {
                var p = base.CreateParams;
                p.ExStyle |= 0x200000 | 0x80000 | 0x80 |
                             0x8000000; // no redirection bitmap, layered, tool window, no activate
                return p;
            }
        }
        protected override void OnPaintBackground(PaintEventArgs e) {}
        protected override void OnPaint(PaintEventArgs e) {}
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x21)
            {
                m.Result = new IntPtr(3);
                return;
            } // MA_NOACTIVATE
            base.WndProc(ref m);
        }
    }

    internal sealed class WebView2Show : IPlayback
    {
        // Cover the host's loading logo while the controller prepares the first actual frame.
        sealed class BlackCover : Form
        {
            protected override bool ShowWithoutActivation
            {
                get {
                    return true;
                }
            }
            protected override CreateParams CreateParams
            {
                get {
                    var p = base.CreateParams;
                    p.ExStyle |= 0x80 | 0x8000000;
                    return p;
                }
            }
        }
        [DllImport("scene")]
        static extern int create_scene(IntPtr hwnd, out IntPtr scene, out IntPtr visual);
        [DllImport("scene")]
        static extern int commit(IntPtr scene);
        [DllImport("scene")]
        static extern void destroy_scene(IntPtr scene);
        [DllImport("user32")]
        static extern uint GetDpiForWindow(IntPtr hwnd);
        static readonly string folder = AppDomain.CurrentDomain.BaseDirectory;
        static readonly JavaScriptSerializer json = new JavaScriptSerializer();
        static Task<CoreWebView2Environment> environment;
        public static bool RuntimeAvailable()
        {
            try
            {
                if (!String.IsNullOrEmpty(CoreWebView2Environment.GetAvailableBrowserVersionString()))
                    return true;
                Log.W("WebView2 Runtime not installed, using WPF");
            }
            catch (WebView2RuntimeNotFoundException)
            {
                Log.W("WebView2 Runtime not installed, using WPF");
            }
            catch (Exception ex)
            {
                Log.W("WebView2 Runtime check failed, using WPF: " + ex.GetType().Name + " " + ex.Message);
            }
            return false;
        }
        static void WarmUp()
        {
            if (environment != null && !environment.IsFaulted)
                return;

            var options = new CoreWebView2EnvironmentOptions("--autoplay-policy=no-user-gesture-required");
            var profile =
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                             typeof(WebView2Show).Namespace, "WebView2");
            environment = CoreWebView2Environment.CreateAsync(null, profile, options);
        }

        public readonly Target Target;
        readonly Action done;
        readonly VideoWindow window;
        BlackCover cover;
        readonly Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
        readonly DispatcherTimer timer;
        readonly Stopwatch time = Stopwatch.StartNew();
        readonly List<IntPtr> hooks = new List<IntPtr>();
        readonly Native.WinEventProc moved;
        CoreWebView2CompositionController controller;
        CoreWebView2 web;
        IntPtr scene;
        Config config;
        bool closed, ending, intro, paused, hidden, ready, gotFrame, recovering;
        long deadline = 16000;
        bool queuedMove;
        int failures;
        int generation;
        bool everGotFrame;
        readonly bool startedWithIntro;
        long nextBeat;
        uint lastDpi;
#if CODEX
        // 开屏一开场就定了用哪套，中途换只影响下次；循环可以中途换
        readonly bool introSword;
        bool loopSword;
#endif

        /// 切换显卡重启前是手动暂停：出了第一帧后恢复成手动暂停
        public bool StartPaused { get; set; }
        /// WebView2 起不来（缺 scene.dll、运行时坏了等）时，交回原来的 WPF 播放器接着放；参数：这次是否带开屏、出帧后是否恢复手动暂停
        public Action<bool, bool> FallBack;

        public bool Playing
        {
            get {
                return !closed && !ending;
            }
        }
        public bool InIntro
        {
            get {
                return Playing && intro;
            }
        }
        public bool CanPause
        {
            get {
                return Playing && !intro;
            }
        }
        public bool Paused
        {
            get {
                return paused;
            }
        }

        public WebView2Show(Target target, Config settings, bool withIntro, Action onDone)
        {
            Target = target;
            config = settings;
            intro = withIntro;
            startedWithIntro = withIntro;
#if CODEX
            introSword = settings.IsSword;
            loopSword = settings.IsSwordLoop;
#endif
            done = onDone;
            window = new VideoWindow { FormBorderStyle = FormBorderStyle.None, ShowInTaskbar = false,
                                       StartPosition = FormStartPosition.Manual,
                                       Text = typeof(WebView2Show).Namespace + " WebView2" };
            var hwnd = window.Handle;
            Native.SetLong(hwnd, Native.GWLP_HWNDPARENT, target.Hwnd.ToInt64());
            Native.SetLayeredWindowAttributes(hwnd, 0, 255, 2);
            ClickThrough(!intro);
            if (intro)
                cover = NewCover();
            window.MouseUp += delegate(object sender, MouseEventArgs e)
            {
                double scale = GetDpiForWindow(hwnd) / 96.0;
                double right = (window.ClientSize.Width - e.X) / scale, y = e.Y / scale;
                if (e.Button == MouseButtons.Left && right >= 18 && right <= 90 && y >= 44 && y <= 72)
                    SkipIntro();
            };
            moved = delegate(IntPtr hook, uint ev, IntPtr h, int obj, int child, uint thread, uint stamp)
            {
                if (h != target.Hwnd || obj != 0 || child != 0 || queuedMove || closed)
                    return;
                queuedMove = true;
                dispatcher.BeginInvoke(DispatcherPriority.Send, new Action(delegate {
                                           queuedMove = false;
                                           if (!closed)
                                               Follow();
                                       }));
            };
            foreach (var ev in new uint[] { 0x800B, 0x8002, 0x8003, 0x16, 0x17, 0x8017, 0x8018 })
            {
                var hook = Native.SetWinEventHook(ev, ev, IntPtr.Zero, moved, target.Pid, 0, 0);
                if (hook != IntPtr.Zero)
                    hooks.Add(hook);
            }
            timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
            timer.Tick += delegate
            {
                Tick();
            };
            dispatcher.BeginInvoke(new Action(delegate {
                if (!closed)
                    Follow();
            }));
            timer.Start();
            dispatcher.BeginInvoke(new Action(Initialize));
        }

        async void Initialize()
        {
            if (closed)
                return;
            int attempt = ++generation;
            try
            {
                WarmUp();
                var env = await environment;
                if (closed || attempt != generation)
                    return;
                var next = await env.CreateCoreWebView2CompositionControllerAsync(window.Handle);
                if (closed || attempt != generation)
                {
                    next.Close();
                    return;
                }
                controller = next;
                IntPtr visual;
                Marshal.ThrowExceptionForHR(create_scene(window.Handle, out scene, out visual));
                try
                {
                    controller.RootVisualTarget = Marshal.GetObjectForIUnknown(visual);
                }
                finally
                {
                    Marshal.Release(visual);
                }
                controller.DefaultBackgroundColor = Color.FromArgb(0, 0, 0, 0);
                controller.Bounds = window.ClientRectangle;
                controller.IsVisible = !hidden;
                Marshal.ThrowExceptionForHR(commit(scene));
                web = controller.CoreWebView2;
                web.Settings.AreDefaultContextMenusEnabled = false;
                web.Settings.AreDevToolsEnabled = false;
                web.Settings.AreBrowserAcceleratorKeysEnabled = false;
                var page = new Uri(Path.Combine(folder, "playback.html")).AbsoluteUri;
                web.NavigationStarting += delegate(object s, CoreWebView2NavigationStartingEventArgs e)
                {
                    if (!IsPage(e.Uri))
                        e.Cancel = true;
                };
                web.NewWindowRequested += delegate(object s, CoreWebView2NewWindowRequestedEventArgs e)
                {
                    e.Handled = true;
                };
                web.WebMessageReceived += Message;
                web.ProcessFailed += delegate(object s, CoreWebView2ProcessFailedEventArgs e)
                {
                    if (!closed && s == web &&
                        (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited ||
                         e.ProcessFailedKind == CoreWebView2ProcessFailedKind.RenderProcessExited))
                    {
                        if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited)
                            environment = null;
                        Recover(e.ProcessFailedKind.ToString());
                    }
                };
                var media = web.GetDevToolsProtocolEventReceiver("Media.playerPropertiesChanged");
                media.DevToolsProtocolEventReceived +=
                    delegate(object s, CoreWebView2DevToolsProtocolEventReceivedEventArgs e)
                {
                    if (e.ParameterObjectAsJson.Contains("D3D11VideoDecoder"))
                        Log.W("WebView2 硬件解码 D3D11VideoDecoder");
                };
                try
                {
                    await web.CallDevToolsProtocolMethodAsync("Media.enable", "{}");
                }
                catch (Exception)
                {
                }
                if (closed || next != controller)
                    return;
                web.Navigate(page);
                Log.W("WebView2 DirectComposition " + env.BrowserVersionString + "，目标 " + Target.Hwnd);
            }
            catch (Exception ex)
            {
                if (!closed && attempt == generation)
                    Recover(ex.GetType().Name + " " + ex.Message,
                            ex is DllNotFoundException || ex is BadImageFormatException || ex is EntryPointNotFoundException ||
                            ex is FileNotFoundException || ex is WebView2RuntimeNotFoundException);
            }
        }
        void Send(object message)
        {
            if (!ready || closed || web == null)
                return;
            try
            {
                web.PostWebMessageAsJson(json.Serialize(message));
            }
            catch (Exception ex)
            {
                Recover(ex.Message);
            }
        }
        void Message(object sender, CoreWebView2WebMessageReceivedEventArgs e)
        {
            if (closed || sender != web)
                return;
            // 只收自己那个本地页面发来的字符串消息
            if (!IsPage(e.Source))
                return;
            string msg;
            try
            {
                msg = e.TryGetWebMessageAsString();
            }
            catch (ArgumentException)
            {
                return;
            }
            switch (msg)
            {
            case "ready":
                ready = true;
                Send(new { command = "start", withIntro = intro, config = PageConfig(),
                           intro = new Uri(Path.Combine(App.AssetsDir, IntroFile())).AbsoluteUri,
                           loop = LoopUri(), paused = paused, suspended = hidden });
                break;
            case "revealed":
                intro = false;
                ClickThrough(true);
                break;
            case "intro":
            case "loop":
                RemoveCover();
                gotFrame = true;
                everGotFrame = true;
                Log.W(msg == "intro" ? "WebView2 开屏首帧" : "WebView2 循环首帧（单视频循环）");
                if (StartPaused && msg == "loop") { StartPaused = false; SetPaused(true); }
                break;
            case "finished":
                if (recovering)
                    break;
                dispatcher.BeginInvoke(new Action(Teardown));
                break;
            default:
                if (msg == null)
                    break;
                if (msg.StartsWith("beat "))
                    Log.W("WebView2 运行中：" + Clip(msg.Substring(5)) + "，窗口 " + window.Bounds + "，缩放 " + (lastDpi * 100 / 96) + "%");
                else if (msg.StartsWith("error "))
                    Recover(Clip(msg));
                else if (msg.StartsWith("intro-error "))
                {
                    Log.W("WebView2 " + Clip(msg));
                    // 只放开屏、又一帧都没出：页面会直接收尾，这里改成重试 / 退回 WPF
                    if (!everGotFrame && !config.LoopBackground)
                        Recover(Clip(msg));
                }
                else
                    Log.W("WebView2 收到未知消息，已忽略（" + msg.Length + " 字）");
                break;
            }
        }
        string IntroFile()
        {
#if CODEX
            return Config.IntroFileFor(introSword);
#else
            return "intro.mp4";
#endif
        }
        string LoopUri()
        {
            string name = "loop";
#if CODEX
            if (loopSword)
                name = "loop_sword";
#endif
            string file = Path.Combine(App.AssetsDir, name + ".mp4");
            if (!File.Exists(file))
                file = Path.Combine(App.AssetsDir, name + "-x2.mp4");
            return new Uri(file).AbsoluteUri;
        }
        /// 播放页只需要这几项；拔剑开屏有自己的淡出时间和字幕
        object PageConfig()
        {
            double fadeStart = config.FadeStartSeconds, fadeDuration = config.FadeDurationSeconds;
            var subtitles = config.Subtitles;
#if CODEX
            if (introSword)
            {
                fadeStart = config.SwordFadeStartSeconds;
                fadeDuration = config.SwordFadeDurationSeconds;
                subtitles = config.SwordSubtitles;
            }
#endif
            return new { LoopBackground = config.LoopBackground, ResidualAlpha = config.ResidualAlpha,
                         IntroVolume = config.IntroVolume, FadeStartSeconds = fadeStart,
                         FadeDurationSeconds = fadeDuration, ShowSubtitles = config.ShowSubtitles,
                         Subtitles = subtitles, SubtitleWidthRatio = config.SubtitleWidthRatio,
                         SubtitleFadeSeconds = config.SubtitleFadeSeconds };
        }
#if CODEX
        /// 换循环样式：直接换片源（没有 WPF 版那 0.5 秒叠化）
        public void SwitchLoop(bool toSword)
        {
            if (toSword == loopSword)
                return;
            loopSword = toSword;
            Log.W("WebView2 换循环样式 → " + (toSword ? "拔剑" : "塔罗"));
            Send(new { command = "loop", loop = LoopUri() });
        }
#endif
        /// 是不是本程序目录里的 playback.html（按规范化后的地址比，路径里有空格、中文、% 也认得）
        static bool IsPage(string uri)
        {
            try
            {
                var u = new Uri(uri);
                return u.IsFile && String.Equals(Path.GetFullPath(u.LocalPath), Path.GetFullPath(Path.Combine(folder, "playback.html")),
                                                 StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception)
            {
                return false;
            }
        }
        static string Clip(string s) { return s.Length > 200 ? s.Substring(0, 200) + "…" : s; }

        void Recover(string reason)
        {
            Recover(reason, false);
        }
        /// fatal：缺 scene.dll / WebView2 组件这类重试也没用的错
        void Recover(string reason, bool fatal)
        {
            if (closed || recovering)
                return;
            recovering = true;
            Log.W("WebView2 播放异常：" + reason);
            dispatcher.BeginInvoke(new Action(delegate {
                if (closed)
                    return;
                if (!everGotFrame && !ending)
                {
                    // 还一帧都没放出来：致命错误立刻、普通错误第三次，交回 WPF；之前按原来的模式（带不带开屏）重试
                    failures++;
                    if (fatal || failures > 2)
                    {
                        var fb = FallBack;
                        FallBack = null;
                        if (fb != null)
                            Log.W("WebView2 起不来（" + reason + "），改用原来的 WPF 播放器");
                        bool sp = StartPaused || paused;
                        Teardown();
                        if (fb != null)
                            fb(startedWithIntro, sp);
                        return;
                    }
                    // 重试开屏时黑色遮罩留着（没有就补一个），盖住宿主的加载画面
                    if (!startedWithIntro)
                        RemoveCover();
                    else if (cover == null)
                        cover = NewCover();
                    SafeRelease();
                    intro = startedWithIntro;
                    ClickThrough(!intro);
                    gotFrame = false;
                    deadline = time.ElapsedMilliseconds + 16000;
                    recovering = false;
                    Initialize();
                    return;
                }
                if (ending || ++failures > 2 || !config.LoopBackground)
                {
                    Teardown();
                    return;
                }
                RemoveCover();
                SafeRelease();
                intro = false;
                ClickThrough(true);
                gotFrame = false;
                deadline = time.ElapsedMilliseconds + 16000;
                recovering = false;
                Initialize();
            }));
        }
        void ClickThrough(bool active)
        {
            var h = window.Handle;
            long style = Native.GetLong(h, Native.GWL_EXSTYLE);
            Native.SetLong(h, Native.GWL_EXSTYLE, active ? style | 0x20 : style & ~0x20L);
        }
        void EnsureAboveTarget()
        {
            if (closed || hidden)
                return;
            var h = window.Handle;
            bool pinned = (Native.GetLong(Target.Hwnd, Native.GWL_EXSTYLE) & 8) != 0;
            if (pinned != ((Native.GetLong(h, Native.GWL_EXSTYLE) & 8) != 0))
                Native.SetWindowPos(h, new IntPtr(pinned ? -1 : -2), 0, 0, 0, 0, 0x213);
            if (Native.GetWindow(Target.Hwnd, 3) == h)
                return;
            for (var below = Native.GetWindow(Target.Hwnd, 2); below != IntPtr.Zero;
                 below = Native.GetWindow(below, 2))
            {
                if (below != h)
                    continue;
                Native.SetWindowPos(h, Native.GetWindow(Target.Hwnd, 3), 0, 0, 0, 0, 0x213);
                break;
            }
        }
        void Follow()
        {
            if (!Native.IsWindow(Target.Hwnd))
            {
                Teardown();
                return;
            }
            bool hide = !Native.IsWindowVisible(Target.Hwnd) || Native.IsIconic(Target.Hwnd) ||
                        Native.Cloaked(Target.Hwnd);
            if (hidden != hide)
            {
                hidden = hide;
                if (controller != null)
                    controller.IsVisible = !hide;
                if (hide)
                {
                    if (cover != null)
                        cover.Hide();
                    window.Hide();
                }
                else
                    deadline = time.ElapsedMilliseconds + 16000;
                Send(new { command = "suspend", value = hide });
            }
            if (hide)
                return;
            Native.RECT rect;
            if (!Native.Bounds(Target.Hwnd, out rect))
                return;
            var bounds = Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom);
            if (bounds.Width <= 0 || bounds.Height <= 0)
                return;
            uint dpi = GetDpiForWindow(Target.Hwnd);
            if (dpi != lastDpi)
            {
                if (lastDpi != 0)
                    Log.W("WebView2 目标窗口换到缩放 " + (dpi * 100 / 96) + "% 的屏");
                lastDpi = dpi;
            }
            if (window.Bounds != bounds)
                Native.SetWindowPos(window.Handle, IntPtr.Zero, bounds.X, bounds.Y, bounds.Width, bounds.Height,
                                    0x214);
            if (controller != null && controller.Bounds != window.ClientRectangle)
                controller.Bounds = window.ClientRectangle;
            if (!window.Visible)
            {
                window.Show();
                ClickThrough(!intro);
                EnsureAboveTarget();
            }
            if (cover != null)
            {
                if (cover.Bounds != bounds)
                    cover.Bounds = bounds;
                if (!cover.Visible)
                    cover.Show(window);
            }
        }
        void Tick()
        {
            Follow();
            if (closed)
                return;
            if (ending && time.ElapsedMilliseconds > deadline)
            {
                Teardown();
                return;
            }
            if (hidden)
                return;
            if (!gotFrame && !paused && !ending && time.ElapsedMilliseconds > deadline)
            {
                Recover("首帧超时");
                return;
            }
            if (gotFrame && Dev.HeartbeatSec > 0 && time.ElapsedMilliseconds >= nextBeat)
            {
                nextBeat = time.ElapsedMilliseconds + (long)(Dev.HeartbeatSec * 1000);
                Send(new { command = "beat" });
            }
        }
        public void Apply(Config value)
        {
            config = value;
            Send(new { command = "config", config = PageConfig() });
        }
        public void SkipIntro()
        {
            if (!InIntro)
                return;
            if (!config.LoopBackground)
            {
                Finish(true);
                return;
            }
            RemoveCover();
            intro = false;
            ClickThrough(true);
            Send(new { command = "skip" });
        }
        public void SetPaused(bool value)
        {
            if (CanPause)
            {
                paused = value;
                Send(new { command = "pause", value = value });
            }
        }
        public void Finish(bool fast)
        {
            if (!Playing)
                return;
            ending = true;
            ClickThrough(true);
            deadline = time.ElapsedMilliseconds + 2000;
            if (!ready || hidden)
            {
                Teardown();
                return;
            }
            Send(new { command = "finish", seconds = fast ? 0.4 : 1.2 });
        }
        public void Snapshot(string path)
        {
            var b = window.Bounds;
            using (var bmp = new Bitmap(b.Width, b.Height))
            {
                using (var g = Graphics.FromImage(bmp))
                    // CaptureBlt 不能跟 SourceCopy 合起来传给 CopyFromScreen（.NET Framework 会报枚举值无效），只用 SourceCopy
                    g.CopyFromScreen(b.Location, Point.Empty, b.Size, CopyPixelOperation.SourceCopy);
                bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
            }
        }
        void Release()
        {
            ready = false;
            web = null;
            if (controller != null)
            {
                try
                {
                    controller.Close();
                }
                catch (Exception)
                {
                }
                controller = null;
            }
            if (scene != IntPtr.Zero)
            {
                destroy_scene(scene);
                scene = IntPtr.Zero;
            }
        }
        static BlackCover NewCover()
        {
            return new BlackCover { BackColor = Color.Black, FormBorderStyle = FormBorderStyle.None,
                                    ShowInTaskbar = false, StartPosition = FormStartPosition.Manual };
        }
        /// 清理出错也不能卡住恢复 / 收尾流程
        void SafeRelease()
        {
            try
            {
                Release();
            }
            catch (Exception ex)
            {
                Log.W("WebView2 清理出错：" + ex.Message);
                ready = false;
                web = null;
                controller = null;
                scene = IntPtr.Zero;
            }
        }
        void RemoveCover()
        {
            if (cover != null)
            {
                cover.Dispose();
                cover = null;
            }
        }
        public void Teardown()
        {
            if (closed)
                return;
            closed = true;
            timer.Stop();
            foreach (var h in hooks)
                Native.UnhookWinEvent(h);
            RemoveCover();
            SafeRelease();
            window.Close();
            window.Dispose();
            if (done != null)
                done();
        }
    }
}
