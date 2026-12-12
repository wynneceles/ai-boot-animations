using System;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AIBootAnimations.Utils;
using SD = System.Drawing;

namespace AIBootAnimations.App
{
    public partial class App
    {
        bool TryRunRenderCommand()
        {
            if (Arg("--render-subtitle") != null) RenderSubtitleTest();
            else if (Arg("--render-icons") != null) RenderIcons(Arg("--render-icons"));
            else if (Arg("--render-settings") != null) RenderSettings(Arg("--render-settings"));
            else if (Arg("--render-contrast") != null) RenderContrast();
            else if (Arg("--render-ico") != null) RenderIco(Arg("--render-ico"));
            else return false;

            return true;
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
                int W = img.PixelWidth;
                int H = img.PixelHeight;
                var g = new Grid
                {
                    Width = W,
                    Height = H
                };
                g.Children.Add(new Image
                {
                    Source = img,
                    Stretch = Stretch.Fill
                });
                var s = new SubtitleElement
                {
                    WidthRatio = c.SubtitleWidthRatio,
                    Opacity = 1
                };
                s.RefText = c.Subtitles[0].Text;
                s.SetText(c.Subtitles[Math.Max(0, Math.Min(c.Subtitles.Count - 1, idx - 1))].Text);
                g.Children.Add(s);
                g.Measure(new Size(W, H));
                g.Arrange(new Rect(0, 0, W, H));
                g.UpdateLayout();
                var rtb = new RenderTargetBitmap(W, H, 96, 96, PixelFormats.Pbgra32);
                rtb.Render(g);
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(rtb));
                using (var f = File.Create(outPath))
                {
                    enc.Save(f);
                }

                Log.W("字幕渲染到 " + outPath + "  字体=" + SubtitleElement.Font.Source);
            }
            catch (Exception ex)
            {
                Log.W("字幕渲染失败：" + ex);
            }

            Shutdown();
        }

        /// 开发用：生成程序图标 src\app.ico（--render-ico 输出.ico），build.ps1 再把它编进 exe
        void RenderIco(string path)
        {
            try
            {
                Icons.WriteIco(path, Icons.Logo, new[]
                {
                    16,
                    20,
                    24,
                    32,
                    40,
                    48,
                    64,
                    96,
                    128,
                    256
                });
                Log.W("程序图标存到 " + path);
            }
            catch (Exception ex)
            {
                Log.W("程序图标生成失败：" + ex);
            }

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
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(rtb));
                using (var f = File.Create(path))
                {
                    enc.Save(f);
                }

                Log.W("渲染到 " + path);
            }
            catch (Exception ex)
            {
                Log.W("渲染失败：" + ex);
            }

            Shutdown();
        }

        /// 开发用：把托盘图标和四个小图标存成 PNG（--render-icons 目录）
        void RenderIcons(string dir)
        {
            try
            {
                Directory.CreateDirectory(dir);
                using (var b = Icons.Render(Icons.Claude, 32))
                {
                    b.Save(Path.Combine(dir, "tray.png"), SD.Imaging.ImageFormat.Png);
                }

                using (var b = Icons.Render(Icons.Logo, 256))
                {
                    b.Save(Path.Combine(dir, "logo-256.png"), SD.Imaging.ImageFormat.Png);
                }

                using (var b = Icons.Render(Icons.Logo, 32))
                {
                    b.Save(Path.Combine(dir, "logo-32.png"), SD.Imaging.ImageFormat.Png);
                }

                using (var b = Icons.Render(Icons.Logo, 16))
                {
                    b.Save(Path.Combine(dir, "logo-16.png"), SD.Imaging.ImageFormat.Png);
                }

                foreach (var p in Profiles)
                {
                    p.IconBitmap.Save(Path.Combine(dir, p.Key + ".png"), SD.Imaging.ImageFormat.Png);
                }

                Log.W("图标存到 " + dir);
            }
            catch (Exception ex)
            {
                Log.W("图标渲染失败：" + ex);
            }

            Shutdown();
        }

        /// 开发用：不弹窗，看背景适配的效果（--render-contrast 循环帧.png 输出.png [不透明度] [--profile 哪段动画的去背景阈值]）。
        /// 两行：白底黑字 / 黑底白字；三列：原样 / 浅色 / 深色。和浮层一样，先过着色器再乘整体不透明度
        void RenderContrast()
        {
            try
            {
                int i = Array.IndexOf(args, "--render-contrast");
                string framePath = args[i + 1];
                string outPath = args[i + 2];
                double alpha = Settings.ResidualAlpha;
                if (args.Length > i + 3 && !args[i + 3].StartsWith("--", StringComparison.Ordinal)) alpha = double.Parse(args[i + 3], CultureInfo.InvariantCulture);
                var frame = new BitmapImage();
                frame.BeginInit();
                frame.CacheOption = BitmapCacheOption.OnLoad;
                frame.UriSource = new Uri(Path.GetFullPath(framePath));
                frame.EndInit();
                const int W = 640;
                const int H = 360;
                const int gap = 12;
                string sample = "帮我把这段代码重构一下，顺便加上单元测试。\n好的，我先看一下现有的结构，再把重复的逻辑抽成函数。\n\nfunction render(items) {\n    return items.map(i => format(i)).join('\\n');\n}\n\nThe quick brown fox jumps over the lazy dog. 0123456789";
                string[] modes = { "原样", "浅色", "深色" };
                var canvas = new Canvas
                {
                    Width = W * 3 + gap * 4,
                    Height = H * 2 + gap * 3,
                    Background = new SolidColorBrush(Color.FromRgb(0x80, 0x80, 0x80))
                };
                for (int row = 0; row < 2; row++)
                {
                    for (int col = 0; col < 3; col++)
                    {
                        bool darkUi = row == 1;
                        var cell = new Grid
                        {
                            Width = W,
                            Height = H,
                            ClipToBounds = true,
                            Background = darkUi ? new SolidColorBrush(Color.FromRgb(24, 24, 27)) : Brushes.White
                        };
                        cell.Children.Add(new TextBlock
                        {
                            Text = sample,
                            Margin = new Thickness(22),
                            FontSize = 15,
                            TextWrapping = TextWrapping.Wrap,
                            FontFamily = new FontFamily("Microsoft YaHei UI"),
                            Foreground = darkUi ? new SolidColorBrush(Color.FromRgb(232, 232, 232)) : new SolidColorBrush(Color.FromRgb(24, 24, 24))
                        });
                        var layer = new Grid
                        {
                            Opacity = alpha
                        };
                        layer.Children.Add(new Image
                        {
                            Source = frame,
                            Stretch = Stretch.UniformToFill
                        });
                        if (col > 0 && ContrastEffect.Shader != null)
                            layer.Effect = new ContrastEffect
                            {
                                Mix = 1,
                                Light = col == 1 ? 1 : 0,
                                KeyLo = testProfile.KeyLo,
                                KeyHi = testProfile.KeyHi
                            };
                        cell.Children.Add(layer);
                        cell.Children.Add(new Border
                        {
                            Background = new SolidColorBrush(Color.FromArgb(200, 99, 102, 241)),
                            CornerRadius = new CornerRadius(6),
                            Padding = new Thickness(8, 3, 8, 3),
                            HorizontalAlignment = HorizontalAlignment.Right,
                            VerticalAlignment = VerticalAlignment.Bottom,
                            Margin = new Thickness(10),
                            Child = new TextBlock
                            {
                                Text = modes[col] + "  " + Math.Round(alpha * 100) + "%",
                                Foreground = Brushes.White,
                                FontSize = 13,
                                FontFamily = new FontFamily("Microsoft YaHei UI")
                            }
                        });
                        Canvas.SetLeft(cell, gap + col * (W + gap));
                        Canvas.SetTop(cell, gap + row * (H + gap));
                        canvas.Children.Add(cell);
                    }
                }

                canvas.Measure(new Size(canvas.Width, canvas.Height));
                canvas.Arrange(new Rect(0, 0, canvas.Width, canvas.Height));
                canvas.UpdateLayout();
                var rtb = new RenderTargetBitmap((int)canvas.Width, (int)canvas.Height, 96, 96, PixelFormats.Pbgra32);
                rtb.Render(canvas);
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(rtb));
                using (var f = File.Create(outPath))
                {
                    enc.Save(f);
                }

                Log.W("对比度效果渲染到 " + outPath);
            }
            catch (Exception ex)
            {
                Log.W("对比度效果渲染失败：" + ex);
            }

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
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(rtb));
                using (var f = File.Create(path))
                {
                    enc.Save(f);
                }

                Log.W("启动设置渲染到 " + path);
            }
            catch (Exception ex)
            {
                Log.W("启动设置渲染失败：" + ex);
            }

            Shutdown();
        }
    }
}
