using System;
using System.IO;
using System.IO.Compression;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

// Mac's premultiplied HEVC alpha tail. Decode off the UI thread before the
// sword arrives. Each frame owns its glow and alpha, so a late video sample
// cannot put a straight mask over a different frame's blade.
internal sealed class MoonReveal : IDisposable
{
    internal const double Start = 361.0 / 60;
    const int Count = 390 - 361;
    readonly ImageSource[] frames = new ImageSource[Count];
    readonly Grid parent;
    readonly Image foreground = new Image { Stretch = Stretch.UniformToFill, IsHitTestVisible = false };
    volatile bool cancelled;
    volatile int ready;
    volatile string failure;
    int shown = -1;
    readonly System.Diagnostics.Stopwatch timer = new System.Diagnostics.Stopwatch();

    internal MoonReveal(Grid root)
    {
        parent = root;
        root.Children.Add(foreground);
        ThreadPool.QueueUserWorkItem(Load);
    }

    void Load(object state)
    {
        try
        {
            using (var raw = typeof(MoonReveal).Assembly.GetManifestResourceStream("MoonReveal.gz"))
            using (var zip = new GZipStream(raw, CompressionMode.Decompress))
            using (var reader = new BinaryReader(zip))
            {
                var buffer = new byte[1920 * 1080 * 4];
                for (int n = 0; n < Count && !cancelled; ++n)
                {
                    int left = reader.ReadInt32();
                    if (left < 0 || left >= 1920) throw new InvalidDataException();
                    int width = 1920 - left, size = width * 1080 * 4;
                    for (int pos = 0; pos < size; )
                    {
                        int got = reader.Read(buffer, pos, size - pos);
                        if (got == 0) throw new EndOfStreamException();
                        pos += got;
                    }
                    var bitmap = BitmapSource.Create(width, 1080, 96, 96, PixelFormats.Pbgra32, null, buffer, width * 4);
                    bitmap.Freeze();
                    var layer = new DrawingGroup();
                    using (var dc = layer.Open())
                    {
                        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, 1920, 1080));
                        dc.DrawImage(bitmap, new Rect(left, 0, width, 1080));
                    }
                    var frame = new DrawingImage(layer);
                    frame.Freeze();
                    frames[n] = frame;
                    ready = n + 1;
                }
            }
        }
        catch (Exception ex) { failure = ex.Message; }
    }

    internal bool Started { get { return shown >= 0; } }
    internal bool Complete { get { return shown == Count; } }
    internal string Error { get { return failure; } }
    internal bool Ready { get { return ready > 0; } }
    internal void Pause(bool pause)
    {
        if (!Started || Complete) return;
        if (pause) timer.Stop(); else timer.Start();
    }

    internal bool CaptureNow { get { return shown >= 16 && !Complete; } }
    internal bool SawBlade { get; private set; }

    // Let WPF present on the display refresh, not just on the watchdog timer.
    void OnRendering(object sender, EventArgs args) { Render(); }

    internal void Render()
    {
        if (!Started)
        {
            CompositionTarget.Rendering += OnRendering;
            timer.Start();
        }
        int index = Math.Min(Count, (int)(timer.Elapsed.TotalSeconds * 60));
        if (index == shown || (index < Count && index >= ready)) return;
        foreground.Source = index == Count ? null : frames[index];
        for (int i = shown + 1; i <= index && i < Count; ++i) frames[i] = null;
        shown = index;
        if (index >= 12 && index <= 17 && foreground.Source != null && foreground.Opacity == 1)
            SawBlade = true;
        if (Complete) CompositionTarget.Rendering -= OnRendering;
    }

    public void Dispose()
    {
        CompositionTarget.Rendering -= OnRendering;
        cancelled = true;
        parent.Children.Remove(foreground);
        foreground.Source = null;
        Array.Clear(frames, 0, frames.Length);
    }
}
