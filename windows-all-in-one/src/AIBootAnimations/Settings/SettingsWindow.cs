using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shell;
using AIBootAnimations.Utils;
using BootApp = AIBootAnimations.App.App;
using SharedSettings = AIBootAnimations.Settings.Settings;

namespace AIBootAnimations
{
    // ───────────────────────── 托盘右键菜单 ─────────────────────────
    public class SettingsWindow : Window
    {
        readonly BootApp app;
        public readonly FrameworkElement View;
        readonly Dictionary<Profile, CheckBox> appBoxes = new Dictionary<Profile, CheckBox>();
        readonly Dictionary<Profile, Button> previewButtons = new Dictionary<Profile, Button>();
        CheckBox introBox;
        CheckBox loopBox;
        CheckBox staticBox;
        Slider alphaSlider;
        Slider volSlider;
        TextBox alphaBox;
        TextBox volBox;
        readonly List<Button> gpuButtons = new List<Button>();
        RadioButton modeLight;
        RadioButton modeOff;
        RadioButton closeTray;
        RadioButton closeExit;
        System.Windows.Controls.Primitives.Popup morePopup; // 右下角「设定」点开的小菜单
        Button moreButton;
        DateTime morePopupClosedAt;
        Border modeThumb; // 浅色 / 深色 / 原样 下面那块会滑动的白色滑块
        int modeIndex = -1;
        bool loading;
        bool typing;

        public SettingsWindow(BootApp app)
        {
            this.app = app;
            Title = "启动设置";
            Width = 760;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize; // 两栏：左边应用和开关，右边背景、声音和关闭方式
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = new SolidColorBrush(Color.FromRgb(0xF6, 0xF7, 0xF9));
            UseLayoutRounding = true;
            Icon = Icons.ToImageSource(Icons.Render(Icons.Logo, 64));
            // 自己画标题栏：顶部 58 像素可以拖动，右上角是自己的关闭按钮
            WindowChrome.SetWindowChrome(this, new WindowChrome
            {
                CaptionHeight = 58,
                ResizeBorderThickness = new Thickness(0),
                CornerRadius = new CornerRadius(0),
                GlassFrameThickness = new Thickness(0, 0, 0, 1),
                UseAeroCaptionButtons = false
            });
            using (var st = Assembly.GetExecutingAssembly().GetManifestResourceStream("SettingsView.xaml"))
            {
                View = (FrameworkElement)XamlReader.Load(st);
            }

            Content = View;
            Wire();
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

        T Find<T>(string name)
            where T : class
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
                if (i > 0)
                    list.Children.Add(new Border
                    {
                        Height = 1,
                        Background = line,
                        Margin = new Thickness(12, 0, 12, 0)
                    });
                var row = new Grid
                {
                    Margin = new Thickness(10, 8, 6, 8)
                };
                row.ColumnDefinitions.Add(new ColumnDefinition
                {
                    Width = new GridLength(1, GridUnitType.Star)
                });
                row.ColumnDefinitions.Add(new ColumnDefinition
                {
                    Width = GridLength.Auto
                });
                var content = new StackPanel
                {
                    Orientation = Orientation.Horizontal
                };
                var icon = new Image
                {
                    Source = p.IconImage,
                    Width = 26,
                    Height = 26,
                    Margin = new Thickness(2, 0, 12, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };
                RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);
                content.Children.Add(icon);
                content.Children.Add(new TextBlock
                {
                    Text = p.AppName,
                    FontSize = 14,
                    FontWeight = FontWeights.Bold,
                    VerticalAlignment = VerticalAlignment.Center
                });
                var cb = new CheckBox
                {
                    Content = content,
                    VerticalAlignment = VerticalAlignment.Center
                };
                var pv = new Button
                {
                    Content = "▶  预览",
                    Style = previewStyle,
                    VerticalAlignment = VerticalAlignment.Center,
                    ToolTip = "在 " + p.AppName + " 当前的窗口上播放一次开屏动画"
                };
                cb.Click += delegate
                {
                    if (loading) return;
                    bool on = cb.IsChecked == true;
                    pv.IsEnabled = on;
                    app.Change(delegate (SharedSettings s) { s.Of(p).Enabled = on; }, this);
                };
                pv.Click += delegate { app.PreviewIntro(p); };
                Grid.SetColumn(pv, 1);
                row.Children.Add(cb);
                row.Children.Add(pv);
                list.Children.Add(row);
                appBoxes[p] = cb;
                previewButtons[p] = pv;
            }

            introBox = Find<CheckBox>("IntroBox");
            loopBox = Find<CheckBox>("LoopBox");
            introBox.Click += delegate { if (!loading) app.Change(delegate (SharedSettings s) { s.PlayIntro = introBox.IsChecked == true; }, this); };
            loopBox.Click += delegate { if (!loading) app.Change(delegate (SharedSettings s) { s.LoopBackground = loopBox.IsChecked == true; }, this); };
            staticBox = Find<CheckBox>("StaticBox");
            staticBox.Click += delegate { if (!loading) app.Change(delegate (SharedSettings s) { s.StaticBackground = staticBox.IsChecked == true; }, this); };

            alphaSlider = Find<Slider>("AlphaSlider");
            alphaBox = Find<TextBox>("AlphaBox");
            volSlider = Find<Slider>("VolSlider");
            volBox = Find<TextBox>("VolBox");
            BindPercent(alphaSlider, alphaBox, 80, delegate (SharedSettings s, double v) { s.ResidualAlpha = v; });
            BindPercent(volSlider, volBox, 100, delegate (SharedSettings s, double v) { s.IntroVolume = v; });

            modeLight = Find<RadioButton>("ModeLight");
            modeOff = Find<RadioButton>("ModeOff");
            modeThumb = Find<Border>("ModeThumb");
            modeThumb.RenderTransform = new TranslateTransform(); // 自己建一个，保证能做动画
            BindMode(modeLight, "light", 0);
            BindMode(modeOff, "off", 1);
            // 窗口换到缩放不同的屏幕、或第一次排好版时，滑块直接对准当前选项（不播动效）
            ((FrameworkElement)modeThumb.Parent).SizeChanged += delegate { if (modeIndex >= 0) MoveThumb(modeIndex, false); };

            closeTray = Find<RadioButton>("CloseTray");
            closeExit = Find<RadioButton>("CloseExit");
            closeTray.Checked += delegate { if (!loading) app.Change(delegate (SharedSettings s) { s.CloseAction = "tray"; }, this); };
            closeExit.Checked += delegate { if (!loading) app.Change(delegate (SharedSettings s) { s.CloseAction = "exit"; }, this); };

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
            Find<Button>("StopAllButton").Click += delegate
            {
                morePopup.IsOpen = false;
                app.StopAll();
            };
            // 双显卡电脑：「设定」菜单里多一组渲染显卡三选一（当前那项前面打勾），换完会自动重启小程序
            if (GpuPref.HasChoice())
            {
                var gp = Find<StackPanel>("GpuPanel");
                gp.Visibility = Visibility.Visible;
                gp.Children.Add(new Border
                {
                    Height = 1,
                    Background = new SolidColorBrush(Color.FromRgb(0xEE, 0xF0, 0xF3)),
                    Margin = new Thickness(8, 4, 8, 4)
                });
                gp.Children.Add(new TextBlock
                {
                    Text = "渲染显卡（换完自动重启）",
                    FontSize = 12,
                    Foreground = new SolidColorBrush(Color.FromRgb(0x6B, 0x72, 0x80)),
                    Margin = new Thickness(12, 4, 12, 2)
                });
                var itemStyle = (Style)View.FindResource("MenuItem");
                for (int i = 0; i < GpuPref.Names.Length; i++)
                {
                    int pref = i;
                    var b = new Button
                    {
                        Style = itemStyle
                    };
                    b.Click += delegate
                    {
                        morePopup.IsOpen = false;
                        app.SetGpu(pref);
                    };
                    gp.Children.Add(b);
                    gpuButtons.Add(b);
                }

                morePopup.Opened += delegate { RefreshGpu(); };
            }

            Find<Button>("FolderButton").Click += delegate
            {
                morePopup.IsOpen = false;
                app.OpenConfigFolder();
            };
            Find<Button>("UninstallButton").Click += delegate
            {
                morePopup.IsOpen = false;
                app.Uninstall();
            };
        }

        /// 拉杆和数字框联动：拖拉杆改数字，直接输入数字改拉杆，都马上生效。数字框里也能用 ↑ ↓ 微调
        void BindPercent(Slider slider, TextBox box, int max, Action<SharedSettings, double> apply)
        {
            slider.Minimum = 0;
            slider.Maximum = max;
            slider.ValueChanged += delegate
            {
                if (!typing) box.Text = ((int)Math.Round(slider.Value)).ToString(CultureInfo.InvariantCulture);
                if (!loading) app.Change(delegate (SharedSettings s) { apply(s, Math.Round(slider.Value) / 100.0); }, this);
            };
            box.PreviewTextInput += delegate (object s, TextCompositionEventArgs e)
            {
                foreach (char ch in e.Text)
                {
                    if (ch < '0' || ch > '9')
                    {
                        e.Handled = true;
                        break;
                    }
                }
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
                if (e.Key == Key.Enter)
                {
                    Keyboard.ClearFocus();
                    e.Handled = true;
                }
                else if (e.Key == Key.Up)
                {
                    slider.Value = Math.Min(max, Math.Round(slider.Value) + 1);
                    box.SelectAll();
                    e.Handled = true;
                }
                else if (e.Key == Key.Down)
                {
                    slider.Value = Math.Max(0, Math.Round(slider.Value) - 1);
                    box.SelectAll();
                    e.Handled = true;
                }
            };
        }

        void BindMode(RadioButton rb, string mode, int index)
        {
            rb.Checked += delegate
            {
                if (!loading) app.Change(delegate (SharedSettings s) { s.ContrastMode = mode; }, this);
                try
                {
                    MoveThumb(index, !loading);
                }
                catch (Exception ex)
                {
                    Log.W("背景适配滑块动画出错：" + ex.Message);
                }
            };
        }

        /// 白色滑块滑到第 index 个选项下面（0.25 秒，先快后慢）
        void MoveThumb(int index, bool animate)
        {
            modeIndex = index;
            var host = (FrameworkElement)modeThumb.Parent;
            double to = index * host.ActualWidth / 2; // 两个选项：浅色 / 原样
            var tt = (TranslateTransform)modeThumb.RenderTransform;
            if (!animate || host.ActualWidth <= 0)
            {
                tt.BeginAnimation(TranslateTransform.XProperty, null);
                tt.X = to;
                return;
            }

            var anim = new DoubleAnimation(to, TimeSpan.FromMilliseconds(250))
            {
                EasingFunction = new CubicEase
                {
                    EasingMode = EasingMode.EaseOut
                }
            };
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
            for (int i = 0; i < gpuButtons.Count; i++)
            {
                gpuButtons[i].Content = (i == cur ? "✓  " : "     ") + GpuPref.Names[i];
            }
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
}
