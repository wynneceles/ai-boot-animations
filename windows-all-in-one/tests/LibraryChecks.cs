using System;
using System.IO;
using System.Linq;
using AIBootAnimations;

class LibraryChecks
{
    static int passed;
    static void Check(bool test, string name)
    {
        if (!test) throw new Exception(name);
        passed++;
    }
    static void Warn(string text) { throw new Exception(text); }
    static void Main()
    {
        string dir = Path.Combine(Path.GetTempPath(), "ai-media-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            Library.Load(dir, Warn);
            Check(Library.Items.Count == 0, "empty library");
            Check(Library.Name("月下舞剑.mp4") == "月下舞剑 (2)", "reserved moon title");
            Check(Library.Name("双剑.mp4") == "双剑 (2)", "reserved twin title");
            var movie = new MediaClip { Id = Guid.NewGuid().ToString("N"), Title = "新视频", Extension = ".mov", Seconds = 1.2, Aspect = .6 };
            var image = new MediaClip { Id = Guid.NewGuid().ToString("N"), Title = "照片", Extension = ".png", Aspect = 3 };
            foreach (var c in new[] { movie, image })
            {
                File.WriteAllText(c.FileName, "fixture");
                File.WriteAllText(c.Poster, "poster");
                Library.Add(c);
            }
            Check(Library.Get(movie.Id, true) == movie && Library.Get(movie.Id, false) == movie, "same source in both lists");
            Check(Library.Get(image.Id, false) == null && Library.Get(image.Id, true) == image, "image only for background");
            Check(Library.Name("新视频.mp4") == "新视频 (2)" && Library.Name("原版.mov") == "原版 (2)", "unique titles");
            Check(Library.Get("../video", true) == null, "untrusted id");
            Library.Load(dir, Warn);
            Check(Library.Get(movie.Id, true).Seconds == 1.2 && Library.Get(image.Id, true).Image, "reload");
            foreach (double ratio in new[] { .6, 16.0 / 9, 3.0 })
                foreach (double edge in new[] { -1.0, .5, 2.0 })
                    foreach (double z in new[] { 1.0, 4.0 })
                    {
                        var c = new MediaClip { Aspect = ratio, X = edge, Y = edge, Zoom = z };
                        c.Clamp();
                        var r = c.Frame(576, 324);
                        Check(r[0] <= 1e-6 && r[1] <= 1e-6 && r[0] + r[2] >= 575.999 && r[1] + r[3] >= 323.999 && Math.Abs(r[2] / r[3] - ratio) < 1e-6, "crop borders");
                    }
            Library.Retire(Library.Get(movie.Id, false));
            Library.Collect(id => id == movie.Id, Warn);
            Check(File.Exists(movie.FileName) && Library.Get(movie.Id, true) == null, "playing");
            Library.Load(dir, Warn);
            Library.Collect(id => false, Warn);
            Check(!File.Exists(movie.FileName) && !File.Exists(movie.Poster) && File.Exists(image.FileName), "deferred delete");
            File.Delete(image.FileName);
            Check(Library.Get(image.Id, true) == null, "missing file fallback");
            File.WriteAllText(Library.FileFor(image.Id, ".meta"), "image\n../bad\n0\n1\n0\n0\n1");
            Library.Load(dir, Warn);
            Check(!Library.Items.Any(), "invalid extension");
            Console.WriteLine("passed " + passed);
        }
        finally { Directory.Delete(dir, true); }
    }
}
