using System;
using System.Diagnostics;
using System.Windows.Threading;
using AIBootAnimations.Utils;
using WF = System.Windows.Forms;

namespace AIBootAnimations.App
{
    public partial class App
    {
        DispatcherTimer watch;

        void StartWatching()
        {
            // 本程序启动时应用已经开着：不补播。
            // 不能只看「看得见的窗口」——应用当时要是最小化或缩在托盘里，窗口找不到，之后一还原就会被当成新启动、
            // 又播一遍开机动画。所以把这几个应用现有的所有进程都记下来，只有真正新开的进程才播
            foreach (var proc in Process.GetProcesses())
            {
                using (proc)
                {
                    try
                    {
                        string name = proc.ProcessName;
                        foreach (var p in Profiles)
                        {
                            if (p.MatchesProcess(name)) p.SeenPids.Add((uint)proc.Id);
                        }
                    }
                    catch (InvalidOperationException)
                    {
                    } // 枚举后进程已经退出
                    catch (System.ComponentModel.Win32Exception)
                    {
                    } // 受保护的系统进程
                }
            }

            foreach (var p in Profiles)
            {
                var t0 = Finder.Find(p);
                if (t0.Valid) p.SeenPids.Add(t0.Pid);
                if (p.SeenPids.Count > 0) Log.W(p.AppName + " 已经在运行，不补播");
            }

            ResumeAfterGpuRestart();
            watch = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(400)
            };
            watch.Tick += delegate { Watch(); };
            watch.Start();
        }

        // 每 0.4 秒看一眼：四个应用有没有新开（新的进程号 = 新启动）
        void Watch()
        {
            foreach (var p in Profiles)
            {
                var t = Finder.Find(p);
                if (!t.Valid || p.SeenPids.Contains(t.Pid)) continue;
                p.SeenPids.Add(t.Pid);
                ReloadSettings();
                bool on = Settings.Of(p).Enabled;
                var cfg = Settings.ConfigFor(p);
                Log.W("检测到 " + p.AppName + " 启动 pid=" + t.Pid + "，启用=" + on + " 开屏=" + cfg.PlayIntro + " 循环背景=" + cfg.LoopBackground);
                if (!on || (!cfg.PlayIntro && !cfg.LoopBackground)) continue;
                Start(p, t, cfg.PlayIntro);
            }
        }

        void Start(Profile p, Target t, bool withIntro)
        {
            if (p.Current != null) p.Current.Teardown();
            Show s = null;
            s = new Show(p, t, Settings.ConfigFor(p), withIntro, delegate { if (p.Current == s) p.Current = null; });
            p.Current = s.Active ? s : null;
        }

        bool StartOnCurrent(Profile p, bool withIntro)
        {
            var t = Finder.Find(p);
            if (!t.Valid)
            {
                if (!testMode && tray != null) tray.ShowBalloonTip(3000, "启动设置", "没找到 " + p.AppName + " 窗口，先把 " + p.AppName + " 打开吧。", WF.ToolTipIcon.Info);
                return false;
            }

            p.SeenPids.Add(t.Pid);
            Start(p, t, withIntro);
            return true;
        }

        public void PreviewIntro(Profile p)
        { StartOnCurrent(p, true); }

        public void PreviewLoop(Profile p)
        { StartOnCurrent(p, false); }

        public void StopShow(Profile p)
        { if (p.Current != null) p.Current.Finish(true); }

        public void StopAll()
        {
            foreach (var p in Profiles)
            {
                StopShow(p);
            }
        }
    }
}
