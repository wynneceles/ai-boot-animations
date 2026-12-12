using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows.Threading;
using Microsoft.Win32;
using AIBootAnimations.Settings;
using AIBootAnimations.Utils;
using SD = System.Drawing;
using WF = System.Windows.Forms;

namespace AIBootAnimations.App
{
    public partial class App
    {
        WF.NotifyIcon tray;
        WF.ContextMenuStrip trayMenu;

        // ── 托盘：一个图标。左键打开「启动设置」，右键是一个小菜单（启动设置、各场暂停/继续、退出）──
        void SetupTray()
        {
            tray = new WF.NotifyIcon
            {
                Icon = SD.Icon.FromHandle(Icons.Render(Icons.Claude, 32).GetHicon()),
                Text = "开机动画 · Claude / ChatGPT / Antigravity / DeepSeek Harness",
                Visible = true
            };
            tray.MouseUp += delegate (object s, WF.MouseEventArgs ev) { if (ev.Button == WF.MouseButtons.Left) OpenSettings(); };
            // 右键菜单常挂在托盘图标上（系统负责弹出和摆位置），每次打开前按当前状态重新生成
            trayMenu = new WF.ContextMenuStrip();
            trayMenu.Opening += delegate { BuildTrayMenu(); };
            tray.ContextMenuStrip = trayMenu;
        }

        /// 右键两级菜单：一级先选应用（开着的后面带 ●），二级是原来单独版的那一整套
        void BuildTrayMenu()
        {
            ReloadSettings();
            var old = new List<WF.ToolStripItem>();
            foreach (WF.ToolStripItem i in trayMenu.Items)
            {
                old.Add(i);
            }

            trayMenu.Items.Clear();
            foreach (var i in old)
            {
                i.Dispose();
            }

            // 装了几个应用就显示几个入口；一个都认不出来时全显示，免得菜单空着
            var shown = Profiles.Where(Installed).ToList();
            if (shown.Count == 0) shown = Profiles;
            foreach (var p in shown)
            {
                trayMenu.Items.Add(AppMenu(p));
            }

            trayMenu.Items.Add(new WF.ToolStripSeparator());
            if (GpuPref.HasChoice())
            {
                var gpu = new WF.ToolStripMenuItem("渲染显卡");
                int cur = GpuPref.Current();
                for (int i = 0; i < GpuPref.Names.Length; i++)
                {
                    int pref = i;
                    gpu.DropDownItems.Add(new WF.ToolStripMenuItem(GpuPref.Names[i], null, delegate { SetGpu(pref); })
                    {
                        Checked = i == cur
                    });
                }

                trayMenu.Items.Add(gpu);
            }

            trayMenu.Items.Add("启动设置…", null, delegate { OpenSettings(); });
            trayMenu.Items.Add("打开设置文件夹…", null, delegate { OpenConfigFolder(); });
            trayMenu.Items.Add("卸载开机动画…", null, delegate { Uninstall(); });
            trayMenu.Items.Add("退出", null, delegate { Quit(); });
        }

        /// 这台电脑上装没装这个应用：正开着 / 正在放动画，或者在「已安装的应用」列表（卸载信息）里，或者是商店版（MSIX）应用
        bool Installed(Profile p)
        {
            if (p.Current != null || Finder.Find(p).Valid) return true;
            string[] hints = InstallHints(p.Key);
            try
            {
                string[] roots =
                {
                    @"Software\Microsoft\Windows\CurrentVersion\Uninstall",
                    @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"
                };
                foreach (var hive in new[] { Registry.CurrentUser, Registry.LocalMachine })
                {
                    foreach (var root in roots)
                    {
                        using (var k = hive.OpenSubKey(root))
                        {
                            if (k == null) continue;
                            foreach (var n in k.GetSubKeyNames())
                            {
                                using (var sub = k.OpenSubKey(n))
                                {
                                    var name = sub == null ? null : sub.GetValue("DisplayName") as string;
                                    if (name != null && Matches(name, hints)) return true;
                                }
                            }
                        }
                    }
                }

                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages"))
                {
                    if (k != null)
                        foreach (var n in k.GetSubKeyNames())
                        {
                            if (Matches(n, hints)) return true;
                        }
                }
            }
            catch (Exception e)
            {
                Log.W("查 " + p.AppName + " 装没装时出错：" + e.Message);
            }

            return false;
        }

        static string[] InstallHints(string key)
        {
            switch (key)
            {
                case "claude":
                    return new[] { "Claude" };
                case "gpt":
                    return new[] { "OpenAI.Codex", "OpenAI.ChatGPT", "ChatGPT" };
                case "antigravity":
                    return new[] { "Antigravity" };
                case "deepseek":
                    return new[] { "DeepSeek" };
                default:
                    return new string[0];
            }
        }

        static bool Matches(string name, string[] hints)
        {
            foreach (var h in hints)
            {
                if (name.IndexOf(h, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }

            return false;
        }

        static string ShortName(Profile p)
        { return p.Title.Replace(" 开机动画", ""); }

        WF.ToolStripMenuItem AppMenu(Profile p)
        {
            var a = Settings.Of(p);
            var cfg = Settings.ConfigFor(p);
            bool running = p.Current != null || Finder.Find(p).Valid;
            var top = new WF.ToolStripMenuItem(ShortName(p) + (running ? "  ●" : ""));
            var d = top.DropDownItems;
            d.Add(new WF.ToolStripLabel("打开 " + p.AppName + " 时")
            {
                Enabled = false
            });
            var intro = new WF.ToolStripMenuItem("播放开屏动画")
            {
                Checked = a.Enabled && cfg.PlayIntro
            };
            intro.Click += delegate
            {
                bool v = !intro.Checked;
                ChangeApp(p, delegate (AppSettings x)
                {
                    x.PlayIntro = v;
                    if (v) x.Enabled = true;
                });
            };
            var loop = new WF.ToolStripMenuItem("保留循环背景")
            {
                Checked = a.Enabled && cfg.LoopBackground
            };
            loop.Click += delegate
            {
                bool v = !loop.Checked;
                ChangeApp(p, delegate (AppSettings x)
                {
                    x.LoopBackground = v;
                    if (v) x.Enabled = true;
                });
            };
            // 勾不勾按设置本身显示、按设置本身切换（不跟「启用」绑：停用的应用手动开着背景时也要能来回切）
            bool statOn = cfg.StaticBackground;
            var stat = new WF.ToolStripMenuItem("背景停在开屏最后一帧")
            {
                Checked = statOn
            };
            stat.Click += delegate { ChangeApp(p, delegate (AppSettings x) { x.StaticBackground = !statOn; }); };
            d.Add(intro);
            d.Add(loop);
            d.Add(stat);
            d.Add(new WF.ToolStripSeparator());
            var alphaLabel = new WF.ToolStripLabel();
            var alphaBar = MakeBar(80, (int)Math.Round(cfg.ResidualAlpha * 100));
            alphaLabel.Text = "背景不透明度  " + alphaBar.Value + "%";
            alphaBar.ValueChanged += delegate
            {
                alphaLabel.Text = "背景不透明度  " + alphaBar.Value + "%";
                double v = alphaBar.Value / 100.0;
                ChangeApp(p, delegate (AppSettings x) { x.ResidualAlpha = v; });
            };
            var volLabel = new WF.ToolStripLabel();
            var volBar = MakeBar(100, (int)Math.Round(cfg.IntroVolume * 100));
            volLabel.Text = "开屏音量  " + volBar.Value + "%";
            volBar.ValueChanged += delegate
            {
                volLabel.Text = "开屏音量  " + volBar.Value + "%";
                double v = volBar.Value / 100.0;
                ChangeApp(p, delegate (AppSettings x) { x.IntroVolume = v; });
            };
            d.Add(alphaLabel);
            d.Add(new WF.ToolStripControlHost(alphaBar));
            d.Add(volLabel);
            d.Add(new WF.ToolStripControlHost(volBar));
            d.Add(new WF.ToolStripSeparator());
            d.Add(new WF.ToolStripLabel("现在，在 " + p.AppName + " 窗口上")
            {
                Enabled = false
            });
            d.Add("播放一次开屏动画", null, delegate { PreviewIntro(p); });
            var show = p.Current;
            d.Add(show == null ? "开启循环背景" : "关掉动画 / 循环背景", null, delegate
            {
                if (p.Current != null) StopShow(p);
                else PreviewLoop(p);
            });
            var pause = new WF.ToolStripMenuItem(show != null && show.Paused ? "继续播放循环背景" : "暂停循环背景")
            {
                Enabled = show != null && show.CanPause
            };
            pause.Click += delegate { if (p.Current == show && show != null && show.CanPause) show.SetPaused(!show.Paused); };
            d.Add(pause);
            return top;
        }

        static WF.TrackBar MakeBar(int max, int value)
        {
            return new WF.TrackBar
            {
                Minimum = 0,
                Maximum = max,
                Value = Math.Max(0, Math.Min(max, value)),
                TickStyle = WF.TickStyle.None,
                Width = 200,
                AutoSize = false,
                Height = 28,
                SmallChange = 1,
                LargeChange = 5
            };
        }

        void ScheduleTrayPromotion()
        {
            var promote = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(6)
            };
            promote.Tick += delegate
            {
                promote.Stop();
                PromoteTrayIcon();
            };
            promote.Start();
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
                            if (k.GetValue("IsPromoted") == null)
                            {
                                k.SetValue("IsPromoted", 1, RegistryValueKind.DWord);
                                Log.W("托盘图标设为常显");
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Log.W("托盘图标常显设置失败：" + ex.Message);
            }
        }

        void DisposeTray()
        {
            if (trayMenu != null)
            {
                try { trayMenu.Dispose(); } catch { }
            }

            if (tray != null)
            {
                tray.Visible = false;
                tray.Dispose();
                tray = null;
            }
        }
    }
}
