using System;
using System.Diagnostics;
using System.Windows;
using AIBootAnimations.Settings;
using AIBootAnimations.Utils;
using SharedSettings = AIBootAnimations.Settings.Settings;
using WF = System.Windows.Forms;

namespace AIBootAnimations.App
{
    public partial class App
    {
        public SharedSettings Settings;
        SettingsWindow win;

        void ReloadSettings()
        { Settings = SharedSettings.Load(Profiles); }

        public void OpenConfigFolder()
        {
            Settings.Save();
            try { Process.Start("explorer.exe", "\"" + SharedSettings.Dir + "\""); } catch { }
        }

        /// 改设置：存盘、马上作用到正在播放的动画、刷新设置窗口（from 是发起修改的那个，不用刷它自己）
        public void Change(Action<SharedSettings> change, object from)
        {
            bool pi = Settings.PlayIntro;
            bool lb = Settings.LoopBackground;
            bool sbg = Settings.StaticBackground;
            double ra = Settings.ResidualAlpha;
            double iv = Settings.IntroVolume;
            change(Settings);
            foreach (var a in Settings.Apps.Values)
            {
                if (Settings.PlayIntro != pi) a.PlayIntro = null;
                if (Settings.LoopBackground != lb) a.LoopBackground = null;
                if (Settings.StaticBackground != sbg) a.StaticBackground = null;
                if (Settings.ResidualAlpha != ra) a.ResidualAlpha = null;
                if (Settings.IntroVolume != iv) a.IntroVolume = null;
            }

            Settings.Save();
            ApplyToShows();
            if (win != null && from != win) win.Refresh();
        }

        /// 托盘二级菜单改某个应用自己的设置：存盘、作用到它正在放的那一场、刷新设置窗口
        void ChangeApp(Profile p, Action<AppSettings> change)
        {
            change(Settings.Of(p));
            Settings.Save();
            ApplyToShows();
            if (win != null) win.Refresh();
        }

        void ApplyToShows()
        {
            foreach (var p in Profiles)
            {
                if (p.Current == null) continue;
                if (!Settings.Of(p).Enabled)
                {
                    p.Current.Finish(false);
                    continue;
                } // 取消勾选：正在放的那一场淡出

                p.Current.Apply(Settings.ConfigFor(p));
            }
        }

        public void OpenSettings()
        {
            ReloadSettings();
            if (win == null)
            {
                win = new SettingsWindow(this);
                win.Closed += delegate { win = null; };
            }
            else win.Refresh();
            win.Show();
            if (win.WindowState == WindowState.Minimized) win.WindowState = WindowState.Normal;
            win.Activate();
        }

        /// 点「启动设置」的关闭按钮：按设置缩到托盘，或者完全退出
        public void OnSettingsClosing(SettingsWindow w, System.ComponentModel.CancelEventArgs e)
        {
            if (w != win || exiting) return;
            if (Settings.CloseAction == "exit")
            {
                Log.W("关闭启动设置：完全退出");
                Dispatcher.BeginInvoke(new Action(Quit));
                return;
            }

            if (!Settings.TrayTipShown && tray != null)
            {
                Settings.TrayTipShown = true;
                Settings.Save();
                tray.ShowBalloonTip(5000, "启动设置", "已缩小到右下角托盘，开机动画继续在后台运行。\n想完全退出：托盘图标右键 →「退出」。", WF.ToolTipIcon.Info);
            }
        }
    }
}
