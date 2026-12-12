using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Media;
using AIBootAnimations.Utils;
using BootApp = AIBootAnimations.App.App;
using SD = System.Drawing;

namespace AIBootAnimations
{
    /// 一个目标应用。各应用的进程、素材和动画参数集中在这里
    public class Profile
    {
        public string Key; // 设置里的名字和素材子文件夹：claude / gpt / antigravity / deepseek
        public string Title; // 原小程序的名字
        public string AppName; // 设置与日志里显示的目标应用名
        public double KeyLo;
        public double KeyHi; // 循环背景去背景的亮度阈值：低于 KeyLo 的星空透明，高于 KeyHi 的人物保留（按各自星空亮度量出来的）
        public string[] ProcessNames; // 目标窗口所属的进程名（不带 .exe）
        public bool IgnoreProcessSeparators;
        public bool RequireChromeClass; // Claude 版只认 Electron 主窗口类名 Chrome_WidgetWin_1
        public string OverlayTitle; // 浮层窗口标题
        public double FadeStartSeconds; // 成片里进入循环帧的时间点（各动画不同）
        public bool ShowSubtitles; // Gemini 成片已经烧录了字幕，程序不再另画
        public Subtitle[] Subtitles;
        public Action<SD.Graphics> DrawIcon;

        // ── 运行时状态 ──
        public Show Current; // 正在播放的那一场
        public readonly HashSet<uint> SeenPids = new HashSet<uint>();
        public SD.Bitmap IconBitmap; // 托盘菜单用
        public ImageSource IconImage; // 设置窗口用（高清）

        public string AssetsDir
        {
            get { return Path.Combine(BootApp.AssetsRoot, Key); }
        }

        public bool MatchesProcess(string name)
        {
            if (IgnoreProcessSeparators) name = name.Replace(" ", "").Replace("-", "").Replace("_", "");
            return Array.Exists(ProcessNames, delegate (string n) { return string.Equals(n, name, StringComparison.OrdinalIgnoreCase); });
        }

        public List<Subtitle> MakeSubtitles()
        {
            var list = new List<Subtitle>();
            foreach (var s in Subtitles)
            {
                list.Add(new Subtitle(s.Text, s.Start, s.End));
            }

            return list;
        }

        public static List<Profile> All()
        {
            return new List<Profile>
            {
                new Profile
                {
                    Key = "claude",
                    Title = "Claude 开机动画",
                    AppName = "Claude",
                    KeyLo = 0.14,
                    KeyHi = 0.26, // 暖棕色星空，亮度大多在 0~0.16
                    ProcessNames = new[] { "claude" },
                    RequireChromeClass = true,
                    OverlayTitle = "Claude Boot Animation",
                    FadeStartSeconds = 10.767,
                    ShowSubtitles = true,
                    Subtitles = new[]
                    {
                        new Subtitle("Under the moonlight... the blade awakens.", 4.087, 7.189),
                        new Subtitle("I am Claude. Ask me anything.", 8.281, 11.3),
                    },
                    DrawIcon = Icons.Claude
                },
                new Profile
                {
                    // ChatGPT 桌面端（Windows 上和 Codex 是同一个应用，包名 OpenAI.Codex，窗口进程 ChatGPT.exe）；单独装的 Codex 窗口进程可能叫 Codex.exe
                    Key = "gpt",
                    Title = "GPT 开机动画",
                    AppName = "ChatGPT",
                    KeyLo = 0.06,
                    KeyHi = 0.16, // 近乎纯黑的星空，亮度大多在 0~0.04
                    ProcessNames = new[] { "chatgpt", "codex" },
                    OverlayTitle = "GPT Boot Animation",
                    FadeStartSeconds = 11.4,
                    ShowSubtitles = true, // 甩牌落定后第 342 帧
                    Subtitles = new[]
                    {
                        new Subtitle("Every answer... is already in my hand.", 3.2, 7.2),
                        new Subtitle("All I lack... is your question.", 8.65, 11.6),
                    },
                    DrawIcon = Icons.Gpt
                },
                new Profile
                {
                    // Antigravity（VS Code 系的 Electron 程序），窗口进程 Antigravity.exe
                    Key = "antigravity",
                    Title = "Gemini 开机动画",
                    AppName = "Antigravity",
                    KeyLo = 0.07,
                    KeyHi = 0.18, // 深色星空，亮度大多在 0~0.04，带一点拖尾
                    ProcessNames = new[] { "antigravity" },
                    OverlayTitle = "Gemini Boot Animation",
                    FadeStartSeconds = 12.93,
                    ShowSubtitles = false, // 成片第 388 帧 ≈ 12.93s 起已经是循环片段
                    Subtitles = new[]
                    {
                        new Subtitle("Where twin stars align, my blades carve a new horizon.", 2.68, 6.86),
                        new Subtitle("Ready to rewrite the universe?", 8.00, 10.20),
                    },
                    DrawIcon = Icons.Gemini
                },
                new Profile
                {
                    Key = "deepseek",
                    Title = "DeepSeek 开机动画",
                    AppName = "DeepSeek Harness",
                    KeyLo = 0.10,
                    KeyHi = 0.22, // 取自循环素材暗部的亮度估值，单独版没有去背景参数
                    ProcessNames = new[] { "deepseekharness" },
                    IgnoreProcessSeparators = true,
                    OverlayTitle = "DeepSeek Boot Animation",
                    FadeStartSeconds = 11.7,
                    ShowSubtitles = true,
                    Subtitles = new[]
                    {
                        new Subtitle("Where the moonlight falls, the deep answers.", 0.0, 3.833),
                        new Subtitle("Name your target, I never miss!", 4.334, 6.8),
                    },
                    DrawIcon = Icons.DeepSeek
                },
            };
        }
    }
}
