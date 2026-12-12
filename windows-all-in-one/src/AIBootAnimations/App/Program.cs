// AI 开机动画 · 合并版（Claude / ChatGPT / Antigravity / DeepSeek Harness 四合一）· Windows —— 外置浮层小程序
// 一个托盘图标统一控制四个开机动画：检测 Claude、ChatGPT（含 Codex）、Antigravity、DeepSeek Harness 启动 → 盖在各自的主窗口上播放各自的开屏动画
// → 进入循环帧后半透明、点击穿透，作为循环背景一直播放。不修改这四个应用的任何文件。
// 用系统自带的 .NET Framework 4.x 编译器编译（C# 5 语法），不需要装任何 SDK。
//
// 原作：wynneceles 的 ai-boot-animations（https://github.com/wynneceles/ai-boot-animations）
//   Windows 版 ClaudeBootAnimation.cs（v1.2.6）、GPTBootAnimation.cs（gpt-v1.2.5）、AntigravityBootAnimation.cs（gemini-v1.1.0）、DeepSeekBootAnimation.cs，
//   原始文件在原作者仓库的 claude/ codex/ antigravity/ deepseek/ 各自的 windows/src 里（单独发布时另存了一份在 upstream\）。
// Copyright (C) 2026 wynneceles
//
// 修改说明：
//   2026-11-27 把原来三个独立的小程序合并成一个。三个版本之间不同的地方（目标进程、素材、字幕、
//     进入循环帧的时间点、托盘图标、文字）收进 Profile；共用一个托盘图标、一个设置窗口、一个开机自启。
//     播放逻辑（Show 类）保持原样，只是改成按 Profile 取素材、日志加上应用名前缀。开屏音量默认改为 0（静音）。
//   2026-11-27 设置改成三个应用共用一份 settings.json，每个应用用勾选框开关；「启动设置」窗口重做（SettingsView.xaml）；
//     点窗口的关闭按钮时可选缩到托盘或完全退出；改为按每块屏幕各自的 DPI 定位（Per-Monitor V2），
//     并且每一帧校正浮层位置，换屏幕、改缩放后不再错位。
//   2026-11-27 循环背景新增「背景适配」：浅色 / 深色 / 原样（ContrastBackground.hlsl：在原样画面上按每段动画的星空亮度
//     去背景，再加饱和、加对比调色；只作用于循环背景，开屏动画始终原样播放）；循环背景预设不透明度 10%；
//     去掉右上角的「跳过」，开屏时点画面任意位置即跳过。
//   2026-11-27 背景适配只留浅色 / 原样；「关闭窗口时」移到左栏，次要功能收进右下角「设定」小菜单；
//     托盘右键菜单改成 WPF 小窗口（TrayMenu.xaml，只有「启动设置 / 退出」）；exe 加上程序图标（Icons.Logo → app.ico）。
//
//   2026-11-28 同步 Windows 单独版的播放器换新、分层外壳、窗口事件和性能采样，加入 DeepSeek Harness。
//   2026-11-28 托盘右键改成两级菜单：一级选应用，二级是原版单独小程序那套设置（去掉 TrayMenu.xaml）；
//     播放开屏、保留背景、不透明度、音量可以每个应用单独设（没单独设的跟着「启动设置」里的总设置）；
//     托盘图标和程序图标改用 Claude 版的三颗金色小星星。安装时发现原版小程序先问再卸。
//     右键菜单只列这台电脑上装了的应用（装了几个就有几个）。
//   2026-12-05 同步 Windows 单独版到 main（2ea3038）：「背景停在开屏最后一帧」静态背景（#13）；没人操作快到熄屏时、
//     浮层被上层窗口盖住九成以上时、目标窗口看不见时自动暂停循环背景，手动暂停 / 继续优先（#7、#17）；浮层显示后挪回
//     目标窗口正上方（#16）；双显卡可在托盘和「设定」里切换渲染显卡，切完自动重启并接着放（#9）。
//     静态背景按应用可单独设（托盘二级菜单），总开关在「启动设置」左栏。
//
// 本程序以 GNU GPL v3 发布，见 LICENSE。修改版同样以 GPL-3.0 授权，并保留原作者署名。
// This program is free software under the GNU General Public License v3.

using System;
using System.Diagnostics;
using System.Threading;
using System.Windows.Threading;
using AIBootAnimations.Utils;

namespace AIBootAnimations.App
{
    public static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
            Native.EnablePerMonitorDpi(); // 清单里已声明 PerMonitorV2，这里是保险
            return Run(args);
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static int Run(string[] args)
        {
            GpuPref.Ensure(); // 要在 WPF 建立显卡渲染之前设好
            bool test = Array.IndexOf(args, "--target-title") >= 0 || Array.IndexOf(args, "--render-subtitle") >= 0
                || Array.IndexOf(args, "--render-icons") >= 0 || Array.IndexOf(args, "--render-settings") >= 0
                || Array.IndexOf(args, "--render-contrast") >= 0 || Array.IndexOf(args, "--render-ico") >= 0
                || Array.IndexOf(args, "--render-traymenu") >= 0 || Array.IndexOf(args, "--bench") >= 0;
            Mutex mutex = null;
            EventWaitHandle showEvent = null;
            int ri = Array.IndexOf(args, "--restart-after");
            if (ri >= 0 && ri + 1 < args.Length)
            {
                // 切换渲染显卡后的重启：等旧的那个完全退出（单实例锁放掉）再往下走
                int oldPid;
                if (int.TryParse(args[ri + 1], out oldPid))
                    try
                    {
                        using (var old = Process.GetProcessById(oldPid))
                        {
                            old.WaitForExit(8000);
                        }
                    }
                    catch
                    {
                    }
            }

            if (!test)
            {
                bool created;
                mutex = new Mutex(true, @"Local\AIBootAnimations.merged", out created);
                showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\AIBootAnimations.merged.show");
                if (!created)
                {
                    // 已经在运行：再打开一次 = 弹出「启动设置」
                    showEvent.Set();
                    return 0;
                }
            }

            AppDomain.CurrentDomain.UnhandledException += delegate (object s, UnhandledExceptionEventArgs e) { Log.W("崩溃：" + e.ExceptionObject); };
            var app = new App(args);
            app.DispatcherUnhandledException += delegate (object s, DispatcherUnhandledExceptionEventArgs e)
            {
                Log.W("出错：" + e.Exception);
                e.Handled = true;
            };
            if (showEvent != null)
            {
                var ev = showEvent;
                var th = new Thread(delegate ()
                {
                    while (true)
                    {
                        ev.WaitOne();
                        app.Dispatcher.BeginInvoke(new Action(delegate { app.OpenSettings(); }));
                    }
                })
                {
                    IsBackground = true
                };
                th.Start();
            }

            int code = app.Run();
            GC.KeepAlive(mutex);
            return code;
        }
    }
}
