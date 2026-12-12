using System;
using System.Collections.Generic;
using System.Diagnostics;
using Microsoft.Win32;
using AIBootAnimations.Utils;

namespace AIBootAnimations
{
    // ───────────────────────── 日志 ─────────────────────────
    /// 双显卡笔记本上 Windows 默认让新程序用核显，播 4K 视频会掉帧。
    /// 启动时检查有没有两块以上显卡：有，就在「设置 → 系统 → 显示 → 图形」里把本程序设为「高性能」（等同用户手动去选）。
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
                    if (cur != null)
                    {
                        Log.W("显卡偏好已有设置（" + cur + "），不改动");
                        return;
                    }

                    var gpus = ListGpus();
                    GpuPref.gpus = gpus;
                    if (gpus.Count < 2)
                    {
                        Log.W("显卡：" + (gpus.Count == 0 ? "未识别" : string.Join("、", gpus)) + "，不用切换独显");
                        return;
                    }

                    k.SetValue(exe, "GpuPreference=2;", RegistryValueKind.String);
                    Log.W("检测到多块显卡（" + string.Join("、", gpus) + "），已设为用高性能显卡渲染");
                }
            }
            catch (Exception ex)
            {
                Log.W("独显设置失败：" + ex.Message);
            }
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
                    if (cur == null) return -1;
                    var m = System.Text.RegularExpressions.Regex.Match(cur, @"GpuPreference=(\d)");
                    return m.Success ? int.Parse(m.Groups[1].Value) : -1;
                }
            }
            catch
            {
                return -1;
            }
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

                Log.W("渲染显卡改为：" + Name(pref));
                return true;
            }
            catch (Exception ex)
            {
                Log.W("渲染显卡设置失败：" + ex.Message);
                return false;
            }
        }

        public static readonly string[] Names = { "让 Windows 决定", "省电（核显）", "高性能（独显）" };

        public static string Name(int pref)
        { return pref >= 0 && pref < Names.Length ? Names[pref] : "未设置"; }

        /// 有两块以上真实显卡才显示切换项（只有一块时选什么都一样）
        static List<string> gpus;

        public static bool HasChoice()
        {
            try
            {
                if (gpus == null) gpus = ListGpus();
            }
            catch
            {
                gpus = new List<string>();
            }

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
                    if (System.Text.RegularExpressions.Regex.IsMatch(name, "NVIDIA|GeForce|Quadro|RTX|AMD|Radeon|Intel|Arc", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) list.Add(name);
                }
            }

            return list;
        }
    }
}
