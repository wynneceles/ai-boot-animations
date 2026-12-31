// Windows 托盘更新。新包的 update.ps1 -Build -Out 只负责编译，原程序负责校验、切换和恢复。
// 五份 Updater.cs 必须一致。兼容 .NET Framework 的 C# 5 编译器。保留发布包名称和目录约定。
// 更新期间原登录启动项临时指向同卷恢复助手，收到新版就绪回执才提交。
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
using W = System.Windows;
using C = System.Windows.Controls;
using M = System.Windows.Media;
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

        public static string Sha256Of(string file, CancellationToken token = default(CancellationToken))
        {
            using (var f = File.OpenRead(file))
            using (var h = SHA256.Create())
            {
                if (!token.CanBeCanceled) return string.Concat(h.ComputeHash(f).Select(b => b.ToString("x2")).ToArray());
                var buffer = new byte[65536]; int n;
                while ((n = f.Read(buffer, 0, buffer.Length)) != 0)
                {
                    token.ThrowIfCancellationRequested();
                    h.TransformBlock(buffer, 0, n, buffer, 0);
                }
                h.TransformFinalBlock(buffer, 0, 0);
                return string.Concat(h.Hash.Select(b => b.ToString("x2")).ToArray());
            }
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
                picked.AddRange(lines.Skip(headers[win].Key + 1).Take(end - headers[win].Key - 1)
                    .TakeWhile(line => !Regex.IsMatch(line, @"^(?:#{1,6}\s+|\*\*)(?:安装|下载|校验|致谢|说明|Checksums|Downloads|Installation)")));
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
            t = Regex.Replace(t, @"^#{1,6}\s+(.+)$", "**$1**");
            if (!t.StartsWith("**", StringComparison.Ordinal) || t.Length <= 4) return null;
            string tail = t.Replace(" ", "");
            if (!(tail.EndsWith("**", StringComparison.Ordinal) || tail.EndsWith("**:", StringComparison.Ordinal) || tail.EndsWith("**：", StringComparison.Ordinal))) return null;
            string x = t.Trim(' ', ':', '：', '*').Replace(" ", "").ToLowerInvariant();
            if (Regex.IsMatch(x, @"^windows(?:版|版本|10|11|10/11|10、11)?$")) return "windows";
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
            string expected = "https://github.com/" + o.Repo + "/releases/download/" + tag + "/" + o.AssetName;
            if (!IsTrustedUrl(url, allowFile) || (url != expected && !(allowFile && new Uri(url).IsFile)))
                throw new UpdateException("下载地址与仓库、版本或安装包不符");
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
                req.AllowAutoRedirect = false;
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
        public static void Download(string url, string dest, bool allowFile, Action<double> progress, CancellationToken cancel, long expected)
        {
            UseTls12();
            for (int hop = 0; hop < 10; hop++)
            {
                cancel.ThrowIfCancellationRequested();
                if (!IsTrustedUrl(url, allowFile)) throw new UpdateException("下载地址不是 GitHub：" + url);
                var u = new Uri(url);
                if (u.IsFile)
                {
                    using (var input = File.OpenRead(u.LocalPath))
                    using (var output = File.Create(dest))
                    {
                        var tmp = new byte[65536]; int count;
                        while ((count = input.Read(tmp, 0, tmp.Length)) > 0)
                        {
                            cancel.ThrowIfCancellationRequested();
                            output.Write(tmp, 0, count);
                            if (progress != null && output.Position >= input.Length / 2 && output.Position - count < input.Length / 2)
                                progress(output.Position / (double)input.Length);
                        }
                    }
                    cancel.ThrowIfCancellationRequested();
                    if (progress != null) progress(1);
                    return;
                }
                var req = (HttpWebRequest)WebRequest.Create(u);
                req.AllowAutoRedirect = false;
                req.UserAgent = "BootAnimationUpdater";
                req.Timeout = 30000; req.ReadWriteTimeout = 30000;
                using (cancel.Register(req.Abort))
                {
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
                        long total = resp.ContentLength > 0 ? resp.ContentLength : expected, got = 0;
                        if (expected > 0 && total != expected) throw new UpdateException("下载大小与发布信息不符，请重新检查更新。");
                        var buf = new byte[1 << 16];
                        using (var s = resp.GetResponseStream())
                        using (var f = File.Create(dest))
                        {
                            int n, lastPct = -1;
                            while ((n = s.Read(buf, 0, buf.Length)) > 0)
                            {
                                cancel.ThrowIfCancellationRequested();
                                f.Write(buf, 0, n); got += n;
                                if (got > MaxUnpackedBytes || (total > 0 && got > total)) throw new UpdateException("下载大小超出预期，已停止。");
                                if (total <= 0 && progress != null && got / 1048576 != lastPct)
                                { lastPct = (int)(got / 1048576); progress(-Math.Max(0.01, got / 1048576.0)); }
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
            }
            throw new UpdateException("下载跳转次数太多");
        }

        /// 解压前逐条检查：不准有绝对路径、盘符、..，解出来的每个文件都必须落在 root 里面
        public static void SafeExtract(string zip, string root, CancellationToken token = default(CancellationToken))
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
                    token.ThrowIfCancellationRequested();
                    if (e.Length < 0 || e.Length > MaxUnpackedBytes - sum) throw new UpdateException("压缩包解开后太大");
                    sum += e.Length;
                    if (sum > MaxUnpackedBytes) throw new UpdateException("压缩包解开后太大");
                }
                foreach (var e in z.Entries)
                {
                    string dest = Path.GetFullPath(Path.Combine(rootFull, e.FullName.Replace('/', '\\')));
                    if (e.FullName.EndsWith("/", StringComparison.Ordinal) || e.FullName.EndsWith("\\", StringComparison.Ordinal)) { Directory.CreateDirectory(dest); continue; }
                    Directory.CreateDirectory(Path.GetDirectoryName(dest));
                    using (var input = e.Open())
                    using (var output = new FileStream(dest, FileMode.CreateNew, FileAccess.Write))
                    {
                        long left = e.Length;
                        var chunk = new byte[65536]; int n;
                        while ((n = input.Read(chunk, 0, chunk.Length)) > 0)
                        {
                            token.ThrowIfCancellationRequested();
                            if (n > left) throw new UpdateException("解压数据超出清单，已停止。");
                            output.Write(chunk, 0, n); left -= n;
                        }
                        if (left != 0) throw new UpdateException("压缩包内容不完整。");
                    }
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
            ok(!WindowsNotes("## macOS\n- Mac", new[] { 1, 0, 0 }).Relevant, "Markdown 平台标题");
            var macOnly = WindowsNotes("**macOS**\n- 只改了 Mac", new[] { 1, 0, 0 });
            ok(!macOnly.Relevant && macOnly.Lines.Count == 0, "只有 macOS 段 → 不用更新");
            var both = WindowsNotes("通用说明段落\n- 通用条目\n\n**macOS**\n- Mac 条目\n\n**Windows：**\n- Win 条目（PR #12，作者 @someone）\n```\nirm x | iex\n```\n**Linux**\n- Linux 条目", new[] { 1, 0, 0 });
            ok(both.Relevant && both.Lines.SequenceEqual(new[] { "通用条目", "Win 条目" }), "取通用 + Windows 条目：" + string.Join(" | ", both.Lines.ToArray()));
            var plain = WindowsNotes("修了点东西\n- 某条", new[] { 1, 0, 0 });
            ok(plain.Relevant && plain.Lines.Count == 1, "不分平台 → 算有改动");
            var winPara = WindowsNotes("**macOS**\n- m\n**Windows**\n写成一段话的说明", new[] { 1, 0, 0 });
            ok(winPara.Relevant && winPara.Lines.Count == 0, "Windows 段是段落也算有改动");
            ok(WindowsNotes("**修复**\n- x", new[] { 1, 0, 0 }).Lines.Count == 1, "别的粗体行不算分段");
            ok(WindowsNotes("**macOS**\n- m\n**Windows 版**\n- w\n### 校验和\n- x", new[] { 1, 0, 0 }).Lines.SequenceEqual(new[] { "w" }), "平台后缀和结束边界");
            ok(!WindowsNotes("简介\n---\n**macOS**\n- m", new[] { 1, 0, 0 }).Relevant, "简介不等于跨平台更新");
            ok(WindowsNotes("### Windows 10/11\n**修复**\n- w\n**安装说明**\n- skip", new[] { 1, 0, 0 }).Lines.SequenceEqual(new[] { "w" }), "保留修复小标题");
            // 选版本：草稿、预发布、别的前缀、没带 Windows 包的都不算
            string digest = "sha256:" + new string('b', 64);
            Func<string, bool, bool, string, string, Dictionary<string, object>> rel = (tag, draft, pre, asset, body) => new Dictionary<string, object> {
                { "tag_name", tag }, { "draft", draft }, { "prerelease", pre }, { "body", body },
                { "assets", new object[] { new Dictionary<string, object> { { "name", asset }, { "browser_download_url", "https://github.com/" + o.Repo + "/releases/download/" + tag + "/" + asset }, { "size", 123 }, { "digest", digest } } } } };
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
            var foreign = rel(o.TagPrefix + "2.0.0", false, false, o.AssetName, "- test");
            ((Dictionary<string, object>)((object[])foreign["assets"])[0])["browser_download_url"] = "https://github.com/other/repo/releases/download/v2.0.0/" + o.AssetName;
            try { PickLatest(new[] { foreign }, o, false); bad.Add("必须拒绝其他仓库的包"); }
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

    // 文件系统部分不依赖桌面或注册表。状态由同卷改名和只写一次的标记决定，
    // 即使在两次 Move 之间断电，也不依赖内存中的布尔标记来找回原目录。
    internal sealed class UpdateTree
    {
        internal readonly string Work, Target, Stage, Backup, Failed, Id, App;
        internal string Exe { get { return Path.Combine(Target, App + ".exe"); } }
        internal string Helper { get { return Path.Combine(Work, "recover.exe"); } }
        internal string Marker { get { return ".candidate-" + Id; } }

        internal UpdateTree(string work, string app)
        {
            Work = Path.GetFullPath(work);
            string prefix = "." + app + "-update-";
            string leaf = Path.GetFileName(Work);
            Guid id;
            if (!leaf.StartsWith(prefix, StringComparison.Ordinal) ||
                !Guid.TryParseExact(leaf.Substring(prefix.Length), "N", out id))
                throw new IOException("更新目录标识无效");
            Id = id.ToString("N");
            App = app;
            Target = Path.Combine(Path.GetDirectoryName(Work), app);
            Stage = Path.Combine(Work, "stage");
            Backup = Path.Combine(Work, "previous");
            Failed = Path.Combine(Work, "unconfirmed");
        }

        internal static void CheckPath(string path)
        {
            for (var p = new DirectoryInfo(path); p != null; p = p.Parent)
                CheckEntry(p.FullName);
        }

        static void CheckEntry(string path)
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("更新路径不能包含链接或联接点：" + path);
        }

        // 文件和空目录都入清单。不跟随联接点，文件名按实际相对路径比较。
        static IEnumerable<string> Entries(string root)
        {
            CheckEntry(root);
            foreach (string p in Directory.GetFileSystemEntries(root))
            {
                CheckEntry(p);
                yield return p;
                if (Directory.Exists(p))
                    foreach (var child in Entries(p)) yield return child;
            }
        }

        internal static string Digest(string root, CancellationToken token = default(CancellationToken))
        {
            var index = new StringBuilder();
            foreach (string p in Entries(root).OrderBy(x => x, StringComparer.Ordinal))
            {
                string key = p.Substring(root.Length + 1);
                index.Append(key.Length).Append(':').Append(key).Append(':')
                    .Append(Directory.Exists(p) ? "/" : UpdateCore.Sha256Of(p, token)).Append('\n');
            }
            using (var hash = SHA256.Create())
                return Convert.ToBase64String(hash.ComputeHash(Encoding.UTF8.GetBytes(index.ToString())));
        }

        internal void WriteOnce(string key, string value)
        {
            string path = Path.Combine(Work, key);
            string tmp = path + "." + Guid.NewGuid().ToString("N");
            byte[] bytes = Encoding.UTF8.GetBytes(value);
            using (var f = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                f.Write(bytes, 0, bytes.Length);
                f.Flush(true);
            }
            File.Move(tmp, path);
        }

        internal string Read(string key)
        {
            string path = Path.Combine(Work, key);
            CheckEntry(path);
            return File.ReadAllText(path, Encoding.UTF8);
        }

        internal bool Has(string key) { return File.Exists(Path.Combine(Work, key)) && Read(key) == Id; }
        internal void Mark(string key) { WriteOnce(key, Id); }
        internal void Validate()
        {
            CheckPath(Work);
            if (!Has("owner")) throw new IOException("更新目录不属于本次操作");
        }

        internal void Prepare() { Prepare(CancellationToken.None); }
        internal void Prepare(CancellationToken token)
        {
            Validate();
            CheckPath(Target);
            CheckPath(Stage);
            foreach (var p in Entries(Stage)) { } // 复制用户文件之前先排除目录联接
            if (!File.Exists(Path.Combine(Stage, App + ".exe")) || !File.Exists(Exe))
                throw new IOException("更新目录不完整");
            string before = Digest(Target, token);
            // 原程序旁的用户文件也要带过去。包内已有的文件以新包为准。
            foreach (string p in Entries(Target))
            {
                token.ThrowIfCancellationRequested();
                string dest = Path.Combine(Stage, p.Substring(Target.Length + 1));
                if (Directory.Exists(p)) Directory.CreateDirectory(dest);
                else if (!File.Exists(dest)) File.Copy(p, dest);
            }
            using (var f = new FileStream(Path.Combine(Stage, Marker), FileMode.CreateNew))
            {
                var bytes = Encoding.ASCII.GetBytes(Id);
                f.Write(bytes, 0, bytes.Length);
                f.Flush(true);
            }
            WriteOnce("old.sha256", before);
            WriteOnce("new.sha256", Digest(Stage, token));
        }

        internal void Verify(string root, string key)
        {
            if (Digest(root) != Read(key)) throw new IOException("更新文件清单不匹配：" + root);
        }

        internal void SaveOld()
        {
            Validate();
            Verify(Stage, "new.sha256");
            Verify(Target, "old.sha256");
            Directory.Move(Target, Backup);
        }

        internal void Activate()
        {
            Validate();
            if (!Directory.Exists(Backup)) throw new IOException("没有可回退的旧版");
            Directory.Move(Stage, Target);
            Verify(Target, "new.sha256");
        }

        internal void Commit(Func<bool> stillRunning)
        {
            Validate();
            Verify(Target, "new.sha256");
            Verify(Backup, "old.sha256");
            if (!stillRunning()) throw new IOException("确认前新版已退出或自启设置已改变");
            Mark("committed");
        }

        // 若在提交和恢复 Run 之间断电，先确认落盘的新版完整。
        // 备份或安装目录身份不明时继续保留现场，不运行未经确认的程序。
        internal void CheckAfterInterruption()
        {
            Validate();
            if (!Has("committed")) return;
            if (Directory.Exists(Target) && Digest(Target) == Read("new.sha256")) return;
            Verify(Backup, "old.sha256");
            File.Move(Path.Combine(Work, "committed"), Path.Combine(Work, "invalidated"));
        }

        internal void Restore()
        {
            Validate();
            if (Has("committed")) throw new IOException("已确认的版本不能再次回退");
            if (Directory.Exists(Backup))
            {
                CheckPath(Backup);
                Verify(Backup, "old.sha256");
                if (!File.Exists(Path.Combine(Backup, App + ".exe")) ||
                    UpdateCore.Sha256Of(Path.Combine(Backup, App + ".exe")) != UpdateCore.Sha256Of(Helper))
                    throw new IOException("旧版程序校验失败，保留备份");
                if (Directory.Exists(Target))
                {
                    CheckPath(Target);
                    string stamp = Path.Combine(Target, Marker);
                    CheckEntry(stamp);
                    if (File.ReadAllText(stamp) != Id) throw new IOException("安装目录已被其他程序替换");
                    Directory.Move(Target, Failed);
                }
                Directory.Move(Backup, Target);
            }
            // 也覆盖尚未改名、已回退但还没写回 Run 的两种中断位置。
            CheckPath(Target);
            CheckEntry(Exe);
            if (UpdateCore.Sha256Of(Exe) != UpdateCore.Sha256Of(Helper))
                throw new IOException("不能确定当前程序是旧版，保留恢复入口");
        }

        // 仅在旧版完整恢复后删除仍与原清单逐字节一致的候选副本。
        internal void RetireCandidate()
        {
            Validate();
            if (Has("committed") || Directory.Exists(Backup)) throw new IOException("仍有恢复事务");
            Verify(Target, "old.sha256");
            foreach (string path in new[] { Failed, Stage })
            {
                if (!Directory.Exists(path)) continue;
                CheckPath(path);
                Verify(path, "new.sha256");
                if (File.ReadAllText(Path.Combine(path, Marker)) != Id) throw new IOException("候选目录标记不符");
                Directory.Delete(path, true);
            }
        }

        internal void RetireBackup()
        {
            Validate();
            if (!Has("committed")) throw new IOException("新版本还没有确认启动");
            Verify(Target, "new.sha256");
            Verify(Backup, "old.sha256");
            Directory.Delete(Backup, true);
            File.Delete(Path.Combine(Target, Marker));
        }

        internal void DiscardPreparation()
        {
            Validate();
            if (File.Exists(Path.Combine(Work, "armed")) || Directory.Exists(Backup) || Directory.Exists(Failed))
                throw new IOException("正在恢复或仍有备份，拒绝清理");
            foreach (var p in Entries(Work)) { } // 先检查整棵树，无重解析点再删除
            Directory.Delete(Work, true);
        }
    }


    // 只在更新期间把原有 Run 项临时指向安装目录以外的本程序副本。
    // 下次登录若没有 committed，就恢复旧版。绝不按目录前缀猜测哪些备份能删。
    internal static class UpdateWorker
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string Trial = "AIBA_UPDATE_TRIAL";
        const string Reverted = "AIBA_UPDATE_REVERTED";
        static string Command(UpdateTree t) { return "\"" + t.Helper + "\" --recover-update"; }
        static string Normal(UpdateTree t) { return "\"" + t.Exe + "\""; }

        internal static void Create(UpdateTree t, string install)
        {
            if (!string.Equals(t.Target, install, StringComparison.OrdinalIgnoreCase))
                throw new IOException("请在标准安装目录内更新");
            UpdateTree.CheckPath(install);
            if (Directory.Exists(t.Work) || Command(t).Length >= 260)
                throw new IOException("无法安全创建更新目录");
            var user = System.Security.Principal.WindowsIdentity.GetCurrent().User;
            var acl = new System.Security.AccessControl.DirectorySecurity();
            acl.SetAccessRuleProtection(true, false);
            acl.AddAccessRule(new System.Security.AccessControl.FileSystemAccessRule(user,
                System.Security.AccessControl.FileSystemRights.FullControl,
                System.Security.AccessControl.InheritanceFlags.ContainerInherit | System.Security.AccessControl.InheritanceFlags.ObjectInherit,
                System.Security.AccessControl.PropagationFlags.None, System.Security.AccessControl.AccessControlType.Allow));
            foreach (var sid in new[] { System.Security.Principal.WellKnownSidType.LocalSystemSid, System.Security.Principal.WellKnownSidType.BuiltinAdministratorsSid })
                acl.AddAccessRule(new System.Security.AccessControl.FileSystemAccessRule(
                    new System.Security.Principal.SecurityIdentifier(sid, null), System.Security.AccessControl.FileSystemRights.FullControl,
                    System.Security.AccessControl.InheritanceFlags.ContainerInherit | System.Security.AccessControl.InheritanceFlags.ObjectInherit,
                    System.Security.AccessControl.PropagationFlags.None, System.Security.AccessControl.AccessControlType.Allow));
            Directory.CreateDirectory(t.Work, acl);
            UpdateTree.CheckPath(t.Work);
            if (!Directory.GetAccessControl(t.Work).AreAccessRulesProtected)
                throw new IOException("更新目录无法设置专用访问权限");
            t.Mark("owner");
        }

        static bool Matches(UpdateTree t, string command)
        {
            using (var k = Registry.CurrentUser.OpenSubKey(RunKey))
                return k != null && string.Equals(k.GetValue(t.App) as string, command, StringComparison.OrdinalIgnoreCase);
        }

        static void ChangeRun(UpdateTree t, string expected, string next)
        {
            using (var k = Registry.CurrentUser.OpenSubKey(RunKey, true))
            {
                if (k == null || !string.Equals(k.GetValue(t.App) as string, expected, StringComparison.OrdinalIgnoreCase))
                    throw new IOException("开机自启设置已变化，停止更新");
                k.SetValue(t.App, next, RegistryValueKind.String);
                k.Flush();
            }
        }

        internal static void Launch(UpdateTree t, string tag, string resume)
        {
            t.Validate();
            File.Copy(t.Exe, t.Helper);
            t.WriteOnce("tag", tag);
            t.WriteOnce("resume", resume ?? "");
            using (var self = Process.GetCurrentProcess())
            {
                t.WriteOnce("pid", self.Id.ToString(CultureInfo.InvariantCulture));
                t.WriteOnce("start", self.StartTime.ToUniversalTime().Ticks.ToString(CultureInfo.InvariantCulture));
            }
            t.Mark("armed");
            try
            {
                ChangeRun(t, Normal(t), Command(t));
                using (var p = Process.Start(new ProcessStartInfo(t.Helper, "--apply-update")
                    { UseShellExecute = false, WorkingDirectory = t.Work }))
                {
                    if (p == null) throw new IOException("无法启动更新助手");
                }
            }
            catch
            {
                if (Matches(t, Command(t))) ChangeRun(t, Command(t), Normal(t));
                if (Matches(t, Normal(t))) File.Delete(Path.Combine(t.Work, "armed"));
                throw;
            }
        }

        static void Log(string app, string message)
        {
            try
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), app);
                Directory.CreateDirectory(dir);
                File.AppendAllText(Path.Combine(dir, "update-log.txt"), DateTime.Now.ToString("s") + " " + message + Environment.NewLine);
            }
            catch { }
        }

        static void WaitForOriginal(UpdateTree t)
        {
            int id = int.Parse(t.Read("pid"), CultureInfo.InvariantCulture);
            Process old;
            try { old = Process.GetProcessById(id); }
            catch (ArgumentException) { return; }
            using (old)
            {
                try
                {
                    if (old.StartTime.ToUniversalTime().Ticks.ToString(CultureInfo.InvariantCulture) != t.Read("start")) return;
                    if (!string.Equals(old.MainModule.FileName, t.Exe, StringComparison.OrdinalIgnoreCase))
                        throw new IOException("旧程序路径不符");
                    if (!old.WaitForExit(20000)) throw new IOException("旧程序仍在运行");
                }
                catch (InvalidOperationException) { if (!old.HasExited) throw; }
                catch (System.ComponentModel.Win32Exception) { if (!old.HasExited) throw; }
            }
        }

        static Process StartApp(UpdateTree t, bool trial, bool reverted)
        {
            string args = trial ? "--updated-to " + t.Read("tag") + " " : "";
            var psi = new ProcessStartInfo(t.Exe, (args + t.Read("resume")).Trim())
                { UseShellExecute = false, WorkingDirectory = t.Target };
            if (trial) psi.EnvironmentVariables[Trial] = t.Id;
            if (reverted) psi.EnvironmentVariables[Reverted] = t.Id;
            return Process.Start(psi);
        }

        internal static void TryNew(UpdateTree t, Func<bool> stillOwner)
        {
            using (Process child = StartApp(t, true, false))
            {
                try
                {
                    var end = Stopwatch.StartNew();
                    while (end.Elapsed.TotalSeconds < 45)
                    {
                        if (child.WaitForExit(150)) throw new IOException("新版启动后提前退出");
                        if (!t.Has("ready-" + child.Id)) continue;
                        if (child.WaitForExit(1200)) throw new IOException("新版未能保持运行");
                        t.Commit(delegate { return stillOwner() && !child.HasExited; });
                        return;
                    }
                    throw new IOException("新版没有报告就绪");
                }
                catch
                {
                    // 仅使用自己创建的进程句柄，不按 PID 或进程名批量终止。
                    if (!child.HasExited) { child.Kill(); child.WaitForExit(10000); }
                    throw;
                }
            }
        }

        internal static int Run(string app, bool apply)
        {
            try
            {
                var t = new UpdateTree(AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\'), app);
                t.Validate();
                if (!t.Has("armed") || !string.Equals(Process.GetCurrentProcess().MainModule.FileName, t.Helper, StringComparison.OrdinalIgnoreCase))
                    throw new IOException("恢复入口无效");
                using (var guard = new FileStream(Path.Combine(t.Work, "lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
                {
                    if (!Matches(t, Command(t))) throw new IOException("已取消或已有更新程序在运行");
                    if (!apply) t.CheckAfterInterruption();
                    if (apply && !t.Has("committed"))
                    {
                        try
                        {
                            WaitForOriginal(t);
                            t.SaveOld();
#if UPDATE_CI
                            if (Environment.GetEnvironmentVariable("AIBA_CI_INTERRUPT") == "after-backup") return 77;
#endif
                            t.Activate();
                            TryNew(t, delegate { return Matches(t, Command(t)); });
                        }
                        catch (Exception ex) { Log(app, "更新中止：" + ex.Message); }
                    }
                    if (t.Has("committed"))
                    {
#if UPDATE_CI
                        if (apply && Environment.GetEnvironmentVariable("AIBA_CI_INTERRUPT") == "after-commit")
                        {
                            Log(app, "CI after-commit");
                            return 78;
                        }
#endif
                        ChangeRun(t, Command(t), Normal(t));
                        if (!apply) using (StartApp(t, true, false)) { }
                        try { t.RetireBackup(); }
                        catch (Exception ex) { Log(app, "保留旧版：" + ex.Message); }
                        Log(app, "新版已就绪，已恢复自启入口");
                    }
                    else
                    {
                        t.Restore();
                        ChangeRun(t, Command(t), Normal(t));
                        try { t.RetireCandidate(); }
                        catch (Exception cleanup) { Log(app, "保留未能验证或仍占用的候选目录：" + cleanup.Message); }
                        using (StartApp(t, false, true)) { }
                        Log(app, "已回退至旧版，更新记录保留在 " + t.Work);
                    }
                }
                return 0;
            }
            catch (Exception ex)
            {
                Log(app, "保留恢复现场：" + ex.Message);
#if !UPDATE_CI
                WF.MessageBox.Show("更新中断，请保留这个文件夹，不要手动删除或覆盖：\n" +
                    AppDomain.CurrentDomain.BaseDirectory + "\n\n请检查自启动项和安全软件记录，重新登录后若仍未恢复，请查看日志：\n" +
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), app, "update-log.txt"),
                    app + " · 需要恢复", WF.MessageBoxButtons.OK, WF.MessageBoxIcon.Warning);
#endif
                return 1;
            }
        }

        internal static bool WasReverted()
        {
            string id = Environment.GetEnvironmentVariable(Reverted);
            Environment.SetEnvironmentVariable(Reverted, null);
            return !string.IsNullOrEmpty(id);
        }

        // 到达 WPF 空闲回调才发送就绪。提交之前不弹成功气泡，不再启动另一次更新。
        internal static void Ready(UpdateOptions o, string install, string tag, Action confirmed, Action quit)
        {
            string id = Environment.GetEnvironmentVariable(Trial);
            Environment.SetEnvironmentVariable(Trial, null);
            if (string.IsNullOrEmpty(id)) return;
            var t = new UpdateTree(Path.Combine(Path.GetDirectoryName(install), "." + o.AppName + "-update-" + id), o.AppName);
            t.Validate();
            if (tag != o.TagPrefix + o.Version || tag != t.Read("tag") || !(Matches(t, Command(t)) || (t.Has("committed") && Matches(t, Normal(t)))) ||
                !string.Equals(t.Target, install, StringComparison.OrdinalIgnoreCase)) return;
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            var elapsed = Stopwatch.StartNew();
            timer.Tick += delegate
            {
                bool committed;
                try { committed = t.Has("committed"); }
                catch (Exception ex) { timer.Stop(); if (o.Log != null) o.Log("更新状态读取失败：" + ex.Message); return; }
                if (committed && Matches(t, Normal(t)))
                {
                    timer.Stop();
                    confirmed();
                    // 助手退出后只删这次事务的元数据。绝不从这里递归删除目录或备份。
                    ThreadPool.QueueUserWorkItem(delegate
                    {
                        for (int i = 0; i < 240; i++)
                        {
                            Thread.Sleep(500);
                            try
                            {
                                t.Validate();
                                if (Directory.GetDirectories(t.Work).Length != 0) continue;
                                File.Delete(t.Helper);
                                foreach (string ready in Directory.GetFiles(t.Work, "ready-*"))
                                {
                                    int pid;
                                    if (int.TryParse(Path.GetFileName(ready).Substring(6), out pid) && t.Has("ready-" + pid))
                                        File.Delete(ready);
                                }
                                foreach (string key in new[] { "armed", "old.sha256", "new.sha256", "tag", "resume", "start",
                                    "pid", "lock", "ready-" + Process.GetCurrentProcess().Id, "committed", "owner" })
                                    File.Delete(Path.Combine(t.Work, key));
                                Directory.Delete(t.Work);
                                return;
                            }
                            catch (IOException) { }
                            catch (UnauthorizedAccessException) { }
                            catch (Exception ex) { Log(o.AppName, "暂时无法清理：" + ex.Message); return; }
                        }
                    });
                }
                else if (elapsed.Elapsed.TotalMinutes > 3 && !committed) { timer.Stop(); quit(); }
            };
            if (!t.Has("committed")) t.Mark("ready-" + Process.GetCurrentProcess().Id);
            timer.Start();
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
                if (pending == null || !getAuto()) return;
                if (tray.BalloonTipTitle == o.DisplayName + " " + BalloonTitlePrefix + pending) Request();
                // 显示过其他消息后，NotifyIcon 不能区分用户点了哪一条，避免误开设置。
            };
        }

        void Log(string s) { if (o.Log != null) o.Log("检查更新：" + s); }
        // 点击时按当前气泡标题分流。其他托盘消息也要同步标题，避免误开更新框。
        public static void ShowTip(WF.NotifyIcon icon, int timeout, string title, string text, WF.ToolTipIcon kind)
        {
            icon.BalloonTipTitle = title;
            icon.BalloonTipText = text;
            icon.BalloonTipIcon = kind;
            icon.ShowBalloonTip(timeout);
        }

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

        // 与助手使用完全相同的 Run 命令格式。缓存只存版本号，绝不从缓存执行安装。
        string InstallProblem()
        {
            try
            {
                if (!string.Equals(Path.GetFileName(InstallDir), o.AppName, StringComparison.OrdinalIgnoreCase))
                    return "当前是源码目录或自定义目录，无法原地更新。请用 README 中的一行安装命令安装标准版，保留原目录直到确认新版可用。";
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))
                {
                    string entry = k == null ? null : k.GetValue(o.AppName) as string;
                    if (string.IsNullOrWhiteSpace(entry)) return "找不到开机启动项，无法保证更新中断后自动恢复。请重新运行安装命令修复。";
                    if (!string.Equals(entry, "\"" + ExePath + "\"", StringComparison.OrdinalIgnoreCase))
                        return "开机启动项的路径或引号与当前程序不一致。请从已安装的那份程序更新，或重新运行安装命令修复。";
                }
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run"))
                {
                    var state = k == null ? null : k.GetValue(o.AppName) as byte[];
                    if (state != null && state.Length >= 4 && BitConverter.ToUInt32(state, 0) == 3)
                        return "任务管理器中此程序的开机启动已禁用，中断时无法自动恢复。请启用后重试，或使用安装命令手动更新。";
                }
                var drive = new DriveInfo(Path.GetPathRoot(InstallDir));
                if (!drive.DriveFormat.Equals("NTFS", StringComparison.OrdinalIgnoreCase))
                    return "此安装盘无法保证更新所需的权限保护。请用安装命令手动更新，或安装到 NTFS 磁盘。";
                var parent = Path.GetDirectoryName(InstallDir);
                if (parent == null || Path.Combine(parent, "." + o.AppName + "-update-" + new string('0',32),
                    "x", o.PackageDir, "assets", "antigravity", "intro_moon-last.png").Length >= 260)
                    return "安装路径过长，更新包可能无法解压。请使用较短的安装路径。";
                UpdateTree.CheckPath(InstallDir);
                return null;
            }
            catch (Exception ex) { Log("安装检查失败：" + ex.Message); return "无法确认安装目录或开机启动项，请检查磁盘权限和目录链接。"; }
        }

        string pending;
        WeakReference settingsButton;
        CancellationTokenSource preparation;
        W.Window progressWindow;
        C.TextBlock stageLabel;
        C.ProgressBar bar;
        C.Button stopButton;
        bool handedOff, disposed;
        public bool BlockChange()
        {
            if (preparation == null && !handedOff) return false;
            ShowProgress();
            return true;
        }

        public void Attach(C.Button button)
        {
            settingsButton = new WeakReference(button);
            button.Click += delegate { Request(); };
            Refresh();
        }

        void Request()
        {
            if (BlockChange() || busy) return;
            Check(true);
        }

        void Forget()
        {
            pending = null; available = null;
            var st = LoadState(); st.Remove("pendingVersion"); SaveState(st);
            Refresh();
        }

        static bool Dark()
        {
            try
            {
                return !W.SystemParameters.HighContrast && Convert.ToInt32(Registry.GetValue(
                    @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                    "AppsUseLightTheme", 1)) == 0;
            }
            catch { return false; }
        }

        static M.Brush Color(byte r, byte g, byte b)
        { return new M.SolidColorBrush(M.Color.FromRgb(r,g,b)); }

        static C.Button Button(string text, bool primary)
        {
            var b = new C.Button { Content = text, Padding = new W.Thickness(16,7,16,7),
                MinWidth = 96, Margin = new W.Thickness(8,0,0,0), Cursor = W.Input.Cursors.Hand };
            if (!W.SystemParameters.HighContrast)
            {
                b.Background = primary ? Color(30, 91, 184) : Dark() ? Color(54,60,70) : Color(237,241,247);
                b.Foreground = primary || Dark() ? M.Brushes.White : Color(34,44,60);
                b.BorderThickness = new W.Thickness(0);
                // 系统按钮模板在悬停时会替换背景。固定前景和背景的配对，保留键盘焦点框。
                var border = new W.FrameworkElementFactory(typeof(C.Border));
                border.SetValue(C.Border.CornerRadiusProperty, new W.CornerRadius(5));
                border.SetValue(C.Border.BackgroundProperty, b.Background);
                border.SetValue(C.Border.PaddingProperty, b.Padding);
                var content = new W.FrameworkElementFactory(typeof(C.ContentPresenter));
                content.SetValue(W.FrameworkElement.HorizontalAlignmentProperty, W.HorizontalAlignment.Center);
                content.SetValue(W.FrameworkElement.VerticalAlignmentProperty, W.VerticalAlignment.Center);
                border.AppendChild(content);
                b.Template = new C.ControlTemplate(typeof(C.Button)) { VisualTree = border };
                b.MouseEnter += delegate { b.Opacity = 0.87; };
                b.MouseLeave += delegate { b.Opacity = b.IsEnabled ? 1 : 0.6; };
                b.IsEnabledChanged += delegate { b.Opacity = b.IsEnabled ? 1 : 0.6; };
            }
            return b;
        }

        W.Window Panel(string title, W.UIElement body, params C.Button[] actions)
        {
            var area = W.SystemParameters.WorkArea;
            var w = new W.Window { Title = o.DisplayName + " · 更新", Width = Math.Min(460, area.Width - 16),
                MaxHeight = Math.Max(200, area.Height - 24), SizeToContent = W.SizeToContent.Height,
                ResizeMode = W.ResizeMode.NoResize, WindowStartupLocation = W.WindowStartupLocation.CenterScreen,
                FontFamily = new M.FontFamily("Microsoft YaHei UI"), FontSize = 14, ShowInTaskbar = true };
            if (!W.SystemParameters.HighContrast)
            {
                w.Background = Dark() ? Color(30,33,39) : M.Brushes.White;
                w.Foreground = Dark() ? Color(235,238,244) : Color(30,41,59);
            }
            var dock = new C.DockPanel { Margin = new W.Thickness(24,20,24,20) };
            var buttons = new C.WrapPanel { HorizontalAlignment = W.HorizontalAlignment.Right, Margin = new W.Thickness(0,20,0,0) };
            foreach (var b in actions) buttons.Children.Add(b);
            C.DockPanel.SetDock(buttons, C.Dock.Bottom); dock.Children.Add(buttons);
            var heading = new C.TextBlock { Text = title, FontWeight = W.FontWeights.SemiBold, FontSize = 19,
                TextWrapping = W.TextWrapping.Wrap, Margin = new W.Thickness(0,0,0,12) };
            C.DockPanel.SetDock(heading, C.Dock.Top); dock.Children.Add(heading);
            dock.Children.Add(body);
            w.Content = dock;
            w.SourceInitialized += delegate { w.Topmost = true; };
            w.ContentRendered += delegate { w.Activate(); w.Topmost = false; };
            return w;
        }

#if UPDATE_CI
        static void Capture(W.Window window, string name)
        {
            string dir = Environment.GetEnvironmentVariable("AIBA_CI_SHOTS");
            if (string.IsNullOrEmpty(dir)) return;
            var view = (W.FrameworkElement)window.Content;
            view.UpdateLayout();
            var bmp = new M.Imaging.RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96, M.PixelFormats.Pbgra32);
            var visual = new M.DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.DrawRectangle(window.Background, null, new W.Rect(0, 0, window.ActualWidth, window.ActualHeight));
                dc.DrawRectangle(new M.VisualBrush(view), null, new W.Rect(24, 20, view.ActualWidth, view.ActualHeight));
            }
            bmp.Render(visual);
            var png = new M.Imaging.PngBitmapEncoder();
            png.Frames.Add(M.Imaging.BitmapFrame.Create(bmp));
            using (var f = File.Create(Path.Combine(dir, name + ".png"))) png.Save(f);
        }
#endif

        bool Dialog(string title, string text, bool confirm)
        {
            var body = new C.ScrollViewer { MaxHeight = Math.Max(80, Math.Min(360, W.SystemParameters.WorkArea.Height - 240)),
                VerticalScrollBarVisibility = C.ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = C.ScrollBarVisibility.Disabled,
                Content = new C.TextBlock { Text = text, TextWrapping = W.TextWrapping.Wrap, LineHeight = 23, Padding = new W.Thickness(0,0,10,0) } };
            var later = Button(confirm ? "稍后再说" : "知道了", false);
            later.IsCancel = true;
            var yes = Button("立即更新", true);
            var w = Panel(title, body, confirm ? new[] { later, yes } : new[] { later });
            later.Click += delegate { w.DialogResult = false; };
            yes.Click += delegate { w.DialogResult = true; };
            w.Loaded += delegate { later.Focus(); };
#if UPDATE_CI
            if (confirm && Testing && !AutoYes && Environment.GetEnvironmentVariable("AIBA_CI_DIALOG") != null)
                w.ContentRendered += delegate {
                    Capture(w, "update-confirm");
                    bool decline = Environment.GetEnvironmentVariable("AIBA_CI_DIALOG") == "later";
                    if (decline) Environment.SetEnvironmentVariable("AIBA_CI_DIALOG", "cancel");
                    Log("确认窗口可见 " + (later.IsVisible && yes.IsVisible && body.ScrollableHeight > 0));
                    (decline ? later : yes).RaiseEvent(new W.RoutedEventArgs(C.Button.ClickEvent));
                };
#endif
            return w.ShowDialog() == true;
        }

        void ShowProgress()
        {
            if (progressWindow == null) return;
            progressWindow.Show(); progressWindow.WindowState = W.WindowState.Normal; progressWindow.Activate();
        }

        void BeginProgress()
        {
            preparation = new CancellationTokenSource();
            if (AutoYes) return;
            var stack = new C.StackPanel();
            stageLabel = new C.TextBlock { Text = "正在连接下载地址…", TextWrapping = W.TextWrapping.Wrap };
            bar = new C.ProgressBar { Height = 8, Margin = new W.Thickness(0,12,0,10), IsIndeterminate = true };
            stack.Children.Add(stageLabel); stack.Children.Add(bar);
            stack.Children.Add(new C.TextBlock { Text = "准备完成后将自动重启小程序。可从托盘或设置查看进度，更新期间请勿退出或卸载。", FontSize = 12, TextWrapping = W.TextWrapping.Wrap });
            stopButton = Button("取消更新", false);
            var hide = Button("转到后台", true);
            progressWindow = Panel("准备更新到 " + available.Display, stack, stopButton, hide);
            stopButton.Click += delegate {
                if (preparation == null || handedOff) return;
                stopButton.IsEnabled = false;
                preparation.Cancel();
                SetBusy("正在取消，等待当前步骤结束并清理文件…");
            };
            hide.Click += delegate { progressWindow.Hide(); };
            progressWindow.Closing += delegate(object sender, System.ComponentModel.CancelEventArgs e) {
                if (preparation != null && !handedOff) { e.Cancel = true; progressWindow.Hide(); }
            };
            ShowProgress();
        }

        void EndProgress()
        {
            if (preparation != null) preparation.Dispose();
            preparation = null;
            if (progressWindow != null) progressWindow.Close();
            progressWindow = null; stageLabel = null; bar = null; stopButton = null;
        }

        void Stage(string text, double percent)
        {
            ui.BeginInvoke(new Action(delegate {
                if (preparation == null || preparation.IsCancellationRequested) return;
                SetBusy(text);
                if (bar != null) { bar.IsIndeterminate = percent < 0; if (percent >= 0) bar.Value = percent; }
            }));
        }

        // ── 菜单 ──
        /// 往托盘菜单里加三项：版本号、自动检查更新、检查更新。四合一每次打开菜单都重建，可以反复调用
        public void AddMenuItems(WF.ToolStripItemCollection items)
        {
            versionItem = new WF.ToolStripMenuItem("版本 " + o.Version) { Enabled = false };
            autoItem = new WF.ToolStripMenuItem("自动检查更新");
            autoItem.Click += delegate { bool v = !getAuto(); setAuto(v); if (!v) Forget(); Log("自动检查更新 → " + v); Refresh(); };
            checkItem = new WF.ToolStripMenuItem("检查更新…");
            checkItem.Click += delegate { Request(); };
            items.Add(versionItem); items.Add(autoItem); items.Add(checkItem);
            Refresh();
        }

        public void Refresh()
        {
            bool enabled = getAuto();
            if (autoItem != null) autoItem.Checked = enabled;
            if (checkItem != null)
            {
                checkItem.Text = preparation != null ? "查看更新进度…" : busy ? busyText : pending != null ? "更新到 " + pending + "…" : "检查更新…";
                checkItem.Enabled = !busy || preparation != null;
            }
            if (autoItem != null) autoItem.Enabled = !busy;
            var button = settingsButton == null ? null : settingsButton.Target as C.Button;
            if (button != null)
            {
                button.Content = "v" + o.Version + "   ·   " + (preparation != null ? "查看更新进度" : busy ? busyText :
                    pending != null ? "更新到 " + pending : "检查更新");
                button.IsEnabled = !busy || preparation != null;
            }
            SetBadge(enabled && pending != null);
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
                            using (var scaled = new SD.Icon(baseIcon, 32, 32)) g.DrawIcon(scaled, new SD.Rectangle(0, 0, 32, 32));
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
            if (disposed) return;
            disposed = true;
            if (timer != null) timer.Stop();
            try { if (tray.Icon == badgeIcon) tray.Icon = baseIcon; } catch { }
            if (badgeIcon != null) { badgeIcon.Dispose(); badgeIcon = null; }
            if (badgeHandle != IntPtr.Zero) { DestroyIcon(badgeHandle); badgeHandle = IntPtr.Zero; }
        }

        // ── 定时检查 ──
        /// 每小时看一次：开着自动检查、而且离上次检查满 24 小时才真的去查。启动 10–60 秒后先看一次（同时装了几个版本时别一起查）
        public void Start(string updatedTo)
        {
            bool reverted = UpdateWorker.WasReverted();
            string cached = reverted ? null : S(LoadState(), "pendingVersion");
            var version = UpdateCore.ParseVersion(cached);
            if (getAuto() && version != null && UpdateCore.Compare(version, UpdateCore.ParseVersion(o.Version)) > 0 && InstallProblem() == null)
            {
                pending = UpdateCore.Show(version); Refresh();
                Log("恢复待更新入口 " + pending);
            }
            if (reverted) AnnounceUpdated(null);
            if (updatedTo != null)
                ui.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(delegate
                {
                    try { UpdateWorker.Ready(o, InstallDir, updatedTo, delegate { AnnounceUpdated(updatedTo); }, quit); }
                    catch (Exception ex) { Log("更新就绪确认失败：" + ex.Message); }
                }));
            timer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(PollIntervalMinutes) };
            timer.Tick += delegate { AutoCheck(); };
            timer.Start();
            var first = new DispatcherTimer { Interval = TimeSpan.FromSeconds(Testing ? 2 : 10 + new Random().Next(0, 50)) };
            first.Tick += delegate { first.Stop(); if (disposed) return; if (Testing && (AutoYes || Environment.GetEnvironmentVariable("AIBA_CI_DIALOG") != null)) Check(true); else AutoCheck(); };
            first.Start();
        }

        // 只有助手确认提交后才提示成功。回滚时不把版本号相等误当成成功。
        void AnnounceUpdated(string tag)
        {
            if (tag != null)
            {
                Forget();
                Log("已更新到 " + o.Version);
                ShowTip(tray, 5000, o.DisplayName + " 已更新到 " + o.Version, "新版本已经在运行了。", WF.ToolTipIcon.Info);
            }
            else
            {
                var rollback = LoadState();
                rollback["failedVersion"] = S(rollback, "pendingVersion");
                rollback.Remove("pendingVersion");
                SaveState(rollback);
                pending = null; available = null; Refresh();
                Log("更新已回退，当前版本 " + o.Version + "（详情见同目录的 update-log.txt）");
                string message = "新版本未能正常启动，已恢复到 " + o.Version + "。设置和旧程序已保留。请等待修复版，或查看日志：\n" +
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), o.AppName, "update-log.txt");
#if !UPDATE_CI
                ui.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(delegate {
                    if (!disposed) Alert("更新已回退", message, true);
                }));
#else
                Log(message);
#endif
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
            Dialog(title, text, false);
        }

        void SetBusy(string text)
        {
            busy = text != null; busyText = text;
            if (stageLabel != null && text != null) stageLabel.Text = text;
            Refresh();
        }

        /// 手动检查：结果（包括失败）都弹窗告诉用户。自动检查：不弹窗，查到新版本只加红点、弹一次气泡；失败只记日志、不算查过，下个小时再试
        public void Check(bool manual)
        {
            if (busy) return;
            string problem = InstallProblem();
            if (problem != null)
            {
                Log(problem);
                if (manual) Alert("无法自动更新", problem, true);
                return;
            }
            var current = UpdateCore.ParseVersion(o.Version);
            if (current == null) { if (manual) Alert("没法检查更新", "读不到这个小程序自己的版本号。", true); return; }
            SetBusy("正在检查更新…");
            W.Window checking = null;
            DispatcherTimer delay = null;
            if (manual && !Testing)
            {
                delay = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
                delay.Tick += delegate {
                    delay.Stop();
                    if (disposed) return;
                    var hide = Button("转到后台", false);
                    checking = Panel("正在检查更新…", new C.ProgressBar { Height = 8, IsIndeterminate = true }, hide);
                    hide.Click += delegate { checking.Close(); };
                    checking.Show();
                };
                delay.Start();
            }
            string feed = FeedFile;
            var opts = o;
            var th = new Thread(delegate ()
            {
                ReleaseInfo r = null; string err = null;
                try { r = UpdateCore.PickLatest(feed != null ? UpdateCore.ParseReleases(File.ReadAllText(feed, Encoding.UTF8)) : UpdateCore.FetchReleases(opts), opts, feed != null); }
                catch (Exception e) { err = e.Message; }
                ui.BeginInvoke(new Action(delegate {
                    if (delay != null) delay.Stop();
                    if (checking != null && checking.IsVisible) checking.Close();
                    CheckDone(manual, current, r, err);
                }));
            }) { IsBackground = true };
            th.Start();
        }

        void CheckDone(bool manual, int[] current, ReleaseInfo r, string err)
        {
            if (disposed) return;
            SetBusy(null);
            if (r == null)
            {
                Log("失败：" + err);
                if (manual) Alert("检查更新失败", FailureText(err), true);
                return;
            }
            var st = LoadState();
            st["lastCheck"] = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
            st.Remove("pendingVersion");
            pending = null;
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
                if (manual) Alert("已经是最新版本", "当前版本 " + o.Version + "。新发布的 " + r.Display + " 只更新了其他平台，Windows 版不用更新。", false);
                return;
            }
            Log("有新版本 " + r.Tag + "，现在是 " + o.Version);
            bool failedBefore = S(st, "failedVersion") == r.Display;
            if (!manual && failedBefore) { available = null; Refresh(); return; }
            available = r;
            if (getAuto() && !failedBefore)
            {
                pending = r.Display;
                st["pendingVersion"] = pending;
                SaveState(st);
            }
            Refresh();
            if (manual) { OpenAvailable(); return; }
            if (S(st, "notified") == r.Display) { Log("已提醒过 " + r.Display); return; }   // 同一个版本只主动提醒一次
            ShowTip(tray, 10000, o.DisplayName + " " + BalloonTitlePrefix + r.Display, "点这里更新，或者右键托盘图标 →「更新到 " + r.Display + "…」。", WF.ToolTipIcon.Info);
            Log("已发出托盘提醒 " + r.Display);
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
                bool accepted;
                SetBusy("等待确认…");
                try { accepted = Dialog("发现新版本 " + r.Display, ConfirmText(r), true); }
                finally { SetBusy(null); }
                if (!accepted)
                {
                    Log("用户选择以后再说");
#if UPDATE_CI
                    if (Testing && Environment.GetEnvironmentVariable("AIBA_CI_DIALOG") == "cancel")
                        ui.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(Request));
#endif
                    return;
                }
            }
            Log("用户选择更新到 " + r.Tag);
            Install(r);
        }

        string ConfirmText(ReleaseInfo r)
        {
            var sb = new StringBuilder();
            if (S(LoadState(), "failedVersion") == r.Display)
                sb.Append("这个版本上次未能启动，已自动回退。建议等待修复版。\n\n");
            sb.Append("当前版本 " + o.Version + "   →   " + r.Display +
                (r.AssetSize > 0 ? "     约 " + Math.Max(1, (int)Math.Round(r.AssetSize / 1048576.0)) + " MB" : "") +
                "\n\n安装时会短暂关闭并重启开机动画，正在使用的应用不会退出。设置将保留，并尝试恢复背景。");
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

            return sb.ToString();
        }

        // ── 下载、编译、换新版 ──
        string FailureText(string error)
        {
            string s = error ?? "";
            if (s.Contains("403") || s.Contains("429")) return "GitHub 暂时限制了访问，请稍后重新检查。";
            if (s.Contains("404")) return "该版本可能已撤回，请重新检查更新。";
            if (s.Contains("sha256")) return "下载文件与发布的校验值不一致，已停止安装。请重新检查版本。";
            if (s.Contains("编译")) return "新版本未能编译，请查看日志或等待修复版。";
            if (s.Contains("空间") || s.Contains("磁盘已满")) return "安装盘剩余空间不足，请释放空间后重试。";
            if (s.Contains("权限") || s.Contains("拒绝访问")) return "无法写入安装目录，请检查文件夹权限和安全软件记录。";
            if (s.Contains("占用") || s.Contains("另一进程")) return "文件正在使用，请关闭占用安装目录的程序后重试。";
            if (s.Contains("路径过长") || s.Contains("标准安装目录")) return "请使用安装命令安装到较短的标准路径。";
            if (s.Contains("超时") || s.Contains("下载失败") || s.Contains("GitHub") || s.Contains("网络"))
                return "无法完成 GitHub 请求，请检查网络，稍后重新检查更新。";
            return "未能完成更新检查或安装。请查看日志：" +
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), o.AppName, "log.txt");
        }

        void Install(ReleaseInfo r)
        {
            if (busy) return;
            string parent = Path.GetDirectoryName(InstallDir);
            string work = Path.Combine(parent ?? Path.GetTempPath(), "." + o.AppName + "-update-" + Guid.NewGuid().ToString("N"));
            string issue = InstallProblem();
            if (issue != null) { Alert("无法自动更新", issue, true); return; }
            BeginProgress();
            var token = preparation.Token;
            SetBusy("正在准备下载…");
            bool allowFile = Testing;
            var th = new Thread(delegate ()
            {
                string err = null;
                try { Prepare(r, work, allowFile, token); }
                catch (Exception e) { err = e is UpdateException ? e.Message : e.ToString(); }
                if ((token.IsCancellationRequested || err != null) && Directory.Exists(work))
                {
                    for (int retry = 0; retry < 12; retry++)
                    {
                        try { new UpdateTree(work, o.AppName).DiscardPreparation(); break; }
                        catch (IOException) { Thread.Sleep(250); }
                        catch (UnauthorizedAccessException) { Thread.Sleep(250); }
                        catch (Exception ex) { Log("无法清理准备目录：" + ex.Message); break; }
                    }
                }
                ui.BeginInvoke(new Action(delegate { Prepared(r, work, err); }));
            }) { IsBackground = true };
            th.Start();
        }

        /// 在后台线程跑：下载 → 核对 → 解压 → 新包的 update.ps1 编译出完整的程序目录 → 核对 exe 版本号和必需文件。
        void Prepare(ReleaseInfo r, string work, bool allowFile, CancellationToken token)
        {
            var tree = new UpdateTree(work, o.AppName);
            var drive = new DriveInfo(Path.GetPathRoot(InstallDir));
            if (r.AssetSize > UpdateCore.MaxUnpackedBytes || r.AssetSize < 0) throw new UpdateException("更新包过大");
            if (drive.AvailableFreeSpace < 4L * r.AssetSize + 67108864L) throw new UpdateException("安装盘空间不足");
            token.ThrowIfCancellationRequested();
            UpdateWorker.Create(tree, InstallDir);
            string zip = Path.Combine(work, o.AssetName);
            UpdateCore.Download(r.AssetUrl, zip, allowFile, delegate (double p)
            {
                Stage(p < 0 ? "已下载 " + (-p).ToString("0.0") + " MB" : "正在下载更新   " + (int)(p * 100) + "%", p * 100);
#if UPDATE_CI
                if (allowFile && p > 0 && p < 1 && Environment.GetEnvironmentVariable("AIBA_CI_DIALOG") == "cancel")
                {
                    ui.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate {
                        Log("下载中取消");
                        Capture(progressWindow, "update-progress");
                        progressWindow.Hide();
                        Request();
                        if (progressWindow.IsVisible) stopButton.RaiseEvent(new W.RoutedEventArgs(C.Button.ClickEvent));
                    }));
                }
#endif
            }, token, r.AssetSize);
            token.ThrowIfCancellationRequested();
            Stage("正在校验安装包…", -1);
            string got = UpdateCore.Sha256Of(zip, token);
            if (got != r.Sha256) throw new UpdateException("sha256 是 " + got + "，和发布里的 " + r.Sha256 + " 对不上");
            string x = Path.Combine(work, "x");
            token.ThrowIfCancellationRequested();
            Stage("正在解压更新…", -1);
            UpdateCore.SafeExtract(zip, x, token);
            File.Delete(zip);
            string package = Path.Combine(x, o.PackageDir);
            string script = Path.Combine(package, "update.ps1");
            bool aio = o.AppName == "AIBootAnimations";
            var required = new List<string> { "uninstall.ps1" };
            if (aio) required.AddRange(new[] { "install.ps1", "build.ps1", "update.ps1", Path.Combine("src", "app.config") });
            foreach (string profile in aio ? new[] { "claude", "gpt", "antigravity", "deepseek" } : new[] { "" })
                foreach (string media in new[] { "intro.mp4", "loop.mp4" })
                    required.Add(Path.Combine("assets", profile, media));
            foreach (string rel in required)
                if (!File.Exists(Path.Combine(package, rel)) || new FileInfo(Path.Combine(package, rel)).Length == 0)
                    throw new UpdateException("更新包缺少 " + rel);
            if (!File.Exists(script)) throw new UpdateException("新版本的安装包里没有 update.ps1");
            string stage = Path.Combine(work, "stage");
            string output;
            string buildArgs = "-Build -Out " + Quote(stage);
#if UPDATE_CI
            buildArgs += " -UpdateCI";
#endif
            token.ThrowIfCancellationRequested();
            Stage("正在编译新版本，请稍候…", -1);
            int code = RunPowerShell(script, buildArgs, 600, token, out output);
            Log("编译新版本：退出码 " + code + (output.Length > 0 ? "\r\n" + output.TrimEnd() : ""));
            if (code != 0) throw new UpdateException("新版本编译失败（退出码 " + code + "）");
            token.ThrowIfCancellationRequested();
            Stage("正在核对新旧文件…", -1);
            var v = UpdateCore.ExeVersion(Path.Combine(stage, o.AppName + ".exe"));
            if (v == null || UpdateCore.Compare(v, r.Version) != 0)
                throw new UpdateException("编出来的程序版本是 " + UpdateCore.Show(v) + "，和 " + r.Tag + " 对不上");
            foreach (string rel in required)
                if (UpdateCore.Sha256Of(Path.Combine(package, rel), token) != UpdateCore.Sha256Of(Path.Combine(stage, rel), token))
                    throw new UpdateException("暂存文件不完整 " + rel);
            if (aio && UpdateCore.Sha256Of(Path.Combine(stage, "src", "app.config")) !=
                UpdateCore.Sha256Of(Path.Combine(stage, o.AppName + ".exe.config")))
                throw new UpdateException("缺少运行配置");
            Directory.Delete(x, true);
            tree.Prepare(token);
        }

        void Prepared(ReleaseInfo r, string work, string err)
        {
            var tree = new UpdateTree(work, o.AppName);
            bool cancelled = preparation.IsCancellationRequested;
            if (cancelled || err != null)
            {
                EndProgress();
                SetBusy(null);
                if (Directory.Exists(work)) try { tree.DiscardPreparation(); } catch (Exception ex) { Log("未清理更新现场：" + ex.Message); }
                if (cancelled)
                {
                    Log("用户已取消更新");
                    if (Directory.Exists(work)) Alert("已取消，仍有文件被占用", "当前程序未改动。请检查临时目录：" + work, true);
                    return;
                }
                Forget();
                Log("更新失败：" + err);
                Alert("更新失败", FailureText(err) + " 当前版本未更改。", true);
                return;
            }
            handedOff = true;
            if (stopButton != null) stopButton.IsEnabled = false;
            SetBusy("正在切换版本，即将重启…");
            string restart;
            try
            {
                restart = (resumeArgs() ?? "").Trim();
                UpdateWorker.Launch(tree, r.Tag, restart);
            }
            catch (Exception e)
            {
                handedOff = false; EndProgress();
                SetBusy(null);
                if (Directory.Exists(work)) try { tree.DiscardPreparation(); } catch (Exception ex) { Log("未清理更新现场：" + ex.Message); }
                Log("启动恢复助手失败：" + e.Message);
                Alert("更新失败", "无法启动更新助手，当前版本未更改。请检查开机启动项和安全软件的拦截记录。", true);
                return;
            }
            Log("新版本 " + r.Tag + " 已编好，退出后换上，重启参数：" + restart);
            available = null;
            EndProgress(); handedOff = false;
            Dispose();
            quit();
        }

        static string Quote(string s) { return "\"" + s.Replace("\"", "") + "\""; }

        static ProcessStartInfo PsInfo(string script, string args)
        {
            return new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"), "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File " + Quote(script) + " " + args)
            {
                UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetTempPath()
            };
        }

        static int RunPowerShell(string script, string args, int timeoutSec, CancellationToken token, out string output)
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
                var elapsed = Stopwatch.StartNew();
                while (!p.WaitForExit(200))
                {
                    if (!token.IsCancellationRequested && elapsed.Elapsed.TotalSeconds < timeoutSec) continue;
                    // 只结束本次启动的构建进程，绝不按名称结束其他 PowerShell。
                    try { p.Kill(); p.WaitForExit(5000); }
                    catch (InvalidOperationException) { if (!p.HasExited) throw; }
                    token.ThrowIfCancellationRequested();
                    lock (sb) output = sb.ToString();
                    return -1;
                }
                p.WaitForExit();
                lock (sb) output = sb.ToString();
                return p.ExitCode;
            }
        }
    }
}
