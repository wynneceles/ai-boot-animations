// Copyright (C) 2026 wynneceles. GNU GPL v3.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace AIBootAnimations
{
    // Coordinates in the source, normalized to [0,1]. Both the preview and playback
    // use the same 16:9 aperture. The local video copy never needs re-encoding.
    internal class MediaClip
    {
        public string Id, Title, Extension;
        public double Seconds, Aspect, X = .5, Y = .5, Zoom = 1;
        public bool Image { get { return Extension == ".png"; } }
        public string FileName { get { return Library.FileFor(Id, Extension); } }
        public string Poster { get { return Library.FileFor(Id, ".png"); } }
        public double Width { get { return Math.Min(1, 16.0 / 9 / Aspect) / Zoom; } }
        public double Height { get { return Math.Min(1, Aspect * 9 / 16) / Zoom; } }
        public void Clamp()
        {
            X = Math.Max(Width / 2, Math.Min(1 - Width / 2, X));
            Y = Math.Max(Height / 2, Math.Min(1 - Height / 2, Y));
        }
        public double[] Frame(double width, double height)
        {
            double unit = Math.Max(width / 16, height / 9);
            double w = 16 * unit / Width, h = 9 * unit / Height;
            return new[] { width / 2 - X * w, height / 2 - Y * h, w, h };
        }
    }

    internal static class Library
    {
        public static string Folder;
        public static readonly List<MediaClip> Items = new List<MediaClip>();
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static readonly string[] Extensions = { ".mp4", ".mov", ".png" };
        public static string FileFor(string id, string ext)
        {
            Guid value;
            if (!Guid.TryParseExact(id, "N", out value)) throw new InvalidDataException("素材编号错误");
            return Path.Combine(Folder, value.ToString("N") + ext);
        }
        public static MediaClip Get(string key, bool loop)
        {
            return Items.FirstOrDefault(i => i.Id == key && (loop || !i.Image) && File.Exists(i.FileName));
        }
        public static string Name(string file)
        {
            string name = new string(Path.GetFileNameWithoutExtension(file).Where(c => !char.IsControl(c)).Take(44).ToArray()).Trim();
            if (name.Length == 0) name = "自定义";
            var titles = new HashSet<string>(Items.Select(i => i.Title)) { "原版", "双剑", "月下舞剑", "龙娘拔剑", "龙娘塔罗" };
            string result = name;
            for (int n = 2; titles.Contains(result); n++) result = name + " (" + n + ")";
            return result;
        }
        public static void Add(MediaClip clip)
        {
            string meta = FileFor(clip.Id, ".meta");
            var fields = new[] { clip.Seconds, clip.Aspect, clip.X, clip.Y, clip.Zoom };
            File.WriteAllLines(meta + ".tmp", new[] { clip.Title, clip.Extension }.Concat(fields.Select(n => n.ToString("R", Inv))));
            File.Move(meta + ".tmp", meta);
            Items.Insert(0, clip);
        }
        public static void Load(string folder, Action<string> warn)
        {
            Folder = folder;
            Items.Clear();
            if (!Directory.Exists(folder)) return;
            try
            {
                foreach (string path in Directory.GetFiles(folder, "*.meta").OrderByDescending(File.GetLastWriteTimeUtc))
                {
                    try
                    {
                        string id = Path.GetFileNameWithoutExtension(path);
                        if (FileFor(id, ".meta") != path || new FileInfo(path).Length > 2048) continue;
                        string[] f = File.ReadAllLines(path);
                        if (f.Length != 7 || !Extensions.Contains(f[1])) continue;
                        var a = f.Skip(2).Select(v => double.Parse(v, Inv)).ToArray();
                        if (a.Any(n => double.IsNaN(n) || double.IsInfinity(n)) || a[1] < .001 || a[1] > 1000 ||
                            a[4] < 1 || a[4] > 4 || (f[1] != ".png" && a[0] < 1)) continue;
                        var clip = new MediaClip { Id = id, Title = f[0], Extension = f[1], Seconds = a[0],
                            Aspect = a[1], X = a[2], Y = a[3], Zoom = a[4] };
                        clip.Clamp();
                        Items.Add(clip);
                    }
                    catch (Exception e) { warn(e.Message); }
                }
            }
            catch (Exception e) { warn(e.Message); }
        }
        // Keep in-use copies until the last show releases its players. Retry on next startup.
        public static void Retire(MediaClip clip)
        {
            File.Move(FileFor(clip.Id, ".meta"), FileFor(clip.Id, ".removed"));
            Items.Remove(clip);
        }
        public static void Collect(Func<string, bool> inUse, Action<string> warn)
        {
            if (!Directory.Exists(Folder)) return;
            try
            {
                foreach (var path in Directory.GetFiles(Folder, "*.removed"))
                {
                    string id = Path.GetFileNameWithoutExtension(path);
                    Guid guid;
                    if (!Guid.TryParseExact(id, "N", out guid) || inUse(id) || File.Exists(FileFor(id, ".meta"))) continue;
                    try
                    {
                        foreach (string ext in Extensions) File.Delete(FileFor(id, ext));
                        File.Delete(path);
                    }
                    catch (IOException e) { warn(e.Message); }
                }
            }
            catch (Exception e) { warn(e.Message); }
        }
    }
}
