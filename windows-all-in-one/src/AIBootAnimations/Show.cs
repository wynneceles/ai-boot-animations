using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using AIBootAnimations.Settings;
using AIBootAnimations.Utils;
using SD = System.Drawing;
using WF = System.Windows.Forms;

namespace AIBootAnimations
{
    public class Show
    {
        enum Phase
        {
            Intro,
            Revealed,
            Ending,
            Done
        }

        Phase phase = Phase.Intro;

        public readonly Target Target;
        Config config;
        readonly Profile profile;
        readonly Perf heartbeatPerf = new Perf();
        ContrastEffect fx;
        readonly Action onDone;

        Window overlay;
        IntPtr overlayH;
        HostForm host;
        HwndSource childSrc;
        IntPtr childH; // Hosted 模式：外壳窗口和里面的 WPF 画面
        Grid grid;
        Grid root;
        int styleFixes;
        MediaElement intro;
        MediaElement loopA;
        MediaElement loopB;
        MediaElement activeLoop;
        // 换播放器时：新的那个真正出帧之前，旧的一直盖在上面（不然机器忙的时候会闪黑）
        MediaElement swapFrom;
        MediaElement swapTo;
        DateTime swapT0;
        bool swapKicked;
        // 重叠交接：loop-x2.mp4 是循环段连放两遍，前后两半画面一模一样。
        // 正在放的播放器走到中点（第二遍开头）时，另一个从头开始放，两个同时放着同样的画面；
        // 新的稳稳走起来后再换到上面、旧的倒回开头待命。谁都放不到文件末尾，也就没有「放完再接」那一下闪。
        public static bool ForceLegacyLoop; // 测试用：--legacy-loop 强制老办法
        bool overlapLoop;
        string loopFile = "loop.mp4";
        MediaElement handFrom;
        MediaElement handTo;
        DateTime handT0;
        double handLead; // 新播放器起步慢多少秒，下次提前这么多开播（自动学）
        int handoffs;

        // ── 循环背景自愈 ──
        // 循环靠「放完 → 换另一个播放器接着放」一环扣一环，任何一环断了（没收到放完通知、新播放器没动起来、
        // 锁屏 / 睡眠 / 显示器休眠后画面冻住）以前都会永远停在一帧。现在每 0.25 秒看一眼进度，卡住就重建播放器。
        readonly Stopwatch clock = Stopwatch.StartNew();
        long nextSampleMs;
        long lastSampleMs;
        long lastMoveMs;
        long lastRecoverMs = -1;
        long nextBeatMs;
        long nextStallTestMs;
        long pendingAt;
        double lastPos = -1;
        int laps;
        int recoveries;
        int failStreak;
        int missedEnds;
        bool verifying;
        string pendingWhy;
        MediaElement retiring;
        long retireT0; // 重建时旧画面先盖着，新播放器动起来再撤
        Dispatcher disp;
        SessionSwitchEventHandler onSession;
        EventHandler onDisplay;
        IntPtr powerNotify;
        int displayState = -1;

        SubtitleElement sub;
        DispatcherTimer tick;
        int currentSub = -1;
        bool introGone;
        bool hidden;
        Native.RECT lastRect;

        // 整窗透明度的渐变
        double alpha;
        double alphaFrom;
        double alphaTo;
        DateTime alphaT0;
        double alphaDur = -1;
        Action alphaThen;
        bool clickThrough;
        // 开屏音量渐变
        double volFrom;
        double volTo;
        DateTime volT0;
        double volDur = -1;

        // ── 静态背景：开屏放完后盖一张开屏最后一帧（assets\<应用>\intro-last.png），循环播放器全部关掉，不再解码 ──
        Image still; // 盖在视频上面的静态图
        Image stillGone; // 正在淡出撤掉的静态图（这时又打开静态背景就把它接回来）
        bool isStatic;
        bool stillLeaving; // stillLeaving：关掉静态背景后，新播放器稳稳动起来之前静态图先盖着
        bool introClosing; // 开屏播放器已经在淡出 / 已经关掉
        bool loopFramed; // 这批循环播放器已经真出过画面（逐像素模式不走 waitFrame，靠它挡住出帧前的自动暂停）
        int staticToken;
        bool stillMissingLogged;

        string Asset(string name)
        { return Path.Combine(profile.AssetsDir, name); }

        void L(string msg)
        { Log.W("[" + profile.AppName + "] " + msg); }

        public Show(Profile p, Target t, Config c, bool withIntro, Action onDone)
        {
            profile = p;
            Target = t;
            config = c;
            this.onDone = onDone;
            disp = Dispatcher.CurrentDispatcher;

            grid = new Grid
            {
                Background = withIntro ? Brushes.Black : Brushes.Transparent,
                ClipToBounds = true
            };
            // 有 loop-x2.mp4（循环段连放两遍）就用「重叠交接」；
            // 用户放了自己的 loop.mp4（比 loop-x2.mp4 新）或只有 loop.mp4，就用老办法，免得换的视频被无视
            string x2 = Asset("loop-x2.mp4");
            string single = Asset("loop.mp4");
            overlapLoop = !ForceLegacyLoop && File.Exists(x2)
                && !(File.Exists(single) && File.GetLastWriteTimeUtc(single) > File.GetLastWriteTimeUtc(x2).AddSeconds(2));
            loopFile = overlapLoop ? "loop-x2.mp4" : "loop.mp4";
            L(overlapLoop ? "循环段：重叠交接（loop-x2.mp4）" : "循环段：放完再接（loop.mp4）");
            // 直接开背景 + 静态背景：根本不建循环播放器，直接盖最后一帧
            BitmapSource startStill = !withIntro && config.StaticBackground ? LoadStill() : null;
            if (startStill == null) CreateLoops();

            if (withIntro)
            {
                intro = MakePlayer("intro.mp4", false);
                intro.Volume = config.IntroVolume;
                Panel.SetZIndex(intro, 2);
                grid.Children.Add(intro);
                intro.MediaEnded += delegate { IntroEnded(); };
                intro.MediaFailed += delegate (object s, ExceptionRoutedEventArgs e) { L("开屏视频播不了：" + e.ErrorException.Message); };
            }
            else introGone = true;

            // 视频和字幕共用同一个可移动的 WPF 根元素。
            root = new Grid
            {
                Background = Brushes.Transparent,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top
            }; // 位置大小由 PlaceContent 按目标窗口定
            root.Children.Add(grid);
            clickThrough = !withIntro;
            alpha = 0; // 开屏也从透明淡入（0.3 秒），不再一出现就整块黑屏盖上去
            if (withIntro)
            {
                sub = new SubtitleElement
                {
                    WidthRatio = config.SubtitleWidthRatio
                };
                if (config.Subtitles.Count > 0) sub.RefText = config.Subtitles[0].Text;
                root.Children.Add(sub);
                root.MouseLeftButtonUp += delegate { SkipIntro(); };
            }

            CreateSurface();
            waitFrame = !withIntro && !PerPixel && startStill == null; // 静态图不用等视频出帧
            Follow(true);
            if (phase == Phase.Done) return;
            long st = Native.GetLong(overlayH, Native.GWL_EXSTYLE);
            L("浮层样式 0x" + st.ToString("X") + " layered=" + ((st & Native.WS_EX_LAYERED) != 0 ? 1 : 0) + " mode=" + surfaceMode);

            if (withIntro)
            {
                intro.Play();
                RampAlpha(1, 0.3, null);
                L("开始播放开屏动画，窗口 " + Target.Hwnd + " " + RectStr(lastRect));
            }
            else
            {
                phase = Phase.Revealed;
                if (startStill != null) EnterStatic(startStill, 0, 0);
                else loopA.Play();
                UpdateEffect();
                RampAlpha(config.ResidualAlpha, config.FadeDurationSeconds, null);
                L("直接开启循环背景" + (startStill != null ? "（静态背景）" : "") + "，窗口 " + Target.Hwnd);
            }

            // 解锁、远程桌面切回、换显示器 / 改分辨率之后，重建一次播放器
            onSession = delegate (object s, SessionSwitchEventArgs e)
            {
                var r = e.Reason;
                if (r == SessionSwitchReason.SessionUnlock || r == SessionSwitchReason.ConsoleConnect || r == SessionSwitchReason.RemoteConnect) disp.BeginInvoke(new Action(delegate { LaterRebuild("解锁 / 切回桌面（" + r + "）"); }));
            };
            onDisplay = delegate { disp.BeginInvoke(new Action(delegate { LaterRebuild("显示器设置变了"); })); };
            try
            {
                SystemEvents.SessionSwitch += onSession;
                SystemEvents.DisplaySettingsChanged += onDisplay;
            }
            catch (Exception ex)
            {
                L("系统事件订阅失败：" + ex.Message);
            }

            nextBeatMs = (long)(Dev.HeartbeatSec * 1000);
            nextStallTestMs = (long)(Dev.StallTestSec * 1000);

            // 跟窗口：不再每 15 毫秒去问一次窗口在哪，改成让系统在目标窗口移动、缩放、最小化、隐藏时通知我们，马上跟上
            winEvent = OnWinEvent;
            foreach (var rng in new[]
            {
                new uint[] { 0x0016, 0x0017 } /*最小化开始/结束*/,
                new uint[] { 0x8002, 0x8003 } /*显示/隐藏*/,
                new uint[] { 0x800B, 0x800B } /*位置变了*/,
                new uint[] { 0x8017, 0x8018 } /*被系统藏起/放出*/
            })
            {
                IntPtr hk = Native.SetWinEventHook(rng[0], rng[1], IntPtr.Zero, winEvent, Target.Pid, 0, 0 /*WINEVENT_OUTOFCONTEXT*/);
                if (hk != IntPtr.Zero) hooks.Add(hk);
            }

            if (hooks.Count < 4) L("窗口事件通知只挂上 " + hooks.Count + "/4 个，靠定时检查兜底");

            // 定时器只做杂事（交接、自愈、渐变、字幕）：要掐时间的时候 15 毫秒一次，平时 100 毫秒一次
            tick = new DispatcherTimer(DispatcherPriority.Render)
            {
                Interval = TimeSpan.FromMilliseconds(15)
            };
            tick.Tick += delegate { Tick(); };
            tick.Start();
        }

        string surfaceMode;

        bool PerPixel
        {
            get { return surfaceMode == "perpixel"; }
        }

        bool Hosted
        {
            get { return surfaceMode == "hosted"; }
        }

        string SurfaceMode()
        {
            if (Dev.OverlayMode != "auto") return Dev.OverlayMode;
            // 黑底的原生外壳只能混合整窗。着色器抠出的透明像素需要逐像素合成。
            bool needsMask = config.ContrastOn && (config.LoopBackground || clickThrough);
            return needsMask && ContrastEffect.Shader != null ? "perpixel" : "hosted";
        }

        void CreateSurface()
        {
            surfaceMode = SurfaceMode();
            appliedAlpha = -1;
            styleFixes = 0;
            grid.Opacity = PerPixel ? alpha : 1;
            if (Hosted)
            {
                host = new HostForm(profile.OverlayTitle, L)
                {
                    ClickThrough = clickThrough
                };
                host.OnMsg = WndProc;
                host.FormClosed += OnHostClosed;
                overlayH = host.Handle; // 这一步建出窗口
                ApplyAlpha(true); // 分层窗口建好后先设成全透明，不然在设之前是看不见也点不到的状态
                InitOverlayHandle();
                childSrc = new HwndSource(new HwndSourceParameters(profile.OverlayTitle)
                {
                    ParentWindow = overlayH,
                    WindowStyle = 0x50000000 /*WS_CHILD | WS_VISIBLE*/,
                    PositionX = 0,
                    PositionY = 0,
                    Width = 10,
                    Height = 10
                });
                childSrc.CompositionTarget.BackgroundColor = Colors.Black;
                childSrc.RootVisual = root;
                childH = childSrc.Handle;
            }
            else
            {
                overlay = new Window
                {
                    WindowStyle = WindowStyle.None,
                    AllowsTransparency = PerPixel,
                    ResizeMode = ResizeMode.NoResize,
                    ShowInTaskbar = false,
                    ShowActivated = false,
                    Background = PerPixel ? Brushes.Transparent : Brushes.Black,
                    Content = root,
                    Left = -32000,
                    Top = -32000,
                    Width = 10,
                    Height = 10,
                    Title = profile.OverlayTitle
                };
                overlay.Closed += OnOverlayClosed;
                overlay.SourceInitialized += delegate
                {
                    overlayH = new WindowInteropHelper(overlay).Handle;
                    EnsureOverlayStyle(true);
                    var hs = HwndSource.FromHwnd(overlayH);
                    if (hs != null) hs.AddHook(WndProc);
                    InitOverlayHandle();
                };
            }

            if (host != null) host.Show();
            else overlay.Show();
            EnsureOverlayStyle(true);
            if (hidden) ShowAll(false);
            else StackAboveTarget(); // #16：刚显示出来的浮层在所有普通窗口最上面，挪回目标窗口正上方
        }

        void OnHostClosed(object sender, WF.FormClosedEventArgs e)
        {
            host.OnMsg = null;
            host = null; // Form.Close 会在事件返回后释放外壳。
            SurfaceClosed();
        }

        void OnOverlayClosed(object sender, EventArgs e)
        {
            // Closed 回调里不再对同一个 WPF 窗口调用 Close。
            overlay = null;
            SurfaceClosed();
        }

        void SurfaceClosed()
        {
            if (phase == Phase.Done) return;
            L("浮层窗口被关掉了，收工");
            Teardown();
        }

        void CloseSurface()
        {
            if (powerNotify != IntPtr.Zero)
            {
                Native.UnregisterPowerSettingNotification(powerNotify);
                powerNotify = IntPtr.Zero;
            }

            if (childSrc != null)
            {
                if (!childSrc.IsDisposed)
                {
                    childSrc.RootVisual = null;
                    childSrc.Dispose();
                }

                childSrc = null;
            }

            childH = overlayH = IntPtr.Zero;
            if (host != null)
            {
                host.OnMsg = null;
                host.FormClosed -= OnHostClosed;
                host.Dispose();
                host = null;
            }

            if (overlay != null)
            {
                overlay.Closed -= OnOverlayClosed;
                overlay.Content = null;
                overlay.Close();
                overlay = null;
            }
        }

        readonly List<IntPtr> hooks = new List<IntPtr>();
        Native.WinEventProc winEvent; // 留着引用，不然被回收后系统回调会崩
        bool waitFrame;

        void OnWinEvent(IntPtr hook, uint ev, IntPtr h, int idObject, int idChild, uint thread, uint time)
        {
            if (overlayH == IntPtr.Zero || h != Target.Hwnd || idObject != 0 /*OBJID_WINDOW*/ || idChild != 0 || phase == Phase.Done) return;
            try
            {
                Follow(false);
            }
            catch (Exception ex)
            {
                L("跟随窗口出错：" + ex.Message);
            }
        }

        /// 现在是不是要掐时间：开屏、渐变、接缝、交接快到点、重建中——这些时候定时器跑快档
        bool Busy()
        {
            if (paused) return alphaDur >= 0 || volDur >= 0;
            if (!introGone || alphaDur >= 0 || volDur >= 0 || swapFrom != null || handTo != null || retiring != null || (pendingAt > 0 && !hidden) || waitFrame) return true;
            if (overlapLoop && activeLoop != null && !hidden && activeLoop.NaturalDuration.HasTimeSpan)
            {
                double half = activeLoop.NaturalDuration.TimeSpan.TotalSeconds / 2;
                double pos = activeLoop.Position.TotalSeconds;
                if (pos >= half - handLead - 0.3) return true;
            }

            if (!overlapLoop && activeLoop != null && !hidden && activeLoop.NaturalDuration.HasTimeSpan
                && activeLoop.Position.TotalSeconds >= activeLoop.NaturalDuration.TimeSpan.TotalSeconds - 0.3) return true;
            return Dev.LoopCutSec > 0;
        }

        /// 浮层窗口建好后：收系统的睡眠唤醒、显示器亮灭通知（这两种之后视频画面最容易冻住），
        /// 并设成目标窗口的「附属窗口」：系统自动让它一直在目标窗口上面，目标窗口被别的窗口挡住时它也一起被挡住
        void InitOverlayHandle()
        {
            try
            {
                Guid g = Native.GUID_CONSOLE_DISPLAY_STATE;
                powerNotify = Native.RegisterPowerSettingNotification(overlayH, ref g, 0);
            }
            catch (Exception ex)
            {
                L("显示器亮灭通知注册失败：" + ex.Message);
            }

            Native.SetLong(overlayH, Native.GWLP_HWNDPARENT, Target.Hwnd.ToInt64());
        }

        IntPtr WndProc(IntPtr h, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == 0x02E0 /*WM_DPICHANGED*/)
            {
                // 浮层换到另一块缩放不同的屏（#7：主屏 150%、副屏 125%）：WPF 可能按系统建议改掉浮层大小，
                // 等它处理完，再按新缩放把浮层和视频摆回目标窗口位置，免得背景变小或错位到窗口再动一下才好
                int dpi = (int)(wParam.ToInt64() & 0xFFFF);
                L("浮层换到缩放 " + (dpi * 100 / 96) + "% 的屏，重新摆放");
                disp.BeginInvoke(new Action(delegate { if (phase != Phase.Done && overlayH != IntPtr.Zero) Follow(true); }));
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
                        if (state != displayState && displayState >= 0) L("显示器状态 " + displayState + " → " + state);
                        displayState = state;
                    }
                }
            }
            catch (Exception ex)
            {
                L("电源通知处理出错：" + ex.Message);
            }

            return IntPtr.Zero;
        }

        static string RectStr(Native.RECT r)
        { return "(" + r.Left + "," + r.Top + " " + (r.Right - r.Left) + "x" + (r.Bottom - r.Top) + ")"; }

        MediaElement MakePlayer(string file, bool muted)
        {
            var m = new MediaElement
            {
                LoadedBehavior = MediaState.Manual,
                UnloadedBehavior = MediaState.Manual,
                Stretch = Stretch.UniformToFill,
                IsMuted = muted,
                ScrubbingEnabled = muted,
                Source = new Uri(Asset(file), UriKind.Absolute)
            };
            if (muted)
            {
                // 预先停在第一帧，轮到它时立刻接上，不会黑一下
                bool primed = false;
                m.MediaOpened += delegate
                {
                    if (primed) return;
                    primed = true;
                    if ((m != activeLoop && m != handTo) || phase == Phase.Intro || paused)
                    {
                        m.Pause();
                        m.Position = TimeSpan.Zero;
                    }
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

        MediaElement OtherLoop(MediaElement m)
        { return m == loopA ? loopB : loopA; }

        /// 建两个循环播放器，loopA 上场（MakePlayer 里已经 Play 了；activeLoop 是它，打开后不会被停在第一帧）
        void CreateLoops()
        {
            loopFramed = false;
            loopA = MakeLoopPlayer();
            loopB = MakeLoopPlayer();
            Panel.SetZIndex(loopA, 1);
            Panel.SetZIndex(loopB, 0);
            grid.Children.Add(loopA);
            grid.Children.Add(loopB);
            activeLoop = loopA;
        }

        // ── 静态背景 ──
        /// 开屏最后一帧：单独版发布包里跟视频一起带的 intro-last.png（release.sh 用 ffmpeg 从 intro.mp4 抽出来），安装时一起取过来。
        /// 用户换了自己的 intro.mp4（比图片新）就不用这张图，免得停在对不上的画面上，照常放循环
        BitmapSource LoadStill()
        {
            string png = Asset("intro-last.png");
            string mp4 = Asset("intro.mp4");
            string why = null;
            try
            {
                if (!File.Exists(png)) why = "没有 intro-last.png";
                else if (File.Exists(mp4) && File.GetLastWriteTimeUtc(mp4) > File.GetLastWriteTimeUtc(png).AddSeconds(2)) why = "intro.mp4 比 intro-last.png 新（换过开屏视频）";
                else
                {
                    var b = new BitmapImage();
                    b.BeginInit();
                    b.CacheOption = BitmapCacheOption.OnLoad;
                    b.UriSource = new Uri(png, UriKind.Absolute);
                    b.EndInit();
                    b.Freeze();
                    return b;
                }
            }
            catch (Exception ex)
            {
                why = "intro-last.png 读不了：" + ex.Message;
            }

            if (!stillMissingLogged)
            {
                stillMissingLogged = true;
                L(why + "，静态背景用不了，照常放循环");
            }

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
                if (!introGone)
                {
                    introGone = true;
                    HideSubtitles();
                }

                EnterStatic(img, fade, fade);
            }
            else if (!config.StaticBackground && isStatic) LeaveStatic();
        }

        /// 盖上最后一帧（fade 秒淡入），stopAfter 秒后把所有播放器停掉关掉——不只是暂停，解码器都释放
        void EnterStatic(BitmapSource img, double fade, double stopAfter)
        {
            isStatic = true;
            int token = ++staticToken;
            paused = false;
            userPaused = false; // 静态背景本来就不动，「暂停」用不上；关掉静态背景后循环照常放
            pendingAt = 0; // 排着的重建作废
            waitFrame = false; // 不等视频出帧了
            stillLeaving = false;
            if (still == null && stillGone != null)
            {
                still = stillGone;
                stillGone = null;
            } // 刚关掉又打开：接回正在淡出的那张

            if (still == null)
            {
                still = new Image
                {
                    Source = img,
                    Stretch = Stretch.UniformToFill,
                    Opacity = fade > 0 ? 0 : 1
                }; // 跟视频一样铺满裁切
                RenderOptions.SetBitmapScalingMode(still, BitmapScalingMode.HighQuality);
                Panel.SetZIndex(still, 5);
                grid.Children.Add(still);
            }

            // 从它现在的透明度接着淡入（还盖着的就不会先变透明再淡回来）
            if (fade > 0) still.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, TimeSpan.FromSeconds(fade)));
            else
            {
                still.BeginAnimation(UIElement.OpacityProperty, null);
                still.Opacity = 1;
            }

            Action stop = delegate
            {
                if (!isStatic || token != staticToken || phase == Phase.Done) return;
                DropCandidate();
                swapFrom = null;
                swapTo = null;
                handFrom = null;
                handTo = null;
                foreach (var m in new[] { loopA, loopB, retiring })
                {
                    DisposePlayer(m);
                }

                loopA = null;
                loopB = null;
                activeLoop = null;
                retiring = null;
                if (intro != null)
                {
                    introClosing = true;
                    try
                    {
                        intro.Visibility = Visibility.Collapsed;
                        intro.Stop();
                        intro.Close();
                    }
                    catch
                    {
                    }
                }

                L("静态背景：停在开屏最后一帧，播放器已全部关掉");
            };
            if (stopAfter <= 0)
            {
                stop();
                return;
            }

            var t = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(stopAfter)
            };
            t.Tick += delegate
            {
                t.Stop();
                stop();
            };
            t.Start();
        }

        /// 关掉静态背景：重新建播放器从循环开头放（循环片头接的就是开屏片尾），新播放器稳稳走起来后再撤静态图
        void LeaveStatic()
        {
            isStatic = false;
            ++staticToken;
            L("静态背景关掉，恢复循环背景");
            // 静态背景期间停掉了遮挡和空闲检查，清掉可能过期的原因（保留 AutoHidden 和手动「继续」豁免），下一轮立刻重查；
            // 已经消失的原因会在重查时连同豁免一起清掉，仍成立的继续沿用豁免
            autoWhy &= ~(AutoCovered | AutoIdle);
            nextCheckCoverTime = 0;
            nextIdleCheckMs = 0;
            if (loopA == null) CreateLoops(); // 播放器已经关掉了就重建
            else if (activeLoop != null) activeLoop.Play(); // 还在淡入、没来得及关：接着放（进静态前若暂停过，这里恢复）
            if (intro != null && !introClosing)
            {
                // 开屏播放器还没关（开屏尾巴暂停在半路时开了又马上关）：它垫在静态图下面、盖在循环上面，淡出关掉
                introClosing = true;
                var iv = intro;
                var f = new DoubleAnimation(0, TimeSpan.FromSeconds(0.25));
                f.Completed += delegate
                {
                    iv.Visibility = Visibility.Collapsed;
                    try
                    {
                        iv.Stop();
                        iv.Close();
                    }
                    catch
                    {
                    }
                };
                iv.BeginAnimation(UIElement.OpacityProperty, f);
            }

            lastMoveMs = clock.ElapsedMilliseconds;
            lastPos = -1; // 卡住检测从现在重新算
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
            var s = still;
            still = null;
            stillGone = s;
            var fade = new DoubleAnimation(0, TimeSpan.FromSeconds(0.25));
            fade.Completed += delegate
            {
                if (stillGone == s)
                {
                    stillGone = null;
                    grid.Children.Remove(s);
                }
            };
            s.BeginAnimation(UIElement.OpacityProperty, fade);
        }

        void OnLoopEnded(object s, RoutedEventArgs e)
        {
            var m = s as MediaElement;
            if (m == null || m != activeLoop || paused || phase == Phase.Done || phase == Phase.Ending) return; // 已经换下去的、或已经重建掉的旧播放器，不理它
            SwapLoop(m, OtherLoop(m));
        }

        void OnLoopFailed(object s, ExceptionRoutedEventArgs e)
        {
            if (s != loopA && s != loopB) return;
            var m = (MediaElement)s;
            bool onStage = m == activeLoop || m == handTo || m == swapTo || m == swapFrom;
            L("循环背景播放器报错（" + (onStage ? "正在放的" : "待命的") + "）：" + ErrStr(e));
            // 正在放的坏了才整个重建；待命的坏了只换待命的，正在放的不受影响（#7：以前待命的一报错就重建，画面会停一下或消失几秒）
            if (onStage) LaterRebuild("播放器报错", 500);
            else
                disp.BeginInvoke(new Action(delegate
                {
                    if (phase != Phase.Done && phase != Phase.Ending && !isStatic && (m == loopA || m == loopB)
                        && m != activeLoop && m != handTo && m != swapTo && m != swapFrom) ReplaceStandby(m);
                }));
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
            try
            {
                m.Stop();
                m.Close();
            }
            catch
            {
            }

            grid.Children.Remove(m);
        }

        /// 两个播放器轮流放循环段：一个放完，另一个已经停在第一帧，马上接上
        void SwapLoop(MediaElement done, MediaElement next)
        {
            if (phase == Phase.Done) return;
            handFrom = null;
            handTo = null; // 重叠交接没赶上、退回老办法时，交接状态作废
            next.Play();
            activeLoop = next;
            BeginSwap(done, next); // done 停在最后一帧盖着，等 next 动起来再换上去
        }

        void BeginSwap(MediaElement from, MediaElement to)
        {
            if (swapFrom != null && swapFrom != from) FinishSwap();
            swapFrom = from;
            swapTo = to;
            swapT0 = DateTime.Now;
            swapKicked = false;
        }

        // 每帧检查：新播放器的进度走起来了（画面已经出来），才把旧的撤掉。
        // 以前等 1.5 秒没动也照样换上去——换上去的是个没在放的播放器，它永远不会「放完」，循环就此停住。
        // 现在没动就再催一次 Play，旧画面继续盖着；还不动交给自愈去重建。
        void CheckSwap()
        {
            if (swapFrom == null) return;
            if (swapTo.Position.TotalSeconds > (swapFrom == intro ? 0.15 : 0.06))
            {
                FinishSwap();
                return;
            }

            if (!swapKicked && (DateTime.Now - swapT0).TotalSeconds > 1.5)
            {
                swapKicked = true;
                L("接缝：新播放器 1.5 秒还没动，再催一次（第 " + laps + " 圈）");
                swapTo.Play();
            }
        }

        void FinishSwap()
        {
            var from = swapFrom;
            var to = swapTo;
            swapFrom = null;
            swapTo = null;
            if (from == intro)
            {
                // 开屏 0.25 秒淡出再关（跟重建时撤旧画面一样）。以前一下子收掉，云端录屏偶尔在这一刻漏出一帧黑
                var iv = intro;
                introClosing = true;
                var fade = new DoubleAnimation(0, TimeSpan.FromSeconds(0.25));
                fade.Completed += delegate
                {
                    iv.Visibility = Visibility.Collapsed;
                    iv.Stop();
                    iv.Close();
                };
                iv.BeginAnimation(UIElement.OpacityProperty, fade);
                return;
            }

            Promote(from, to);
        }

        /// to 换到上面成为正在放的，from 退回第一帧待命（每隔几圈换成新的）
        void Promote(MediaElement from, MediaElement to)
        {
            Panel.SetZIndex(to, 1);
            Panel.SetZIndex(from, 0);
            activeLoop = to;
            laps++;
            if (Dev.RecycleEvery > 0 && laps % Dev.RecycleEvery == 0) ReplaceStandby(from);
            else
            {
                from.Pause();
                from.Position = TimeSpan.Zero;
            } // 退回第一帧备用（ScrubbingEnabled 让它暂停时也解出这一帧）
        }

        // 每帧检查重叠交接（只在有 loop-x2.mp4 时）
        void CheckHandoff()
        {
            if (paused || isStatic || !overlapLoop || phase == Phase.Done || !introGone || swapFrom != null || activeLoop == null) return; // 静态背景淡入期间不再开新的交接
            if (handFrom != null && handFrom != activeLoop)
            {
                handFrom = null;
                handTo = null;
            } // 被重建 / 老办法接走了

            var cur = activeLoop;
            if (!cur.NaturalDuration.HasTimeSpan) return;
            double dur = cur.NaturalDuration.TimeSpan.TotalSeconds;
            double half = dur / 2;
            double pos = cur.Position.TotalSeconds;

            if (handTo == null)
            {
                if (pos < 0.05 || pos < half - handLead) return;
                var next = OtherLoop(cur);
                next.Position = TimeSpan.Zero;
                next.Play();
                handFrom = cur;
                handTo = next;
                handT0 = DateTime.Now;
                return;
            }

            // 新的走过 0.8 秒（画面肯定已经稳了），旧的还在第二遍里，此时两边画面相同，换上去看不出来。
            // 新的一直没走起来就不换，旧的放到头会走「放完再接」的老路，那时新的已经在放了
            double toPos = handTo.Position.TotalSeconds;
            if (toPos < 0.8) return;
            double fromPos = handFrom.Position.TotalSeconds;
            double offset = (fromPos - half) - toPos; // 正数 = 新的比旧的慢
            handLead = Math.Max(0, Math.Min(0.5, handLead + offset));
            var from = handFrom;
            var to = handTo;
            handFrom = null;
            handTo = null;
            Promote(from, to);
            handoffs++;
            if (handoffs <= 5 || handoffs % 200 == 0) L("循环交接（第 " + handoffs + " 次）：错位 " + Math.Round(offset * 1000) + "ms，下次提前 " + Math.Round(handLead * 1000) + "ms");
        }

        /// 后台待命的那个播放器定期换成新的：同一个播放器暂停、倒回、再放成百上千次，不让它一直用下去。
        /// 它此刻垫在下面看不见，换掉不影响画面；新的自己会停在第一帧等着
         // #7：新播放器偶尔打不开（报「找不到媒体文件」）。以前是先换上去再说，它一报错就整个重建，画面停一下或消失几秒。
        // 现在旧的照常留着待命，新的打开成功才顶替它；打不开就扔掉新的，旧的继续用，画面完全不受影响
        MediaElement candidate;
        MediaElement candidateFor; // 正在打开、还没顶上去的新待命播放器，和它要顶替的那个
        int standbyReplaces;
        int standbyFails;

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
            candidate = fresh;
            candidateFor = old;
            try
            {
                old.Pause();
                old.Position = TimeSpan.Zero;
            }
            catch
            {
            } // 旧的先照常退回第一帧待命
        }

        void OnCandidateOpened(object s, RoutedEventArgs e)
        {
            var fresh = s as MediaElement;
            if (fresh == null || fresh != candidate) return;
            var old = candidateFor;
            candidate = null;
            candidateFor = null;
            fresh.MediaOpened -= OnCandidateOpened;
            fresh.MediaFailed -= OnCandidateFailed;
            // 旧的这会儿已经上场（正在放、正在交接）或已经被重建换掉：不顶替了，扔掉新的，下次再换
            if (phase == Phase.Done || (old != loopA && old != loopB) || old == activeLoop || old == handTo || old == swapTo || old == swapFrom || old == retiring)
            {
                DisposePlayer(fresh);
                return;
            }

            fresh.MediaEnded += OnLoopEnded;
            fresh.MediaFailed += OnLoopFailed;
            Panel.SetZIndex(fresh, 0);
            if (old == loopA) loopA = fresh;
            else loopB = fresh;
            DisposePlayer(old);
            standbyFails = 0;
        }

        void OnCandidateFailed(object s, ExceptionRoutedEventArgs e)
        {
            var fresh = s as MediaElement;
            if (fresh == null || fresh != candidate) return;
            candidate = null;
            candidateFor = null;
            fresh.MediaOpened -= OnCandidateOpened;
            fresh.MediaFailed -= OnCandidateFailed;
            standbyFails++;
            L("待命播放器没换成（" + ErrStr(e) + "），旧的继续用，画面不受影响（连续第 " + standbyFails + " 次，已循环 " + laps + " 圈）");
            disp.BeginInvoke(new Action(delegate { DisposePlayer(fresh); }));
        }

        void DropCandidate()
        {
            if (candidate == null) return;
            var c = candidate;
            candidate = null;
            candidateFor = null;
            c.MediaOpened -= OnCandidateOpened;
            c.MediaFailed -= OnCandidateFailed;
            DisposePlayer(c);
        }

        // ── 自愈 ──
        /// 过一会儿再重建（系统刚唤醒、刚解锁时显卡可能还没缓过来）。连着来好几次只算最后一次
        void LaterRebuild(string why)
        { LaterRebuild(why, 2000); }

        void LaterRebuild(string why, int delayMs)
        {
            if (phase == Phase.Done || phase == Phase.Ending || isStatic) return; // 静态背景没有播放器，不用重建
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
            recoveries++;
            lastRecoverMs = now;
            double p = -1;
            try { if (activeLoop != null) p = activeLoop.Position.TotalSeconds; } catch { }

            L("循环背景自动恢复（" + why + "）：第 " + recoveries + " 次，已循环 " + laps + " 圈，当时进度 " + p.ToString("0.00", CultureInfo.InvariantCulture) + " 秒");
            if (swapFrom != null && swapFrom == intro) FinishSwap(); // 开屏还盖着就收掉
            // 正在接缝的话，屏幕上看到的是还盖着的旧播放器，留它盖着；
            // 上一次重建的新播放器还没动起来、旧画面还盖着的话，屏幕上看到的是那个旧画面，继续让它盖着
            var old = retiring != null ? retiring : swapFrom != null ? swapFrom : activeLoop;
            swapFrom = null;
            swapTo = null;
            handFrom = null;
            handTo = null;
            if (retiring != null && retiring != old) DisposePlayer(retiring);
            retiring = null;
            if (loopA != old) DisposePlayer(loopA);
            if (loopB != old) DisposePlayer(loopB);
            if (old != null)
            {
                old.MediaEnded -= OnLoopEnded;
                old.MediaFailed -= OnLoopFailed;
                Panel.SetZIndex(old, 3);
                retiring = old;
                retireT0 = now;
            }

            loopA = MakeLoopPlayer();
            loopB = MakeLoopPlayer();
            Panel.SetZIndex(loopA, 1);
            Panel.SetZIndex(loopB, 0);
            grid.Children.Add(loopA);
            grid.Children.Add(loopB);
            activeLoop = loopA; // MakePlayer 里已经 Play 了；activeLoop 是它，打开后不会被停在第一帧
            verifying = true;
            lastMoveMs = now;
            lastPos = -1;
            return true;
        }

        void CheckRetire(long now)
        {
            if (retiring == null || paused || activeLoop == null) return;
            // 新播放器稳稳走过 1 秒才撤旧画面，而且 0.25 秒淡出、不是一下拿掉。
            // 云端实测：新播放器进度刚过 0.3 秒时画面还会黑一两帧，那时撤掉旧画面就闪黑；以前 2.5 秒没动也照撤，撤完是一块空白
            if (activeLoop.Position.TotalSeconds < 1.0 && now - retireT0 < 20000) return;
            var r = retiring;
            retiring = null;
            var fade = new DoubleAnimation(0, TimeSpan.FromSeconds(0.25));
            fade.Completed += delegate { DisposePlayer(r); };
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
                lastMoveMs = now;
                lastPos = -1; // 藏着、暂停着、还在开屏时不算；回来后重新计时
                return;
            }

            double p = activeLoop.Position.TotalSeconds;
            if (now >= nextBeatMs)
            {
                nextBeatMs = now + (long)(Math.Max(1, Dev.HeartbeatSec) * 1000);
                L("循环背景运行中：已循环 " + laps + " 圈，自动恢复 " + recoveries + " 次，进度 " + p.ToString("0.00", CultureInfo.InvariantCulture) + " 秒，" + heartbeatPerf.Sample());
            }

            if (Math.Abs(p - lastPos) > 0.0005)
            {
                lastPos = p;
                lastMoveMs = now;
                if (verifying && p > 0.3)
                {
                    verifying = false;
                    failStreak = 0;
                    L("恢复成功：循环背景又动起来了");
                }

                return;
            }

            long stuck = now - lastMoveMs;
            // 停在最后一帧却没收到「放完」通知：直接手动接到另一个播放器，跟正常接缝一样无缝
            if (stuck >= 400 && swapFrom == null && activeLoop.NaturalDuration.HasTimeSpan
                && p >= activeLoop.NaturalDuration.TimeSpan.TotalSeconds - 0.08)
            {
                missedEnds++;
                if (missedEnds <= 20 || missedEnds % 100 == 0) L("循环段放到头没收到放完通知，手动接上（第 " + missedEnds + " 次）");
                SwapLoop(activeLoop, OtherLoop(activeLoop));
                lastMoveMs = now;
                lastPos = -1;
                return;
            }

            if (stuck < Dev.StallMs) return;
            RebuildLoops("画面 " + (stuck / 1000.0).ToString("0.0", CultureInfo.InvariantCulture) + " 秒没动");
        }

        /// 开发用：提前换播放器（--loop-cut）、故意制造卡住（--stall-test）
        void DevHooks(long now)
        {
            if (paused || phase != Phase.Revealed || !introGone || activeLoop == null) return;
            if (Dev.LoopCutSec > 0 && !overlapLoop && swapFrom == null && activeLoop.Position.TotalSeconds >= Dev.LoopCutSec) SwapLoop(activeLoop, OtherLoop(activeLoop));
            if (Dev.StallTestSec > 0 && now >= nextStallTestMs)
            {
                nextStallTestMs = now + (long)(Dev.StallTestSec * 1000);
                L("测试：故意把正在放的循环播放器暂停，等自愈接回来");
                activeLoop.Pause();
            }
        }

        void IntroEnded()
        {
            if (introGone || phase == Phase.Done || phase == Phase.Ending) return;
            introGone = true;
            // 静态背景：不接循环段，最后一帧原样停住，静态图盖上去（和开屏最后一帧是同一张画面，看不出切换）
            BitmapSource img = config.StaticBackground && config.LoopBackground ? LoadStill() : null;
            if (img != null)
            {
                L("开屏放完，停在最后一帧（静态背景）");
                if (phase == Phase.Intro) Reveal(false);
                EnterStatic(img, 0, 0.3); // 静态图先盖上，0.3 秒后再关开屏和循环播放器
                return;
            }

            L("开屏放完，接循环段");
            loopA.Play();
            activeLoop = loopA;
            BeginSwap(intro, loopA); // 开屏停在最后一帧盖着，循环段动起来再撤
            if (phase == Phase.Intro) Reveal(false);
        }

        // ── 定时检查窗口、字幕、渐变和播放器状态 ──
        void Tick()
        {
            if (phase == Phase.Done) return;
            Follow(false);
            if (phase == Phase.Done) return;
            EnsureOverlayStyle(false);
            CheckSwap();
            CheckHandoff();
            long now = clock.ElapsedMilliseconds;
            // 遮挡每秒量一次，免得太频繁
            if (now >= nextCheckCoverTime)
            {
                nextCheckCoverTime = now + 1000;
                CheckCover();
            }

            CheckRetire(now);
            CheckStillLeave(now);
            DevHooks(now);
            CheckIdle(now);
            // 要等循环视频真出了第一帧再暂停（逐像素模式不走 waitFrame，只看 waitFrame 会在出帧前就停住、画面是空的）
            if (!loopFramed && activeLoop != null && activeLoop.Position.TotalSeconds > 0.05) loopFramed = true;
            if (StartPaused && isStatic) StartPaused = false; // 静态背景本来就不动，用不上暂停
            if (StartPaused && phase == Phase.Revealed && introGone && !waitFrame && loopFramed)
            {
                StartPaused = false;
                L("切换显卡前是手动暂停：恢复成手动暂停");
                SetPaused(true);
            }

            ApplyPause(false); // 几种原因都登记完再统一决定停不停；被时机保护推迟的自动暂停也在这里尽快补上
            if (phase == Phase.Done) return;
            if (pendingAt > 0 && now >= pendingAt && !hidden && !paused && phase == Phase.Revealed && introGone) // 暂停时先不重建，继续播放后再补
            {
                pendingAt = RebuildLoops(pendingWhy) ? 0 : now + 1000; // 被退避挡住就过一秒再问
            }

            Watchdog(now);

            if (!introGone && intro != null)
            {
                double t = intro.Position.TotalSeconds;
                if (phase == Phase.Intro && t >= config.FadeStartSeconds) Reveal(false);
                UpdateSubtitle(t);
            }

            if (waitFrame)
            {
                // 视频还没出第一帧：保持全透明、渐变先不开始计时
                if (activeLoop != null && activeLoop.Position.TotalSeconds > 0.05)
                {
                    waitFrame = false;
                    alphaT0 = DateTime.Now;
                }
                else alphaT0 = DateTime.Now;
            }

            if (alphaDur >= 0 && !waitFrame)
            {
                double k = alphaDur <= 0 ? 1 : Math.Min(1, (DateTime.Now - alphaT0).TotalSeconds / alphaDur);
                k = k * k * (3 - 2 * k);
                SetAlpha(alphaFrom + (alphaTo - alphaFrom) * k);
                if (k >= 1)
                {
                    alphaDur = -1;
                    var then = alphaThen;
                    alphaThen = null;
                    if (then != null) then();
                }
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

        /// 跟着 目标应用窗口移动、缩放；目标应用 最小化或藏到托盘时一起藏起来；目标应用 关了就收工
        void Follow(bool force)
        {
            if (!Native.IsWindow(Target.Hwnd))
            {
                L("窗口没了，收工");
                Teardown();
                return;
            }

            bool vis = Native.IsWindowVisible(Target.Hwnd) && !Native.IsIconic(Target.Hwnd) && !Native.Cloaked(Target.Hwnd);
            if (!vis)
            {
                if (!hidden)
                {
                    hidden = true;
                    ShowAll(false);
                    SetAutoReason(AutoHidden, true, "目标窗口看不见了（最小化 / 藏到托盘 / 在别的桌面），循环背景跟着停");
                } // 停不停由 Tick 里的 ApplyPause 统一决定

                return;
            }

            if (hidden)
            {
                hidden = false;
                ShowAll(true);
                force = true;
                SetAutoReason(AutoHidden, false, "目标窗口又看得见了");
                nextCheckCoverTime = 0; // 这一轮就重量遮挡：露出来但其实被盖着时，不先放一下再停
                // 循环背景阶段：先透明再 0.35 秒淡回去，盖住 目标应用还原动画和视频层刚恢复时的那一下
                if (phase == Phase.Revealed && alphaDur < 0)
                {
                    SetAlpha(0);
                    RampAlpha(config.ResidualAlpha, 0.35, null);
                }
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
                    L("浮层" + (moved ? "大小被改动" : "所在屏缩放变了") + "，按 " + Math.Round(100 / sc) + "% 重新摆放");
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
            }

            PlaceContent(r, box);
        }

        Native.RECT overlayBox;

        PresentationSource Src()
        {
            if (childSrc != null) return childSrc;
            return overlay == null ? null : PresentationSource.FromVisual(overlay);
        }

        double placedScale = 1;

        double CurrentScale()
        {
            var src = Src();
            return src != null && src.CompositionTarget != null ? src.CompositionTarget.TransformFromDevice.M11 : 1;
        }

        static bool SameRect(Native.RECT a, Native.RECT b)
        { return a.Left == b.Left && a.Top == b.Top && a.Right == b.Right && a.Bottom == b.Bottom; }

        /// 把视频和字幕摆到 目标应用窗口在浮层里的位置（物理像素换成 WPF 的逻辑单位）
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
            if (show) StackAboveTarget(); // #16：重新显示也会被放到最上面
        }

        /// 把浮层挪到目标窗口正上方（只改前后顺序，不动位置、不抢焦点）。
        /// #16：浮层新建或重新显示时，Windows 会把它放到所有普通窗口的最上面。设成附属窗口只保证它在目标窗口之上、不保证紧挨着，
        /// 所以目标窗口被别的窗口（比如另一个应用的窗口，四合一里常见：两个应用都开着动画）压着时，浮层会盖到那个窗口上面，直到点一下窗口、系统重排才回去
        void StackAboveTarget()
        {
            if (overlayH == IntPtr.Zero || !Native.IsWindow(Target.Hwnd)) return;
            IntPtr prev = Native.GetWindow(Target.Hwnd, Native.GW_HWNDPREV); // 紧挨在目标窗口上面的那个窗口
            if (prev == overlayH) return; // 已经紧贴着
            // 上面是置顶窗口（目标自己不是）：目标就是普通窗口里最上面的，浮层放到普通窗口最上面即可；插到置顶窗口后面会把浮层也变成置顶
            if (prev != IntPtr.Zero && (Native.GetLong(prev, Native.GWL_EXSTYLE) & Native.WS_EX_TOPMOST) != 0
                && (Native.GetLong(Target.Hwnd, Native.GWL_EXSTYLE) & Native.WS_EX_TOPMOST) == 0) prev = IntPtr.Zero;
            // 插到 prev 后面 = 紧贴在目标窗口上面；prev 为 0 时就是 HWND_TOP。不带 NOOWNERZORDER 的话目标窗口会被一起拽上来
            Native.SetWindowPos(overlayH, prev, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | Native.SWP_NOOWNERZORDER);
        }

        long nextCheckCoverTime; // 下次量遮挡的时间（每秒一次）

        /// 每秒估算浮层被更上层窗口盖住的面积；多个窗口重叠的部分只算一次。只看循环背景阶段，开屏不暂停
        void CheckCover()
        {
            if (isStatic || hidden || overlayH == IntPtr.Zero || phase != Phase.Revealed || !introGone) return;
            Native.RECT box;
            if (!Native.Bounds(overlayH, out box) || box.Right <= box.Left || box.Bottom <= box.Top) return;
            var monitors = new List<Native.RECT>();
            if (!Native.AllMonitorRects(monitors)) return;

            // 从整个浮层开始，只保留各显示器内的区域；屏幕外和多屏之间的空隙都算不可见
            using (var visible = new SD.Region(new SD.Rectangle(box.Left, box.Top, box.Right - box.Left, box.Bottom - box.Top)))
            {
                using (var screenArea = new SD.Region())
                {
                    screenArea.MakeEmpty();
                    foreach (var screen in monitors)
                    {
                        screenArea.Union(new SD.Rectangle(screen.Left, screen.Top, screen.Right - screen.Left, screen.Bottom - screen.Top));
                    }

                    visible.Intersect(screenArea);
                }

                // 顺着叠放顺序往上走，把看得见、不透明的窗口跟浮层重叠的部分扣掉
                var seen = new HashSet<IntPtr>();
                IntPtr h = Native.GetWindow(overlayH, Native.GW_HWNDPREV);
                while (h != IntPtr.Zero && seen.Add(h))
                {
                    if (Native.IsWindowVisible(h) && !Native.IsIconic(h) && !Native.Cloaked(h) && !Native.FullyTransparent(h))
                    {
                        Native.RECT r;
                        if (Native.Bounds(h, out r))
                        {
                            int left = Math.Max(box.Left, r.Left);
                            int top = Math.Max(box.Top, r.Top);
                            int right = Math.Min(box.Right, r.Right);
                            int bottom = Math.Min(box.Bottom, r.Bottom);
                            if (right > left && bottom > top) visible.Exclude(new SD.Rectangle(left, top, right - left, bottom - top));
                        }
                    }

                    h = Native.GetWindow(h, Native.GW_HWNDPREV);
                }

                // 剩下露出来的面积；不到一成 = 被盖住九成以上
                double remaining = 0;
                using (var transform = new SD.Drawing2D.Matrix())
                {
                    foreach (var r in visible.GetRegionScans(transform))
                    {
                        remaining += r.Width * r.Height;
                    }
                }

                bool covered = remaining <= (double)(box.Right - box.Left) * (box.Bottom - box.Top) * 0.1;
                // 这里只登记「被遮挡」这个原因；停不停、什么时候接着放由 ApplyPause 统一决定（用户手动的优先）
                SetAutoReason(AutoCovered, covered, covered ? "浮层被上层窗口盖住九成以上" : "浮层露出来了");
                // 已暂停时可能刚切到新播放器，每秒重新确认它也停住了。只在真的停着时才补：用户手动点了「继续」时，盖着也照样放
                if (paused)
                    foreach (var m in new[] { intro, loopA, loopB })
                    {
                        if (m != null)
                        {
                            try { m.Pause(); } catch { }
                        }
                    }
            }
        }

        /// 分层（整窗半透明）+ 不出现在任务栏 + 不抢焦点；透出后再加点击穿透。被冲掉就补回来
        void EnsureOverlayStyle(bool force)
        {
            if (overlayH == IntPtr.Zero) return;
            long ex = Native.GetLong(overlayH, Native.GWL_EXSTYLE);
            long want = (ex | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE) & ~Native.WS_EX_APPWINDOW;
            if (Hosted)
            {
                if (host != null) host.ClickThrough = clickThrough;
                want |= Native.WS_EX_LAYERED;
            }

            if (clickThrough) want |= Native.WS_EX_TRANSPARENT;
            if (want != ex && (styleFixes < 20 || (Hosted && (ex & Native.WS_EX_LAYERED) == 0)))
            {
                if (!force)
                {
                    styleFixes++;
                    if (styleFixes <= 20) L("浮层样式被改过，已补回 0x" + ex.ToString("X") + " → 0x" + want.ToString("X"));
                }

                Native.SetLong(overlayH, Native.GWL_EXSTYLE, want);
                if (Hosted && (ex & Native.WS_EX_LAYERED) == 0) ApplyAlpha(true); // 分层样式被拿掉又补上后，透明度要重新告诉系统，不然整个窗口看不见
            }
        }

        void SetAlpha(double a)
        {
            alpha = Math.Max(0, Math.Min(1, a));
            ApplyAlpha();
            if (fx != null) fx.Mix = MixFor();
        }

        int appliedAlpha = -1; // -1 = 还没设过

        void ApplyAlpha()
        { ApplyAlpha(false); }

        void ApplyAlpha(bool always)
        {
            if (PerPixel)
            {
                grid.Opacity = alpha;
                return;
            }

            if (!Hosted || overlayH == IntPtr.Zero) return; // opaque 模式只测性能，不做透明
            int b = (int)Math.Round((waitFrame ? 0 : alpha) * 255);
            if (b == appliedAlpha && !always) return;
            appliedAlpha = b;
            Native.SetLayeredWindowAttributes(overlayH, 0, (byte)b, Native.LWA_ALPHA);
        }

        void RampAlpha(double to, double seconds, Action then)
        {
            alphaFrom = alpha;
            alphaTo = to;
            alphaT0 = DateTime.Now;
            alphaDur = Math.Max(0, seconds);
            alphaThen = then;
        }

        void RampVolume(double to, double seconds)
        {
            if (intro == null) return;
            volFrom = intro.Volume;
            volTo = to;
            volT0 = DateTime.Now;
            volDur = seconds;
        }

        // 字幕：按播放时间算透明度，入场、出场各渐变 SubtitleFadeSeconds
        void UpdateSubtitle(double t)
        {
            if (sub == null || !config.ShowSubtitles) return;
            double fade = Math.Max(0.01, config.SubtitleFadeSeconds);
            int idx = -1;
            for (int i = 0; i < config.Subtitles.Count; i++)
            {
                if (t >= config.Subtitles[i].Start && t <= config.Subtitles[i].End)
                {
                    idx = i;
                    break;
                }
            }

            if (idx < 0)
            {
                if (currentSub >= 0 && sub.Opacity > 0) L("字幕 " + (currentSub + 1) + " 消失，视频时间 " + t.ToString("0.000"));
                sub.Opacity = 0;
                currentSub = idx >= 0 ? idx : currentSub;
                return;
            }

            var s = config.Subtitles[idx];
            if (idx != currentSub)
            {
                currentSub = idx;
                sub.SetText(s.Text);
                L("字幕 " + (idx + 1) + " 出现，视频时间 " + t.ToString("0.000"));
            }

            sub.Opacity = Math.Max(0, Math.Min(1, Math.Min((t - s.Start) / fade, (s.End - t) / fade)));
        }

        void HideSubtitles()
        {
            if (sub == null) return;
            sub.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, TimeSpan.FromSeconds(0.4)));
            sub = null;
        }

        /// 进入循环帧：透出目标应用界面，点击穿透
        void Reveal(bool quick)
        {
            if (phase != Phase.Intro) return;
            phase = Phase.Revealed;
            clickThrough = true;
            EnsureOverlayStyle(true);
            grid.Background = Brushes.Transparent;
            if (!config.LoopBackground)
            {
                L("进入循环帧，循环背景已关，淡出");
                Finish(false);
                return;
            }

            L("进入循环帧，透出界面");
            UpdateEffect();
            RampAlpha(config.ResidualAlpha, quick ? 0.9 : config.FadeDurationSeconds, null);
        }

        /// 点「跳过」：开着循环背景就淡出开屏、接到循环段，否则整个关掉
        public void SkipIntro()
        {
            if (phase != Phase.Intro) return;
            L("点了跳过开屏");
            if (!config.LoopBackground)
            {
                Finish(true);
                return;
            }

            HideSubtitles();
            BitmapSource img = config.StaticBackground ? LoadStill() : null;
            if (img != null)
            {
                // 静态背景：不接循环段。最后一帧垫在开屏下面，开屏淡出后露出它，0.9 秒后关掉所有播放器
                Panel.SetZIndex(intro, 6);
                EnterStatic(img, 0, 0.9);
            }
            else
            {
                loopA.Play();
                activeLoop = loopA;
            }

            introGone = true;
            var fade = new DoubleAnimation(0, TimeSpan.FromSeconds(0.9))
            {
                EasingFunction = new SineEase
                {
                    EasingMode = EasingMode.EaseInOut
                }
            };
            var iv = intro;
            introClosing = true;
            fade.Completed += delegate
            {
                iv.Visibility = Visibility.Collapsed;
                iv.Stop();
                iv.Close();
            };
            intro.BeginAnimation(UIElement.OpacityProperty, fade);
            RampVolume(0, 0.9); // 开屏音效随画面一起淡出
            Reveal(true);
        }

        /// 菜单、设置窗口里拖滑块时实时生效
        public void Apply(Config c)
        {
            config = c;
            if (phase == Phase.Ending || phase == Phase.Done) return;
            if (surfaceMode != SurfaceMode())
            {
                CloseSurface();
                CreateSurface();
                Follow(true);
                if (phase == Phase.Done) return;
                L("切换浮层模式 " + surfaceMode);
            }

            if (phase == Phase.Revealed && alphaDur < 0) SetAlpha(c.ResidualAlpha);
            if (intro != null && !introGone)
            {
                volDur = -1;
                intro.Volume = c.IntroVolume;
            }

            UpdateEffect();
            UpdateStatic(0.5); // 托盘菜单 / 设置窗口里开关静态背景时马上切换
        }

        /// 循环背景阶段才挂「去背景 + 调色」着色器；开屏阶段不挂，开屏动画始终原样播放
        void UpdateEffect()
        {
            if (phase != Phase.Revealed) return;
            bool want = PerPixel && config.ContrastOn && ContrastEffect.Shader != null;
            if (!want)
            {
                if (fx != null)
                {
                    grid.Effect = null;
                    fx = null;
                    L("循环背景：原样半透明");
                }

                return;
            }

            bool fresh = fx == null;
            if (fresh)
            {
                fx = new ContrastEffect();
                grid.Effect = fx;
            }

            bool light = config.ContrastLight;
            if (fresh || fx.Light != (light ? 1 : 0)) L("循环背景：去背景 + " + (light ? "浅色" : "深色") + "调色");
            fx.Light = light ? 1 : 0;
            fx.KeyLo = profile.KeyLo;
            fx.KeyHi = profile.KeyHi;
            fx.Mix = MixFor();
        }

        /// 从开屏过渡到循环背景时，跟着整窗透明度一起从「原样」渐变到「适配」
        double MixFor()
        {
            if (phase == Phase.Intro) return 0;
            double r = config.ResidualAlpha;
            if (r >= 0.999) return 1;
            return Math.Max(0, Math.Min(1, (1 - alpha) / (1 - r)));
        }

        public void Finish(bool fast)
        {
            if (phase == Phase.Ending || phase == Phase.Done) return;
            phase = Phase.Ending;
            waitFrame = false;
            clickThrough = true;
            EnsureOverlayStyle(true);
            double d = fast ? 0.4 : 1.2;
            L(fast ? "关闭（跳过）" : "淡出");
            HideSubtitles();
            RampVolume(0, d);
            RampAlpha(0, d, Teardown);
        }

        public void Teardown()
        {
            if (phase == Phase.Done) return;
            phase = Phase.Done;
            if (tick != null) tick.Stop();
            foreach (var hk in hooks)
            {
                try { Native.UnhookWinEvent(hk); } catch { }
            }

            hooks.Clear();
            try
            {
                SystemEvents.SessionSwitch -= onSession;
                SystemEvents.DisplaySettingsChanged -= onDisplay;
            }
            catch
            {
            }

            DropCandidate();
            foreach (var m in new[] { intro, loopA, loopB, retiring })
            {
                if (m != null)
                {
                    try
                    {
                        m.Stop();
                        m.Close();
                    }
                    catch
                    {
                    }
                }
            }

            try
            {
                CloseSurface();
            }
            catch (Exception ex)
            {
                L("关浮层出错：" + ex.Message);
            }

            L("播放结束");
            if (onDone != null) onDone();
        }

        public bool Active
        {
            get { return phase != Phase.Done; }
        }

        /// 正在放开屏或循环背景（不算正在淡出关掉）
        public bool Playing
        {
            get { return phase == Phase.Intro || phase == Phase.Revealed; }
        }

        public bool InIntro
        {
            get { return phase == Phase.Intro; }
        }

        public bool CanPause
        {
            get { return phase == Phase.Revealed && !isStatic; }
        } // 静态背景时没有在放的视频

        public bool IsStatic
        {
            get { return isStatic; }
        }

        // ── #7：没人用电脑时暂停循环背景，不挡显示器熄屏 ──
        // WPF 的视频播放器（底层是 Windows Media Player）放视频时会一直告诉系统「有人在看视频」，显示器到点也不熄。
        // 循环背景只是装饰：没人操作够久就自动暂停（画面停在当前帧），播放器不放了系统才按电源设置熄屏；一碰键盘鼠标马上接着放。
        // 用户自己点的暂停不受影响，回来也不会被自动接着放
        public static int IdlePauseLeadSec = 15; // 离「关显示器时间」还剩这么多秒没人操作就暂停；熄屏时间不到 1 分钟时改为过一半就暂停
        long nextIdleCheckMs;
        long nextPowerReadMs;
        int displayOffSec;

        void CheckIdle(long now)
        {
            if (isStatic) return;
            if (now < nextIdleCheckMs) return;
            nextIdleCheckMs = now + 1000;
            if (now >= nextPowerReadMs)
            {
                displayOffSec = Native.DisplayOffAfterSec();
                nextPowerReadMs = now + 60000;
            }

            long idle = Native.IdleMs();
            if (idle < 0) return; // 读不到：不知道有没有人，原因保持原样
            long limit = displayOffSec >= 60 ? (displayOffSec - IdlePauseLeadSec) * 1000L : displayOffSec * 500L;
            bool away = displayOffSec > 0 && idle >= limit;
            SetAutoReason(AutoIdle, away, away ? "已 " + (idle / 1000) + " 秒没人操作（系统 " + displayOffSec + " 秒不操作关显示器），不挡熄屏"
                : displayOffSec > 0 ? "有人操作了" : "关显示器改成了「从不」");
        }

        // ── 暂停循环背景：画面停在当前这一帧，背景照样盖着；再点继续 ──
        // 暂停有两种来历，合起来算一个结果：
        //   用户手动暂停（userPaused）：自动逻辑永远不替他接着放；
        //   自动暂停原因（autoWhy）：没人操作（#7）、被上层窗口遮挡（#17）、目标窗口看不见，可以同时成立；任一成立就停，全部消失才自动接着放。
        // 用户在自动暂停期间手动点「继续」：当时成立的原因记进 autoMuted 先不管，等这个原因消失一次、再出现时才重新生效
        // （比如先露出来再被盖住），不会再「点了继续一秒后又被停掉」。
        // 托盘菜单只显示用户手动的暂停（Paused），自动暂停不显示
        const int AutoIdle = 1;
        const int AutoCovered = 2;
        const int AutoHidden = 4; // AutoHidden：目标窗口最小化、藏到托盘、切到别的桌面，浮层跟着藏起来的时候
        bool paused; // 播放器现在实际停着没有
        bool userPaused;
        public bool StartPaused; // 切换显卡重启前用户是手动暂停：出了第一帧后恢复成手动暂停
        int autoWhy;
        int autoMuted;

        public bool Paused
        {
            get { return userPaused; }
        }

        /// 用户在托盘菜单里点「暂停 / 继续」
        public void SetPaused(bool p)
        {
            if (phase != Phase.Revealed || isStatic) return;
            if (p && paused && !userPaused) L("自动暂停期间用户点了暂停：转成手动暂停，之后不会自动接着放");
            userPaused = p;
            if (!p) CheckCover(); // 先重新量一次遮挡：刚被盖住、每秒检查还没轮到时，也算在这次「继续」里，不会下一秒又被停掉
            int active = autoWhy & ~autoMuted;
            if (!p && active != 0)
            {
                L("用户手动继续：" + AutoWhyText(active) + "这个原因先不管，等它消失后再出现才重新自动暂停");
                autoMuted |= active & ~AutoHidden; // 「窗口看不见」不让手动继续压掉：看不见时在后台放也白放
            }

            ApplyPause(true);
        }

        /// 自动暂停原因成立 / 消失；CheckIdle、CheckCover、Follow 各自登记。读不到情况时调用方不要调，原因保持原样。
        /// 这里只登记，停不停由 Tick 里随后的 ApplyPause 统一决定（同一轮一个原因消失、另一个出现时不会先放一下再停）
        void SetAutoReason(int why, bool on, string log)
        {
            bool was = (autoWhy & why) != 0;
            if (on) autoWhy |= why;
            else
            {
                autoWhy &= ~why;
                autoMuted &= ~why;
            } // 原因消失：用户对它点过的「继续」也作废，下次再出现照常暂停

            if (on != was) L(log);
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
            // 四合一默认「浅色」走逐像素窗口，不经 waitFrame：循环还没出过画面时也算交接中，免得停在空画面上
            bool handoffPending = !hidden && (waitFrame || stillLeaving || (introGone && !loopFramed));
            bool autoDefer = !introGone || retiring != null || swapFrom != null || handoffPending;
            bool want = autoHidden || (userPaused && !handoffPending) || (active != 0 && !autoDefer);
            if (want == paused) return;
            if (want)
            {
                if (swapFrom != null) FinishSwap(); // 正在接缝：先接完
                if (handTo != null)
                {
                    handTo.Pause();
                    handTo.Position = TimeSpan.Zero;
                    handFrom = null;
                    handTo = null;
                } // 正在重叠交接：新的退回待命

                foreach (var m in new[] { intro, loopA, loopB, retiring }) // retiring：重建时还盖在最上面的旧画面（只有手动暂停会赶上它，自动暂停等重建完）
                {
                    if (m != null)
                    {
                        try { m.Pause(); } catch { }
                    }
                }

                paused = true;
            }
            else
            {
                paused = false;
                if (!introGone && intro != null) intro.Play(); // 开屏尾巴被暂停在半路：接着放完
                else if (activeLoop != null) activeLoop.Play();
                lastMoveMs = clock.ElapsedMilliseconds;
                lastPos = -1; // 卡住检测从现在重新算
            }

            bool manual = byUser || (want && userPaused);
            L((want ? "暂停循环背景" : "继续播放循环背景")
                + (manual ? "（手动）" : want ? "（自动：" + AutoWhyText(active) + "）" : "（自动）"));
            if (want) UpdateStatic(0.5); // 开着静态背景、开屏尾巴还没放完就暂停：等不到放完，直接定格到最后一帧
        }

        /// 测试用：把目标应用窗口那块屏幕截下来
        public void Snapshot(string path)
        {
            Native.RECT r = lastRect;
            int w = r.Right - r.Left;
            int h = r.Bottom - r.Top;
            if (w <= 0 || h <= 0) return;
            using (var bmp = new SD.Bitmap(w, h))
            {
                using (var g = SD.Graphics.FromImage(bmp))
                {
                    IntPtr dst = g.GetHdc();
                    IntPtr src = Native.GetDC(IntPtr.Zero);
                    Native.BitBlt(dst, 0, 0, w, h, src, r.Left, r.Top, 0x00CC0020 | 0x40000000); // SRCCOPY | CAPTUREBLT：分层窗口也拍进去
                    Native.ReleaseDC(IntPtr.Zero, src);
                    g.ReleaseHdc(dst);
                }

                bmp.Save(path, SD.Imaging.ImageFormat.Png);
            }

            // 点击穿透检查：窗口中心这一点，鼠标点下去会落到哪个窗口
            IntPtr hit = Native.WindowFromPoint(new Native.POINT
            {
                X = r.Left + w / 2,
                Y = r.Top + h / 2
            });
            IntPtr root = Native.GetAncestor(hit, 2 /*GA_ROOT*/);
            string who = root == overlayH ? "浮层" : root == Target.Hwnd ? "目标窗口" : ("其他 " + Native.ClassOf(root));
            L("截图 " + path + "  播放阶段=" + phase + " 透明度=" + alpha.ToString("0.00")
                + " 样式=0x" + Native.GetLong(overlayH, Native.GWL_EXSTYLE).ToString("X")
                + " 中心点击落到=" + who + " hit=" + (root == Target.Hwnd ? "target" : root == overlayH ? "overlay" : "other"));
        }
    }
}
