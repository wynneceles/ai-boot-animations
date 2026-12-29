// Copyright (C) 2026 wynneceles. GNU GPL v3.
using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace AIBootAnimations
{
    internal sealed class MediaImport : Window
    {
        readonly MediaClip clip;
        readonly MediaPlayer player = new MediaPlayer { IsMuted = true, ScrubbingEnabled = true };
        readonly DispatcherTimer timer = new DispatcherTimer();
        readonly Canvas preview = new Canvas { Width = 576, Height = 324, ClipToBounds = true, Background = Brushes.Black, Cursor = Cursors.SizeAll };
        readonly Image picture = new Image { Stretch = Stretch.Fill };
        readonly Slider seek = new Slider { Minimum = 0, Margin = new Thickness(0, 12, 0, 8), IsMoveToPointEnabled = true };
        readonly Slider zoom = new Slider { Minimum = 1, Maximum = 4, Value = 1, Width = 152, Margin = new Thickness(8, 0, 12, 0) };
        readonly Button save = new Button { Content = "完成裁剪", IsEnabled = false, MinWidth = 90 };
        readonly TextBlock hint = new TextBlock { Text = "正在读取素材…", Margin = new Thickness(0, 0, 0, 10) };
        BitmapSource photo;
        bool saving, closed;
        Point last;
        public Exception Failure;

        public static void Import()
        {
            var open = new OpenFileDialog { Title = "自定义导入", Filter = "视频和图片|*.mp4;*.mov;*.png;*.jpg;*.jpeg", CheckFileExists = true };
            if (open.ShowDialog() != true) return;
            string source = open.FileName;
            string ext = Path.GetExtension(source).ToLowerInvariant();
            if (!new[] { ".jpg", ".jpeg", ".png", ".mp4", ".mov" }.Contains(ext) ||
                (File.GetAttributes(source) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("请选择本机上的 MP4、MOV、PNG 或 JPEG 文件。");
            Directory.CreateDirectory(Library.Folder);
            var clip = new MediaClip { Id = Guid.NewGuid().ToString("N"), Title = Library.Name(source),
                Extension = ext == ".mp4" || ext == ".mov" ? ext : ".png" };
            bool kept = false;
            try
            {
                var dialog = new MediaImport(clip, source);
                bool accepted = dialog.ShowDialog() == true;
                if (dialog.Failure != null) throw dialog.Failure;
                if (!accepted) return;
                Library.Add(clip);
                kept = true;
            }
            finally
            {
                if (!kept)
                    foreach (var file in new[] { clip.FileName, clip.Poster, Library.FileFor(clip.Id, ".meta.tmp") })
                        try { File.Delete(file); } catch (Exception e) { Log.W(e.Message); }
            }
        }

        MediaImport(MediaClip item, string source)
        {
            clip = item;
            Title = "自定义导入 · " + clip.Title;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            SizeToContent = SizeToContent.WidthAndHeight;
            ResizeMode = ResizeMode.NoResize;
            var body = new StackPanel { Margin = new Thickness(18) };
            Content = body;
            body.Children.Add(hint);
            preview.Children.Add(picture);
            body.Children.Add(preview);
            body.Children.Add(seek);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
            body.Children.Add(buttons);
            buttons.Children.Add(new TextBlock { Text = "缩放", VerticalAlignment = VerticalAlignment.Center });
            buttons.Children.Add(zoom);
            var reset = new Button { Content = "重置", Width = 66 };
            var cancel = new Button { Content = "取消", Width = 80, Margin = new Thickness(118, 0, 10, 0), IsCancel = true };
            buttons.Children.Add(reset); buttons.Children.Add(cancel); buttons.Children.Add(save);
            foreach (var b in new[] { reset, cancel, save }) b.Height = 32;
            reset.Click += delegate { zoom.Value = 1; clip.X = clip.Y = .5; LayoutFrame(); };
            zoom.ValueChanged += delegate { clip.Zoom = zoom.Value; LayoutFrame(); };
            preview.MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e) { last = e.GetPosition(preview); preview.CaptureMouse(); };
            preview.MouseLeftButtonUp += delegate { preview.ReleaseMouseCapture(); };
            preview.MouseMove += delegate(object sender, MouseEventArgs e)
            {
                if (!preview.IsMouseCaptured || !save.IsEnabled) return;
                var pt = e.GetPosition(preview);
                clip.X -= (pt.X - last.X) / picture.Width;
                clip.Y -= (pt.Y - last.Y) / picture.Height;
                last = pt;
                LayoutFrame();
            };
            seek.ValueChanged += delegate { if (!saving && !clip.Image) player.Position = TimeSpan.FromSeconds(seek.Value); };
            save.Click += delegate { Save(); };
            Closed += delegate { closed = true; timer.Stop(); player.Close(); };
            Loaded += delegate
            {
                try
                {
                    if (clip.Image)
                    {
                        seek.Visibility = Visibility.Collapsed;
                        using (var stream = File.OpenRead(source))
                        {
                            var bitmap = new BitmapImage();
                            bitmap.BeginInit(); bitmap.CacheOption = BitmapCacheOption.OnLoad;
                            bitmap.StreamSource = stream; bitmap.EndInit(); bitmap.Freeze();
                            photo = bitmap;
                        }
                        picture.Source = photo;
                        Ready(photo.PixelWidth, photo.PixelHeight);
                        return;
                    }
                    player.MediaFailed += delegate(object sender, ExceptionEventArgs e) { Fail(new InvalidDataException("Windows 无法解码该视频，请尝试 H.264 MP4。", e.ErrorException)); };
                    player.MediaOpened += delegate
                    {
                        if (closed) return;
                        try
                        {
                            if (!player.NaturalDuration.HasTimeSpan || player.NaturalDuration.TimeSpan.TotalSeconds < 1)
                                throw new InvalidDataException("请选择时长至少 1 秒的视频。");
                            clip.Seconds = player.NaturalDuration.TimeSpan.TotalSeconds;
                            seek.Maximum = clip.Seconds - .05;
                            var drawing = new VideoDrawing { Player = player, Rect = new Rect(0, 0, 576, 324) };
                            picture.Source = new DrawingImage(drawing);
                            player.Pause(); seek.Value = .25;
                            Ready(player.NaturalVideoWidth, player.NaturalVideoHeight);
                        }
                        catch (Exception e) { Fail(e); }
                    };
                    timer.Interval = TimeSpan.FromSeconds(20);
                    timer.Tick += OnTimer;
                    timer.Start();
                    player.Open(new Uri(source, UriKind.Absolute));
                }
                catch (Exception e) { Fail(e); }
            };
            this.sourceFile = source;
        }
        readonly string sourceFile;
        void Fail(Exception e) { if (!closed) { Failure = e; DialogResult = false; } }
        void Ready(int w, int h)
        {
            timer.Stop();
            if (w <= 0 || h <= 0) throw new InvalidDataException("没有可用的画面。");
            clip.Aspect = (double)w / h;
            hint.Text = "拖动画面调整 16∶9 取景范围。导入后，所有应用都能选用。";
            LayoutFrame();
            save.IsEnabled = true;
            if (w * 9 == h * 16) Save();
        }
        void LayoutFrame()
        {
            if (clip.Aspect <= 0) return;
            clip.Clamp();
            double[] r = clip.Frame(576, 324);
            Canvas.SetLeft(picture, r[0]); Canvas.SetTop(picture, r[1]);
            picture.Width = r[2]; picture.Height = r[3];
        }
        void Save()
        {
            if (saving) return;
            saving = true; save.IsEnabled = false; ((StackPanel)Content).IsEnabled = false;
            hint.Text = "正在保存素材…";
            if (clip.Image) { WritePoster(); return; }
            player.Position = TimeSpan.FromSeconds(seek.Maximum);
            timer.Interval = TimeSpan.FromMilliseconds(450);
            timer.Start();
        }
        void OnTimer(object sender, EventArgs args)
        {
            timer.Stop();
            if (!saving) { Fail(new InvalidDataException("视频打开超时，请选择本机可播放的视频。")); return; }
            WritePoster();
        }
        async void WritePoster()
        {
            try
            {
                int width = clip.Image ? photo.PixelWidth : player.NaturalVideoWidth;
                int units = Math.Max(1, Math.Min(240, (int)Math.Round(width * clip.Width / 16)));
                int w = units * 16, h = units * 9;
                var r = clip.Frame(w, h);
                var visual = new DrawingVisual();
                using (var dc = visual.RenderOpen())
                {
                    var bounds = new Rect(r[0], r[1], r[2], r[3]);
                    if (clip.Image) dc.DrawImage(photo, bounds); else dc.DrawVideo(player, bounds);
                }
                var frame = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
                frame.Render(visual); frame.Freeze();
                if (!clip.Image) player.Close();
                writing = true;
                await System.Threading.Tasks.Task.Run(delegate
                {
                    if (!clip.Image) File.Copy(sourceFile, clip.FileName);
                    var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(frame));
                    using (var output = File.Open(clip.Poster, FileMode.CreateNew)) png.Save(output);
                });
                writing = false;
                DialogResult = true;
            }
            catch (Exception e) { writing = false; Fail(e); }
        }
        bool writing;
        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            if (writing) e.Cancel = true;
            base.OnClosing(e);
        }
    }
}
