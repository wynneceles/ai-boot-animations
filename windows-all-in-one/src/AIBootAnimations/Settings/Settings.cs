using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;
using AIBootAnimations.Utils;

namespace AIBootAnimations.Settings
{
    /// 四个应用共用的一份设置：%APPDATA%\AIBootAnimations\settings.json
    public class Settings
    {
        public bool PlayIntro = true; // 应用启动时播放开屏动画
        public bool LoopBackground = true; // 开屏后保留半透明循环背景
        public bool StaticBackground; // 背景停在开屏最后一帧（不放循环视频，省电）
        public double ResidualAlpha = 0.10; // 循环背景不透明度。原版默认 25%，压字太明显，预设 10%
        public double IntroVolume = 0; // 开屏音量（再乘系统音量）。默认静音
        public string ContrastMode = "light"; // 背景适配：light 浅色（去背景 + 调色）/ off 原样
        public string CloseAction = "tray"; // 点「启动设置」的关闭按钮：tray 缩到托盘 / exit 完全退出
        public bool TrayTipShown; // 第一次缩到托盘时提示过了
        public readonly Dictionary<string, AppSettings> Apps = new Dictionary<string, AppSettings>();
        readonly List<Profile> profiles;

        public Settings(List<Profile> profiles)
        {
            this.profiles = profiles;
            foreach (var p in profiles)
            {
                Apps[p.Key] = new AppSettings(p);
            }
        }

        public static string Dir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AIBootAnimations"); }
        }

        public static string FilePath
        {
            get { return Path.Combine(Dir, "settings.json"); }
        }

        public AppSettings Of(Profile p)
        { return Apps[p.Key]; }

        public Config ConfigFor(Profile p)
        {
            var a = Of(p);
            return new Config
            {
                PlayIntro = a.PlayIntro ?? PlayIntro,
                LoopBackground = a.LoopBackground ?? LoopBackground,
                StaticBackground = a.StaticBackground ?? StaticBackground,
                ResidualAlpha = a.ResidualAlpha ?? ResidualAlpha,
                IntroVolume = a.IntroVolume ?? IntroVolume,
                FadeStartSeconds = a.FadeStartSeconds,
                FadeDurationSeconds = a.FadeDurationSeconds,
                ShowSubtitles = a.ShowSubtitles,
                SubtitleFadeSeconds = a.SubtitleFadeSeconds,
                SubtitleWidthRatio = a.SubtitleWidthRatio,
                Subtitles = a.Subtitles,
                ContrastOn = ContrastMode != "off",
                ContrastLight = true,
            };
        }

        static double D(Dictionary<string, object> d, string k, double def)
        {
            object v;
            if (d.TryGetValue(k, out v) && v != null)
            {
                try { return Convert.ToDouble(v, CultureInfo.InvariantCulture); } catch { }
            }

            return def;
        }

        static bool B(Dictionary<string, object> d, string k, bool def)
        {
            object v;
            if (d.TryGetValue(k, out v) && v is bool) return (bool)v;
            return def;
        }

        static bool? NB(Dictionary<string, object> d, string k)
        {
            object v;
            return d.TryGetValue(k, out v) && v is bool ? (bool?)(bool)v : null;
        }

        static double? ND(Dictionary<string, object> d, string k, double lo, double hi)
        {
            object v;
            if (!d.TryGetValue(k, out v) || v == null) return null;
            try
            {
                return Clamp(Convert.ToDouble(v, CultureInfo.InvariantCulture), lo, hi);
            }
            catch
            {
                return null;
            }
        }

        static string S(Dictionary<string, object> d, string k, string def)
        {
            object v;
            return d.TryGetValue(k, out v) && v is string ? (string)v : def;
        }

        static double Clamp(double v, double lo, double hi)
        { return Math.Max(lo, Math.Min(hi, v)); }

        static Dictionary<string, object> Parse(string json)
        { return new JavaScriptSerializer().DeserializeObject(json) as Dictionary<string, object>; }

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
            catch (Exception e)
            {
                Log.W("设置文件读不了，用默认值：" + e.Message);
            }

            if (s.Save() && migrated) s.DeletePerAppFiles(); // 合并成功后再删旧文件
            return s;
        }

        void Read(Dictionary<string, object> d)
        {
            PlayIntro = B(d, "playIntro", PlayIntro);
            LoopBackground = B(d, "loopBackground", LoopBackground);
            StaticBackground = B(d, "staticBackground", StaticBackground);
            ResidualAlpha = Clamp(D(d, "residualAlpha", ResidualAlpha), 0, 0.8);
            IntroVolume = Clamp(D(d, "introVolume", IntroVolume), 0, 1);
            ContrastMode = S(d, "contrastMode", ContrastMode) == "off" ? "off" : "light"; // 上一版的「自动」「深色」都并入浅色
            CloseAction = S(d, "closeAction", CloseAction) == "exit" ? "exit" : "tray";
            TrayTipShown = B(d, "trayTipShown", TrayTipShown);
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
            a.PlayIntro = NB(d, "playIntro");
            a.LoopBackground = NB(d, "loopBackground");
            a.StaticBackground = NB(d, "staticBackground");
            a.ResidualAlpha = ND(d, "residualAlpha", 0, 0.8);
            a.IntroVolume = ND(d, "introVolume", 0, 1);
            a.FadeStartSeconds = D(d, "fadeStartSeconds", a.FadeStartSeconds);
            a.FadeDurationSeconds = D(d, "fadeDurationSeconds", a.FadeDurationSeconds);
            a.ShowSubtitles = B(d, "showSubtitles", a.ShowSubtitles);
            a.SubtitleFadeSeconds = D(d, "subtitleFadeSeconds", a.SubtitleFadeSeconds);
            a.SubtitleWidthRatio = D(d, "subtitleWidthRatio", a.SubtitleWidthRatio);
            object subs;
            if (d.TryGetValue("subtitles", out subs) && subs is object[])
            {
                var list = new List<Subtitle>();
                foreach (var o in (object[])subs)
                {
                    var x = o as Dictionary<string, object>;
                    if (x == null || !x.ContainsKey("text")) continue;
                    list.Add(new Subtitle(Convert.ToString(x["text"]), D(x, "start", 0), D(x, "end", 0)));
                }

                a.Subtitles = list;
            }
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
                    Of(p).PlayIntro = null;
                    Of(p).LoopBackground = null;
                    Of(p).StaticBackground = null;
                    Of(p).ResidualAlpha = null;
                    Of(p).IntroVolume = null;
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
                catch (Exception e)
                {
                    Log.W("旧设置 " + f + " 读不了：" + e.Message);
                }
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

        static string N(double v)
        { return v.ToString("0.###", CultureInfo.InvariantCulture); }

        static string L(bool v)
        { return v ? "true" : "false"; }

        public bool Save()
        {
            try
            {
                Directory.CreateDirectory(Dir);
                var js = new JavaScriptSerializer();
                var sb = new StringBuilder();
                sb.Append("{\n");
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
                    var p = profiles[i];
                    var a = Of(p);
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
                    sb.Append("      \"subtitles\" : [\n");
                    for (int j = 0; j < a.Subtitles.Count; j++)
                    {
                        var t = a.Subtitles[j];
                        sb.Append("        { \"start\" : " + N(t.Start) + ", \"end\" : " + N(t.End) + ", \"text\" : " + js.Serialize(t.Text) + " }");
                        sb.Append(j < a.Subtitles.Count - 1 ? ",\n" : "\n");
                    }

                    sb.Append("      ]\n    }");
                    sb.Append(i < profiles.Count - 1 ? ",\n" : "\n");
                }

                sb.Append("  }\n}\n");
                File.WriteAllText(FilePath, sb.ToString(), new UTF8Encoding(false));
                return true;
            }
            catch (Exception e)
            {
                Log.W("设置文件写不了：" + e.Message);
                return false;
            }
        }
    }
}
