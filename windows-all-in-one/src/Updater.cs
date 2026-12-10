// 开机动画 Windows 版共用的「检查更新」：看 GitHub Releases 上本产品的最新正式版本，有新版就在托盘图标上加红点、弹一次气泡，
// 用户点「更新」后：下载 → 核对 sha256 → 检查压缩包路径 → 解压 → 用新包里的 update.ps1 先编译到临时目录（失败的话旧版完全不动）
// → 小程序自己退出 → update.ps1 换上新版并重新启动（正在显示的背景会接回来，不再弹设置窗口）。
//
// 五个 Windows 版（Claude / GPT / Gemini / DeepSeek 单独版和四合一）各放一份完全相同的这个文件，CI 会比对五份是否一致：
// 改的话五份一起改。用系统自带的 .NET Framework 4.x 编译器编译（C# 5 语法：不用 $""、?.、out var）。
//
// 旧版程序会调用新版包里的 update.ps1，所以下面这些一旦发布就不能再改（改了旧版就更新不上来）：
//   发布资产名 <应用>-Windows.zip、压缩包顶层目录名 <应用>-Windows、
//   update.ps1 的参数：-Build -Out <目录>（编译出完整的程序目录，成功返回 0）
//                      -Swap -From <目录> -Target <安装目录> -WaitPid <进程号> -RestartArgs "<参数>"（等旧进程退出，换上新版，重新启动）
//
// Copyright (C) 2026 wynneceles
// 本程序以 GNU GPL v3 发布，见仓库根目录 LICENSE。
// This program is free software under the GNU General Public License v3.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Threading;
using Microsoft.Win32;
using WF = System.Windows.Forms;
using SD = System.Drawing;

namespace BootAnimationUpdate
{
    /// 每个版本不一样的部分
    public class UpdateOptions
    {
        public string Repo = "wynneceles/ai-boot-animations";
        public string AppName;        // 进程名 / exe 名 / 开机自启项名，例如 ClaudeBootAnimation
        public string DisplayName;    // 给用户看的名字，例如 Claude 开机动画
        public string TagPrefix;      // v、gpt-v、gemini-v、deepseek-v、aio-win-v
        public string Version;        // 本程序的版本号，例如 1.5.0
        public string StateDir;       // 记检查时间等的地方（和设置文件放一起）
        public Action<string> Log;
        public string AssetName { get { return AppName + "-Windows.zip"; } }
        public string PackageDir { get { return AppName + "-Windows"; } }
    }

    public class ReleaseNote
    {
        public int[] Version;
        public List<string> Lines = new List<string>();
        public bool Relevant;   // 这一版有没有 Windows 的改动：只写了 macOS / Linux 段的是 false
        public string Display { get { return UpdateCore.Show(Version); } }
    }

    public class ReleaseInfo
    {
        public string Tag;
        public int[] Version;
        public string AssetUrl;
        public long AssetSize;
        public string Sha256;
        public List<ReleaseNote> Notes = new List<ReleaseNote>();   // 不比这一版新的各个发布，新的在前
        public string Display { get { return UpdateCore.Show(Version); } }
    }

    public class UpdateException : Exception
    {
        public UpdateException(string msg) : base(msg) { }
    }

    /// 不碰界面的部分：版本号、发布说明、下载、校验、解压。CI 用 --update-selftest 直接测这些
    public static class UpdateCore
    {
        public const int PageSize = 100;
        public const int MaxPages = 10;
        public const long MaxUnpackedBytes = 2L * 1024 * 1024 * 1024;   // 防压缩炸弹：正常的包远小于这个

        public static string Show(int[] v) { return v == null ? "?" : string.Join(".", v.Select(x => x.ToString(CultureInfo.InvariantCulture)).ToArray()); }

        /// "1.3.0" → [1, 3, 0]；每段只能是数字、不带正负号和前导零，不是三段就是 null
        public static int[] ParseVersion(string s)
        {
            if (s == null) return null;
            var parts = s.Split('.');
            if (parts.Length != 3) return null;
            var r = new int[3];
            for (int i = 0; i < 3; i++)
            {
                var p = parts[i];
                if (p.Length == 0 || p.Length > 9 || !p.All(c => c >= '0' && c <= '9') || (p.Length > 1 && p[0] == '0')) return null;
                r[i] = int.Parse(p, CultureInfo.InvariantCulture);
            }
            return r;
        }

        public static int Compare(int[] a, int[] b)
        {
            for (int i = 0; i < 3; i++) if (a[i] != b[i]) return a[i] < b[i] ? -1 : 1;
            return 0;
        }

        public static int[] ReleaseVersion(string tag, string prefix)
        {
            if (tag == null || !tag.StartsWith(prefix, StringComparison.Ordinal)) return null;
            return ParseVersion(tag.Substring(prefix.Length));
        }

        /// 只认 GitHub 的 https 地址；allowFile 只给自动测试用（本地假发布）
        public static bool IsTrustedUrl(string url, bool allowFile)
        {
            Uri u;
            if (!Uri.TryCreate(url, UriKind.Absolute, out u)) return false;
            if (allowFile && u.IsFile) return true;
            if (u.Scheme != Uri.UriSchemeHttps) return false;
            string host = u.Host.ToLowerInvariant();
            return host == "github.com" || host.EndsWith(".githubusercontent.com", StringComparison.Ordinal);
        }

        /// GitHub 的 digest 是 "sha256:<64 位十六进制>"
        public static string Sha256FromDigest(string digest)
        {
            if (digest == null || !digest.StartsWith("sha256:", StringComparison.Ordinal)) return null;
            string hex = digest.Substring(7).ToLowerInvariant();
            if (hex.Length != 64 || !hex.All(c => (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f'))) return null;
            return hex;
        }

        public static string Sha256Of(string file)
        {
            using (var f = File.OpenRead(file))
            using (var h = SHA256.Create())
                return string.Concat(h.ComputeHash(f).Select(b => b.ToString("x2")).ToArray());
        }

        static string Str(Dictionary<string, object> d, string k)
        {
            object v; return d.TryGetValue(k, out v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : null;
        }
        static bool Bool(Dictionary<string, object> d, string k)
        {
            object v; return d.TryGetValue(k, out v) && v is bool && (bool)v;
        }

        /// 从发布说明里取 Windows 相关的条目：第一个平台段（「**macOS**」「**Windows**」「**Linux**」这类粗体标题行）之前的通用条目，加上 Windows 段的条目；
        /// 只认「- 」「* 」开头的条目，代码块、安装命令、说明段落都不要；去掉 **、`、末尾的（PR #…，作者 @…）。
        /// Relevant：有 Windows 改动。有 Windows 段（写成段落也算）、不分平台段、或开头有通用条目都算；只有 macOS / Linux 段的不算
        public static ReleaseNote WindowsNotes(string body, int[] version)
        {
            var note = new ReleaseNote { Version = version, Relevant = true };
            if (string.IsNullOrEmpty(body)) return note;
            if (body.Length > 100000) body = body.Substring(0, 100000);
            var lines = new List<string>();
            bool inCode = false;
            foreach (var raw in body.Replace("\r\n", "\n").Split('\n'))
            {
                string t = raw.Trim();
                if (t.StartsWith("```", StringComparison.Ordinal)) { inCode = !inCode; continue; }
                if (!inCode) lines.Add(t);
            }
            var headers = new List<KeyValuePair<int, string>>();
            for (int i = 0; i < lines.Count; i++) { string h = Header(lines[i]); if (h != null) headers.Add(new KeyValuePair<int, string>(i, h)); }
            int firstHeader = headers.Count > 0 ? headers[0].Key : lines.Count;
            var picked = lines.Take(firstHeader).ToList();
            int win = headers.FindIndex(h => h.Value == "windows");
            if (win >= 0)
            {
                int end = win + 1 < headers.Count ? headers[win + 1].Key : lines.Count;
                picked.AddRange(lines.Skip(headers[win].Key + 1).Take(end - headers[win].Key - 1));
            }
            foreach (var t in picked)
            {
                if (!t.StartsWith("- ", StringComparison.Ordinal) && !t.StartsWith("* ", StringComparison.Ordinal)) continue;
                string x = t.Substring(2).Replace("**", "").Replace("`", "");
                x = Regex.Replace(x, @"[（(]PR #[0-9]+[，,] *作者 *@[^）)]+[）)]\s*$", "").Trim();
                if (x.Length > 300) x = x.Substring(0, 300) + "…";   // 网上来的内容，单条太长就截断
                if (x.Length > 0) note.Lines.Add(x);
            }
            note.Relevant = win >= 0 || headers.Count == 0 || note.Lines.Count > 0;
            return note;
        }

        /// 平台标题：整行是「**macOS**」「**Windows：**」这类粗体，去掉空格和中英文冒号后是平台名才算；别的粗体行（如「**修复**」）不算分段
        static string Header(string t)
        {
            if (!t.StartsWith("**", StringComparison.Ordinal) || t.Length <= 4) return null;
            string tail = t.Replace(" ", "");
            if (!(tail.EndsWith("**", StringComparison.Ordinal) || tail.EndsWith("**:", StringComparison.Ordinal) || tail.EndsWith("**：", StringComparison.Ordinal))) return null;
            string x = t.Trim(' ', ':', '：', '*').Replace(" ", "").ToLowerInvariant();
            if (x == "mac") x = "macos";
            return x == "macos" || x == "windows" || x == "linux" ? x : null;
        }

        /// 只在带本版 Windows 安装包的正式发布里挑版本号最大的：不看草稿、预发布、别的产品，也不看没带 Windows 包的发布
        public static ReleaseInfo PickLatest(IEnumerable<Dictionary<string, object>> releases, UpdateOptions o, bool allowFile)
        {
            var cands = new List<Tuple<Dictionary<string, object>, Dictionary<string, object>, int[]>>();
            foreach (var r in releases)
            {
                if (Bool(r, "draft") || Bool(r, "prerelease")) continue;
                var v = ReleaseVersion(Str(r, "tag_name"), o.TagPrefix);
                if (v == null) continue;
                object assets; if (!r.TryGetValue("assets", out assets) || !(assets is object[])) continue;
                var a = ((object[])assets).OfType<Dictionary<string, object>>().FirstOrDefault(x => Str(x, "name") == o.AssetName);
                if (a == null) continue;
                cands.Add(Tuple.Create(r, a, v));
            }
            if (cands.Count == 0) throw new UpdateException("仓库里找不到带 Windows 安装包的正式发布");
            var best = cands[0];
            foreach (var c in cands) if (Compare(c.Item3, best.Item3) > 0) best = c;
            string tag = Str(best.Item1, "tag_name");
            string sha = Sha256FromDigest(Str(best.Item2, "digest"));
            if (sha == null) throw new UpdateException(tag + " 的 " + o.AssetName + " 没有 sha256，没法核对");
            string url = Str(best.Item2, "browser_download_url");
            if (!IsTrustedUrl(url, allowFile)) throw new UpdateException("下载地址不是 GitHub：" + url);
            long size = 0; long.TryParse(Str(best.Item2, "size"), NumberStyles.Integer, CultureInfo.InvariantCulture, out size);
            var info = new ReleaseInfo { Tag = tag, Version = best.Item3, AssetUrl = url, AssetSize = size, Sha256 = sha };
            var older = cands.Where(c => Compare(c.Item3, best.Item3) <= 0).ToList();
            older.Sort((a, b) => Compare(b.Item3, a.Item3));   // 新的在前
            info.Notes = older.Select(c => WindowsNotes(Str(c.Item1, "body"), c.Item3)).ToList();
            return info;
        }

        public static List<Dictionary<string, object>> ParseReleases(string json)
        {
            var js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
            var arr = js.DeserializeObject(json) as object[];
            if (arr == null) throw new UpdateException("GitHub 返回的不是发布列表");
            return arr.OfType<Dictionary<string, object>>().ToList();
        }

        static void UseTls12()
        {
            try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; } catch { }
        }

        /// 一页一页拿，直到某页不满一页
        public static List<Dictionary<string, object>> FetchReleases(UpdateOptions o)
        {
            UseTls12();
            var all = new List<Dictionary<string, object>>();
            for (int page = 1; page <= MaxPages; page++)
            {
                var req = (HttpWebRequest)WebRequest.Create("https://api.github.com/repos/" + o.Repo + "/releases?per_page=" + PageSize + "&page=" + page);
                req.Accept = "application/vnd.github+json";
                req.UserAgent = o.AppName;
                req.Timeout = 30000; req.ReadWriteTimeout = 30000;
                req.CachePolicy = new System.Net.Cache.RequestCachePolicy(System.Net.Cache.RequestCacheLevel.NoCacheNoStore);
                string body;
                try
                {
                    using (var resp = (HttpWebResponse)req.GetResponse())
                    using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                        body = sr.ReadToEnd();
                }
                catch (WebException e)
                {
                    var hr = e.Response as HttpWebResponse;
                    throw new UpdateException(hr != null ? "GitHub 返回 HTTP " + (int)hr.StatusCode : "连不上 GitHub：" + e.Message);
                }
                var batch = ParseReleases(body);
                all.AddRange(batch);
                if (batch.Count < PageSize) break;
            }
            return all;
        }

        /// 下载：自己一跳一跳地跟重定向，每一跳都还得是 GitHub 的 https 地址
        public static void Download(string url, string dest, bool allowFile, Action<double> progress)
        {
            UseTls12();
            for (int hop = 0; hop < 10; hop++)
            {
                if (!IsTrustedUrl(url, allowFile)) throw new UpdateException("下载地址不是 GitHub：" + url);
                var u = new Uri(url);
                if (u.IsFile)
                {
                    File.Copy(u.LocalPath, dest, true);
                    if (progress != null) progress(1);
                    return;
                }
                var req = (HttpWebRequest)WebRequest.Create(u);
                req.AllowAutoRedirect = false;
                req.UserAgent = "BootAnimationUpdater";
                req.Timeout = 30000; req.ReadWriteTimeout = 120000;
                HttpWebResponse resp;
                try { resp = (HttpWebResponse)req.GetResponse(); }
                catch (WebException e)
                {
                    var hr = e.Response as HttpWebResponse;
                    if (hr == null) throw new UpdateException("下载失败：" + e.Message);
                    resp = hr;
                }
                using (resp)
                {
                    int code = (int)resp.StatusCode;
                    if (code >= 300 && code < 400)
                    {
                        string loc = resp.Headers["Location"];
                        if (string.IsNullOrEmpty(loc)) throw new UpdateException("下载跳转没有目标地址");
                        url = new Uri(u, loc).AbsoluteUri;
                        continue;
                    }
                    if (code != 200) throw new UpdateException("下载失败：HTTP " + code);
                    long total = resp.ContentLength, got = 0;
                    var buf = new byte[1 << 16];
                    using (var s = resp.GetResponseStream())
                    using (var f = File.Create(dest))
                    {
                        int n, lastPct = -1;
                        while ((n = s.Read(buf, 0, buf.Length)) > 0)
                        {
                            f.Write(buf, 0, n); got += n;
                            if (total > 0 && progress != null)
                            {
                                int pct = (int)(got * 100 / total);
                                if (pct != lastPct) { lastPct = pct; progress(got / (double)total); }
                            }
                        }
                    }
                    if (total > 0 && got != total) throw new UpdateException("下载没有完成（" + got + "/" + total + " 字节）");
                    return;
                }
            }
            throw new UpdateException("下载跳转次数太多");
        }

        /// 解压前逐条检查：不准有绝对路径、盘符、..，解出来的每个文件都必须落在 root 里面
        public static void SafeExtract(string zip, string root)
        {
            string rootFull = Path.GetFullPath(root).TrimEnd('\\') + "\\";
            Directory.CreateDirectory(rootFull);
            using (var z = ZipFile.OpenRead(zip))
            {
                long sum = 0;
                foreach (var e in z.Entries)
                {
                    string name = e.FullName.Replace('/', '\\');
                    if (name.Length == 0 || name.StartsWith("\\", StringComparison.Ordinal) || name.Contains(":")
                        || name.Split('\\').Any(p => p == ".."))
                        throw new UpdateException("压缩包里有越界路径 " + e.FullName);
                    string dest = Path.GetFullPath(Path.Combine(rootFull, name));
                    if (!dest.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase)) throw new UpdateException("压缩包里有越界路径 " + e.FullName);
                    sum += e.Length;
                    if (sum > MaxUnpackedBytes) throw new UpdateException("压缩包解开后太大");
                }
                foreach (var e in z.Entries)
                {
                    string dest = Path.GetFullPath(Path.Combine(rootFull, e.FullName.Replace('/', '\\')));
                    if (e.FullName.EndsWith("/", StringComparison.Ordinal) || e.FullName.EndsWith("\\", StringComparison.Ordinal)) { Directory.CreateDirectory(dest); continue; }
                    Directory.CreateDirectory(Path.GetDirectoryName(dest));
                    e.ExtractToFile(dest, true);
                }
            }
        }

        /// 编译出来的 exe 自带的版本号（AssemblyFileVersion）
        public static int[] ExeVersion(string exe)
        {
            try { return ParseVersion(FileVersionInfo.GetVersionInfo(exe).FileVersion); } catch { return null; }
        }

        /// 自测（CI 用，不联网）：版本号、发布说明、选版本、zip 越界路径。返回出错的条目，全对就是空列表
        public static List<string> SelfTest(UpdateOptions o, string workDir)
        {
            var bad = new List<string>();
            Action<bool, string> ok = (c, what) => { if (!c) bad.Add(what); };
            ok(ParseVersion("1.2.3") != null && Compare(ParseVersion("1.10.0"), ParseVersion("1.9.9")) > 0, "版本号比较");
            ok(ParseVersion("1.2") == null && ParseVersion("01.2.3") == null && ParseVersion("1.2.3-beta") == null && ParseVersion("-1.2.3") == null, "非法版本号");
            ok(ReleaseVersion(o.TagPrefix + "1.2.3", o.TagPrefix) != null && ReleaseVersion("other-v1.2.3", o.TagPrefix) == null, "tag 前缀");
            ok(IsTrustedUrl("https://github.com/a/b", false) && IsTrustedUrl("https://objects.githubusercontent.com/x", false), "可信地址");
            ok(!IsTrustedUrl("http://github.com/a", false) && !IsTrustedUrl("https://github.com.evil.com/a", false) && !IsTrustedUrl("https://evilgithubusercontent.com/a", false)
               && !IsTrustedUrl("file:///C:/x.zip", false), "不可信地址");
            ok(Sha256FromDigest("sha256:" + new string('a', 64)) != null && Sha256FromDigest("sha1:" + new string('a', 64)) == null && Sha256FromDigest("sha256:xyz") == null, "digest 格式");
            var macOnly = WindowsNotes("**macOS**\n- 只改了 Mac", new[] { 1, 0, 0 });
            ok(!macOnly.Relevant && macOnly.Lines.Count == 0, "只有 macOS 段 → 不用更新");
            var both = WindowsNotes("通用说明段落\n- 通用条目\n\n**macOS**\n- Mac 条目\n\n**Windows：**\n- Win 条目（PR #12，作者 @someone）\n```\nirm x | iex\n```\n**Linux**\n- Linux 条目", new[] { 1, 0, 0 });
            ok(both.Relevant && both.Lines.SequenceEqual(new[] { "通用条目", "Win 条目" }), "取通用 + Windows 条目：" + string.Join(" | ", both.Lines.ToArray()));
            var plain = WindowsNotes("修了点东西\n- 某条", new[] { 1, 0, 0 });
            ok(plain.Relevant && plain.Lines.Count == 1, "不分平台 → 算有改动");
            var winPara = WindowsNotes("**macOS**\n- m\n**Windows**\n写成一段话的说明", new[] { 1, 0, 0 });
            ok(winPara.Relevant && winPara.Lines.Count == 0, "Windows 段是段落也算有改动");
            ok(WindowsNotes("**修复**\n- x", new[] { 1, 0, 0 }).Lines.Count == 1, "别的粗体行不算分段");
            // 选版本：草稿、预发布、别的前缀、没带 Windows 包的都不算
            string digest = "sha256:" + new string('b', 64);
            Func<string, bool, bool, string, string, Dictionary<string, object>> rel = (tag, draft, pre, asset, body) => new Dictionary<string, object> {
                { "tag_name", tag }, { "draft", draft }, { "prerelease", pre }, { "body", body },
                { "assets", new object[] { new Dictionary<string, object> { { "name", asset }, { "browser_download_url", "https://github.com/x/y/releases/download/" + tag + "/" + asset }, { "size", 123 }, { "digest", digest } } } } };
            var list = new List<Dictionary<string, object>> {
                rel(o.TagPrefix + "1.0.0", false, false, o.AssetName, "**Windows**\n- 一"),
                rel(o.TagPrefix + "1.2.0", false, false, o.AssetName, "**macOS**\n- 只有 Mac"),
                rel(o.TagPrefix + "9.0.0", true, false, o.AssetName, "草稿"),
                rel(o.TagPrefix + "8.0.0", false, true, o.AssetName, "预发布"),
                rel(o.TagPrefix + "7.0.0", false, false, o.AppName + ".zip", "只有 Mac 包"),
                rel("zz-other-v5.0.0", false, false, o.AssetName, "别的产品"),
                rel(o.TagPrefix + "1.1.0", false, false, o.AssetName, "- 通用"),
            };
            try
            {
                var best = PickLatest(list, o, false);
                ok(best.Display == "1.2.0" && best.Notes.Count == 3 && best.Notes[0].Display == "1.2.0" && !best.Notes[0].Relevant && best.Notes[1].Relevant, "选最新正式版：" + best.Display);
            }
            catch (Exception e) { bad.Add("选最新正式版出错：" + e.Message); }
            try { PickLatest(new List<Dictionary<string, object>> { rel(o.TagPrefix + "1.0.0", false, false, "x.zip", "") }, o, false); bad.Add("没有 Windows 包时应该报错"); }
            catch (UpdateException) { }
            // zip 越界路径
            try
            {
                Directory.CreateDirectory(workDir);
                string z = Path.Combine(workDir, "slip.zip"), outDir = Path.Combine(workDir, "slip-out");
                if (File.Exists(z)) File.Delete(z);
                using (var a = ZipFile.Open(z, ZipArchiveMode.Create))
                {
                    using (var w = new StreamWriter(a.CreateEntry("ok/fine.txt").Open())) w.Write("ok");
                    using (var w = new StreamWriter(a.CreateEntry("../evil.txt").Open())) w.Write("evil");
                }
                bool threw = false;
                try { SafeExtract(z, outDir); } catch (UpdateException) { threw = true; }
                ok(threw && !File.Exists(Path.Combine(workDir, "evil.txt")) && !File.Exists(Path.Combine(outDir, "ok", "fine.txt")), "zip 越界路径要整包拒绝");
            }
            catch (Exception e) { bad.Add("zip 测试出错：" + e.Message); }
            return bad;
        }
    }

    /// 托盘里的检查更新：菜单项、红点、气泡、确认框、下载安装和重启
    public class UpdateController
    {
        public const double CheckIntervalHours = 24;
        public const double PollIntervalMinutes = 60;
        readonly UpdateOptions o;
        readonly WF.NotifyIcon tray;
        readonly Func<bool> getAuto;
        readonly Action<bool> setAuto;
        readonly Func<string> resumeArgs;   // 重启后要接回的状态，例如 --resume-loop；由各版本自己给
        readonly Action quit;               // 收起浮层、托盘，退出程序
        readonly Dispatcher ui;
        WF.ToolStripMenuItem versionItem, autoItem, checkItem;
        DispatcherTimer timer;
        SD.Icon baseIcon, badgeIcon;
        IntPtr badgeHandle = IntPtr.Zero;
        bool busy;
        string busyText;
        ReleaseInfo available;
        const string BalloonTitlePrefix = "有新版本 ";

        // 自动测试用（命令行参数，正常从开机自启启动时都没有）
        public string FeedFile;      // --update-feed：用本地 JSON 代替 GitHub 发布列表，允许 file:// 下载地址
        public bool AutoYes;         // --update-yes：不弹确认框和提示框，直接更新，结果只记日志

        public UpdateController(UpdateOptions options, WF.NotifyIcon tray, Func<bool> getAuto, Action<bool> setAuto, Func<string> resumeArgs, Action quit)
        {
            o = options; this.tray = tray; this.getAuto = getAuto; this.setAuto = setAuto; this.resumeArgs = resumeArgs; this.quit = quit;
            ui = Dispatcher.CurrentDispatcher;
            baseIcon = tray.Icon;
            tray.BalloonTipClicked += delegate
            {
                if (tray.BalloonTipTitle != null && tray.BalloonTipTitle.StartsWith(o.DisplayName + " " + BalloonTitlePrefix, StringComparison.Ordinal)) OpenAvailable();
            };
        }

        void Log(string s) { if (o.Log != null) o.Log("检查更新：" + s); }
        bool Testing { get { return FeedFile != null; } }

        // ── 记录：上次检查时间、已经提醒过的版本 ──
        string StatePath { get { return Path.Combine(o.StateDir, "update-state.json"); } }
        Dictionary<string, object> LoadState()
        {
            try
            {
                if (File.Exists(StatePath))
                {
                    var d = new JavaScriptSerializer().DeserializeObject(File.ReadAllText(StatePath, Encoding.UTF8)) as Dictionary<string, object>;
                    if (d != null) return d;
                }
            }
            catch (Exception e) { Log("记录读不了：" + e.Message); }
            return new Dictionary<string, object>();
        }
        void SaveState(Dictionary<string, object> d)
        {
            try { Directory.CreateDirectory(o.StateDir); File.WriteAllText(StatePath, new JavaScriptSerializer().Serialize(d), new UTF8Encoding(false)); }
            catch (Exception e) { Log("记录写不了：" + e.Message); }
        }
        static string S(Dictionary<string, object> d, string k) { object v; return d.TryGetValue(k, out v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : null; }

        /// 程序目录（exe 所在目录）
        public static string InstallDir { get { return AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\'); } }
        string ExePath { get { return Path.Combine(InstallDir, o.AppName + ".exe"); } }

        /// 只有安装命令装好的那一份（开机自启指向的就是自己）才更新：别处的副本换了也用不上
        public bool IsInstalledCopy
        {
            get
            {
                try
                {
                    using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))
                    {
                        var v = k == null ? null : k.GetValue(o.AppName) as string;
                        if (v == null) return false;
                        return string.Equals(Path.GetFullPath(v.Trim().Trim('"')), Path.GetFullPath(ExePath), StringComparison.OrdinalIgnoreCase);
                    }
                }
                catch { return false; }
            }
        }

        // ── 菜单 ──
        /// 往托盘菜单里加三项：版本号、自动检查更新、检查更新。四合一每次打开菜单都重建，可以反复调用
        public void AddMenuItems(WF.ToolStripItemCollection items)
        {
            versionItem = new WF.ToolStripMenuItem("版本 " + o.Version) { Enabled = false };
            autoItem = new WF.ToolStripMenuItem("自动检查更新");
            autoItem.Click += delegate { bool v = !getAuto(); setAuto(v); Log("自动检查更新 → " + v); Refresh(); };
            checkItem = new WF.ToolStripMenuItem("检查更新…");
            checkItem.Click += delegate { if (available != null) OpenAvailable(); else Check(true); };
            items.Add(versionItem); items.Add(autoItem); items.Add(checkItem);
            Refresh();
        }

        public void Refresh()
        {
            if (autoItem != null) autoItem.Checked = getAuto();
            if (checkItem != null)
            {
                checkItem.Text = busy ? busyText : available != null ? "更新到 " + available.Display + "…" : "检查更新…";
                checkItem.Enabled = !busy;
            }
            SetBadge(available != null);
        }

        /// 托盘图标右上角加个红点：有新版本可以更新
        void SetBadge(bool on)
        {
            try
            {
                if (!on) { if (tray.Icon != baseIcon) tray.Icon = baseIcon; return; }
                if (badgeIcon == null)
                {
                    using (var bmp = new SD.Bitmap(32, 32))
                    {
                        using (var g = SD.Graphics.FromImage(bmp))
                        {
                            g.SmoothingMode = SD.Drawing2D.SmoothingMode.AntiAlias;
                            g.DrawIcon(new SD.Icon(baseIcon, 32, 32), new SD.Rectangle(0, 0, 32, 32));
                            using (var white = new SD.SolidBrush(SD.Color.White)) g.FillEllipse(white, 17, 0, 15, 15);
                            using (var red = new SD.SolidBrush(SD.Color.FromArgb(232, 47, 47))) g.FillEllipse(red, 19, 2, 11, 11);
                        }
                        badgeHandle = bmp.GetHicon();
                        badgeIcon = SD.Icon.FromHandle(badgeHandle);
                    }
                }
                if (tray.Icon != badgeIcon) tray.Icon = badgeIcon;
            }
            catch (Exception e) { Log("红点画不了：" + e.Message); }
        }

        [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);
        public void Dispose()
        {
            if (timer != null) timer.Stop();
            try { if (tray.Icon == badgeIcon) tray.Icon = baseIcon; } catch { }
            if (badgeHandle != IntPtr.Zero) { DestroyIcon(badgeHandle); badgeHandle = IntPtr.Zero; }
        }

        // ── 定时检查 ──
        /// 每小时看一次：开着自动检查、而且离上次检查满 24 小时才真的去查。启动 10–60 秒后先看一次（同时装了几个版本时别一起查）
        public void Start(string updatedTo)
        {
            CleanLeftovers();
            AnnounceUpdated(updatedTo);
            timer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(PollIntervalMinutes) };
            timer.Tick += delegate { AutoCheck(); };
            timer.Start();
            var first = new DispatcherTimer { Interval = TimeSpan.FromSeconds(Testing ? 2 : 10 + new Random().Next(0, 50)) };
            first.Tick += delegate { first.Stop(); if (Testing) Check(true); else AutoCheck(); };
            first.Start();
        }

        /// 更新到一半被打断（关机、注销）留下的临时目录：放了 10 分钟以上的就删掉
        void CleanLeftovers()
        {
            try
            {
                string parent = Path.GetDirectoryName(InstallDir);
                if (parent == null) return;
                foreach (var d in Directory.GetDirectories(parent, "." + o.AppName + "-update-*"))
                    if ((DateTime.Now - Directory.GetLastWriteTime(d)).TotalMinutes > 10)
                    {
                        try { Directory.Delete(d, true); Log("清掉上次没装完的更新目录 " + Path.GetFileName(d)); }
                        catch (Exception e) { Log("清不掉上次没装完的更新目录 " + Path.GetFileName(d) + "：" + e.Message); }
                    }
            }
            catch { }
        }

        /// 更新后第一次启动（update.ps1 带着 --updated-to 启动的）：版本对得上就弹气泡说已更新，对不上说明没装上、还是旧版
        void AnnounceUpdated(string tag)
        {
            if (tag == null) return;
            var want = UpdateCore.ReleaseVersion(tag, o.TagPrefix);
            if (want != null && UpdateCore.Show(want) == o.Version)
            {
                Log("已更新到 " + o.Version);
                tray.ShowBalloonTip(5000, o.DisplayName + " 已更新到 " + o.Version, "新版本已经在运行了。", WF.ToolTipIcon.Info);
            }
            else
            {
                Log("更新到 " + tag + " 没装上，现在还是 " + o.Version + "（详情见同目录的 update-log.txt）");
                tray.ShowBalloonTip(5000, o.DisplayName + " 这次没更新成", "还在用 " + o.Version + "，过一会儿可以再试一次。", WF.ToolTipIcon.Warning);
            }
        }

        void AutoCheck()
        {
            if (!getAuto() || busy) return;
            DateTime last;
            var st = LoadState();
            if (DateTime.TryParse(S(st, "lastCheck"), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out last)
                && (DateTime.UtcNow - last.ToUniversalTime()).TotalHours < CheckIntervalHours && (DateTime.UtcNow - last.ToUniversalTime()).TotalHours >= 0) return;
            Check(false);
        }

        void Alert(string title, string text, bool warn)
        {
            Log(title + "：" + text.Replace("\n", " "));
            if (AutoYes) return;
            System.Windows.MessageBox.Show(text, title, System.Windows.MessageBoxButton.OK, warn ? System.Windows.MessageBoxImage.Warning : System.Windows.MessageBoxImage.Information);
        }

        void SetBusy(string text) { busy = text != null; busyText = text; Refresh(); }

        /// 手动检查：结果（包括失败）都弹窗告诉用户。自动检查：不弹窗，查到新版本只加红点、弹一次气泡；失败只记日志、不算查过，下个小时再试
        public void Check(bool manual)
        {
            if (busy) return;
            if (!IsInstalledCopy)
            {
                Log("现在运行的不是安装命令装好的那一份（" + ExePath + "），跳过");
                if (manual) Alert("没法在这里更新", "现在运行的不是用安装命令装好的那一份（" + ExePath + "）。请用 README 里的一行安装命令安装或更新。", false);
                return;
            }
            var current = UpdateCore.ParseVersion(o.Version);
            if (current == null) { if (manual) Alert("没法检查更新", "读不到这个小程序自己的版本号。", true); return; }
            SetBusy("正在检查更新…");
            string feed = FeedFile;
            var opts = o;
            var th = new Thread(delegate ()
            {
                ReleaseInfo r = null; string err = null;
                try { r = UpdateCore.PickLatest(feed != null ? UpdateCore.ParseReleases(File.ReadAllText(feed, Encoding.UTF8)) : UpdateCore.FetchReleases(opts), opts, feed != null); }
                catch (Exception e) { err = e.Message; }
                ui.BeginInvoke(new Action(delegate { CheckDone(manual, current, r, err); }));
            }) { IsBackground = true };
            th.Start();
        }

        void CheckDone(bool manual, int[] current, ReleaseInfo r, string err)
        {
            SetBusy(null);
            if (r == null)
            {
                Log("失败：" + err);
                if (manual) Alert("检查更新失败", "这次没能查到新版本的信息，可能是网络不好或 GitHub 暂时访问不了，过一会儿再试试。", true);
                return;
            }
            var st = LoadState();
            st["lastCheck"] = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
            SaveState(st);
            if (UpdateCore.Compare(r.Version, current) <= 0)
            {
                available = null; Refresh();
                Log("已经是最新版本 " + o.Version + "（最新发布 " + r.Tag + "）");
                if (manual) Alert("已经是最新版本", "当前版本 " + o.Version + "。", false);
                return;
            }
            // 和 Mac 版共用发布：比当前新的这几版要是都只改了 macOS / Linux，Windows 就不用下载
            if (!r.Notes.Any(n => n.Relevant && UpdateCore.Compare(n.Version, current) > 0))
            {
                available = null; Refresh();
                Log("最新发布 " + r.Tag + " 比 " + o.Version + " 新，但这期间只有别的平台的改动，Windows 不用更新");
                if (manual) Alert("已经是最新版本", "当前版本 " + o.Version + "。新发布的 " + r.Display + " 只更新了 Mac 版，Windows 版不用更新。", false);
                return;
            }
            Log("有新版本 " + r.Tag + "，现在是 " + o.Version);
            available = r; Refresh();
            if (manual) { OpenAvailable(); return; }
            if (S(st, "notified") == r.Display) return;   // 同一个版本只主动提醒一次
            tray.ShowBalloonTip(10000, o.DisplayName + " " + BalloonTitlePrefix + r.Display, "点这里更新，或者右键托盘图标 →「更新到 " + r.Display + "…」。", WF.ToolTipIcon.Info);
            st["notified"] = r.Display;
            SaveState(st);
        }

        /// 从气泡或菜单点进来：用户这时正看着，才弹确认框
        public void OpenAvailable()
        {
            if (busy || available == null) return;
            var r = available;
            if (!AutoYes)
            {
                var res = System.Windows.MessageBox.Show(ConfirmText(r), o.DisplayName + " 有新版本 " + r.Display,
                    System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Question);
                if (res != System.Windows.MessageBoxResult.Yes) { Log("用户选择以后再说"); return; }   // 红点和「更新到 …」留着，想更新时直接点
            }
            Log("用户选择更新到 " + r.Tag);
            Install(r);
        }

        string ConfirmText(ReleaseInfo r)
        {
            var sb = new StringBuilder();
            sb.Append("当前版本 " + o.Version + "。更新要下载约 " + Math.Max(1, (int)Math.Round(r.AssetSize / 1048576.0)) + " MB，"
                + "装好后这个小程序会自动重新启动（大约半分钟）：不影响你的应用，正在显示的背景会接回来，不会再放开屏动画。");
            var cur = UpdateCore.ParseVersion(o.Version);
            var notes = r.Notes.Where(n => n.Lines.Count > 0 && (cur == null ? UpdateCore.Compare(n.Version, r.Version) == 0 : UpdateCore.Compare(n.Version, cur) > 0)).ToList();
            if (notes.Count > 0)
            {
                sb.Append("\n\n本次更新包括：");
                int shown = 0;
                foreach (var n in notes)
                {
                    if (shown >= 15) { sb.Append("\n……"); break; }
                    if (!(notes.Count == 1 && UpdateCore.Compare(n.Version, r.Version) == 0)) sb.Append("\n" + n.Display);
                    foreach (var l in n.Lines) { if (shown >= 15) break; sb.Append("\n· " + l); shown++; }
                }
            }
            sb.Append("\n\n现在更新吗？");
            return sb.ToString();
        }

        // ── 下载、编译、换新版 ──
        void Install(ReleaseInfo r)
        {
            if (busy) return;
            string parent = Path.GetDirectoryName(InstallDir);
            string work = Path.Combine(parent ?? Path.GetTempPath(), "." + o.AppName + "-update-" + Guid.NewGuid().ToString("N"));
            SetBusy("正在下载更新… 0%");
            bool allowFile = Testing;
            var th = new Thread(delegate ()
            {
                string err = null, stage = null;
                try { stage = Prepare(r, work, allowFile); }
                catch (Exception e) { err = e is UpdateException ? e.Message : e.ToString(); }
                ui.BeginInvoke(new Action(delegate { Prepared(r, work, stage, err); }));
            }) { IsBackground = true };
            th.Start();
        }

        /// 在后台线程跑：下载 → 核对 → 解压 → 新包的 update.ps1 编译出完整的程序目录 → 核对 exe 版本号。返回编好的目录
        string Prepare(ReleaseInfo r, string work, bool allowFile)
        {
            Directory.CreateDirectory(work);
            string zip = Path.Combine(work, o.AssetName);
            UpdateCore.Download(r.AssetUrl, zip, allowFile, delegate (double p)
            {
                ui.BeginInvoke(new Action(delegate { if (busy && busyText.StartsWith("正在下载", StringComparison.Ordinal)) SetBusy("正在下载更新… " + (int)(p * 100) + "%"); }));
            });
            ui.BeginInvoke(new Action(delegate { SetBusy("正在安装更新…"); }));
            string got = UpdateCore.Sha256Of(zip);
            if (got != r.Sha256) throw new UpdateException("sha256 是 " + got + "，和发布里的 " + r.Sha256 + " 对不上");
            string x = Path.Combine(work, "x");
            UpdateCore.SafeExtract(zip, x);
            File.Delete(zip);
            string script = Path.Combine(x, o.PackageDir, "update.ps1");
            if (!File.Exists(script)) throw new UpdateException("新版本的安装包里没有 update.ps1");
            string stage = Path.Combine(work, "stage");
            string output;
            int code = RunPowerShell(script, "-Build -Out " + Quote(stage), 600, out output);
            Log("编译新版本：退出码 " + code + (output.Length > 0 ? "\r\n" + output.TrimEnd() : ""));
            if (code != 0) throw new UpdateException("新版本编译失败（退出码 " + code + "）");
            var v = UpdateCore.ExeVersion(Path.Combine(stage, o.AppName + ".exe"));
            if (v == null || UpdateCore.Compare(v, r.Version) != 0)
                throw new UpdateException("编出来的程序版本是 " + UpdateCore.Show(v) + "，和 " + r.Tag + " 对不上");
            // 换新版的那一步要用新包里的脚本：先复制到 work 根目录（解压目录换完要删）
            File.Copy(script, Path.Combine(work, "update.ps1"), true);
            return stage;
        }

        void Prepared(ReleaseInfo r, string work, string stage, string err)
        {
            if (err != null)
            {
                SetBusy(null);
                try { Directory.Delete(work, true); } catch { }
                Log("更新失败：" + err);
                Alert("更新失败", "没能下载或装好新版本，当前版本没有被改动，过一会儿再试试。", true);
                return;
            }
            // 交给 update.ps1：等本程序退出 → 换上新版 → 带着这些参数重新启动
            string restart = ("--updated-to " + r.Tag + " " + (resumeArgs() ?? "")).Trim();
            string args = "-Swap -From " + Quote(stage) + " -Target " + Quote(InstallDir) + " -WaitPid " + Process.GetCurrentProcess().Id + " -RestartArgs " + Quote(restart);
            try
            {
                StartPowerShell(Path.Combine(work, "update.ps1"), args);
            }
            catch (Exception e)
            {
                SetBusy(null);
                try { Directory.Delete(work, true); } catch { }
                Log("启动换新版脚本失败：" + e.Message);
                Alert("更新失败", "没能启动安装步骤，当前版本没有被改动，过一会儿再试试。", true);
                return;
            }
            Log("新版本 " + r.Tag + " 已编好，退出后换上，重启参数：" + restart);
            available = null;
            Dispose();
            quit();
        }

        static string Quote(string s) { return "\"" + s.Replace("\"", "") + "\""; }

        static ProcessStartInfo PsInfo(string script, string args)
        {
            return new ProcessStartInfo("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File " + Quote(script) + " " + args)
            {
                UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetTempPath()
            };
        }

        static void StartPowerShell(string script, string args)
        {
            using (Process.Start(PsInfo(script, args))) { }
        }

        static int RunPowerShell(string script, string args, int timeoutSec, out string output)
        {
            var psi = PsInfo(script, args);
            psi.RedirectStandardOutput = true; psi.RedirectStandardError = true;
            psi.StandardOutputEncoding = Encoding.UTF8; psi.StandardErrorEncoding = Encoding.UTF8;
            var sb = new StringBuilder();
            using (var p = new Process { StartInfo = psi })
            {
                DataReceivedEventHandler h = delegate (object s, DataReceivedEventArgs e) { if (e.Data != null) lock (sb) { if (sb.Length < 20000) sb.AppendLine(e.Data); } };
                p.OutputDataReceived += h; p.ErrorDataReceived += h;
                p.Start(); p.BeginOutputReadLine(); p.BeginErrorReadLine();
                if (!p.WaitForExit(timeoutSec * 1000)) { try { p.Kill(); } catch { } output = sb.ToString(); return -1; }
                p.WaitForExit();
                lock (sb) output = sb.ToString();
                return p.ExitCode;
            }
        }
    }
}
