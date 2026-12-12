using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Windows.Media;
using System.Windows.Threading;
using AIBootAnimations.Utils;

namespace AIBootAnimations.App
{
    public partial class App
    {
        bool testMode;
        Profile testProfile;

        void ConfigureDiagnostics()
        {
            Finder.TestTitle = Arg("--target-title");
            testMode = Finder.TestTitle != null || Has("--bench");
            testProfile = FindProfile(Arg("--profile")) ?? Profiles[0];
            Dev.LoopCutSec = ArgD("--loop-cut", Dev.LoopCutSec);
            Dev.StallTestSec = ArgD("--stall-test", Dev.StallTestSec);
            Dev.RecycleEvery = (int)ArgD("--recycle-every", Dev.RecycleEvery);
            Dev.HeartbeatSec = ArgD("--heartbeat", Dev.HeartbeatSec);
            Dev.StandbyFailEvery = (int)ArgD("--standby-fail-test", Dev.StandbyFailEvery);
            Dev.PerfSec = ArgD("--perf-log", Dev.PerfSec);
            string mode = Arg("--overlay-mode");
            if (mode == "hosted" || mode == "perpixel" || mode == "opaque") Dev.OverlayMode = mode;
            if (Dev.PerfSec > 0)
            {
                var samples = new Perf();
                samples.Sample();
                var timer = new DispatcherTimer
                {
                    Interval = TimeSpan.FromSeconds(Dev.PerfSec)
                };
                timer.Tick += delegate { Log.W("性能：" + samples.Sample()); };
                timer.Start();
            }

            bool noScale;
            AppContext.TryGetSwitch("Switch.System.Windows.DoNotScaleForDpiChanges", out noScale);
            Log.W("启动 " + string.Join(" ", args) + "  程序目录 " + BaseDir + "  DPI 模式：" + Native.DpiModeName() + "  WPF 按屏幕缩放：" + (noScale ? "关" : "开")
                + "  显卡渲染等级 " + (RenderCapability.Tier >> 16) + "  浮层 " + Dev.OverlayMode);
        }

        double ArgD(string name, double def)
        {
            double v;
            var s = Arg(name);
            return s != null && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : def;
        }

        Profile FindProfile(string key)
        {
            if (key == null) return null;
            foreach (var p in Profiles)
            {
                if (string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase)) return p;
            }

            return null;
        }

        // ── 测试：--target-title 窗口标题 [--profile claude|gpt|antigravity|deepseek]，用指定应用的素材盖在那个窗口上 ──
        void RunTest()
        {
            var p = testProfile;
            string mode = Arg("--play") ?? "intro";
            double exitAfter = double.Parse(Arg("--exit-after") ?? "30", CultureInfo.InvariantCulture);
            string shotDir = Arg("--shot-dir");
            string shots = Arg("--shot-at");
            string skip = Arg("--test-skip");
            var startAt = DateTime.Now;
            var timer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(100)
            };
            bool started = false;
            bool skipped = false;
            var pending = new List<double>();
            if (shots != null)
                foreach (var s in shots.Split(','))
                {
                    pending.Add(double.Parse(s, CultureInfo.InvariantCulture));
                }

            DateTime showStart = DateTime.Now;
            timer.Tick += delegate
            {
                if (!started)
                {
                    if (StartOnCurrent(p, mode != "loop"))
                    {
                        started = true;
                        showStart = DateTime.Now;
                    }
                    else if ((DateTime.Now - startAt).TotalSeconds > 15)
                    {
                        Log.W("测试：找不到目标窗口");
                        Quit();
                    }

                    return;
                }

                double el = (DateTime.Now - showStart).TotalSeconds;
                var show = p.Current;
                if (skip != null && !skipped && el >= double.Parse(skip, CultureInfo.InvariantCulture) && show != null)
                {
                    skipped = true;
                    show.SkipIntro();
                }

                for (int i = pending.Count - 1; i >= 0; i--)
                {
                    if (el >= pending[i] && show != null && shotDir != null)
                    {
                        double at = pending[i];
                        pending.RemoveAt(i);
                        try
                        {
                            Directory.CreateDirectory(shotDir);
                            show.Snapshot(Path.Combine(shotDir, "shot_" + at.ToString("00.0", CultureInfo.InvariantCulture) + ".png"));
                        }
                        catch (Exception ex)
                        {
                            Log.W("截图失败：" + ex.Message);
                        }
                    }
                }

                if (el >= exitAfter)
                {
                    timer.Stop();
                    if (show != null) show.Teardown();
                    Log.W("测试结束");
                    Quit();
                }
            };
            timer.Start();
        }
    }
}
