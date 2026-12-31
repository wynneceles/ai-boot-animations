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
//   2026-12-21 回收开屏、长暂停时的待命播放器和托盘图标资源。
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
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Threading;
using Microsoft.Win32;
using WF = System.Windows.Forms;
using SD = System.Drawing;

[assembly: System.Reflection.AssemblyFileVersion(AIBootAnimations.AppInfo.Version)]
[assembly: System.Reflection.AssemblyInformationalVersion(AIBootAnimations.AppInfo.Version)]

namespace AIBootAnimations
{
    /// 版本号：发版时改这里，要和发布的 tag（aio-win-v1.2.3 里的 1.2.3）一致，release.sh 会核对。托盘「检查更新」拿它和 GitHub 上的最新版比
    public static class AppInfo { public const string Version = "1.3.0"; }

    // ───────────────────────── 四个应用 ─────────────────────────

    public class Subtitle
    {
        public string Text; public double Start; public double End;
        public Subtitle(string t, double s, double e) { Text = t; Start = s; End = e; }
    }

    /// 一个目标应用。各应用的进程、素材和动画参数集中在这里
    public class Profile
    {
        public string Key;               // 设置里的名字和素材子文件夹：claude / gpt / antigravity / deepseek
        public string Title;             // 原小程序的名字
        public string AppName;           // 设置与日志里显示的目标应用名
        public double KeyLo, KeyHi;      // 循环背景去背景的亮度阈值：低于 KeyLo 的星空透明，高于 KeyHi 的人物保留（按各自星空亮度量出来的）
        public string[] ProcessNames;    // 目标窗口所属的进程名（不带 .exe）
        public bool IgnoreProcessSeparators;
        public bool RequireChromeClass;  // Claude 版只认 Electron 主窗口类名 Chrome_WidgetWin_1
        public string OverlayTitle;      // 浮层窗口标题
        public double FadeStartSeconds;  // 成片里进入循环帧的时间点（各动画不同）
        public bool ShowSubtitles;       // Gemini 成片已经烧录了字幕，程序不再另画
        public Subtitle[] Subtitles;
        public Action<SD.Graphics> DrawIcon;
        // 能选哪几套动画（目前只有 GPT 有第二套「龙娘拔剑」）；null = 只有一套
        public string[] AnimKeys, AnimTitles;
        public double SwordFadeStartSeconds, SwordFadeDurationSeconds;
        public Subtitle[] SwordSubtitles;
        public bool HasAnim(string k) { return AnimKeys != null && Array.IndexOf(AnimKeys, k) >= 0; }
        public string AnimTitle(string k) { int i = AnimKeys == null ? -1 : Array.IndexOf(AnimKeys, k); return i >= 0 ? AnimTitles[i] : k; }
        /// 这一套的素材在不在（塔罗是原版，总在）
        public bool AnimAvailable(string k, bool loop)
        {
            if (k == "moon")
                return HasAnim(k) && (loop ? File.Exists(Path.Combine(AssetsDir, "loop_moon.mp4")) ||
                    File.Exists(Path.Combine(AssetsDir, "loop_moon-x2.mp4")) : File.Exists(Path.Combine(AssetsDir, "intro_moon.mp4")));
            if (k != "sword") return true;
            if (!HasAnim("sword")) return false;
            Func<string, bool> has = delegate (string f) { return File.Exists(Path.Combine(AssetsDir, f)); };
            return loop ? has("loop_sword-x2.mp4") || has("loop_sword.mp4") : has("intro_sword.mp4");
        }

        // ── 运行时状态 ──
        public Show Current;                                   // 正在播放的那一场
        public readonly HashSet<uint> SeenPids = new HashSet<uint>();
        public SD.Bitmap IconBitmap;                           // 托盘菜单用
        public ImageSource IconImage;                          // 设置窗口用（高清）

        public string AssetsDir { get { return Path.Combine(App.AssetsRoot, Key); } }

        public bool MatchesProcess(string name)
        {
            if (IgnoreProcessSeparators) name = name.Replace(" ", "").Replace("-", "").Replace("_", "");
            return Array.Exists(ProcessNames, delegate (string n) { return string.Equals(n, name, StringComparison.OrdinalIgnoreCase); });
        }

        public List<Subtitle> MakeSubtitles()
        {
            var list = new List<Subtitle>();
            foreach (var s in Subtitles) list.Add(new Subtitle(s.Text, s.Start, s.End));
            return list;
        }

        public static List<Profile> All()
        {
            return new List<Profile>
            {
                new Profile
                {
                    Key = "claude", Title = "Claude 开机动画", AppName = "Claude",
                    KeyLo = 0.14, KeyHi = 0.26,   // 暖棕色星空，亮度大多在 0~0.16
                    ProcessNames = new[] { "claude" }, RequireChromeClass = true,
                    OverlayTitle = "Claude Boot Animation",
                    FadeStartSeconds = 10.767, ShowSubtitles = true,
                    Subtitles = new[] {
                        new Subtitle("Under the moonlight... the blade awakens.", 4.087, 7.189),
                        new Subtitle("I am Claude. Ask me anything.", 8.281, 11.3),
                    },
                    DrawIcon = Icons.Claude
                },
                new Profile
                {
                    // ChatGPT 桌面端（Windows 上和 Codex 是同一个应用，包名 OpenAI.Codex，窗口进程 ChatGPT.exe）；单独装的 Codex 窗口进程可能叫 Codex.exe
                    Key = "gpt", Title = "GPT 开机动画", AppName = "ChatGPT",
                    KeyLo = 0.06, KeyHi = 0.16,   // 近乎纯黑的星空，亮度大多在 0~0.04
                    ProcessNames = new[] { "chatgpt", "codex" },
                    OverlayTitle = "GPT Boot Animation",
                    FadeStartSeconds = 11.4, ShowSubtitles = true,  // 甩牌落定后第 342 帧
                    Subtitles = new[] {
                        new Subtitle("Every answer... is already in my hand.", 3.2, 7.2),
                        new Subtitle("All I lack... is your question.", 8.65, 11.6),
                    },
                    // 第二套「龙娘拔剑」：素材 intro_sword / loop_sword；最后 1 秒剑光扫过（9.4–10.35s），浮层跟着先慢后快淡出
                    AnimKeys = new[] { "tarot", "sword" }, AnimTitles = new[] { "龙娘塔罗", "龙娘拔剑" },
                    SwordFadeStartSeconds = 9.4, SwordFadeDurationSeconds = 0.95,
                    SwordSubtitles = new[] {
                        new Subtitle("The storm has passed...", 5.1, 6.6),
                        new Subtitle("Now, I'm listening.", 7.0, 8.3),
                    },
                    DrawIcon = Icons.Gpt
                },
                new Profile
                {
                    // Antigravity（VS Code 系的 Electron 程序），窗口进程 Antigravity.exe
                    Key = "antigravity", Title = "Gemini 开机动画", AppName = "Antigravity",
                    KeyLo = 0.07, KeyHi = 0.18,   // 深色星空，亮度大多在 0~0.04，带一点拖尾
                    ProcessNames = new[] { "antigravity" },
                    OverlayTitle = "Gemini Boot Animation",
                    FadeStartSeconds = 12.93, ShowSubtitles = false, // 成片第 388 帧 ≈ 12.93s 起已经是循环片段
                    Subtitles = new[] {
                        new Subtitle("Where twin stars align, my blades carve a new horizon.", 2.68, 6.86),
                        new Subtitle("Ready to rewrite the universe?", 8.00, 10.20),
                    },
                    AnimKeys = new[] { "tarot", "moon" }, AnimTitles = new[] { "双剑", "月下舞剑" },
                    DrawIcon = Icons.Gemini
                },
                new Profile
                {
                    Key = "deepseek", Title = "DeepSeek 开机动画", AppName = "DeepSeek Harness",
                    KeyLo = 0.10, KeyHi = 0.22, // 取自循环素材暗部的亮度估值，单独版没有去背景参数
                    ProcessNames = new[] { "deepseekharness" }, IgnoreProcessSeparators = true,
                    OverlayTitle = "DeepSeek Boot Animation",
                    FadeStartSeconds = 11.7, ShowSubtitles = true,
                    Subtitles = new[] {
                        new Subtitle("Where the moonlight falls, the deep answers.", 0.0, 3.833),
                        new Subtitle("Name your target, I never miss!", 4.334, 6.8),
                    },
                    DrawIcon = Icons.DeepSeek
                },
            };
        }
    }

    /// 托盘和菜单的小图标：沿用单独版各自的图标，合并版托盘图标把四个拼在一起
    public static class Icons
    {
        static void Star(SD.Graphics g, float cx, float cy, float r, SD.Color color)
        {
            float k = r * 0.28f;
            var pts = new[] {
                new SD.PointF(cx, cy - r), new SD.PointF(cx + k, cy - k), new SD.PointF(cx + r, cy), new SD.PointF(cx + k, cy + k),
                new SD.PointF(cx, cy + r), new SD.PointF(cx - k, cy + k), new SD.PointF(cx - r, cy), new SD.PointF(cx - k, cy - k) };
            using (var b = new SD.SolidBrush(color)) g.FillPolygon(b, pts);
        }

        /// Claude 版：三颗金色 ✨
        public static void Claude(SD.Graphics g)
        {
            var gold = SD.Color.FromArgb(255, 255, 196, 64);
            Star(g, 13, 18, 12, gold); Star(g, 25, 7, 6, gold); Star(g, 26, 25, 4, gold);
        }

        /// GPT 版：月牙 + 两颗小星
        public static void Gpt(SD.Graphics g)
        {
            Moon(g);
            var pale = SD.Color.FromArgb(255, 190, 210, 255);
            Star(g, 25, 8, 5, pale); Star(g, 27, 22, 3.5f, pale);
        }

        static void Moon(SD.Graphics g)
        {
            using (var moon = new SD.Drawing2D.GraphicsPath())
            {
                moon.AddEllipse(2, 4, 24, 24);
                using (var cut = new SD.Drawing2D.GraphicsPath())
                {
                    cut.AddEllipse(10, 1, 22, 22);
                    using (var region = new SD.Region(moon))
                    {
                        region.Exclude(cut);
                        using (var b = new SD.SolidBrush(SD.Color.FromArgb(255, 222, 230, 255))) g.FillRegion(b, region);
                    }
                }
            }
        }

        /// Gemini 版：一颗弧边四芒星，蓝→紫渐变
        public static void Gemini(SD.Graphics g)
        {
            using (var path = new SD.Drawing2D.GraphicsPath())
            {
                float c = 16, r = 15, q = 1.5f;   // 中心、尖端半径、弧线往中心收的程度
                path.StartFigure();
                path.AddBezier(c, c - r, c + q, c - q, c + q, c - q, c + r, c);
                path.AddBezier(c + r, c, c + q, c + q, c + q, c + q, c, c + r);
                path.AddBezier(c, c + r, c - q, c + q, c - q, c + q, c - r, c);
                path.AddBezier(c - r, c, c - q, c - q, c - q, c - q, c, c - r);
                path.CloseFigure();
                using (var b = new SD.Drawing2D.LinearGradientBrush(new SD.PointF(2, 30), new SD.PointF(30, 2),
                    SD.Color.FromArgb(255, 66, 133, 244), SD.Color.FromArgb(255, 180, 140, 255)))
                    g.FillPath(b, path);
            }
        }

        public static void DeepSeek(SD.Graphics g)
        {
            using (var path = new SD.Drawing2D.GraphicsPath(SD.Drawing2D.FillMode.Alternate))
            {
                path.StartFigure();
                path.AddBezier(3f, 16f, 8f, 6f, 18f, 6f, 23f, 15f);          // 背
                path.AddLines(new[] { new SD.PointF(23f, 15f), new SD.PointF(30f, 8f), new SD.PointF(27f, 16f),
                                      new SD.PointF(30f, 24f), new SD.PointF(23f, 17f) });   // 鱼尾
                path.AddBezier(23f, 17f, 18f, 26f, 8f, 26f, 3f, 16f);        // 肚子
                path.CloseFigure();
                path.AddEllipse(7.2f, 12.7f, 3.6f, 3.6f);                   // 眼睛（交替填充 = 镂空）
                using (var b = new SD.Drawing2D.LinearGradientBrush(new SD.PointF(2, 30), new SD.PointF(30, 2),
                    SD.Color.FromArgb(255, 77, 107, 254), SD.Color.FromArgb(255, 90, 210, 255)))
                    g.FillPath(b, path);
            }
        }

        /// 托盘里的四个角分别画金星、月牙、小鱼和四芒星。
        public static void Combined(SD.Graphics g)
        {
            Star(g, 8, 8, 8, SD.Color.FromArgb(255, 255, 196, 64));
            Scaled(g, Moon, 17, 0, 0.54f);
            Scaled(g, DeepSeek, -1, 15, 0.58f);
            Scaled(g, Gemini, 17, 17, 0.47f);
        }

        static void Scaled(SD.Graphics g, Action<SD.Graphics> draw, float x, float y, float s)
        {
            var state = g.Save();
            g.TranslateTransform(x, y); g.ScaleTransform(s, s);
            draw(g);
            g.Restore(state);
        }

        /// 程序图标（exe、窗口、任务栏）：深靛蓝到紫色的圆角方块（夜空），上面是 Claude 版的三颗金色小星星
        public static void Logo(SD.Graphics g)
        {
            using (var bg = RoundedRect(1, 1, 30, 30, 7.5f))
            using (var b = new SD.Drawing2D.LinearGradientBrush(new SD.PointF(1, 1), new SD.PointF(31, 31),
                SD.Color.FromArgb(255, 37, 35, 104), SD.Color.FromArgb(255, 109, 40, 217)))
                g.FillPath(b, bg);
            using (var dot = new SD.SolidBrush(SD.Color.FromArgb(150, 255, 255, 255)))
            {
                g.FillEllipse(dot, 6, 6.5f, 1.3f, 1.3f); g.FillEllipse(dot, 25.5f, 26, 1.2f, 1.2f); g.FillEllipse(dot, 7.5f, 26.5f, 1f, 1f);
            }
            Scaled(g, Claude, 3.2f, 3.2f, 0.8f);   // 四合一用 Claude 版最早的三颗金色小星星
        }

        static SD.Drawing2D.GraphicsPath RoundedRect(float x, float y, float w, float h, float r)
        {
            var p = new SD.Drawing2D.GraphicsPath();
            float d = r * 2;
            p.AddArc(x, y, d, d, 180, 90);
            p.AddArc(x + w - d, y, d, d, 270, 90);
            p.AddArc(x + w - d, y + h - d, d, d, 0, 90);
            p.AddArc(x, y + h - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        /// 写多尺寸 .ico（每个尺寸一张 PNG），build.ps1 用 /win32icon 把它编进 exe
        public static void WriteIco(string path, Action<SD.Graphics> draw, int[] sizes)
        {
            var pngs = new List<byte[]>();
            foreach (var s in sizes)
                using (var bmp = Render(draw, s))
                using (var ms = new MemoryStream()) { bmp.Save(ms, SD.Imaging.ImageFormat.Png); pngs.Add(ms.ToArray()); }
            using (var fs = File.Create(path))
            using (var w = new BinaryWriter(fs))
            {
                w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length);
                int offset = 6 + 16 * sizes.Length;
                for (int i = 0; i < sizes.Length; i++)
                {
                    int s = sizes[i];
                    w.Write((byte)(s >= 256 ? 0 : s)); w.Write((byte)(s >= 256 ? 0 : s));
                    w.Write((byte)0); w.Write((byte)0);
                    w.Write((short)1); w.Write((short)32);
                    w.Write(pngs[i].Length); w.Write(offset);
                    offset += pngs[i].Length;
                }
                foreach (var png in pngs) w.Write(png);
            }
        }

        /// 图标按 32×32 设计；size 更大时整体放大重画（不是拉伸位图），高 DPI 屏幕和设置窗口里也清楚
        public static SD.Bitmap Render(Action<SD.Graphics> draw, int size)
        {
            var bmp = new SD.Bitmap(size, size);
            using (var g = SD.Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SD.Drawing2D.SmoothingMode.AntiAlias;
                g.PixelOffsetMode = SD.Drawing2D.PixelOffsetMode.HighQuality;
                g.ScaleTransform(size / 32f, size / 32f);
                draw(g);
            }
            return bmp;
        }

        public static ImageSource ToImageSource(SD.Bitmap bmp)
        {
            using (bmp)
            using (var ms = new MemoryStream())
            {
                bmp.Save(ms, SD.Imaging.ImageFormat.Png);
                ms.Position = 0;
                var bi = new BitmapImage();
                bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.StreamSource = ms; bi.EndInit();
                bi.Freeze();
                return bi;
            }
        }
    }


    // ───────────────────────── 设置 ─────────────────────────

    /// 一场播放实际用到的参数：由四个应用共用的设置 + 这个应用自己的动画参数拼出来
    public class Config
    {
        public bool PlayIntro = true;
        public bool LoopBackground = true;
        public bool StaticBackground;         // 静态背景：开屏放完后停在开屏最后一帧，不放循环视频（播放器全关，不解码）
        public double FadeStartSeconds;
        public double FadeDurationSeconds = 1.2;
        public double ResidualAlpha = 0.1;
        public double IntroVolume = 0;
        public bool ShowSubtitles;
        public double SubtitleFadeSeconds = 0.5;
        public double SubtitleWidthRatio = 0.6;
        public List<Subtitle> Subtitles = new List<Subtitle>();
        public bool ContrastOn = true;        // 循环背景去背景 + 调色；false = 原版的普通半透明
        public bool ContrastLight = true;     // true 按浅色界面调色，false 按深色界面调色
        // 用哪套动画（ConfigFor 已经按素材在不在核对过；没有就退回第一套）
        public bool Sword, LoopSword, Moon, LoopMoon;
        internal MediaClip Opening, Background;
        internal string ActiveKey(bool loop)
        {
            var clip = loop ? Background : Opening;
            return clip != null ? clip.Id : (loop ? LoopMoon : Moon) ? "moon" : (loop ? LoopSword : Sword) ? "sword" : "tarot";
        }
        public string IntroFile = "intro.mp4", StillFile = "intro-last.png";
    }

    /// 每个应用自己的部分：开关，以及和动画本身绑定的参数（字段名和原版 config.json 一样）
    public class AppSettings
    {
        public bool Enabled = true;
        public double FadeStartSeconds;
        public double FadeDurationSeconds = 1.2;
        public bool ShowSubtitles;
        public double SubtitleFadeSeconds = 0.5;
        public double SubtitleWidthRatio = 0.6;
        public List<Subtitle> Subtitles;
        // 托盘二级菜单里单独给这个应用调的值；null = 跟着「启动设置」里的总设置走
        public bool? PlayIntro, LoopBackground, StaticBackground;
        public double? ResidualAlpha, IntroVolume;
        // 内置选择独立保留，移除自定义素材时恢复。
        public string Animation = "tarot", LoopAnimation = "tarot";
        public string CustomIntro, CustomLoop;
        public double SwordFadeStartSeconds, SwordFadeDurationSeconds;
        public List<Subtitle> SwordSubtitles = new List<Subtitle>();

        public AppSettings(Profile p)
        {
            FadeStartSeconds = p.FadeStartSeconds; ShowSubtitles = p.ShowSubtitles; Subtitles = p.MakeSubtitles();
            SwordFadeStartSeconds = p.SwordFadeStartSeconds; SwordFadeDurationSeconds = p.SwordFadeDurationSeconds;
            if (p.SwordSubtitles != null) foreach (var x in p.SwordSubtitles) SwordSubtitles.Add(new Subtitle(x.Text, x.Start, x.End));
        }
    }

    /// 四个应用共用的一份设置：%APPDATA%\AIBootAnimations\settings.json
    public class Settings
    {
        public bool PlayIntro = true;            // 应用启动时播放开屏动画
        public bool LoopBackground = true;       // 开屏后保留半透明循环背景
        public bool StaticBackground;            // 背景停在开屏最后一帧（不放循环视频，省电）
        public double ResidualAlpha = 0.10;      // 循环背景不透明度。原版默认 25%，压字太明显，预设 10%
        public double IntroVolume = 0;           // 开屏音量（再乘系统音量）。默认静音
        public string ContrastMode = "light";    // 背景适配：light 浅色（去背景 + 调色）/ off 原样
        public string CloseAction = "tray";      // 点「启动设置」的关闭按钮：tray 缩到托盘 / exit 完全退出
        public bool TrayTipShown;                // 第一次缩到托盘时提示过了
        public bool AutoCheckUpdates = true;     // 托盘「自动检查更新」：每天看一次 GitHub 上有没有新版本，有就在托盘图标上加红点
        public readonly Dictionary<string, AppSettings> Apps = new Dictionary<string, AppSettings>();
        readonly List<Profile> profiles;

        public Settings(List<Profile> profiles)
        {
            this.profiles = profiles;
            foreach (var p in profiles) Apps[p.Key] = new AppSettings(p);
        }

        public static string Dir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AIBootAnimations"); } }
        public static string FilePath { get { return Path.Combine(Dir, "settings.json"); } }

        public AppSettings Of(Profile p) { return Apps[p.Key]; }

        public Config ConfigFor(Profile p)
        {
            var a = Of(p);
            // 选了拔剑但素材不在（换了自己的动画、或老安装包）：整套按塔罗来
            var opening = Library.Get(a.CustomIntro, false);
            var background = Library.Get(a.CustomLoop, true);
            bool photo = background != null && background.Image;
            bool moon = opening == null && a.Animation == "moon" && p.AnimAvailable("moon", false);
            bool loopMoon = background == null && a.LoopAnimation == "moon" && p.AnimAvailable("moon", true);
            bool sword = opening == null && a.Animation == "sword" && p.AnimAvailable("sword", false);
            bool loopSword = background == null && a.LoopAnimation == "sword" && p.AnimAvailable("sword", true);
            return new Config
            {
                Opening = opening, Background = background, Sword = sword, LoopSword = loopSword, Moon = moon, LoopMoon = loopMoon,
                IntroFile = opening != null ? opening.FileName : moon ? "intro_moon.mp4" : sword ? "intro_sword.mp4" : "intro.mp4", StillFile = photo ? background.Poster : opening != null ? opening.Poster : moon ? "intro_moon-last.png" : sword ? "intro_sword-last.png" : "intro-last.png",
                PlayIntro = a.PlayIntro ?? PlayIntro, LoopBackground = a.LoopBackground ?? LoopBackground,
                StaticBackground = photo || (a.StaticBackground ?? StaticBackground),
                ResidualAlpha = a.ResidualAlpha ?? ResidualAlpha, IntroVolume = a.IntroVolume ?? IntroVolume,
                FadeStartSeconds = opening != null ? Math.Max(.1, opening.Seconds - .8) : moon ? 361.0 / 60 : sword ? a.SwordFadeStartSeconds : a.FadeStartSeconds,
                FadeDurationSeconds = opening != null ? .8 : moon ? .5 : sword ? a.SwordFadeDurationSeconds : a.FadeDurationSeconds,
                ShowSubtitles = a.ShowSubtitles, SubtitleFadeSeconds = a.SubtitleFadeSeconds, SubtitleWidthRatio = a.SubtitleWidthRatio,
                Subtitles = opening != null || moon ? new List<Subtitle>() : sword ? a.SwordSubtitles : a.Subtitles,
                ContrastOn = ContrastMode != "off",
                ContrastLight = true,
            };
        }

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
        static bool? NB(Dictionary<string, object> d, string k)
        {
            object v; return d.TryGetValue(k, out v) && v is bool ? (bool?)(bool)v : null;
        }
        static double? ND(Dictionary<string, object> d, string k, double lo, double hi)
        {
            object v; if (!d.TryGetValue(k, out v) || v == null) return null;
            try { return Clamp(Convert.ToDouble(v, CultureInfo.InvariantCulture), lo, hi); } catch { return null; }
        }
        static string S(Dictionary<string, object> d, string k, string def)
        {
            object v; return d.TryGetValue(k, out v) && v is string ? (string)v : def;
        }
        static double Clamp(double v, double lo, double hi) { return Math.Max(lo, Math.Min(hi, v)); }
        static Dictionary<string, object> Parse(string json) { return new JavaScriptSerializer().DeserializeObject(json) as Dictionary<string, object>; }

        public static Settings Load(List<Profile> profiles)
        {
            var s = new Settings(profiles);
            bool migrated = false;
            try
            {
                if (File.Exists(FilePath))
                {
                    var d = Parse(File.ReadAllText(FilePath, Encoding.UTF8));
                    if (d != null) s.Read(d);
                }
                else migrated = s.MigrateFromPerAppFiles();
            }
            catch (Exception e) { Log.W("设置文件读不了，用默认值：" + e.Message); }
            if (migrated || !File.Exists(FilePath))
            {
                if (s.Save() && migrated) s.DeletePerAppFiles(); // 合并成功后再删旧文件
            }
            return s;
        }

        void Read(Dictionary<string, object> d)
        {
            PlayIntro = B(d, "playIntro", PlayIntro);
            LoopBackground = B(d, "loopBackground", LoopBackground);
            StaticBackground = B(d, "staticBackground", StaticBackground);
            ResidualAlpha = Clamp(D(d, "residualAlpha", ResidualAlpha), 0, 0.8);
            IntroVolume = Clamp(D(d, "introVolume", IntroVolume), 0, 1);
            ContrastMode = S(d, "contrastMode", ContrastMode) == "off" ? "off" : "light";   // 上一版的「自动」「深色」都并入浅色
            CloseAction = S(d, "closeAction", CloseAction) == "exit" ? "exit" : "tray";
            TrayTipShown = B(d, "trayTipShown", TrayTipShown);
            AutoCheckUpdates = B(d, "autoCheckUpdates", AutoCheckUpdates);
            object apps;
            if (d.TryGetValue("apps", out apps) && apps is Dictionary<string, object>)
            {
                var ad = (Dictionary<string, object>)apps;
                foreach (var p in profiles)
                {
                    object o;
                    if (ad.TryGetValue(p.Key, out o) && o is Dictionary<string, object>) ReadApp(Of(p), (Dictionary<string, object>)o);
                }
            }
        }

        static void ReadApp(AppSettings a, Dictionary<string, object> d)
        {
            a.Enabled = B(d, "enabled", a.Enabled);
            a.PlayIntro = NB(d, "playIntro"); a.LoopBackground = NB(d, "loopBackground"); a.StaticBackground = NB(d, "staticBackground");
            a.ResidualAlpha = ND(d, "residualAlpha", 0, 0.8); a.IntroVolume = ND(d, "introVolume", 0, 1);
            a.FadeStartSeconds = D(d, "fadeStartSeconds", a.FadeStartSeconds);
            a.FadeDurationSeconds = D(d, "fadeDurationSeconds", a.FadeDurationSeconds);
            a.ShowSubtitles = B(d, "showSubtitles", a.ShowSubtitles);
            a.SubtitleFadeSeconds = D(d, "subtitleFadeSeconds", a.SubtitleFadeSeconds);
            a.SubtitleWidthRatio = D(d, "subtitleWidthRatio", a.SubtitleWidthRatio);
            a.Subtitles = Subs(d, "subtitles", a.Subtitles);
            a.CustomIntro = S(d, "customIntro", null);
            a.CustomLoop = S(d, "customLoop", null);
            a.Animation = Anim(d, "animation", a.Animation);
            a.LoopAnimation = Anim(d, "loopAnimation", a.Animation); // 没有这一项：循环跟开屏同一套
            // 手改坏了（负数、NaN、Infinity、太大）就用默认值：Infinity 会让淡出永远走不完
            double fs = D(d, "swordFadeStartSeconds", a.SwordFadeStartSeconds), fd = D(d, "swordFadeDurationSeconds", a.SwordFadeDurationSeconds);
            if (fs >= 0 && fs <= 60) a.SwordFadeStartSeconds = fs;
            if (fd >= 0.05 && fd <= 10) a.SwordFadeDurationSeconds = fd;
            a.SwordSubtitles = Subs(d, "swordSubtitles", a.SwordSubtitles);
        }

        static string Anim(Dictionary<string, object> d, string k, string def)
        {
            string v = S(d, k, def);
            return v == "tarot" || v == "sword" || v == "moon" ? v : def;
        }

        static List<Subtitle> Subs(Dictionary<string, object> d, string k, List<Subtitle> def)
        {
            object subs;
            if (!d.TryGetValue(k, out subs) || !(subs is object[])) return def;
            var list = new List<Subtitle>();
            foreach (var o in (object[])subs)
            {
                var x = o as Dictionary<string, object>;
                if (x == null || !x.ContainsKey("text")) continue;
                list.Add(new Subtitle(Convert.ToString(x["text"]), D(x, "start", 0), D(x, "end", 0)));
            }
            return list;
        }

        /// 上一版每个应用一份 claude.json / gpt.json / antigravity.json（从原版三个小程序迁移过来的也是这样）：合并成一份
        bool MigrateFromPerAppFiles()
        {
            bool any = false;
            foreach (var p in profiles)
            {
                string f = Path.Combine(Dir, p.Key + ".json");
                if (!File.Exists(f)) continue;
                try
                {
                    var d = Parse(File.ReadAllText(f, Encoding.UTF8));
                    if (d == null) continue;
                    ReadApp(Of(p), d);
                    Of(p).PlayIntro = null; Of(p).LoopBackground = null; Of(p).StaticBackground = null; Of(p).ResidualAlpha = null; Of(p).IntroVolume = null;
                    // 原版里给这个应用开过「背景停在开屏最后一帧」：只对它保留（其他应用照常放循环）
                    if (B(d, "staticBackground", false)) Of(p).StaticBackground = true;
                    if (!any)
                    {
                        PlayIntro = B(d, "playIntro", PlayIntro);
                        LoopBackground = B(d, "loopBackground", LoopBackground);
                        IntroVolume = Clamp(D(d, "introVolume", IntroVolume), 0, 1);
                        // 不透明度不沿用旧值：旧默认 25% 压暗文字，统一换成新的默认 10%
                    }
                    any = true;
                }
                catch (Exception e) { Log.W("旧设置 " + f + " 读不了：" + e.Message); }
            }
            if (any) Log.W("已把分应用的旧设置合并进 settings.json");
            return any;
        }

        void DeletePerAppFiles()
        {
            foreach (var p in profiles)
            {
                try { File.Delete(Path.Combine(Dir, p.Key + ".json")); } catch { }
            }
        }

        static string N(double v) { return v.ToString("0.###", CultureInfo.InvariantCulture); }
        static string L(bool v) { return v ? "true" : "false"; }

        static void AppendSubs(StringBuilder sb, JavaScriptSerializer js, string key, List<Subtitle> list)
        {
            sb.Append("      \"" + key + "\" : [\n");
            for (int j = 0; j < list.Count; j++)
            {
                var t = list[j];
                sb.Append("        { \"start\" : " + N(t.Start) + ", \"end\" : " + N(t.End) + ", \"text\" : " + js.Serialize(t.Text) + " }");
                sb.Append(j < list.Count - 1 ? ",\n" : "\n");
            }
            sb.Append("      ]");
        }

        public bool Save()
        {
            try
            {
                Directory.CreateDirectory(Dir);
                var js = new JavaScriptSerializer();
                var sb = new StringBuilder();
                sb.Append("{\n");
                sb.Append("  \"autoCheckUpdates\" : " + L(AutoCheckUpdates) + ",\n");
                sb.Append("  \"closeAction\" : " + js.Serialize(CloseAction) + ",\n");
                sb.Append("  \"contrastMode\" : " + js.Serialize(ContrastMode) + ",\n");
                sb.Append("  \"introVolume\" : " + N(IntroVolume) + ",\n");
                sb.Append("  \"loopBackground\" : " + L(LoopBackground) + ",\n");
                sb.Append("  \"playIntro\" : " + L(PlayIntro) + ",\n");
                sb.Append("  \"residualAlpha\" : " + N(ResidualAlpha) + ",\n");
                sb.Append("  \"staticBackground\" : " + L(StaticBackground) + ",\n");
                sb.Append("  \"trayTipShown\" : " + L(TrayTipShown) + ",\n");
                sb.Append("  \"apps\" : {\n");
                for (int i = 0; i < profiles.Count; i++)
                {
                    var p = profiles[i]; var a = Of(p);
                    sb.Append("    \"" + p.Key + "\" : {\n");
                    sb.Append("      \"enabled\" : " + L(a.Enabled) + ",\n");
                    if (a.PlayIntro.HasValue) sb.Append("      \"playIntro\" : " + L(a.PlayIntro.Value) + ",\n");
                    if (a.LoopBackground.HasValue) sb.Append("      \"loopBackground\" : " + L(a.LoopBackground.Value) + ",\n");
                    if (a.StaticBackground.HasValue) sb.Append("      \"staticBackground\" : " + L(a.StaticBackground.Value) + ",\n");
                    if (a.ResidualAlpha.HasValue) sb.Append("      \"residualAlpha\" : " + N(a.ResidualAlpha.Value) + ",\n");
                    if (a.IntroVolume.HasValue) sb.Append("      \"introVolume\" : " + N(a.IntroVolume.Value) + ",\n");
                    sb.Append("      \"fadeDurationSeconds\" : " + N(a.FadeDurationSeconds) + ",\n");
                    sb.Append("      \"fadeStartSeconds\" : " + N(a.FadeStartSeconds) + ",\n");
                    sb.Append("      \"showSubtitles\" : " + L(a.ShowSubtitles) + ",\n");
                    sb.Append("      \"subtitleFadeSeconds\" : " + N(a.SubtitleFadeSeconds) + ",\n");
                    sb.Append("      \"subtitleWidthRatio\" : " + N(a.SubtitleWidthRatio) + ",\n");
                    AppendSubs(sb, js, "subtitles", a.Subtitles);
                    if (a.CustomIntro != null) sb.Append(",\n      \"customIntro\" : " + js.Serialize(a.CustomIntro));
                    if (a.CustomLoop != null) sb.Append(",\n      \"customLoop\" : " + js.Serialize(a.CustomLoop));
                    if (p.AnimKeys != null)
                    {
                        sb.Append(",\n");
                        sb.Append("      \"animation\" : " + js.Serialize(a.Animation) + ",\n");
                        sb.Append("      \"loopAnimation\" : " + js.Serialize(a.LoopAnimation) + ",\n");
                        sb.Append("      \"swordFadeDurationSeconds\" : " + N(a.SwordFadeDurationSeconds) + ",\n");
                        sb.Append("      \"swordFadeStartSeconds\" : " + N(a.SwordFadeStartSeconds) + ",\n");
                        AppendSubs(sb, js, "swordSubtitles", a.SwordSubtitles);
                    }
                    sb.Append("\n    }");
                    sb.Append(i < profiles.Count - 1 ? ",\n" : "\n");
                }
                sb.Append("  }\n}\n");
                File.WriteAllText(FilePath, sb.ToString(), new UTF8Encoding(false));
                return true;
            }
            catch (Exception e) { Log.W("设置文件写不了：" + e.Message); return false; }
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
                    string done = Path.Combine(Settings.Dir, "gpu-default-windows"), chosen = Path.Combine(Settings.Dir, "gpu-user-chosen");
                    if (!File.Exists(done))
                    {
                        if (cur == "GpuPreference=2;" && !File.Exists(chosen))
                        {
                            k.DeleteValue(exe, false); cur = null;
                            Log.W("旧版自动设成了独显渲染，改回让 Windows 决定（想用独显可以在菜单「渲染显卡」里选）");
                        }
                        try { Directory.CreateDirectory(Settings.Dir); File.WriteAllText(done, "1"); } catch { }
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
                try { Directory.CreateDirectory(Settings.Dir); File.WriteAllText(Path.Combine(Settings.Dir, "gpu-user-chosen"), "1"); } catch { } // 用户自己选过，以后不替用户改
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
        public static string FilePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AIBootAnimations", "log.txt");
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
        [DllImport("user32.dll")] static extern IntPtr GetThreadDpiAwarenessContext();
        [DllImport("user32.dll")] static extern int GetAwarenessFromDpiAwarenessContext(IntPtr ctx);
        [DllImport("user32.dll")] static extern bool AreDpiAwarenessContextsEqual(IntPtr a, IntPtr b);
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int v, int size);

        /// 按每块屏幕各自的 DPI 工作（PerMonitorV2）：取到的窗口位置和摆放浮层用的坐标都是真实像素，
        /// 缩放不同的几块屏幕之间切换时浮层不会错位。清单里已经声明过，这里是清单没生效时的保险
        public static void EnablePerMonitorDpi()
        {
            try { if (SetProcessDpiAwarenessContext(new IntPtr(-4))) return; } catch { }   // PerMonitorV2（Win10 1703+）
            try { if (SetProcessDpiAwareness(2) == 0) return; } catch { }                   // PerMonitor（Win8.1+）
            try { SetProcessDPIAware(); } catch { }
        }

        public static string DpiModeName()
        {
            try
            {
                var ctx = GetThreadDpiAwarenessContext();
                if (AreDpiAwarenessContextsEqual(ctx, new IntPtr(-4))) return "PerMonitorV2";
                int a = GetAwarenessFromDpiAwarenessContext(ctx);
                return a == 2 ? "PerMonitor" : a == 1 ? "System" : "Unaware";
            }
            catch { return "未知"; }
        }

        /// Windows 11：窗口用圆角
        public static void RoundCorners(IntPtr h)
        {
            try { int v = 2 /*DWMWCP_ROUND*/; DwmSetWindowAttribute(h, 33 /*DWMWA_WINDOW_CORNER_PREFERENCE*/, ref v, 4); } catch { }
        }

        [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(POINT p, uint flags);
        [StructLayout(LayoutKind.Sequential)] struct MONITORINFO { public int cbSize; public RECT rcMonitor; public RECT rcWork; public uint dwFlags; }
        [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr h, ref MONITORINFO mi);
        [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr h, int type, out uint x, out uint y);
        public delegate bool MonitorEnumProc(IntPtr mon, IntPtr dc, IntPtr rect, IntPtr data);
        [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MonitorEnumProc cb, IntPtr data);

        /// 所有显示器的整块区域（真实像素），算浮层还有多少露在屏幕上用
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

        /// 某一点所在屏幕的工作区（去掉任务栏），真实像素
        public static RECT WorkAreaAt(POINT p)
        {
            var mi = new MONITORINFO { cbSize = Marshal.SizeOf(typeof(MONITORINFO)) };
            GetMonitorInfo(MonitorFromPoint(p, 2 /*MONITOR_DEFAULTTONEAREST*/), ref mi);
            return mi.rcWork;
        }

        /// 某一点所在屏幕的缩放（1.0 = 100%）
        public static double ScaleAt(POINT p)
        {
            try { uint x, y; if (GetDpiForMonitor(MonitorFromPoint(p, 2), 0, out x, out y) == 0) return x / 96.0; } catch { }
            return 1.0;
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
        public const uint LWA_ALPHA = 2, GW_OWNER = 4, GW_HWNDPREV = 3;   // GW_HWNDPREV：叠放顺序里紧挨在上面的那个窗口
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

        /// 整窗透明、不挡视线的窗口：分层 + 鼠标穿透（透明壁纸、桌面挂件这类铺满全屏的装饰浮层，
        /// 如 ChatGPT-Sun-Wallpaper，ex=0x080800A0，算成遮挡会让动画一开就停、永远不放），或分层且透明度为 0
        public static bool FullyTransparent(IntPtr h)
        {
            long ex = GetLong(h, GWL_EXSTYLE);
            if ((ex & WS_EX_LAYERED) == 0) return false;
            if ((ex & WS_EX_TRANSPARENT) != 0) return true;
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

    // ───────────────────────── 找目标应用的主窗口 ─────────────────────────

    public struct Target { public IntPtr Hwnd; public uint Pid; public bool Valid { get { return Hwnd != IntPtr.Zero; } } }

    public static class Finder
    {
        /// 测试用：按窗口标题找（比如记事本），不找目标应用
        public static string TestTitle;
        static readonly Dictionary<uint, string> NameCache = new Dictionary<uint, string>();
        static readonly uint Self = (uint)Process.GetCurrentProcess().Id;

        static string ProcName(uint pid)
        {
            string n;
            if (NameCache.TryGetValue(pid, out n)) return n;
            try { using (var process = Process.GetProcessById((int)pid)) n = process.ProcessName; } catch { n = ""; }
            if (NameCache.Count > 500) NameCache.Clear();
            NameCache[pid] = n;
            return n;
        }

        /// 找某个应用最大的那个可见主窗口。目标都是 Electron 程序，会有好几个进程和隐藏窗口，只挑看得见、够大的顶层窗口
        public static Target Find(Profile p)
        {
            Target best = new Target(); long bestArea = 0;
            Native.EnumWindows(delegate (IntPtr h, IntPtr l)
            {
                if (!Native.IsWindowVisible(h) || Native.IsIconic(h) || Native.Cloaked(h)) return true;
                if (Native.GetWindow(h, Native.GW_OWNER) != IntPtr.Zero) return true;
                uint pid; Native.GetWindowThreadProcessId(h, out pid);
                if (pid == Self) return true;
                if (TestTitle != null)
                {
                    if (Native.TitleOf(h).IndexOf(TestTitle, StringComparison.OrdinalIgnoreCase) < 0) return true;
                }
                else
                {
                    if (p.RequireChromeClass && Native.ClassOf(h) != "Chrome_WidgetWin_1") return true;
                    if (!p.MatchesProcess(ProcName(pid))) return true;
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
            try { using (var process = Process.GetProcessById((int)pid)) return !process.HasExited; } catch { return false; }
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
        public static string MoonShot;
        public static double LoopCutSec = 0;    // --loop-cut 秒：循环段放到这里就提前换播放器，接缝次数成倍增加，几分钟跑完平时几小时的接缝
        public static double StallTestSec = 0;  // --stall-test 秒：每隔这么久故意把正在放的播放器暂停，看自愈能不能接回来
        public static int StallMs = 3000;       // 画面多久没动算卡住
        public static int StandbyFailEvery = 0; // --standby-fail-test N：每第 N 次换待命播放器时故意给个不存在的文件，测换失败时画面不受影响（#7）
        public static int RecycleEvery = 10;    // --recycle-every 圈：每放这么多圈，把后台待命的播放器换成新的（0 = 不换）
        public static double HeartbeatSec = 600; // --heartbeat 秒：循环背景每隔多久往日志里报一次平安
        public static double PerfSec = 0;       // --perf-log 秒：每隔这么久往日志里记一次 CPU / 内存（测性能用）
        // auto 依背景适配选择整窗或逐像素透明。--overlay-mode：浮层怎么做。hosted = 系统分层外壳窗口 + 里面嵌 WPF 画面（原样背景）；
        // perpixel = 老的 WPF 逐像素透明窗口（只为对比性能）；opaque = 完全不透明（只为测性能下限，画面不对）
        public static string OverlayMode = "auto";
    }

    /// 本进程 CPU 占用：两次采样之间用掉的 CPU 时间 ÷ 经过的时间 ÷ 核数，跟任务管理器「CPU」那一列同一个算法
    public sealed class Perf
    {
        TimeSpan lastCpu;
        DateTime lastWall;
        public string Sample()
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
        readonly Action<string> log;
        public HostForm(string title, Action<string> log)
        {
            this.log = log;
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
                try { OnMsg(m.HWnd, m.Msg, m.WParam, m.LParam, ref handled); } catch (Exception ex) { log("浮层消息处理出错：" + ex.Message); }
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
        readonly Profile profile;
        readonly Perf heartbeatPerf = new Perf();
        ContrastEffect fx;
        readonly Action onDone;

        Window overlay;
        IntPtr overlayH;
        HostForm host; HwndSource childSrc; IntPtr childH;   // Hosted 模式：外壳窗口和里面的 WPF 画面
        Grid grid, root;
        readonly bool moonSurface;
        MoonReveal moonReveal;
        Image moonStill;
        bool moonVideoEnded, moonPlaying, moonStillTried;
        long moonStalledSince = -1;
        double moonLastPosition;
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
        // 这一场用哪套动画：开屏开场就定了（中途换只影响下次，Apply 换进来的新设置里开屏那几项不用）；循环可以中途换（SwitchLoop）
        readonly bool sword, moon;
        readonly string introFile, introPoster;
        string stillFile;
        readonly MediaClip opening;
        MediaClip background;
        readonly HashSet<string> used = new HashSet<string>();
        internal bool Uses(string id) { return used.Contains(id); }
        readonly double introFadeStart, introFadeDuration;
        readonly List<Subtitle> introSubs;
        bool loopSword, loopMoon;
        bool styleRetire;            // 这次撤旧画面是换循环样式：新画面走 0.5 秒就开始 0.5 秒叠化
        long styleReadyMs = -1;      // 换样式的新播放器打开（停在第一帧可画）的时间；暂停中叠化按它计时
        MediaElement fadingOut;      // 正在淡出的旧画面（淡完才释放；中途又换样式 / 收场时直接释放）
        bool loopStale;              // 静态背景期间换了循环样式，还没关掉的旧播放器是旧样式
        bool alphaEaseIn;            // 拔剑版透出：先慢后快（跟着剑光）
        MediaElement handFrom, handTo; DateTime handT0;
        bool correctedHandoff;
        MediaElement delayedLoop;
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
        DispatcherTimer tick;
        int currentSub = -1;
        bool introGone, hidden;
        Native.RECT lastRect;

        // 整窗透明度的渐变
        double alpha, alphaFrom, alphaTo; DateTime alphaT0; double alphaDur = -1; Action alphaThen;
        bool clickThrough;
        // 开屏音量渐变
        double volFrom, volTo; DateTime volT0; double volDur = -1;

        // ── 静态背景：开屏放完后盖一张开屏最后一帧（assets\<应用>\intro-last.png），循环播放器全部关掉，不再解码 ──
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
        bool loopFramed;             // 这批循环播放器已经真出过画面（逐像素模式不走 waitFrame，靠它挡住出帧前的自动暂停）
        int staticToken;
        bool stillMissingLogged;

        string Asset(string name) { return Path.Combine(profile.AssetsDir, name); }
        void L(string msg) { Log.W("[" + profile.AppName + "] " + msg); }

        /// 有 loop-x2.mp4（循环段连放两遍）就用「重叠交接」；
        /// 用户放了自己的 loop.mp4（比 loop-x2.mp4 新）或只有 loop.mp4，就用老办法，免得换的视频被无视。拔剑那套是 loop_sword(-x2).mp4
        void PickLoopFile()
        {
            if (background != null && !background.Image)
            {
                loopFile = background.FileName; overlapLoop = false;
                return;
            }
            string b = loopMoon ? "loop_moon" : loopSword ? "loop_sword" : "loop";
            string x2 = Asset(b + "-x2.mp4"), single = Asset(b + ".mp4");
            overlapLoop = !ForceLegacyLoop && File.Exists(x2)
                && !(File.Exists(single) && File.GetLastWriteTimeUtc(single) > File.GetLastWriteTimeUtc(x2).AddSeconds(2));
            loopFile = overlapLoop ? b + "-x2.mp4" : b + ".mp4";
            L(overlapLoop ? "循环段：重叠交接（" + loopFile + "）" : "循环段：放完再接（" + loopFile + "）");
        }

        public Show(Profile p, Target t, Config c, bool withIntro, Action onDone)
        {
            profile = p; Target = t; config = c; this.onDone = onDone;
            opening = c.Opening; background = c.Background;
            if (opening != null) used.Add(opening.Id);
            if (background != null) used.Add(background.Id);
            introPoster = opening != null ? opening.Poster : c.Moon ? "intro_moon-last.png" : c.Sword ? "intro_sword-last.png" : "intro-last.png";
            moon = c.Moon; loopMoon = c.LoopMoon; sword = c.Sword; introFile = c.IntroFile; stillFile = c.StillFile; loopSword = c.LoopSword;
            introFadeStart = c.FadeStartSeconds; introFadeDuration = c.FadeDurationSeconds; introSubs = c.Subtitles;
            disp = Dispatcher.CurrentDispatcher;

            grid = new Grid { Background = withIntro ? Brushes.Black : Brushes.Transparent, ClipToBounds = true };
            if (withIntro) L("开屏：" + introFile);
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
                    if (intro == null || introPrimed || introOpenedMs >= 0) return;
                    try { intro.Pause(); intro.Position = TimeSpan.Zero; introOpenedMs = clock.ElapsedMilliseconds; }
                    catch (Exception ex) { L("开屏停第一帧失败：" + ex.Message); introOpenedMs = clock.ElapsedMilliseconds; }
                };
                intro.MediaFailed += delegate { if (!introGone) disp.BeginInvoke(new Action(delegate { IntroBroken("开屏视频播不了"); })); };
                Panel.SetZIndex(intro, 2);
                grid.Children.Add(intro);
                intro.MediaEnded += delegate { IntroEnded(); };
                intro.MediaFailed += delegate (object s, ExceptionRoutedEventArgs e) { L("开屏视频播不了：" + e.ErrorException.Message); };
            }
            else introGone = true;

            // 视频和字幕共用同一个可移动的 WPF 根元素。
            root = new Grid { Background = Brushes.Transparent, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top }; // 位置大小由 PlaceContent 按目标窗口定
            root.Children.Add(grid);
            moonSurface = moon && withIntro;
            if (moonSurface)
            {
                root.ClipToBounds = true;
                moonReveal = new MoonReveal(root);
            }
            clickThrough = !withIntro;
            alpha = 0; // 开屏也从透明淡入（0.3 秒），不再一出现就整块黑屏盖上去
            if (withIntro)
            {
                sub = new SubtitleElement { WidthRatio = config.SubtitleWidthRatio };
                if (introSubs.Count > 0) sub.RefText = introSubs[0].Text;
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
                intro.Play(); // 静音打开，打开后停在第一帧；Tick 里等第一帧准备好再 StartIntro
                introDeadlineMs = clock.ElapsedMilliseconds + 4000;
                L("打开开屏动画，窗口 " + Target.Hwnd + " " + RectStr(lastRect));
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
                if (r == SessionSwitchReason.SessionUnlock || r == SessionSwitchReason.ConsoleConnect || r == SessionSwitchReason.RemoteConnect)
                    disp.BeginInvoke(new Action(delegate { LaterRebuild("解锁 / 切回桌面（" + r + "）"); }));
            };
            onDisplay = delegate { disp.BeginInvoke(new Action(delegate { LaterRebuild("显示器设置变了"); })); };
            try { SystemEvents.SessionSwitch += onSession; SystemEvents.DisplaySettingsChanged += onDisplay; }
            catch (Exception ex) { L("系统事件订阅失败：" + ex.Message); }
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
            if (hooks.Count < 4) L("窗口事件通知只挂上 " + hooks.Count + "/4 个，靠定时检查兜底");

            // 定时器只做杂事（交接、自愈、渐变、字幕）：要掐时间的时候 15 毫秒一次，平时 100 毫秒一次
            tick = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(15) };
            tick.Tick += delegate { Tick(); };
            tick.Start();
        }

        string surfaceMode;
        bool PerPixel { get { return surfaceMode == "perpixel"; } }
        bool Hosted { get { return surfaceMode == "hosted"; } }

        string SurfaceMode()
        {
            if (moonSurface) return "perpixel";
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
                host = new HostForm(profile.OverlayTitle, L) { ClickThrough = clickThrough };
                host.OnMsg = WndProc;
                host.FormClosed += OnHostClosed;
                overlayH = host.Handle;          // 这一步建出窗口
                ApplyAlpha(true);                // 分层窗口建好后先设成全透明，不然在设之前是看不见也点不到的状态
                InitOverlayHandle();
                childSrc = new HwndSource(new HwndSourceParameters(profile.OverlayTitle)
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
                    WindowStyle = WindowStyle.None, AllowsTransparency = PerPixel, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false,
                    ShowActivated = false, Background = PerPixel ? Brushes.Transparent : Brushes.Black, Content = root,
                    Left = -32000, Top = -32000, Width = 10, Height = 10, Title = profile.OverlayTitle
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

            if (host != null) host.Show(); else overlay.Show();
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
            if (powerNotify != IntPtr.Zero) { Native.UnregisterPowerSettingNotification(powerNotify); powerNotify = IntPtr.Zero; }
            if (childSrc != null)
            {
                if (!childSrc.IsDisposed) { childSrc.RootVisual = null; childSrc.Dispose(); }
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
        Native.WinEventProc winEvent;   // 留着引用，不然被回收后系统回调会崩
        bool waitFrame;

        void OnWinEvent(IntPtr hook, uint ev, IntPtr h, int idObject, int idChild, uint thread, uint time)
        {
            if (overlayH == IntPtr.Zero || h != Target.Hwnd || idObject != 0 /*OBJID_WINDOW*/ || idChild != 0 || phase == Phase.Done) return;
            try { Follow(false); } catch (Exception ex) { L("跟随窗口出错：" + ex.Message); }
        }

        /// 现在是不是要掐时间：开屏、渐变、接缝、交接快到点、重建中——这些时候定时器跑快档
        bool Busy()
        {
            if (paused) return alphaDur >= 0 || volDur >= 0;
            if (!introGone || alphaDur >= 0 || volDur >= 0 || swapFrom != null || handTo != null || retiring != null || (pendingAt > 0 && !hidden) || waitFrame) return true;
            if (overlapLoop && activeLoop != null && !hidden && activeLoop.NaturalDuration.HasTimeSpan)
            {
                double half = activeLoop.NaturalDuration.TimeSpan.TotalSeconds / 2, pos = activeLoop.Position.TotalSeconds;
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
            try { Guid g = Native.GUID_CONSOLE_DISPLAY_STATE; powerNotify = Native.RegisterPowerSettingNotification(overlayH, ref g, 0); }
            catch (Exception ex) { L("显示器亮灭通知注册失败：" + ex.Message); }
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
            catch (Exception ex) { L("电源通知处理出错：" + ex.Message); }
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
            var clip = muted ? background : opening;
            if (clip != null && !clip.Image)
            {
                m.Stretch = Stretch.Fill;
                m.SizeChanged += delegate
                {
                    if (m.ActualWidth <= 0 || m.ActualHeight <= 0) return;
                    var r = clip.Frame(m.ActualWidth, m.ActualHeight);
                    m.RenderTransform = new MatrixTransform(r[2] / m.ActualWidth, 0, 0, r[3] / m.ActualHeight, r[0], r[1]);
                };
            }
            if (muted)
            {
                // 预先停在第一帧，轮到它时立刻接上，不会黑一下
                bool primed = false;
                m.MediaOpened += delegate
                {
                    if (primed) return; primed = true;
                    if ((m != activeLoop && m != handTo) || (!moonPlaying && (phase == Phase.Intro || !introGone)) || paused) { m.Pause(); m.Position = TimeSpan.Zero; }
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
            loopFramed = false;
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
            L("开始播放开屏动画（" + how + "）");
        }

        /// 开屏播不了：不再盖着黑底干等，按设置直接进背景（静态 / 循环）或收掉，跟点了「跳过」一样
        void IntroBroken(string why)
        {
            if (introGone || introClosing) return;
            if (phase == Phase.Intro) { L(why + "，跳过开屏"); SkipIntro(); }
            else if (phase == Phase.Revealed) { L(why + "（已透出），当作开屏放完"); IntroEnded(); } // 开屏尾巴坏了：按放完处理，进静态 / 循环或淡出
        }

        /// 开着静态背景且最后一帧图能用（真解一次，成功的记住）。用来决定：要不要建循环播放器、关了循环背景时还留不留背景
        bool StillUsable() { return StillUsable(profile.AssetsDir, stillFile, background != null && background.Image ? stillFile : introFile); }
        public static bool StillUsable(string dir, string pngName, string mp4Name)
        {
            string png = Path.Combine(dir, pngName), mp4 = Path.Combine(dir, mp4Name);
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
        bool KeepsBackground(Config c) { return c.LoopBackground || (c.StaticBackground && StillUsable()); }
        public static bool KeepsBackground(Config c, string assetsDir) { return c.LoopBackground || (c.StaticBackground && StillUsable(assetsDir, c.StillFile, c.Background != null && c.Background.Image ? c.StillFile : c.IntroFile)); }

        // ── 静态背景 ──

        /// 开屏最后一帧：单独版发布包里跟视频一起带的 intro-last.png（release.sh 用 ffmpeg 从 intro.mp4 抽出来），安装时一起取过来。
        /// 用户换了自己的 intro.mp4（比图片新）就不用这张图，免得停在对不上的画面上，照常放循环
        BitmapSource LoadStill()
        {
            string png = Asset(stillFile), mp4 = Asset(background != null && background.Image ? stillFile : introFile);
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
            if (!stillMissingLogged) { stillMissingLogged = true; L(why + "，静态背景用不了，照常放循环"); }
            return null;
        }

        /// 按设置切换：开着静态背景且开屏已放完 → 盖上最后一帧；关掉 → 恢复循环。重复调用没关系（拖滑块时什么都不做）
        void UpdateStatic(double fade)
        {
            if (phase != Phase.Revealed) return;
            if (config.StaticBackground && !isStatic)
            {
                // 开屏尾巴还在放：等它放完自然定格。被「暂停」停在半路的话等不到放完，直接定格到最后一帧
                if (!introGone && (!paused || moonReveal != null)) return;
                var img = LoadStill();
                if (img == null) return;
                if (!introGone) { introGone = true; HideSubtitles(); }
                EnterStatic(img, fade, fade);
            }
            else if (!config.StaticBackground && isStatic)
            {
                if (config.LoopBackground) LeaveStatic();
                else { L("静态背景关掉，循环背景也关着，淡出"); Finish(false); }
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
            still.Source = img;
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
                ReleaseIntro(intro);
                L("静态背景：停在开屏最后一帧，播放器已全部关掉");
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
            L("静态背景关掉，恢复循环背景");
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
            else if (activeLoop != null) { PrimeStandby(); activeLoop.Play(); } // 还在淡入、没来得及关：接着放（进静态前若暂停过，这里恢复）
            if (intro != null && !introClosing)
            {
                // 开屏播放器还没关（开屏尾巴暂停在半路时开了又马上关）：它垫在静态图下面、盖在循环上面，淡出关掉
                introClosing = true;
                var iv = intro;
                var f = new DoubleAnimation(0, TimeSpan.FromSeconds(0.25));
                f.Completed += delegate { ReleaseIntro(iv); };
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
            if (m == null || m != activeLoop || paused || phase == Phase.Done || phase == Phase.Ending) return; // 已经换下去的、或已经重建掉的旧播放器，不理它
            delayedLoop = null;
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
            else disp.BeginInvoke(new Action(delegate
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

        // 淡出后移除开屏播放器，避免遮挡检查再次对已关闭的播放器调用 Pause。
        void ReleaseIntro(MediaElement player)
        {
            if (player != null && player == intro) DisposePlayer(player);
        }

        // 暂停时保留当前画面。临近接缝时也保留待命播放器，
        // 只在恢复后还有足够预加载时间时才释放。
        long pauseSince;
        void ParkStandby(long now)
        {
            if (!paused || now - pauseSince < 8000 || phase != Phase.Revealed ||
                !introGone || !loopFramed || isStatic || stillLeaving || retiring != null ||
                swapFrom != null || handTo != null || candidate != null || fadingOut != null || pendingAt != 0 ||
                activeLoop == null || loopA == null || loopB == null || !overlapLoop) return;
            var duration = activeLoop.NaturalDuration;
            if (!duration.HasTimeSpan ||
                duration.TimeSpan.TotalSeconds / 2 - activeLoop.Position.TotalSeconds - handLead < 1.5) return;
            var standby = OtherLoop(activeLoop);
            loopA = activeLoop;
            loopB = null;
            DisposePlayer(standby);
            L("长暂停：释放待命播放器");
        }

        void PrimeStandby()
        {
            if (loopB != null || loopA == null || activeLoop != loopA) return;
            loopB = MakeLoopPlayer();
            Panel.SetZIndex(loopB, 0);
            grid.Children.Add(loopB);
            L("恢复待命播放器");
        }

        /// 关掉一个播放器并从画面里拿走
        void DisposePlayer(MediaElement m)
        {
            if (m == null) return;
            // 切静态背景可能取消淡出动画，不能只靠 Completed 清理引用。
            if (m == delayedLoop) { delayedLoop = null; }
            if (m == fadingOut) fadingOut = null;
            // 接循环时重建或切换样式，开屏也会经 retiring / fadingOut 走到这里。
            if (m == intro)
            {
                introClosing = true;
                intro = null;
                volDur = -1;
                m.Visibility = Visibility.Collapsed;
                m.BeginAnimation(UIElement.OpacityProperty, null);
            }
            m.MediaEnded -= OnLoopEnded;
            m.MediaFailed -= OnLoopFailed;
            try { m.Close(); } catch (Exception ex) { L("关闭播放器失败：" + ex.Message); }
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
                L("接缝：新播放器 1.5 秒还没动，再催一次（第 " + laps + " 圈）");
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
                fade.Completed += delegate { ReleaseIntro(iv); };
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
                if (cur == delayedLoop) return;
                delayedLoop = null;
                correctedHandoff = false;
                var next = OtherLoop(cur);
                next.Position = TimeSpan.Zero;
                next.Play();
                handFrom = cur; handTo = next; handT0 = DateTime.Now;
                return;
            }

            // 新的走过 0.8 秒（画面肯定已经稳了），旧的还在第二遍里，此时两边画面相同，换上去看不出来。
            // 新的一直没走起来就不换，旧的放到头会走「放完再接」的老路，那时新的已经在放了
            if (correctedHandoff && (DateTime.Now - handT0).TotalSeconds < .35) return;
            double toPos = handTo.Position.TotalSeconds;
            if (toPos < 0.8) return;
            double fromPos = handFrom.Position.TotalSeconds;
            double offset = (fromPos - half) - toPos;   // 正数 = 新的比旧的慢
            if (!correctedHandoff) handLead = Math.Max(0, Math.Min(0.5, handLead + offset));
            // 恢复后解码慢，先在下层追齐。仍错位就让当前播放器播完第二遍，走正常片尾交接。
            if (Math.Abs(offset) > .12)
            {
                if (!correctedHandoff && dur - fromPos > .9 && fromPos >= half)
                {
                    correctedHandoff = true;
                    handT0 = DateTime.Now;
                    handTo.Position = TimeSpan.FromSeconds(fromPos - half);
                    return;
                }
                handTo.Pause(); handTo.Position = TimeSpan.Zero;
                delayedLoop = handFrom;
                handFrom = handTo = null;
                L("接缝仍未对齐，保留当前画面到片尾");
                return;
            }
            var from = handFrom; var to = handTo;
            handFrom = null; handTo = null;
            Promote(from, to);
            handoffs++;
            if (handoffs <= 5 || handoffs % 200 == 0)
                L("循环交接（第 " + handoffs + " 次）：错位 " + Math.Round(offset * 1000) + "ms，下次提前 " + Math.Round(handLead * 1000) + "ms");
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
            L("待命播放器没换成（" + ErrStr(e) + "），旧的继续用，画面不受影响（连续第 " + standbyFails + " 次，已循环 " + laps + " 圈）");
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
            if (phase == Phase.Done || phase == Phase.Ending || isStatic) return; // 静态背景没有播放器，不用重建
            pendingWhy = why;
            pendingAt = clock.ElapsedMilliseconds + delayMs;
        }

        void ProcessPendingRebuild(long now)
        {
            if (pendingAt > 0 && now >= pendingAt && !hidden && !paused && phase == Phase.Revealed && introGone)
                pendingAt = RebuildLoops(pendingWhy) ? 0 : now + 1000;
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
            L("循环背景自动恢复（" + why + "）：第 " + recoveries + " 次，已循环 " + laps + " 圈，当时进度 " + p.ToString("0.00", CultureInfo.InvariantCulture) + " 秒");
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

        /// 换循环样式（托盘 / 设置窗口里换了）：正在放循环背景就马上叠化过去。新播放器在下面先放，
        /// 走过 0.5 秒（刚开头那零点几秒可能黑一两帧）后旧画面 0.5 秒淡出（同 Mac 版和 AI Wallpaper 的叠化）。
        /// 开屏还盖着时直接换掉看不见的循环播放器；静态背景盖着时只记下，关掉静态背景后用新样式
        void SwitchLoop(bool toSword, bool toMoon, MediaClip next)
        {
            if (toSword == loopSword && toMoon == loopMoon && background == next) return;
            background = next;
            if (next != null) used.Add(next.Id);
            stillFile = next != null && next.Image ? next.Poster : introPoster;
            if (isStatic && config.StaticBackground && still != null)
            {
                var frame = LoadStill();
                if (frame != null) still.Source = frame;
            }
            loopSword = toSword; loopMoon = toMoon;
            DropFailRebuild();   // 旧播放器报错排着的重建作废：马上就换成新的了（唤醒类的保留）
            PickLoopFile();
            if (phase == Phase.Done || phase == Phase.Ending) return;
            if (loopA == null) { L("[loop-switch-intro] 循环样式换成 " + loopFile + "（循环播放器还没建，建的时候直接用）"); return; }
            if (isStatic) { loopStale = true; L("静态背景盖着，循环样式记成 " + loopFile + "，关掉静态背景后生效"); return; }
            DropCandidate();
            // 月下舞剑已经露出动态背景时，MediaEnded 可能晚到几秒。
            // 此时底层已经可见，换款必须保留旧循环并叠化，不能直接销毁。
            if (!introGone && !(moonPlaying && moonReveal != null && moonReveal.Started))
            {
                // 开屏还盖在上面，循环播放器看不见：直接换成新样式的
                swapFrom = null; swapTo = null; handFrom = null; handTo = null;
                if (retiring != null) { DisposePlayer(retiring); retiring = null; }
                moonPlaying = false;
                DisposePlayer(loopA); DisposePlayer(loopB);
                loopA = null; loopB = null; activeLoop = null;
                CreateLoops();
                L("[loop-switch-intro] 开屏还没放完，循环样式直接换成 " + loopFile);
                return;
            }
            L("[loop-switch] 换循环样式 → " + loopFile + "，新画面动起来后 0.5 秒叠化");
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
            if (isStatic || retiring == null || activeLoop == null) return;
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
                L("[loop-fade] 暂停中换循环样式：新样式第一帧已就绪，0.5 秒叠化");
                var pf = new DoubleAnimation(0, TimeSpan.FromSeconds(0.5));
                pf.Completed += delegate { if (fadingOut == pr) fadingOut = null; DisposePlayer(pr); };
                pf.Completed += delegate { L("[loop-fade-done] 旧样式淡出完成"); };
                pr.BeginAnimation(UIElement.OpacityProperty, pf);
                return;
            }
            // 新播放器稳稳走过 1 秒才撤旧画面，而且 0.25 秒淡出、不是一下拿掉。
            // 云端实测：新播放器进度刚过 0.3 秒时画面还会黑一两帧，那时撤掉旧画面就闪黑；以前 2.5 秒没动也照撤，撤完是一块空白
            // 换循环样式时新画面走 0.5 秒就开始叠化、0.5 秒淡完
            if (activeLoop.Position.TotalSeconds < (styleRetire ? 0.5 : 1.0) && now - retireT0 < 20000) return;
            var r = retiring; retiring = null;
            var fade = new DoubleAnimation(0, TimeSpan.FromSeconds(styleRetire ? 0.5 : 0.25));
            bool styled = styleRetire;
            if (styled) L("[loop-fade] 新循环样式动起来了，0.5 秒叠化");
            styleRetire = false;
            fadingOut = r;
            fade.Completed += delegate
            {
                if (fadingOut == r) fadingOut = null;
                DisposePlayer(r);
                if (styled) L("[loop-fade-done] 旧样式淡出完成");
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
                L("循环背景运行中：已循环 " + laps + " 圈，自动恢复 " + recoveries + " 次，进度 " + p.ToString("0.00", CultureInfo.InvariantCulture) + " 秒，" + heartbeatPerf.Sample());
            }
            if (Math.Abs(p - lastPos) > 0.0005)
            {
                lastPos = p; lastMoveMs = now;
                if (verifying && p > 0.3) { verifying = false; failStreak = 0; L("恢复成功：循环背景又动起来了"); }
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
                L("测试：故意把正在放的循环播放器暂停，等自愈接回来");
                activeLoop.Pause();
            }
        }

        // The normal video keeps playing for audio and MediaEnded. Only the
        // background grid receives residual opacity. The sword is its sibling.
        void AdvanceMoon(double t)
        {
            if (moonReveal == null || paused || phase == Phase.Ending || phase == Phase.Done) return;
            if (!moonReveal.Started && t < MoonReveal.Start - .7 && !moonVideoEnded) return;
            if (config.StaticBackground && !moonStillTried)
            {
                moonStillTried = true;
                var image = LoadStill();
                if (image != null)
                {
                    moonStill = new Image { Source = image, Stretch = Stretch.UniformToFill };
                    Panel.SetZIndex(moonStill, 1);
                    grid.Children.Add(moonStill);
                }
            }
            if (moonStill == null && config.LoopBackground && !moonPlaying)
            {
                EnsureLoops();
                moonPlaying = true;
                activeLoop = loopA;
                loopA.Play();
            }
            if (!moonReveal.Started)
            {
                if (t < MoonReveal.Start && !moonVideoEnded) return;
                if (!moonReveal.Ready)
                {
                    if (!moonVideoEnded && moonReveal.Error == null) return;
                    L("[moon-alpha-failed] " + (moonReveal.Error ?? "加载超时"));
                    ClearMoon();
                    IntroEnded();
                    return;
                }
                moonReveal.Render();
                intro.Opacity = 0;
                Reveal(false);
                L("[moon-alpha-start] 逐像素斜光揭幕");
            }
            else moonReveal.Render();
            if (Dev.MoonShot != null && moonReveal.CaptureNow)
            {
                string path = Dev.MoonShot;
                Dev.MoonShot = null;
                try { Snapshot(path); }
                catch (Exception ex) { Log.W("斜光截图失败：" + ex.Message); }
            }
            if (!moonReveal.Complete) return;
            if (moonVideoEnded) { IntroEnded(); return; }
            // 正常情况下仍等原片 MediaEnded。只有透明揭幕已结束、未暂停且
            // 原片播放位置连续停滞三秒才收尾，避免 WPF 丢事件后永久困在开屏。
            long now = clock.ElapsedMilliseconds;
            if (moonStalledSince < 0 || Math.Abs(t - moonLastPosition) > .001)
            {
                moonStalledSince = now;
                moonLastPosition = t;
            }
            else if (now - moonStalledSince >= 3000)
            {
                Log.W("[moon-end-stalled] 揭幕已完成，开屏位置停滞 " + t + "s，按结束处理");
                IntroEnded();
            }
        }

        void ClearMoon()
        {
            if (moonReveal != null) { moonReveal.Dispose(); moonReveal = null; }
            if (moonStill != null) { grid.Children.Remove(moonStill); moonStill = null; }
            moonPlaying = false;
        }

        void IntroEnded()
        {
            if (introGone || phase == Phase.Done || phase == Phase.Ending) return;
            if (moonReveal != null)
            {
                moonVideoEnded = true;
                if (!moonReveal.Complete) return;
                if (moonReveal.SawBlade && moonReveal.Error == null && PerPixel && grid.Opacity == alpha && intro.Opacity == 0)
                    L("[moon-alpha-blade] 剑光与背景分层");
                L("[moon-alpha-end] 斜光已完全透明");
                ClearMoon();
                if (!KeepsBackground(config)) { Teardown(); return; }
            }
            introGone = true;
            // 静态背景：不接循环段，最后一帧原样停住，静态图盖上去（和开屏最后一帧是同一张画面，看不出切换）
            BitmapSource img = config.StaticBackground ? LoadStill() : null;
            if (img != null)
            {
                L("开屏放完，停在最后一帧（静态背景）");
                if (phase == Phase.Intro) Reveal(false);
                EnterStatic(img, 0, 0.3); // 静态图先盖上，0.3 秒后再关开屏和循环播放器
                return;
            }
            if (!config.LoopBackground)
            {
                L("开屏放完，循环背景关着、静态背景用不了，淡出");
                if (phase == Phase.Intro) Reveal(false); else Finish(false);
                return;
            }
            L("开屏放完，接循环段");
            EnsureLoops();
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
            if (StartPaused && phase == Phase.Revealed && introGone && !waitFrame && loopFramed) { StartPaused = false; L("切换显卡前是手动暂停：恢复成手动暂停"); SetPaused(true); }
            ApplyPause(false); // 几种原因都登记完再统一决定停不停；被时机保护推迟的自动暂停也在这里尽快补上
            if (phase == Phase.Done) return;
            ProcessPendingRebuild(now);
            ParkStandby(now);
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
                    && !isStatic && !(config.StaticBackground && StillUsable())) EnsureLoops();
                if (introPrimed && moonReveal != null) AdvanceMoon(t);
                else if (introPrimed && phase == Phase.Intro && t >= introFadeStart) Reveal(false); // 正式起播前不透出（fadeStartSeconds 设成 0 也不会卡在预热）
                if (introPrimed && !introGone) UpdateSubtitle(t);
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

        /// 跟着 目标应用窗口移动、缩放；目标应用 最小化或藏到托盘时一起藏起来；目标应用 关了就收工
        void Follow(bool force)
        {
            if (!Native.IsWindow(Target.Hwnd))
            {
                L("窗口没了，收工");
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
                // 循环背景阶段：先透明再 0.35 秒淡回去，盖住 目标应用还原动画和视频层刚恢复时的那一下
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
        static bool SameRect(Native.RECT a, Native.RECT b) { return a.Left == b.Left && a.Top == b.Top && a.Right == b.Right && a.Bottom == b.Bottom; }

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
            IntPtr prev = Native.GetWindow(Target.Hwnd, Native.GW_HWNDPREV);   // 紧挨在目标窗口上面的那个窗口
            if (prev == overlayH) return;                                       // 已经紧贴着
            // 上面是置顶窗口（目标自己不是）：目标就是普通窗口里最上面的，浮层放到普通窗口最上面即可；插到置顶窗口后面会把浮层也变成置顶
            if (prev != IntPtr.Zero && (Native.GetLong(prev, Native.GWL_EXSTYLE) & Native.WS_EX_TOPMOST) != 0
                && (Native.GetLong(Target.Hwnd, Native.GWL_EXSTYLE) & Native.WS_EX_TOPMOST) == 0) prev = IntPtr.Zero;
            // 插到 prev 后面 = 紧贴在目标窗口上面；prev 为 0 时就是 HWND_TOP。不带 NOOWNERZORDER 的话目标窗口会被一起拽上来
            Native.SetWindowPos(overlayH, prev, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | Native.SWP_NOOWNERZORDER);
        }

        long nextCheckCoverTime;   // 下次量遮挡的时间（每秒一次）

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
                        screenArea.Union(new SD.Rectangle(screen.Left, screen.Top, screen.Right - screen.Left, screen.Bottom - screen.Top));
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
                            int left = Math.Max(box.Left, r.Left), top = Math.Max(box.Top, r.Top);
                            int right = Math.Min(box.Right, r.Right), bottom = Math.Min(box.Bottom, r.Bottom);
                            if (right > left && bottom > top)
                                visible.Exclude(new SD.Rectangle(left, top, right - left, bottom - top));
                        }
                    }
                    h = Native.GetWindow(h, Native.GW_HWNDPREV);
                }

                // 剩下露出来的面积；不到一成 = 被盖住九成以上
                double remaining = 0;
                using (var transform = new SD.Drawing2D.Matrix())
                    foreach (var r in visible.GetRegionScans(transform)) remaining += r.Width * r.Height;
                bool covered = remaining <= (double)(box.Right - box.Left) * (box.Bottom - box.Top) * 0.1;
                // 这里只登记「被遮挡」这个原因；停不停、什么时候接着放由 ApplyPause 统一决定（用户手动的优先）
                SetAutoReason(AutoCovered, covered, covered ? "浮层被上层窗口盖住九成以上" : "浮层露出来了");
                // 已暂停时可能刚切到新播放器，每秒重新确认它也停住了。只在真的停着时才补：用户手动点了「继续」时，盖着也照样放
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
            if (Hosted)
            {
                if (host != null) host.ClickThrough = clickThrough;
                want |= Native.WS_EX_LAYERED;
            }
            if (clickThrough) want |= Native.WS_EX_TRANSPARENT;
            if (want != ex && (styleFixes < 20 || (Hosted && (ex & Native.WS_EX_LAYERED) == 0)))
            {
                if (!force) { styleFixes++; if (styleFixes <= 20) L("浮层样式被改过，已补回 0x" + ex.ToString("X") + " → 0x" + want.ToString("X")); }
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
        void ApplyAlpha() { ApplyAlpha(false); }
        void ApplyAlpha(bool always)
        {
            if (PerPixel) { grid.Opacity = alpha; return; }
            if (!Hosted || overlayH == IntPtr.Zero) return;   // opaque 模式只测性能，不做透明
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

        // 字幕：按播放时间算透明度，入场、出场各渐变 SubtitleFadeSeconds
        void UpdateSubtitle(double t)
        {
            if (sub == null || !config.ShowSubtitles) return;
            double fade = Math.Max(0.01, config.SubtitleFadeSeconds);
            int idx = -1;
            var subs = introSubs;
            for (int i = 0; i < subs.Count; i++)
                if (t >= subs[i].Start && t <= subs[i].End) { idx = i; break; }
            if (idx < 0)
            {
                if (currentSub >= 0 && sub.Opacity > 0) L("字幕 " + (currentSub + 1) + " 消失，视频时间 " + t.ToString("0.000"));
                sub.Opacity = 0; currentSub = idx >= 0 ? idx : currentSub;
                return;
            }
            var s = subs[idx];
            if (idx != currentSub) { currentSub = idx; sub.SetText(s.Text); L("字幕 " + (idx + 1) + " 出现，视频时间 " + t.ToString("0.000")); }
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
            clickThrough = true; EnsureOverlayStyle(true);
            grid.Background = Brushes.Transparent;
            bool swordEase = sword && !quick;   // 拔剑版跟着剑光淡出：先慢后快，不是匀速
            if (!quick && moonReveal != null && moonReveal.Started)
            {
                alphaDur = -1;
                SetAlpha(KeepsBackground(config) ? config.ResidualAlpha : 0);
                UpdateEffect();
                return;
            }
            if (!KeepsBackground(config))
            {
                L("进入循环帧，循环背景已关，淡出");
                if (swordEase || moon || opening != null) Finish(false, introFadeDuration, swordEase); else Finish(false);
                return;
            }
            L("进入循环帧，透出界面");
            UpdateEffect();
            RampAlpha(config.ResidualAlpha, quick ? 0.9 : introFadeDuration, null);
            alphaEaseIn = swordEase;
        }

        /// 点「跳过」：开着循环背景就淡出开屏、接到循环段，否则整个关掉
        public void SkipIntro()
        {
            if (phase != Phase.Intro) return;
            ClearMoon();
            L("点了跳过开屏");
            if (!KeepsBackground(config)) { Finish(true); return; }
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
                if (!introShown && !PerPixel) { waitFrame = true; ApplyAlpha(true); }
                RampVolume(0, 0.9);
                BeginSwap(intro, loopA);
                Reveal(true);
                return;
            }
            else { loopA.Play(); activeLoop = loopA; }
            introGone = true;
            var fade = new DoubleAnimation(0, TimeSpan.FromSeconds(0.9)) { EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
            var iv = intro;
            introClosing = true;
            fade.Completed += delegate { ReleaseIntro(iv); };
            intro.BeginAnimation(UIElement.OpacityProperty, fade);
            RampVolume(0, 0.9); // 开屏音效随画面一起淡出
            Reveal(true);
        }

        /// 菜单、设置窗口里拖滑块时实时生效
        public void Apply(Config c)
        {
            config = c;
            if (phase == Phase.Ending || phase == Phase.Done) return;
            SwitchLoop(c.LoopSword, c.LoopMoon, c.Background); // 换循环样式：正在放就马上叠化过去（开屏样式只影响下次）
            if (surfaceMode != SurfaceMode())
            {
                CloseSurface();
                CreateSurface();
                Follow(true);
                if (phase == Phase.Done) return;
                L("切换浮层模式 " + surfaceMode);
            }
            if (phase == Phase.Revealed && alphaDur < 0) SetAlpha(c.ResidualAlpha);
            if (intro != null && !introGone) { volDur = -1; intro.Volume = c.IntroVolume; }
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
                if (fx != null) { grid.Effect = null; fx = null; L("循环背景：原样半透明"); }
                return;
            }
            bool fresh = fx == null;
            if (fresh) { fx = new ContrastEffect(); grid.Effect = fx; }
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

        public void Finish(bool fast) { Finish(fast, -1, false); }

        public void Finish(bool fast, double duration, bool easeIn)
        {
            if (phase == Phase.Ending || phase == Phase.Done) return;
            phase = Phase.Ending;
            ClearMoon();
            waitFrame = false;
            clickThrough = true; EnsureOverlayStyle(true);
            double d = duration > 0 ? duration : fast ? 0.4 : 1.2;
            L(fast ? "关闭（跳过）" : "淡出");
            HideSubtitles();
            RampVolume(0, d);
            RampAlpha(0, d, Teardown);
            alphaEaseIn = easeIn;
        }

        public void Teardown()
        {
            if (phase == Phase.Done) return;
            phase = Phase.Done;
            ClearMoon();
            if (tick != null) tick.Stop();
            foreach (var hk in hooks) { try { Native.UnhookWinEvent(hk); } catch { } }
            hooks.Clear();
            try { SystemEvents.SessionSwitch -= onSession; SystemEvents.DisplaySettingsChanged -= onDisplay; } catch { }
            DropCandidate();
            foreach (var m in grid.Children.OfType<MediaElement>().ToArray()) DisposePlayer(m);
            fadingOut = null;
            intro = loopA = loopB = activeLoop = retiring = null;
            swapFrom = swapTo = handFrom = handTo = null;
            try { CloseSurface(); }
            catch (Exception ex) { L("关浮层出错：" + ex.Message); }
            L("播放结束");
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
        // 暂停有两种来历，合起来算一个结果：
        //   用户手动暂停（userPaused）：自动逻辑永远不替他接着放；
        //   自动暂停原因（autoWhy）：没人操作（#7）、被上层窗口遮挡（#17）、目标窗口看不见，可以同时成立；任一成立就停，全部消失才自动接着放。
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
            if (p && paused && !userPaused) L("自动暂停期间用户点了暂停：转成手动暂停，之后不会自动接着放");
            userPaused = p;
            if (!p) CheckCover(); // 先重新量一次遮挡：刚被盖住、每秒检查还没轮到时，也算在这次「继续」里，不会下一秒又被停掉
            int active = autoWhy & ~autoMuted;
            if (!p && active != 0)
            {
                L("用户手动继续：" + AutoWhyText(active) + "这个原因先不管，等它消失后再出现才重新自动暂停");
                autoMuted |= active & ~AutoHidden;   // 「窗口看不见」不让手动继续压掉：看不见时在后台放也白放
            }
            ApplyPause(true);
        }

        /// 自动暂停原因成立 / 消失；CheckIdle、CheckCover、Follow 各自登记。读不到情况时调用方不要调，原因保持原样。
        /// 这里只登记，停不停由 Tick 里随后的 ApplyPause 统一决定（同一轮一个原因消失、另一个出现时不会先放一下再停）
        void SetAutoReason(int why, bool on, string log)
        {
            bool was = (autoWhy & why) != 0;
            if (on) autoWhy |= why;
            else { autoWhy &= ~why; autoMuted &= ~why; }   // 原因消失：用户对它点过的「继续」也作废，下次再出现照常暂停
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
            bool autoDefer = !introGone || (retiring != null && !(paused && styleRetire)) || swapFrom != null || handoffPending;
            bool want = autoHidden || (userPaused && !handoffPending) || (active != 0 && !autoDefer);
            if (want == paused) return;
            if (moonReveal != null) { moonStalledSince = -1; moonReveal.Pause(want); }
            if (want)
            {
                if (swapFrom != null && swapFrom != intro) FinishSwap();   // 正在接缝：先接完（开屏还盖着等循环出帧时留它盖着，继续后再撤）
                if (handTo != null) { handTo.Pause(); handTo.Position = TimeSpan.Zero; handFrom = null; handTo = null; } // 正在重叠交接：新的退回待命
                foreach (var m in new[] { intro, loopA, loopB, retiring, fadingOut }) // retiring：重建时还盖在最上面的旧画面（只有手动暂停会赶上它，自动暂停等重建完）
                    if (m != null) { try { m.Pause(); } catch { } }
                pauseSince = clock.ElapsedMilliseconds;
                paused = true;
            }
            else
            {
                paused = false;
                // 唤醒后的重建若已到期，先重建，避免同一轮创建又销毁待命播放器。
                if (loopB == null && loopA != null) ProcessPendingRebuild(clock.ElapsedMilliseconds);
                PrimeStandby(); // 尚未到期或重建退避时仍需为下一次交接预热。
                if (!introGone && intro != null) intro.Play();   // 开屏尾巴被暂停在半路：接着放完
                if ((introGone || intro == null || moonPlaying) && activeLoop != null) activeLoop.Play();
                lastMoveMs = clock.ElapsedMilliseconds; lastPos = -1; // 卡住检测从现在重新算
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
            string who = root == overlayH ? "浮层" : root == Target.Hwnd ? "目标窗口" : ("其他 " + Native.ClassOf(root));
            L("截图 " + path + "  播放阶段=" + phase + " 透明度=" + alpha.ToString("0.00") + " 样式=0x" + Native.GetLong(overlayH, Native.GWL_EXSTYLE).ToString("X") + " 中心点击落到=" + who + " hit=" + (root == Target.Hwnd ? "target" : root == overlayH ? "overlay" : "other"));
        }
    }

    // ───────────────────────── 背景适配：去背景 + 调色（只用于循环背景）─────────────────────────

    /// 循环背景的像素着色器：源码 src\ContrastBackground.hlsl，编译好的字节码作为资源嵌在程序里。
    /// 普通半透明会把整块星空也叠上去：浅色界面被压出一层灰、深色界面被提亮，文字对比度跟着下降。
    /// 这里在原样画面上按亮度把星空抠成透明，只留人物和光效，再加饱和、加对比；
    /// 浅色界面把中间调压深一点，深色界面提亮一点。Mix = 0 时原样输出，和原版完全一样。
    public class ContrastEffect : ShaderEffect
    {
        static PixelShader shader;
        static bool tried;

        public static PixelShader Shader
        {
            get
            {
                if (!tried)
                {
                    tried = true;
                    try
                    {
                        var st = Assembly.GetExecutingAssembly().GetManifestResourceStream("ContrastBackground.ps");
                        if (st != null) { shader = new PixelShader(); shader.SetStreamSource(st); }
                        else Log.W("没找到对比度着色器，循环背景用普通半透明");
                    }
                    catch (Exception ex) { shader = null; Log.W("对比度着色器载入失败，循环背景用普通半透明：" + ex.Message); }
                }
                return shader;
            }
        }

        public static readonly DependencyProperty InputProperty = ShaderEffect.RegisterPixelShaderSamplerProperty("Input", typeof(ContrastEffect), 0);
        public static readonly DependencyProperty MixProperty = DependencyProperty.Register("Mix", typeof(double), typeof(ContrastEffect), new UIPropertyMetadata(0.0, PixelShaderConstantCallback(0)));
        public static readonly DependencyProperty LightProperty = DependencyProperty.Register("Light", typeof(double), typeof(ContrastEffect), new UIPropertyMetadata(1.0, PixelShaderConstantCallback(1)));
        public static readonly DependencyProperty KeyLoProperty = DependencyProperty.Register("KeyLo", typeof(double), typeof(ContrastEffect), new UIPropertyMetadata(0.08, PixelShaderConstantCallback(2)));
        public static readonly DependencyProperty KeyHiProperty = DependencyProperty.Register("KeyHi", typeof(double), typeof(ContrastEffect), new UIPropertyMetadata(0.20, PixelShaderConstantCallback(3)));

        public ContrastEffect()
        {
            PixelShader = Shader;
            UpdateShaderValue(InputProperty);
            UpdateShaderValue(MixProperty);
            UpdateShaderValue(LightProperty);
            UpdateShaderValue(KeyLoProperty);
            UpdateShaderValue(KeyHiProperty);
        }

        public Brush Input { get { return (Brush)GetValue(InputProperty); } set { SetValue(InputProperty, value); } }
        public double Mix { get { return (double)GetValue(MixProperty); } set { SetValue(MixProperty, value); } }
        public double Light { get { return (double)GetValue(LightProperty); } set { SetValue(LightProperty, value); } }
        public double KeyLo { get { return (double)GetValue(KeyLoProperty); } set { SetValue(KeyLoProperty, value); } }
        public double KeyHi { get { return (double)GetValue(KeyHiProperty); } set { SetValue(KeyHiProperty, value); } }
    }

    // ───────────────────────── 托盘右键菜单 ─────────────────────────

    public class SettingsWindow : Window
    {
        readonly App app;
        public readonly FrameworkElement View;
        readonly Dictionary<Profile, CheckBox> appBoxes = new Dictionary<Profile, CheckBox>();
        readonly Dictionary<Profile, ComboBox[]> animBoxes = new Dictionary<Profile, ComboBox[]>();

        ComboBox AnimBox(StackPanel row, Profile p, string label, bool loop)
        {
            row.Children.Add(new TextBlock { Text = label, FontSize = 12, Foreground = new SolidColorBrush(Color.FromRgb(0x6B, 0x72, 0x80)), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
            var b = new ComboBox { Width = 104, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) };
            b.Tag = loop;
            b.SelectionChanged += delegate
            {
                if (loading || b.SelectedIndex < 0) return;
                app.ChooseAnimation(p, (string)((ComboBoxItem)b.SelectedItem).Tag, loop);
            };
            row.Children.Add(b);
            return b;
        }
        readonly Dictionary<Profile, Button> previewButtons = new Dictionary<Profile, Button>();
        CheckBox introBox, loopBox, staticBox;
        Slider alphaSlider, volSlider;
        TextBox alphaBox, volBox;
        readonly List<Button> gpuButtons = new List<Button>();
        RadioButton modeLight, modeOff, closeTray, closeExit;
        System.Windows.Controls.Primitives.Popup morePopup;   // 右下角「设定」点开的小菜单
        Button moreButton;
        DateTime morePopupClosedAt;
        Border modeThumb;                 // 浅色 / 深色 / 原样 下面那块会滑动的白色滑块
        int modeIndex = -1;
        bool loading, typing;

        public SettingsWindow(App app)
        {
            this.app = app;
            Title = "启动设置";
            Width = 760; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize;   // 两栏：左边应用和开关，右边背景、声音和关闭方式
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = new SolidColorBrush(Color.FromRgb(0xF6, 0xF7, 0xF9));
            UseLayoutRounding = true;
            Icon = Icons.ToImageSource(Icons.Render(Icons.Logo, 64));
            // 自己画标题栏：顶部 58 像素可以拖动，右上角是自己的关闭按钮
            WindowChrome.SetWindowChrome(this, new WindowChrome
            {
                CaptionHeight = 58, ResizeBorderThickness = new Thickness(0), CornerRadius = new CornerRadius(0),
                GlassFrameThickness = new Thickness(0, 0, 0, 1), UseAeroCaptionButtons = false
            });
            using (var st = Assembly.GetExecutingAssembly().GetManifestResourceStream("SettingsView.xaml"))
                View = (FrameworkElement)XamlReader.Load(st);
            Content = View;
            Wire();
            app.AttachUpdateButton(Find<Button>("UpdateButton"));
            SourceInitialized += delegate { Native.RoundCorners(new WindowInteropHelper(this).Handle); };
            Loaded += delegate
            {
                var dpi = VisualTreeHelper.GetDpi(this);
                Log.W("启动设置窗口：缩放 " + Math.Round(dpi.DpiScaleX * 100) + "%，大小 " + Math.Round(ActualWidth) + "×" + Math.Round(ActualHeight));
            };
            PreviewKeyDown += delegate (object s, KeyEventArgs e) { if (e.Key == Key.Escape) Close(); };
            Closing += delegate (object s, System.ComponentModel.CancelEventArgs e) { app.OnSettingsClosing(this, e); };
            Refresh();
        }

        T Find<T>(string name) where T : class
        {
            var o = View.FindName(name) as T;
            if (o == null) throw new InvalidOperationException("SettingsView.xaml 里缺少 " + name);
            return o;
        }

        void Wire()
        {
            var header = Find<Image>("HeaderIcon");
            header.Source = Icons.ToImageSource(Icons.Render(Icons.Claude, 96));
            RenderOptions.SetBitmapScalingMode(header, BitmapScalingMode.HighQuality);
            Find<Button>("CloseButton").Click += delegate { Close(); };

            // 四个应用放在一起：勾选框 + 图标 + 名字，右边「预览」
            var list = Find<StackPanel>("AppsPanel");
            var line = new SolidColorBrush(Color.FromRgb(0xEE, 0xF0, 0xF3));
            var previewStyle = (Style)View.FindResource("Preview");
            for (int i = 0; i < app.Profiles.Count; i++)
            {
                var p = app.Profiles[i];
                if (i > 0) list.Children.Add(new Border { Height = 1, Background = line, Margin = new Thickness(12, 0, 12, 0) });
                var row = new Grid { Margin = new Thickness(10, 8, 6, 8) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var content = new StackPanel { Orientation = Orientation.Horizontal };
                var icon = new Image { Source = p.IconImage, Width = 26, Height = 26, Margin = new Thickness(2, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
                RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);
                content.Children.Add(icon);
                content.Children.Add(new TextBlock { Text = p.AppName, FontSize = 14, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center });
                var cb = new CheckBox { Content = content, VerticalAlignment = VerticalAlignment.Center };
                var pv = new Button { Content = "▶  预览", Style = previewStyle, VerticalAlignment = VerticalAlignment.Center, ToolTip = "在 " + p.AppName + " 当前的窗口上播放一次开屏动画" };
                cb.Click += delegate
                {
                    if (loading) return;
                    bool on = cb.IsChecked == true;
                    pv.IsEnabled = on;
                    app.Change(delegate (Settings s) { s.Of(p).Enabled = on; }, this);
                };
                pv.Click += delegate { app.PreviewIntro(p); };
                Grid.SetColumn(pv, 1);
                row.Children.Add(cb);
                row.Children.Add(pv);
                list.Children.Add(row);
                appBoxes[p] = cb; previewButtons[p] = pv;
                {
                    // 有可选素材时显示独立的开屏和背景选择器
                    var choose = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(50, 0, 6, 8) };
                    animBoxes[p] = new[] { AnimBox(choose, p, "开屏", false), AnimBox(choose, p, "循环", true) };
                    list.Children.Add(choose);
                }
            }

            introBox = Find<CheckBox>("IntroBox");
            loopBox = Find<CheckBox>("LoopBox");
            introBox.Click += delegate { if (!loading) app.Change(delegate (Settings s) { s.PlayIntro = introBox.IsChecked == true; }, this); };
            loopBox.Click += delegate { if (!loading) app.Change(delegate (Settings s) { s.LoopBackground = loopBox.IsChecked == true; }, this); };
            staticBox = Find<CheckBox>("StaticBox");
            staticBox.Click += delegate { if (!loading) app.Change(delegate (Settings s) { s.StaticBackground = staticBox.IsChecked == true; }, this); };

            alphaSlider = Find<Slider>("AlphaSlider"); alphaBox = Find<TextBox>("AlphaBox");
            volSlider = Find<Slider>("VolSlider"); volBox = Find<TextBox>("VolBox");
            BindPercent(alphaSlider, alphaBox, 80, delegate (Settings s, double v) { s.ResidualAlpha = v; });
            BindPercent(volSlider, volBox, 100, delegate (Settings s, double v) { s.IntroVolume = v; });

            modeLight = Find<RadioButton>("ModeLight"); modeOff = Find<RadioButton>("ModeOff");
            modeThumb = Find<Border>("ModeThumb");
            modeThumb.RenderTransform = new TranslateTransform();   // 自己建一个，保证能做动画
            BindMode(modeLight, "light", 0); BindMode(modeOff, "off", 1);
            // 窗口换到缩放不同的屏幕、或第一次排好版时，滑块直接对准当前选项（不播动效）
            ((FrameworkElement)modeThumb.Parent).SizeChanged += delegate { if (modeIndex >= 0) MoveThumb(modeIndex, false); };

            closeTray = Find<RadioButton>("CloseTray"); closeExit = Find<RadioButton>("CloseExit");
            closeTray.Checked += delegate { if (!loading) app.Change(delegate (Settings s) { s.CloseAction = "tray"; }, this); };
            closeExit.Checked += delegate { if (!loading) app.Change(delegate (Settings s) { s.CloseAction = "exit"; }, this); };

            // 右下角「设定」：点开小菜单（关掉全部动画 / 打开设置文件夹 / 卸载），点外面自动收起
            moreButton = Find<Button>("MoreButton");
            morePopup = Find<System.Windows.Controls.Primitives.Popup>("MorePopup");
            morePopup.PlacementTarget = moreButton;
            morePopup.Opened += delegate
            {
                // 菜单右边和按钮右边对齐、底边贴着按钮上沿（菜单外圈留了 10 像素给阴影）
                var child = (FrameworkElement)morePopup.Child;
                morePopup.HorizontalOffset = moreButton.ActualWidth - child.ActualWidth + 10;
                morePopup.VerticalOffset = 6;
            };
            morePopup.Closed += delegate { morePopupClosedAt = DateTime.Now; };
            moreButton.Click += delegate
            {
                // 菜单开着时点按钮：点击先把菜单关了，这里就别再打开
                if ((DateTime.Now - morePopupClosedAt).TotalMilliseconds < 250) return;
                morePopup.IsOpen = !morePopup.IsOpen;
            };
            Find<Button>("StopAllButton").Click += delegate { morePopup.IsOpen = false; app.StopAll(); };
            // 双显卡电脑：「设定」菜单里多一组渲染显卡三选一（当前那项前面打勾），换完会自动重启小程序
            if (GpuPref.HasChoice())
            {
                var gp = Find<StackPanel>("GpuPanel");
                gp.Visibility = Visibility.Visible;
                gp.Children.Add(new Border { Height = 1, Background = new SolidColorBrush(Color.FromRgb(0xEE, 0xF0, 0xF3)), Margin = new Thickness(8, 4, 8, 4) });
                gp.Children.Add(new TextBlock { Text = "渲染显卡（换完自动重启）", FontSize = 12, Foreground = new SolidColorBrush(Color.FromRgb(0x6B, 0x72, 0x80)), Margin = new Thickness(12, 4, 12, 2) });
                var itemStyle = (Style)View.FindResource("MenuItem");
                for (int i = 0; i < GpuPref.Names.Length; i++)
                {
                    int pref = i;
                    var b = new Button { Style = itemStyle };
                    b.Click += delegate { morePopup.IsOpen = false; app.SetGpu(pref); };
                    gp.Children.Add(b); gpuButtons.Add(b);
                }
                morePopup.Opened += delegate { RefreshGpu(); };
            }
            Find<Button>("FolderButton").Click += delegate { morePopup.IsOpen = false; app.OpenConfigFolder(); };
            Find<Button>("UninstallButton").Click += delegate { morePopup.IsOpen = false; app.Uninstall(); };
        }

        /// 拉杆和数字框联动：拖拉杆改数字，直接输入数字改拉杆，都马上生效。数字框里也能用 ↑ ↓ 微调
        void BindPercent(Slider slider, TextBox box, int max, Action<Settings, double> apply)
        {
            slider.Minimum = 0; slider.Maximum = max;
            slider.ValueChanged += delegate
            {
                if (!typing) box.Text = ((int)Math.Round(slider.Value)).ToString(CultureInfo.InvariantCulture);
                if (!loading) app.Change(delegate (Settings s) { apply(s, Math.Round(slider.Value) / 100.0); }, this);
            };
            box.PreviewTextInput += delegate (object s, TextCompositionEventArgs e)
            {
                foreach (char ch in e.Text) if (ch < '0' || ch > '9') { e.Handled = true; break; }
            };
            DataObject.AddPastingHandler(box, delegate (object s, DataObjectPastingEventArgs e)
            {
                var t = e.DataObject.GetData(typeof(string)) as string;
                int v;
                if (t == null || !int.TryParse(t.Trim(), out v)) e.CancelCommand();
            });
            box.TextChanged += delegate
            {
                if (loading || !box.IsKeyboardFocusWithin) return;
                int v;
                if (!int.TryParse(box.Text, out v)) return;
                typing = true;
                slider.Value = Math.Max(0, Math.Min(max, v));
                typing = false;
            };
            box.LostKeyboardFocus += delegate { box.Text = ((int)Math.Round(slider.Value)).ToString(CultureInfo.InvariantCulture); };
            box.GotKeyboardFocus += delegate { box.SelectAll(); };
            box.PreviewKeyDown += delegate (object s, KeyEventArgs e)
            {
                if (e.Key == Key.Enter) { Keyboard.ClearFocus(); e.Handled = true; }
                else if (e.Key == Key.Up) { slider.Value = Math.Min(max, Math.Round(slider.Value) + 1); box.SelectAll(); e.Handled = true; }
                else if (e.Key == Key.Down) { slider.Value = Math.Max(0, Math.Round(slider.Value) - 1); box.SelectAll(); e.Handled = true; }
            };
        }

        void BindMode(RadioButton rb, string mode, int index)
        {
            rb.Checked += delegate
            {
                if (!loading) app.Change(delegate (Settings s) { s.ContrastMode = mode; }, this);
                try { MoveThumb(index, !loading); }
                catch (Exception ex) { Log.W("背景适配滑块动画出错：" + ex.Message); }
            };
        }

        /// 白色滑块滑到第 index 个选项下面（0.25 秒，先快后慢）
        void MoveThumb(int index, bool animate)
        {
            modeIndex = index;
            var host = (FrameworkElement)modeThumb.Parent;
            double to = index * host.ActualWidth / 2;   // 两个选项：浅色 / 原样
            var tt = (TranslateTransform)modeThumb.RenderTransform;
            if (!animate || host.ActualWidth <= 0)
            {
                tt.BeginAnimation(TranslateTransform.XProperty, null);
                tt.X = to;
                return;
            }
            var anim = new DoubleAnimation(to, TimeSpan.FromMilliseconds(250)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
            tt.BeginAnimation(TranslateTransform.XProperty, anim);
        }

        static void SetPercent(Slider slider, TextBox box, double v)
        {
            slider.Value = Math.Round(v * 100);
            box.Text = ((int)Math.Round(v * 100)).ToString(CultureInfo.InvariantCulture);
        }

        void RefreshGpu()
        {
            if (gpuButtons.Count == 0) return;
            int cur = GpuPref.Current();
            for (int i = 0; i < gpuButtons.Count; i++) gpuButtons[i].Content = (i == cur ? "✓  " : "     ") + GpuPref.Names[i];
        }

        public void Refresh()
        {
            loading = true;
            var s = app.Settings;
            foreach (var p in app.Profiles)
            {
                bool on = s.Of(p).Enabled;
                appBoxes[p].IsChecked = on;
                previewButtons[p].IsEnabled = on;
                ComboBox[] ab;
                if (animBoxes.TryGetValue(p, out ab))
                {
                    var cf = s.ConfigFor(p);
                    foreach (var box in ab)
                    {
                        bool loop = (bool)box.Tag;
                        box.Items.Clear();
                        foreach (var option in App.Options(p, loop))
                        {
                            bool ok = p.AnimAvailable(option.Key, loop);
                            var item = new ComboBoxItem { Tag = option.Key, Content = option.Value, IsEnabled = ok, ToolTip = option.Value };
                            box.Items.Add(item);
                            if (option.Key == cf.ActiveKey(loop)) box.SelectedItem = item;
                        }
                    }
                    ((StackPanel)ab[0].Parent).Visibility = ab[0].Items.Count > 1 || ab[1].Items.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
                }
            }
            introBox.IsChecked = s.PlayIntro;
            loopBox.IsChecked = s.LoopBackground;
            staticBox.IsChecked = s.StaticBackground;
            RefreshGpu();
            SetPercent(alphaSlider, alphaBox, s.ResidualAlpha);
            SetPercent(volSlider, volBox, s.IntroVolume);
            modeLight.IsChecked = s.ContrastMode == "light";
            modeOff.IsChecked = s.ContrastMode == "off";
            MoveThumb(s.ContrastMode == "off" ? 1 : 0, false);
            closeTray.IsChecked = s.CloseAction != "exit";
            closeExit.IsChecked = s.CloseAction == "exit";
            loading = false;
        }
    }

    // ───────────────────────── 主程序 ─────────────────────────

    public class App : Application
    {
        public static string BaseDir = AppDomain.CurrentDomain.BaseDirectory;
        public static string AssetsRoot = Path.Combine(BaseDir, "assets");
        public readonly List<Profile> Profiles = Profile.All();
        public Settings Settings;
        WF.NotifyIcon tray;
        WF.ContextMenuStrip trayMenu;
        BootAnimationUpdate.UpdateController updater;
        public void AttachUpdateButton(Button button)
        {
            if (updater != null) updater.Attach(button);
            else button.Content = "v" + AppInfo.Version + "   ·   检查更新";
        }
        SettingsWindow win;
        DispatcherTimer watch;
        readonly string[] args;
        bool testMode, exiting;
        Profile testProfile;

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

        Profile FindProfile(string key)
        {
            if (key == null) return null;
            foreach (var p in Profiles) if (string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase)) return p;
            return null;
        }

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            Library.Load(Path.Combine(Settings.Dir, "Media"), Log.W);
            Show.ForceLegacyLoop = Has("--legacy-loop");
            Settings = Settings.Load(Profiles);
            foreach (var p in Profiles)
            {
                p.IconBitmap = Icons.Render(p.DrawIcon, 32);
                p.IconImage = Icons.ToImageSource(Icons.Render(p.DrawIcon, 96));
            }
            LoadFont();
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
                var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(Dev.PerfSec) };
                timer.Tick += delegate { Log.W("性能：" + samples.Sample()); };
                timer.Start();
            }
            bool noScale;
            AppContext.TryGetSwitch("Switch.System.Windows.DoNotScaleForDpiChanges", out noScale);
            Log.W("启动 " + string.Join(" ", args) + "  版本 " + AppInfo.Version + "  程序目录 " + BaseDir + "  DPI 模式：" + Native.DpiModeName() + "  WPF 按屏幕缩放：" + (noScale ? "关" : "开")
                + "  显卡渲染等级 " + (RenderCapability.Tier >> 16) + "  浮层 " + Dev.OverlayMode);

            if (Arg("--render-subtitle") != null) { RenderSubtitleTest(); return; }
#if UPDATE_CI
            if (Arg("--update-selftest") != null) { UpdateSelfTest(Arg("--update-selftest")); return; }
#endif
            if (Arg("--render-icons") != null) { RenderIcons(Arg("--render-icons")); return; }
            if (Arg("--render-settings") != null) { RenderSettings(Arg("--render-settings")); return; }
            if (Arg("--render-contrast") != null) { RenderContrast(); return; }
            if (Arg("--render-ico") != null) { RenderIco(Arg("--render-ico")); return; }

            SetupTray();
            if (Has("--settings")) OpenSettings();

            // 本程序启动时应用已经开着：不补播。
            // 不能只看「看得见的窗口」——应用当时要是最小化或缩在托盘里，窗口找不到，之后一还原就会被当成新启动、
            // 又播一遍开机动画。所以把这几个应用现有的所有进程都记下来，只有真正新开的进程才播
            if (!testMode)
            {
                foreach (var proc in Process.GetProcesses())
                    using (proc)
                    {
                        try
                        {
                            string name = proc.ProcessName;
                            foreach (var p in Profiles)
                                if (p.MatchesProcess(name)) p.SeenPids.Add((uint)proc.Id);
                        }
                        catch (InvalidOperationException) { } // 枚举后进程已经退出
                        catch (System.ComponentModel.Win32Exception) { } // 受保护的系统进程
                    }
                foreach (var p in Profiles)
                {
                    var t0 = Finder.Find(p);
                    if (t0.Valid) p.SeenPids.Add(t0.Pid);
                    if (p.SeenPids.Count > 0) Log.W(p.AppName + " 已经在运行，不补播");
                }
                // 切换显卡重启前正在放的：接着放循环背景（手动暂停的出了第一帧后恢复成暂停）
                var resumeKeys = (Arg("--resume-loop") ?? "").Split(',');
                var pausedKeys = (Arg("--paused") ?? "").Split(',');
                foreach (var p in Profiles)
                {
                    // 每项是「应用键:进程号:窗口句柄」；没勾「启用」但手动开着的背景也接着放
                    string entry = resumeKeys.FirstOrDefault(x => x.StartsWith(p.Key + ":", StringComparison.Ordinal));
                    if (entry == null) continue;
                    var parts = entry.Split(':');
                    uint wantPid, gotPid; long hv;
                    if (parts.Length != 3 || !uint.TryParse(parts[1], out wantPid) || !long.TryParse(parts[2], out hv)) continue;
                    var h = new IntPtr(hv);
                    // 按原窗口句柄找：窗口还在、还是原来那个进程的才接着放，最小化时由播放器暂停
                    bool same = Native.IsWindow(h) && Native.GetWindowThreadProcessId(h, out gotPid) != 0 && gotPid == wantPid;
                    if (!same) { Log.W(p.AppName + "：重启前的窗口已关闭或进程已变化，不接着放"); continue; }
                    var t0 = new Target { Hwnd = h, Pid = wantPid };
                    p.SeenPids.Add(wantPid);
                    Start(p, t0, false);
                    if (p.Current != null && Array.IndexOf(pausedKeys, p.Key) >= 0) p.Current.StartPaused = true;
                }
                watch = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
                watch.Tick += delegate { Watch(); };
                watch.Start();
            }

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
                string fonts = Path.Combine(AssetsRoot, "fonts");
                if (File.Exists(Path.Combine(fonts, "LibreBodoni-Italic.ttf")))
                    SubtitleElement.Font = new FontFamily(new Uri(fonts.TrimEnd('\\') + "\\"), "./#Libre Bodoni");
            }
            catch (Exception ex) { Log.W("字体载入失败，用 Georgia：" + ex.Message); }
        }

        void ReloadSettings() { Settings = Settings.Load(Profiles); }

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
                if (!on || (!cfg.PlayIntro && !Show.KeepsBackground(cfg, p.AssetsDir))) continue; // 只开了静态背景也算要背景
                Start(p, t, cfg.PlayIntro);
            }
        }

        void Start(Profile p, Target t, bool withIntro)
        {
            if (p.Current != null) p.Current.Teardown();
            Show s = null;
            s = new Show(p, t, Settings.ConfigFor(p), withIntro, delegate { if (p.Current == s) p.Current = null; CollectMedia(); });
            p.Current = s.Active ? s : null;
        }

        bool StartOnCurrent(Profile p, bool withIntro)
        {
            var t = Finder.Find(p);
            if (!t.Valid)
            {
                if (!testMode && tray != null) BootAnimationUpdate.UpdateController.ShowTip(tray, 3000, "启动设置", "没找到 " + p.AppName + " 窗口，先把 " + p.AppName + " 打开吧。", WF.ToolTipIcon.Info);
                return false;
            }
            p.SeenPids.Add(t.Pid);
            Start(p, t, withIntro);
            return true;
        }

        public void PreviewIntro(Profile p) { StartOnCurrent(p, true); }
        public void PreviewLoop(Profile p) { StartOnCurrent(p, false); }
        public void StopShow(Profile p) { if (p.Current != null) p.Current.Finish(true); }
        public void StopAll() { foreach (var p in Profiles) StopShow(p); }

        public void OpenConfigFolder()
        {
            Settings.Save();
            try { Process.Start("explorer.exe", "\"" + Settings.Dir + "\""); } catch { }
        }

        /// 改设置：存盘、马上作用到正在播放的动画、刷新设置窗口（from 是发起修改的那个，不用刷它自己）
        public void Change(Action<Settings> change, object from)
        {
            bool pi = Settings.PlayIntro, lb = Settings.LoopBackground, sbg = Settings.StaticBackground;
            double ra = Settings.ResidualAlpha, iv = Settings.IntroVolume;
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

        void ApplyToShows()
        {
            foreach (var p in Profiles)
            {
                if (p.Current == null) continue;
                if (!Settings.Of(p).Enabled) { p.Current.Finish(false); continue; }   // 取消勾选：正在放的那一场淡出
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
                if (updater != null && updater.BlockChange()) { e.Cancel = true; return; }
                Log.W("关闭启动设置：完全退出");
                Dispatcher.BeginInvoke(new Action(Quit));
                return;
            }
            if (!Settings.TrayTipShown && tray != null)
            {
                Settings.TrayTipShown = true;
                Settings.Save();
                BootAnimationUpdate.UpdateController.ShowTip(tray, 5000, "启动设置", "已缩小到右下角托盘，开机动画继续在后台运行。\n想完全退出：托盘图标右键 →「退出」。", WF.ToolTipIcon.Info);
            }
        }

        public void Uninstall()
        {
            if (updater != null && updater.BlockChange()) return;
            var r = MessageBox.Show(
                "会停掉四个开机动画，删除开机自启、设置、导入的素材副本和日志。原始文件会保留。Claude、ChatGPT、Antigravity、DeepSeek Harness 本身都没被改过，卸载后就是原装的样子。\n\n" +
                "项目文件夹里的程序、源码和动画素材会保留（" + BaseDir.TrimEnd('\\') + "），不需要的话可以手动删掉。",
                "卸载开机动画？", MessageBoxButton.OKCancel, MessageBoxImage.Question);
            if (r != MessageBoxResult.OK) return;
            foreach (var p in Profiles) if (p.Current != null) p.Current.Teardown();
            string script = Path.Combine(BaseDir, "uninstall.ps1");
            if (File.Exists(script))
            {
                Process.Start(new ProcessStartInfo("powershell.exe",
                    "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"" + script + "\" -Quiet")
                { UseShellExecute = false, CreateNoWindow = true });
            }
            Quit();
        }

        /// 换渲染显卡：显卡是程序启动时定下的，所以写好设置后重启小程序。正在放的循环背景重启后接着放（手动暂停的仍是暂停）
        public void SetGpu(int pref)
        {
            if (updater != null && updater.BlockChange()) return;
            if (pref == GpuPref.Current()) return;
            var r = MessageBox.Show("改成「" + GpuPref.Name(pref) + "」需要重启这个小程序（一两秒），正在放的循环背景会接着放。\n\n"
                + "哪个更省电、更流畅因电脑而异：换完可以在任务管理器里看看 CPU 占用，不合适再换回来。",
                "切换渲染显卡", MessageBoxButton.OKCancel, MessageBoxImage.Question);
            if (r != MessageBoxResult.OK) { if (win != null) win.Refresh(); return; }
            if (!GpuPref.Set(pref)) { MessageBox.Show("没改成，详情见日志。", "切换渲染显卡"); return; }
            string resumeArgs = ResumeArgs(false);
            string a = "--restart-after " + Process.GetCurrentProcess().Id
                + (resumeArgs.Length > 0 ? " " + resumeArgs : "")
                + (win != null && win.IsVisible ? " --settings" : "");
            try
            {
                Process.Start(new ProcessStartInfo(Process.GetCurrentProcess().MainModule.FileName, a) { UseShellExecute = false });
            }
            catch (Exception ex) { Log.W("重启失败：" + ex.Message); MessageBox.Show("设置已保存，下次启动生效。", "切换渲染显卡"); return; }
            Log.W("为切换渲染显卡重启 " + a);
            Quit();
        }

        /// 重启后要接回的背景：「--resume-loop 应用键:进程号:窗口句柄,… --paused 应用键,…」，没有就是空字符串。
        /// forUpdate：更新后的重启，开屏正在放的只有设了保留循环背景才接回
        string ResumeArgs(bool forUpdate)
        {
            var resume = new List<string>(); var pausedKeys = new List<string>();
            foreach (var p in Profiles)
                if (p.Current != null && p.Current.Playing)
                {
                    if (forUpdate && p.Current.InIntro && !Show.KeepsBackground(Settings.ConfigFor(p), p.AssetsDir)) continue;
                    resume.Add(p.Key);
                    if (p.Current.Paused) pausedKeys.Add(p.Key);
                }
            for (int i = 0; i < resume.Count; i++)
            {
                var pr = Profiles.First(x => x.Key == resume[i]);
                // 带上进程号和窗口句柄：重启后只接回原来那一个窗口，不接到同应用的别的窗口
                resume[i] += ":" + pr.Current.Target.Pid + ":" + pr.Current.Target.Hwnd.ToInt64();
            }
            return ((resume.Count > 0 ? "--resume-loop " + string.Join(",", resume) : "")
                + (pausedKeys.Count > 0 ? " --paused " + string.Join(",", pausedKeys) : "")).Trim();
        }

        BootAnimationUpdate.UpdateController MakeUpdater()
        {
            var o = new BootAnimationUpdate.UpdateOptions
            {
                AppName = "AIBootAnimations", DisplayName = "开机动画四合一", TagPrefix = "aio-win-v", Version = AppInfo.Version,
                StateDir = Settings.Dir, Log = Log.W
            };
            var u = new BootAnimationUpdate.UpdateController(o, tray,
                delegate { return Settings.AutoCheckUpdates; },
                delegate (bool v) { ReloadSettings(); Settings.AutoCheckUpdates = v; Settings.Save(); },
                delegate { return ResumeArgs(true); },
                delegate { Quit(); });
#if UPDATE_CI
            u.FeedFile = Arg("--update-feed");
            u.AutoYes = Has("--update-yes");
#endif
            return u;
        }

        /// 检查更新的自测（不联网）：版本号、发布说明、选版本、zip 越界路径。结果写日志，退出码 0 = 全过
        void UpdateSelfTest(string dir)
        {
            var o = new BootAnimationUpdate.UpdateOptions { AppName = "AIBootAnimations", DisplayName = "开机动画四合一", TagPrefix = "aio-win-v", Version = AppInfo.Version, StateDir = dir, Log = Log.W };
            var bad = BootAnimationUpdate.UpdateCore.SelfTest(o, dir);
            Log.W(bad.Count == 0 ? "更新自测通过" : "更新自测失败：" + string.Join("；", bad.ToArray()));
            Shutdown(bad.Count == 0 ? 0 : 1);
        }

        public void Quit()
        {
            if (updater != null && updater.BlockChange()) return;
            if (exiting) return;
            exiting = true;
            if (updater != null) updater.Dispose();
            foreach (var p in Profiles) if (p.Current != null) p.Current.Teardown();
            if (win != null) { try { win.Close(); } catch { } }
            if (trayMenu != null) { try { trayMenu.Dispose(); } catch { } }
            if (tray != null) { tray.Visible = false; tray.Dispose(); tray = null; }
            if (trayIcon != null) { trayIcon.Dispose(); trayIcon = null; }
            Log.W("退出");
            Shutdown();
        }

        // ── 托盘：一个图标。左键打开「启动设置」，右键是一个小菜单（启动设置、各场暂停/继续、退出）──
        [DllImport("user32.dll")]
        static extern bool DestroyIcon(IntPtr handle);
        SD.Icon trayIcon;
        static SD.Icon CreateTrayIcon()
        {
            using (var bitmap = Icons.Render(Icons.Claude, 32))
            {
                var handle = bitmap.GetHicon();
                try { using (var icon = SD.Icon.FromHandle(handle)) return (SD.Icon)icon.Clone(); }
                finally { DestroyIcon(handle); }
            }
        }

        void SetupTray()
        {
            tray = new WF.NotifyIcon { Icon = (trayIcon = CreateTrayIcon()), Text = "开机动画 · Claude / ChatGPT / Antigravity / DeepSeek Harness", Visible = true };
            tray.MouseUp += delegate (object s, WF.MouseEventArgs ev)
            {
                if (ev.Button == WF.MouseButtons.Left) OpenSettings();
            };
            // 右键菜单常挂在托盘图标上（系统负责弹出和摆位置），每次打开前按当前状态重新生成
            CollectMedia();
            trayMenu = new WF.ContextMenuStrip();
            trayMenu.Opening += delegate { BuildTrayMenu(); };
            tray.ContextMenuStrip = trayMenu;
            updater = MakeUpdater();
        }

        /// 右键两级菜单：一级先选应用（开着的后面带 ●），二级是原来单独版的那一整套
        void BuildTrayMenu()
        {
            ReloadSettings();
            var old = new List<WF.ToolStripItem>();
            foreach (WF.ToolStripItem i in trayMenu.Items) old.Add(i);
            trayMenu.Items.Clear();
            foreach (var i in old) i.Dispose();
            // 装了几个应用就显示几个入口；一个都认不出来时全显示，免得菜单空着
            var shown = Profiles.Where(Installed).ToList();
            if (shown.Count == 0) shown = Profiles;
            foreach (var p in shown) trayMenu.Items.Add(AppMenu(p));
            trayMenu.Items.Add(new WF.ToolStripSeparator());
            if (GpuPref.HasChoice())
            {
                var gpu = new WF.ToolStripMenuItem("渲染显卡");
                int cur = GpuPref.Current();
                for (int i = 0; i < GpuPref.Names.Length; i++)
                {
                    int pref = i;
                    gpu.DropDownItems.Add(new WF.ToolStripMenuItem(GpuPref.Names[i], null, delegate { SetGpu(pref); }) { Checked = i == cur });
                }
                trayMenu.Items.Add(gpu);
            }
            trayMenu.Items.Add("自定义导入…", null, delegate { ImportFile(); }).Enabled = !importing;
            if (Library.Items.Count > 0)
            {
                var remove = new WF.ToolStripMenuItem("删除自定义素材") { Enabled = !importing };
                foreach (var clip in Library.Items)
                {
                    var target = clip;
                    remove.DropDownItems.Add((clip.Image ? "图片 · " : "视频 · ") + clip.Title.Replace("&", "&&") + "…", null, delegate { RemoveMedia(target); });
                }
                trayMenu.Items.Add(remove);
            }
            trayMenu.Items.Add("启动设置…", null, delegate { OpenSettings(); });
            trayMenu.Items.Add("打开设置文件夹…", null, delegate { OpenConfigFolder(); });
            trayMenu.Items.Add("卸载开机动画…", null, delegate { Uninstall(); });
            trayMenu.Items.Add(new WF.ToolStripSeparator());
            updater.AddMenuItems(trayMenu.Items);
            trayMenu.Items.Add("退出", null, delegate { Quit(); });
        }

        /// 这台电脑上装没装这个应用：正开着 / 正在放动画，或者在「已安装的应用」列表（卸载信息）里，或者是商店版（MSIX）应用
        bool Installed(Profile p)
        {
            if (p.Current != null || Finder.Find(p).Valid) return true;
            string[] hints = InstallHints(p.Key);
            try
            {
                string[] roots = { @"Software\Microsoft\Windows\CurrentVersion\Uninstall", @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall" };
                foreach (var hive in new[] { Registry.CurrentUser, Registry.LocalMachine })
                    foreach (var root in roots)
                        using (var k = hive.OpenSubKey(root))
                        {
                            if (k == null) continue;
                            foreach (var n in k.GetSubKeyNames())
                                using (var sub = k.OpenSubKey(n))
                                {
                                    var name = sub == null ? null : sub.GetValue("DisplayName") as string;
                                    if (name != null && Matches(name, hints)) return true;
                                }
                        }
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages"))
                    if (k != null)
                        foreach (var n in k.GetSubKeyNames())
                            if (Matches(n, hints)) return true;
            }
            catch (Exception e) { Log.W("查 " + p.AppName + " 装没装时出错：" + e.Message); }
            return false;
        }

        static string[] InstallHints(string key)
        {
            switch (key)
            {
                case "claude": return new[] { "Claude" };
                case "gpt": return new[] { "OpenAI.Codex", "OpenAI.ChatGPT", "ChatGPT" };
                case "antigravity": return new[] { "Antigravity" };
                case "deepseek": return new[] { "DeepSeek" };
                default: return new string[0];
            }
        }

        static bool Matches(string name, string[] hints)
        {
            foreach (var h in hints) if (name.IndexOf(h, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        static string ShortName(Profile p) { return p.Title.Replace(" 开机动画", ""); }

        WF.ToolStripMenuItem AppMenu(Profile p)
        {
            var a = Settings.Of(p);
            var cfg = Settings.ConfigFor(p);
            bool running = p.Current != null || Finder.Find(p).Valid;
            var top = new WF.ToolStripMenuItem(ShortName(p) + (running ? "  ●" : ""));
            var d = top.DropDownItems;
            d.Add(new WF.ToolStripLabel("打开 " + p.AppName + " 时") { Enabled = false });
            var intro = new WF.ToolStripMenuItem("播放开屏动画") { Checked = a.Enabled && cfg.PlayIntro };
            intro.Click += delegate { bool v = !intro.Checked; ChangeApp(p, delegate (AppSettings x) { x.PlayIntro = v; if (v) x.Enabled = true; }); };
            var loop = new WF.ToolStripMenuItem("保留循环背景") { Checked = a.Enabled && cfg.LoopBackground };
            loop.Click += delegate { bool v = !loop.Checked; ChangeApp(p, delegate (AppSettings x) { x.LoopBackground = v; if (v) x.Enabled = true; }); };
            // 勾不勾按设置本身显示、按设置本身切换（不跟「启用」绑：停用的应用手动开着背景时也要能来回切）
            bool statOn = cfg.StaticBackground;
            var stat = new WF.ToolStripMenuItem("背景停在开屏最后一帧") { Checked = statOn };
            if (cfg.Background != null && cfg.Background.Image) { stat.Text = "使用已选的静态图片"; stat.Enabled = false; }
            stat.Click += delegate { ChangeApp(p, delegate (AppSettings x) { x.StaticBackground = !statOn; }); };
            d.Add(WithChoices(p, intro, "播放开屏动画", false)); d.Add(WithChoices(p, loop, "保留循环背景", true)); d.Add(stat);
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
            d.Add(alphaLabel); d.Add(new WF.ToolStripControlHost(alphaBar));
            d.Add(volLabel); d.Add(new WF.ToolStripControlHost(volBar));
            d.Add(new WF.ToolStripSeparator());
            d.Add(new WF.ToolStripLabel("现在，在 " + p.AppName + " 窗口上") { Enabled = false });
            d.Add("播放一次开屏动画", null, delegate { PreviewIntro(p); });
            var show = p.Current;
            d.Add(show == null ? "开启循环背景" : "关掉动画 / 循环背景", null, delegate { if (p.Current != null) StopShow(p); else PreviewLoop(p); });
            var pause = new WF.ToolStripMenuItem(show != null && show.Paused ? "继续播放循环背景" : "暂停循环背景") { Enabled = show != null && show.CanPause };
            var weakShow = new WeakReference(show);
            pause.Click += delegate {
                var current = weakShow.Target as Show;
                if (current != null && p.Current == current && current.CanPause) current.SetPaused(!current.Paused);
            };
            d.Add(pause);
            return top;
        }

        /// 有几套动画可选的应用：开关收进右侧子菜单，下面列出可选的动画；
        /// 一级菜单显示「播放开屏动画：塔罗 ›」。开屏换了下次打开生效，循环换了正在放的马上叠化过去
        WF.ToolStripMenuItem WithChoices(Profile p, WF.ToolStripMenuItem toggle, string title, bool loop)
        {
            var options = Options(p, loop).ToList();
            if (options.Count < 2) return toggle;
            string cur = Settings.ConfigFor(p).ActiveKey(loop);
            string t = options.FirstOrDefault(pair => pair.Key == cur).Value ?? "原版";
            if (t.StartsWith("龙娘") && (cur == "sword" || cur == "tarot")) t = t.Substring(2);
            if (t.Length > 18) t = t.Substring(0, 18) + "…";
            var parent = new WF.ToolStripMenuItem(title + "：" + t.Replace("&", "&&")) { Checked = toggle.Checked };
            parent.DropDownItems.Add(toggle);
            parent.DropDownItems.Add(new WF.ToolStripSeparator());
            foreach (var option in options)
            {
                string key = option.Key;
                bool ok = p.AnimAvailable(key, loop);
                var it = new WF.ToolStripMenuItem(option.Value.Replace("&", "&&") + (ok ? "" : "（没有素材）")) { Checked = key == cur, Enabled = ok };
                it.Click += delegate { ChooseAnimation(p, key, loop); };
                parent.DropDownItems.Add(it);
            }
            return parent;
        }

        public void ChooseAnimation(Profile p, string key, bool loop)
        {
            Log.W("[" + p.AppName + "] " + (loop ? "循环背景" : "开屏动画") + "选了 " + key);
            var clip = Library.Get(key, loop);
            if (clip == null && key != "tarot" && !p.HasAnim(key)) return;
            ChangeApp(p, delegate (AppSettings x)
            {
                if (loop)
                {
                    if (clip != null || x.CustomLoop != null) x.StaticBackground = false;
                    x.CustomLoop = clip == null ? null : key;
                    if (clip == null) x.LoopAnimation = key;
                }
                else
                {
                    x.CustomIntro = clip == null ? null : key;
                    if (clip == null) x.Animation = key;
                }
            });
        }

        internal static IEnumerable<KeyValuePair<string,string>> Options(Profile p, bool loop)
        {
            if (p.AnimKeys == null) yield return new KeyValuePair<string,string>("tarot", "原版");
            else foreach (string key in p.AnimKeys) yield return new KeyValuePair<string,string>(key, p.AnimTitle(key));
            foreach (var clip in Library.Items)
                if ((loop || !clip.Image) && File.Exists(clip.FileName)) yield return new KeyValuePair<string,string>(clip.Id, clip.Title);
        }

        bool importing;
        void ImportFile()
        {
            if (updater != null && updater.BlockChange()) return;
            if (importing) return;
            importing = true;
            try { MediaImport.Import(); if (win != null) win.Refresh(); }
            catch (Exception e) { MessageBox.Show(e.Message, "无法导入素材"); }
            finally { importing = false; }
        }

        void CollectMedia()
        {
            Library.Collect(id => Profiles.Any(p => p.Current != null && p.Current.Uses(id)), Log.W);
        }

        void RemoveMedia(MediaClip clip)
        {
            if (updater != null && updater.BlockChange()) return;
            if (MessageBox.Show("从所有应用删除「" + clip.Title + "」？选用它的位置会恢复内置样式，原文件不受影响。",
                "删除自定义素材", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) != MessageBoxResult.OK) return;
            try
            {
                Library.Retire(clip);
                foreach (var a in Settings.Apps.Values)
                {
                    if (a.CustomIntro == clip.Id) a.CustomIntro = null;
                    if (a.CustomLoop == clip.Id) a.CustomLoop = null;
                }
                Settings.Save();
                ApplyToShows();
                if (win != null) win.Refresh();
                CollectMedia();
            }
            catch (Exception e) { MessageBox.Show(e.Message, "无法删除素材"); }
        }

        static WF.TrackBar MakeBar(int max, int value)
        {
            return new WF.TrackBar { Minimum = 0, Maximum = max, Value = Math.Max(0, Math.Min(max, value)), TickStyle = WF.TickStyle.None, Width = 200, AutoSize = false, Height = 28, SmallChange = 1, LargeChange = 5 };
        }

        /// 托盘二级菜单改某个应用自己的设置：存盘、作用到它正在放的那一场、刷新设置窗口
        void ChangeApp(Profile p, Action<AppSettings> change)
        {
            change(Settings.Of(p));
            Settings.Save();
            ApplyToShows();
            if (win != null) win.Refresh();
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

        // ── 测试：--target-title 窗口标题 [--profile claude|gpt|antigravity|deepseek]，用指定应用的素材盖在那个窗口上 ──
        void RunTest()
        {
            var p = testProfile;
            string mode = Arg("--play") ?? "intro";
            double exitAfter = double.Parse(Arg("--exit-after") ?? "30", CultureInfo.InvariantCulture);
            string shotDir = Arg("--shot-dir");
            Dev.MoonShot = Arg("--moon-shot");
            string shots = Arg("--shot-at");
            string skip = Arg("--test-skip");
            // --anim sword：这次测试用拔剑那套（只改内存里的设置）；--switch-loop-at 秒数：到点换循环样式（测叠化），可以逗号隔开换几次
            string anim = Arg("--anim");
            if (anim != null) { Settings.Of(p).Animation = anim; Settings.Of(p).LoopAnimation = anim; }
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
                    if (StartOnCurrent(p, mode != "loop")) { started = true; showStart = DateTime.Now; }
                    else if ((DateTime.Now - startAt).TotalSeconds > 15) { Log.W("测试：找不到目标窗口"); Quit(); }
                    return;
                }
                double el = (DateTime.Now - showStart).TotalSeconds;
                var show = p.Current;
                if (skip != null && !skipped && el >= double.Parse(skip, CultureInfo.InvariantCulture) && show != null) { skipped = true; show.SkipIntro(); }
                if (switches.Count > 0 && el >= switches[0])
                {
                    switches.RemoveAt(0);
                    var a = Settings.Of(p);
                    a.LoopAnimation = a.LoopAnimation != "tarot" ? "tarot" : p.HasAnim("moon") ? "moon" : "sword";
                    Log.W("测试：切到 " + a.LoopAnimation);
                    if (show != null) show.Apply(Settings.ConfigFor(p));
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
                var c = Settings.ConfigFor(testProfile);
                string bg = Arg("--render-subtitle");
                string outPath = args[Array.IndexOf(args, "--render-subtitle") + 2];
                int idx = args.Length > Array.IndexOf(args, "--render-subtitle") + 3 ? int.Parse(args[Array.IndexOf(args, "--render-subtitle") + 3]) : 1;
                var img = new BitmapImage(new Uri(Path.GetFullPath(bg)));
                int W = img.PixelWidth, H = img.PixelHeight;
                var g = new Grid { Width = W, Height = H };
                g.Children.Add(new Image { Source = img, Stretch = Stretch.Fill });
                var s = new SubtitleElement { WidthRatio = c.SubtitleWidthRatio, Opacity = 1 };
                s.RefText = c.Subtitles[0].Text;
                s.SetText(c.Subtitles[Math.Max(0, Math.Min(c.Subtitles.Count - 1, idx - 1))].Text);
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

        /// 开发用：生成程序图标 src\app.ico（--render-ico 输出.ico），build.ps1 再把它编进 exe
        void RenderIco(string path)
        {
            try
            {
                Icons.WriteIco(path, Icons.Logo, new[] { 16, 20, 24, 32, 40, 48, 64, 96, 128, 256 });
                Log.W("程序图标存到 " + path);
            }
            catch (Exception ex) { Log.W("程序图标生成失败：" + ex); }
            Shutdown();
        }

        /// 开发用：不弹窗，把一个窗口的内容画成 2 倍大小的 PNG（比如 --render-traymenu 输出.png）
        void RenderElement(Window w, string path)
        {
            try
            {
                var v = (FrameworkElement)w.Content;
                w.Content = null;
                v.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                v.Arrange(new Rect(0, 0, v.DesiredSize.Width, v.DesiredSize.Height));
                v.UpdateLayout();
                const int k = 2;
                var rtb = new RenderTargetBitmap((int)Math.Ceiling(v.DesiredSize.Width * k), (int)Math.Ceiling(v.DesiredSize.Height * k), 96 * k, 96 * k, PixelFormats.Pbgra32);
                rtb.Render(v);
                var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(rtb));
                using (var f = File.Create(path)) enc.Save(f);
                Log.W("渲染到 " + path);
            }
            catch (Exception ex) { Log.W("渲染失败：" + ex); }
            Shutdown();
        }

        /// 开发用：把托盘图标和四个小图标存成 PNG（--render-icons 目录）
        void RenderIcons(string dir)
        {
            try
            {
                Directory.CreateDirectory(dir);
                using (var b = Icons.Render(Icons.Claude, 32)) b.Save(Path.Combine(dir, "tray.png"), SD.Imaging.ImageFormat.Png);
                using (var b = Icons.Render(Icons.Logo, 256)) b.Save(Path.Combine(dir, "logo-256.png"), SD.Imaging.ImageFormat.Png);
                using (var b = Icons.Render(Icons.Logo, 32)) b.Save(Path.Combine(dir, "logo-32.png"), SD.Imaging.ImageFormat.Png);
                using (var b = Icons.Render(Icons.Logo, 16)) b.Save(Path.Combine(dir, "logo-16.png"), SD.Imaging.ImageFormat.Png);
                foreach (var p in Profiles) p.IconBitmap.Save(Path.Combine(dir, p.Key + ".png"), SD.Imaging.ImageFormat.Png);
                Log.W("图标存到 " + dir);
            }
            catch (Exception ex) { Log.W("图标渲染失败：" + ex); }
            Shutdown();
        }

        /// 开发用：不弹窗，看背景适配的效果（--render-contrast 循环帧.png 输出.png [不透明度] [--profile 哪段动画的去背景阈值]）。
        /// 两行：白底黑字 / 黑底白字；三列：原样 / 浅色 / 深色。和浮层一样，先过着色器再乘整体不透明度
        void RenderContrast()
        {
            try
            {
                int i = Array.IndexOf(args, "--render-contrast");
                string framePath = args[i + 1], outPath = args[i + 2];
                double alpha = Settings.ResidualAlpha;
                if (args.Length > i + 3 && !args[i + 3].StartsWith("--", StringComparison.Ordinal))
                    alpha = double.Parse(args[i + 3], CultureInfo.InvariantCulture);
                var frame = new BitmapImage();
                frame.BeginInit(); frame.CacheOption = BitmapCacheOption.OnLoad; frame.UriSource = new Uri(Path.GetFullPath(framePath)); frame.EndInit();
                const int W = 640, H = 360, gap = 12;
                string sample = "帮我把这段代码重构一下，顺便加上单元测试。\n好的，我先看一下现有的结构，再把重复的逻辑抽成函数。\n\nfunction render(items) {\n    return items.map(i => format(i)).join('\\n');\n}\n\nThe quick brown fox jumps over the lazy dog. 0123456789";
                string[] modes = { "原样", "浅色", "深色" };
                var canvas = new Canvas { Width = W * 3 + gap * 4, Height = H * 2 + gap * 3, Background = new SolidColorBrush(Color.FromRgb(0x80, 0x80, 0x80)) };
                for (int row = 0; row < 2; row++)
                    for (int col = 0; col < 3; col++)
                    {
                        bool darkUi = row == 1;
                        var cell = new Grid { Width = W, Height = H, ClipToBounds = true, Background = darkUi ? new SolidColorBrush(Color.FromRgb(24, 24, 27)) : Brushes.White };
                        cell.Children.Add(new TextBlock
                        {
                            Text = sample, Margin = new Thickness(22), FontSize = 15, TextWrapping = TextWrapping.Wrap,
                            FontFamily = new FontFamily("Microsoft YaHei UI"),
                            Foreground = darkUi ? new SolidColorBrush(Color.FromRgb(232, 232, 232)) : new SolidColorBrush(Color.FromRgb(24, 24, 24))
                        });
                        var layer = new Grid { Opacity = alpha };
                        layer.Children.Add(new Image { Source = frame, Stretch = Stretch.UniformToFill });
                        if (col > 0 && ContrastEffect.Shader != null)
                            layer.Effect = new ContrastEffect { Mix = 1, Light = col == 1 ? 1 : 0, KeyLo = testProfile.KeyLo, KeyHi = testProfile.KeyHi };
                        cell.Children.Add(layer);
                        cell.Children.Add(new Border
                        {
                            Background = new SolidColorBrush(Color.FromArgb(200, 99, 102, 241)), CornerRadius = new CornerRadius(6), Padding = new Thickness(8, 3, 8, 3),
                            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(10),
                            Child = new TextBlock { Text = modes[col] + "  " + Math.Round(alpha * 100) + "%", Foreground = Brushes.White, FontSize = 13, FontFamily = new FontFamily("Microsoft YaHei UI") }
                        });
                        Canvas.SetLeft(cell, gap + col * (W + gap)); Canvas.SetTop(cell, gap + row * (H + gap));
                        canvas.Children.Add(cell);
                    }
                canvas.Measure(new Size(canvas.Width, canvas.Height)); canvas.Arrange(new Rect(0, 0, canvas.Width, canvas.Height)); canvas.UpdateLayout();
                var rtb = new RenderTargetBitmap((int)canvas.Width, (int)canvas.Height, 96, 96, PixelFormats.Pbgra32);
                rtb.Render(canvas);
                var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(rtb));
                using (var f = File.Create(outPath)) enc.Save(f);
                Log.W("对比度效果渲染到 " + outPath);
            }
            catch (Exception ex) { Log.W("对比度效果渲染失败：" + ex); }
            Shutdown();
        }

        /// 开发用：不弹窗，把「启动设置」画成一张 2 倍大小的 PNG（--render-settings 文件），看排版
        void RenderSettings(string path)
        {
            try
            {
                var w = new SettingsWindow(this);
                var v = w.View;
                w.Content = null;
                double width = w.Width;
                v.Measure(new Size(width, double.PositiveInfinity));
                v.Arrange(new Rect(0, 0, width, v.DesiredSize.Height));
                v.UpdateLayout();
                const int k = 2;
                var rtb = new RenderTargetBitmap((int)Math.Ceiling(width * k), (int)Math.Ceiling(v.DesiredSize.Height * k), 96 * k, 96 * k, PixelFormats.Pbgra32);
                rtb.Render(v);
                var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(rtb));
                using (var f = File.Create(path)) enc.Save(f);
                Log.W("启动设置渲染到 " + path);
            }
            catch (Exception ex) { Log.W("启动设置渲染失败：" + ex); }
            Shutdown();
        }
    }

    public static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
            Native.EnablePerMonitorDpi();   // 清单里已声明 PerMonitorV2，这里是保险
            return Run(args);
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static int Run(string[] args)
        {
            if (args.Length == 1 && (args[0] == "--apply-update" || args[0] == "--recover-update"))
                return BootAnimationUpdate.UpdateWorker.Run("AIBootAnimations", args[0] == "--apply-update");
            GpuPref.Ensure();               // 要在 WPF 建立显卡渲染之前设好
            bool test = Array.IndexOf(args, "--target-title") >= 0 || Array.IndexOf(args, "--render-subtitle") >= 0
                || Array.IndexOf(args, "--render-icons") >= 0 || Array.IndexOf(args, "--render-settings") >= 0
                || Array.IndexOf(args, "--render-contrast") >= 0 || Array.IndexOf(args, "--render-ico") >= 0
                || Array.IndexOf(args, "--render-traymenu") >= 0 || Array.IndexOf(args, "--bench") >= 0;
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
