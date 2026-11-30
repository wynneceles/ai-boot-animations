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
        void Apply(Config value);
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
                return !String.IsNullOrEmpty(CoreWebView2Environment.GetAvailableBrowserVersionString());
            }
            catch (Exception ex)
            {
                Log.W("WebView2 Runtime unavailable, using WPF: " + ex.Message);
                return false;
            }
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
            done = onDone;
            window = new VideoWindow { FormBorderStyle = FormBorderStyle.None, ShowInTaskbar = false,
                                       StartPosition = FormStartPosition.Manual,
                                       Text = typeof(WebView2Show).Namespace + " WebView2" };
            var hwnd = window.Handle;
            Native.SetLong(hwnd, Native.GWLP_HWNDPARENT, target.Hwnd.ToInt64());
            Native.SetLayeredWindowAttributes(hwnd, 0, 255, 2);
            ClickThrough(!intro);
            if (intro)
                cover = new BlackCover { BackColor = Color.Black, FormBorderStyle = FormBorderStyle.None,
                                         ShowInTaskbar = false, StartPosition = FormStartPosition.Manual };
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
                    if (e.Uri != page)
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
                    Recover(ex.Message);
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
            var msg = e.TryGetWebMessageAsString();
            switch (msg)
            {
            case "ready":
                ready = true;
                string loopFile = Path.Combine(App.AssetsDir, "loop.mp4");
                if (!File.Exists(loopFile))
                    loopFile = Path.Combine(App.AssetsDir, "loop-x2.mp4");
                Send(new { command = "start", withIntro = intro, config = config,
                           intro = new Uri(Path.Combine(App.AssetsDir, "intro.mp4")).AbsoluteUri,
                           loop = new Uri(loopFile).AbsoluteUri, paused = paused, suspended = hidden });
                break;
            case "revealed":
                intro = false;
                ClickThrough(true);
                break;
            case "intro":
            case "loop":
                RemoveCover();
                gotFrame = true;
                Log.W(msg == "intro" ? "WebView2 开屏首帧" : "WebView2 循环首帧（单视频循环）");
                break;
            case "finished":
                dispatcher.BeginInvoke(new Action(Teardown));
                break;
            default:
                if (msg.StartsWith("error "))
                    Recover(msg);
                else
                    Log.W(msg);
                break;
            }
        }
        void Recover(string reason)
        {
            if (closed || recovering)
                return;
            recovering = true;
            Log.W("WebView2 播放异常：" + reason);
            dispatcher.BeginInvoke(new Action(delegate {
                if (closed)
                    return;
                if (ending || ++failures > 2 || !config.LoopBackground)
                {
                    Teardown();
                    return;
                }
                RemoveCover();
                Release();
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
        }
        public void Apply(Config value)
        {
            config = value;
            Send(new { command = "config", config = value });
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
                    g.CopyFromScreen(b.Location, Point.Empty, b.Size,
                                     CopyPixelOperation.SourceCopy | CopyPixelOperation.CaptureBlt);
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
            Release();
            window.Close();
            window.Dispose();
            if (done != null)
                done();
        }
    }
}
