using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using AIBootAnimations.Utils;

namespace AIBootAnimations.App
{
    public partial class App
    {
        /// 换渲染显卡：显卡是程序启动时定下的，所以写好设置后重启小程序。正在放的循环背景重启后接着放（手动暂停的仍是暂停）
        public void SetGpu(int pref)
        {
            if (pref == GpuPref.Current()) return;
            var r = MessageBox.Show("改成「" + GpuPref.Name(pref) + "」需要重启这个小程序（一两秒），正在放的循环背景会接着放。\n\n"
                + "哪个更省电、更流畅因电脑而异：换完可以在任务管理器里看看 CPU 占用，不合适再换回来。",
                "切换渲染显卡", MessageBoxButton.OKCancel, MessageBoxImage.Question);
            if (r != MessageBoxResult.OK)
            {
                if (win != null) win.Refresh();
                return;
            }

            if (!GpuPref.Set(pref))
            {
                MessageBox.Show("没改成，详情见日志。", "切换渲染显卡");
                return;
            }

            var resume = new List<string>();
            var pausedKeys = new List<string>();
            foreach (var p in Profiles)
            {
                if (p.Current != null && p.Current.Playing)
                {
                    resume.Add(p.Key);
                    if (p.Current.Paused) pausedKeys.Add(p.Key);
                }
            }

            for (int i = 0; i < resume.Count; i++)
            {
                var pr = Profiles.First(x => x.Key == resume[i]);
                // 带上进程号和窗口句柄：重启后只接回原来那一个窗口，不接到同应用的别的窗口
                resume[i] += ":" + pr.Current.Target.Pid + ":" + pr.Current.Target.Hwnd.ToInt64();
            }

            string a = "--restart-after " + Process.GetCurrentProcess().Id
                + (resume.Count > 0 ? " --resume-loop " + string.Join(",", resume) : "")
                + (pausedKeys.Count > 0 ? " --paused " + string.Join(",", pausedKeys) : "")
                + (win != null && win.IsVisible ? " --settings" : "");
            try
            {
                Process.Start(new ProcessStartInfo(Process.GetCurrentProcess().MainModule.FileName, a)
                {
                    UseShellExecute = false
                });
            }
            catch (Exception ex)
            {
                Log.W("重启失败：" + ex.Message);
                MessageBox.Show("设置已保存，下次启动生效。", "切换渲染显卡");
                return;
            }

            Log.W("为切换渲染显卡重启 " + a);
            Quit();
        }

        void ResumeAfterGpuRestart()
        {
            // 切换显卡重启前正在放的：接着放循环背景（手动暂停的出了第一帧后恢复成暂停）
            var resumeKeys = (Arg("--resume-loop") ?? "").Split(',');
            var pausedKeys = (Arg("--paused") ?? "").Split(',');
            foreach (var p in Profiles)
            {
                // 每项是「应用键:进程号:窗口句柄」；没勾「启用」但手动开着的背景也接着放
                string entry = resumeKeys.FirstOrDefault(x => x.StartsWith(p.Key + ":", StringComparison.Ordinal));
                if (entry == null) continue;
                var parts = entry.Split(':');
                uint wantPid;
                uint gotPid;
                long hv;
                if (parts.Length != 3 || !uint.TryParse(parts[1], out wantPid) || !long.TryParse(parts[2], out hv)) continue;
                var h = new IntPtr(hv);
                // 按原窗口句柄找：窗口还在、还是原来那个进程的、看得见，才接着放
                bool same = Native.IsWindow(h) && Native.GetWindowThreadProcessId(h, out gotPid) != 0 && gotPid == wantPid
                    && Native.IsWindowVisible(h) && !Native.IsIconic(h) && !Native.Cloaked(h);
                if (!same)
                {
                    Log.W(p.AppName + "：切显卡前的窗口现在找不到或看不见，不接着放");
                    continue;
                }

                var t0 = new Target
                {
                    Hwnd = h,
                    Pid = wantPid
                };
                p.SeenPids.Add(wantPid);
                Start(p, t0, false);
                if (p.Current != null && Array.IndexOf(pausedKeys, p.Key) >= 0) p.Current.StartPaused = true;
            }
        }
    }
}
