using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using AIBootAnimations.Utils;

namespace AIBootAnimations.App
{
    // ───────────────────────── 主程序 ─────────────────────────
    public partial class App : Application
    {
        public static string BaseDir = AppDomain.CurrentDomain.BaseDirectory;
        public static string AssetsRoot = Path.Combine(BaseDir, "assets");
        public readonly List<Profile> Profiles = Profile.All();
        readonly string[] args;
        bool exiting;

        public App(string[] args)
        {
            this.args = args;
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
        }

        string Arg(string name)
        {
            int i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        }

        bool Has(string name)
        { return Array.IndexOf(args, name) >= 0; }

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            Show.ForceLegacyLoop = Has("--legacy-loop");
            ReloadSettings();
            foreach (var p in Profiles)
            {
                p.IconBitmap = Icons.Render(p.DrawIcon, 32);
                p.IconImage = Icons.ToImageSource(Icons.Render(p.DrawIcon, 96));
            }

            LoadFont();
            ConfigureDiagnostics();
            if (TryRunRenderCommand()) return;

            SetupTray();
            if (Has("--settings")) OpenSettings();

            if (testMode) RunTest();
            else
            {
                StartWatching();
                ScheduleTrayPromotion();
            }
        }

        void LoadFont()
        {
            try
            {
                string fonts = Path.Combine(AssetsRoot, "fonts");
                if (File.Exists(Path.Combine(fonts, "LibreBodoni-Italic.ttf"))) SubtitleElement.Font = new FontFamily(new Uri(fonts.TrimEnd('\\') + "\\"), "./#Libre Bodoni");
            }
            catch (Exception ex)
            {
                Log.W("字体载入失败，用 Georgia：" + ex.Message);
            }
        }

        public void Uninstall()
        {
            var r = MessageBox.Show(
                "会停掉四个开机动画，删除开机自启、设置和日志。Claude、ChatGPT、Antigravity、DeepSeek Harness 本身都没被改过，卸载后就是原装的样子。\n\n" +
                "项目文件夹里的程序、源码和动画素材会保留（" + BaseDir.TrimEnd('\\') + "），不需要的话可以手动删掉。",
                "卸载开机动画？", MessageBoxButton.OKCancel, MessageBoxImage.Question);
            if (r != MessageBoxResult.OK) return;
            foreach (var p in Profiles)
            {
                if (p.Current != null) p.Current.Teardown();
            }

            string script = Path.Combine(BaseDir, "uninstall.ps1");
            if (File.Exists(script))
            {
                Process.Start(new ProcessStartInfo("powershell.exe",
                    "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"" + script + "\" -Quiet")
                    {
                        UseShellExecute = false,
                        CreateNoWindow = true
                    });
            }

            Quit();
        }

        public void Quit()
        {
            if (exiting) return;
            exiting = true;
            foreach (var p in Profiles)
            {
                if (p.Current != null) p.Current.Teardown();
            }

            if (win != null)
            {
                try { win.Close(); } catch { }
            }

            DisposeTray();
            Log.W("退出");
            Shutdown();
        }
    }
}
