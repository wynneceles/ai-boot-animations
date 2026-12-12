using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SD = System.Drawing;

namespace AIBootAnimations.Utils
{
    /// 托盘和菜单的小图标：沿用单独版各自的图标，合并版托盘图标把四个拼在一起
    public static class Icons
    {
        static void Star(SD.Graphics g, float cx, float cy, float r, SD.Color color)
        {
            float k = r * 0.28f;
            var pts = new[]
            {
                new SD.PointF(cx, cy - r),
                new SD.PointF(cx + k, cy - k),
                new SD.PointF(cx + r, cy),
                new SD.PointF(cx + k, cy + k),
                new SD.PointF(cx, cy + r),
                new SD.PointF(cx - k, cy + k),
                new SD.PointF(cx - r, cy),
                new SD.PointF(cx - k, cy - k)
            };
            using (var b = new SD.SolidBrush(color))
            {
                g.FillPolygon(b, pts);
            }
        }

        /// Claude 版：三颗金色 ✨
        public static void Claude(SD.Graphics g)
        {
            var gold = SD.Color.FromArgb(255, 255, 196, 64);
            Star(g, 13, 18, 12, gold);
            Star(g, 25, 7, 6, gold);
            Star(g, 26, 25, 4, gold);
        }

        /// GPT 版：月牙 + 两颗小星
        public static void Gpt(SD.Graphics g)
        {
            Moon(g);
            var pale = SD.Color.FromArgb(255, 190, 210, 255);
            Star(g, 25, 8, 5, pale);
            Star(g, 27, 22, 3.5f, pale);
        }

        static void Moon(SD.Graphics g)
        {
            using (var moon = new SD.Drawing2D.GraphicsPath())
            {
                moon.AddEllipse(2, 4, 24, 24);
                using (var cut = new SD.Drawing2D.GraphicsPath())
                {
                    cut.AddEllipse(10, 1, 22, 22);
                    using (var region = new SD.Region(moon))
                    {
                        region.Exclude(cut);
                        using (var b = new SD.SolidBrush(SD.Color.FromArgb(255, 222, 230, 255)))
                        {
                            g.FillRegion(b, region);
                        }
                    }
                }
            }
        }

        /// Gemini 版：一颗弧边四芒星，蓝→紫渐变
        public static void Gemini(SD.Graphics g)
        {
            using (var path = new SD.Drawing2D.GraphicsPath())
            {
                float c = 16;
                float r = 15;
                float q = 1.5f; // 中心、尖端半径、弧线往中心收的程度
                path.StartFigure();
                path.AddBezier(c, c - r, c + q, c - q, c + q, c - q, c + r, c);
                path.AddBezier(c + r, c, c + q, c + q, c + q, c + q, c, c + r);
                path.AddBezier(c, c + r, c - q, c + q, c - q, c + q, c - r, c);
                path.AddBezier(c - r, c, c - q, c - q, c - q, c - q, c, c - r);
                path.CloseFigure();
                using (var b = new SD.Drawing2D.LinearGradientBrush(new SD.PointF(2, 30), new SD.PointF(30, 2),
                    SD.Color.FromArgb(255, 66, 133, 244), SD.Color.FromArgb(255, 180, 140, 255)))
                {
                    g.FillPath(b, path);
                }
            }
        }

        public static void DeepSeek(SD.Graphics g)
        {
            using (var path = new SD.Drawing2D.GraphicsPath(SD.Drawing2D.FillMode.Alternate))
            {
                path.StartFigure();
                path.AddBezier(3f, 16f, 8f, 6f, 18f, 6f, 23f, 15f); // 背
                path.AddLines(new[]
                {
                    new SD.PointF(23f, 15f),
                    new SD.PointF(30f, 8f),
                    new SD.PointF(27f, 16f),
                    new SD.PointF(30f, 24f),
                    new SD.PointF(23f, 17f)
                }); // 鱼尾
                path.AddBezier(23f, 17f, 18f, 26f, 8f, 26f, 3f, 16f); // 肚子
                path.CloseFigure();
                path.AddEllipse(7.2f, 12.7f, 3.6f, 3.6f); // 眼睛（交替填充 = 镂空）
                using (var b = new SD.Drawing2D.LinearGradientBrush(new SD.PointF(2, 30), new SD.PointF(30, 2),
                    SD.Color.FromArgb(255, 77, 107, 254), SD.Color.FromArgb(255, 90, 210, 255)))
                {
                    g.FillPath(b, path);
                }
            }
        }

        /// 托盘里的四个角分别画金星、月牙、小鱼和四芒星。
        public static void Combined(SD.Graphics g)
        {
            Star(g, 8, 8, 8, SD.Color.FromArgb(255, 255, 196, 64));
            Scaled(g, Moon, 17, 0, 0.54f);
            Scaled(g, DeepSeek, -1, 15, 0.58f);
            Scaled(g, Gemini, 17, 17, 0.47f);
        }

        static void Scaled(SD.Graphics g, Action<SD.Graphics> draw, float x, float y, float s)
        {
            var state = g.Save();
            g.TranslateTransform(x, y);
            g.ScaleTransform(s, s);
            draw(g);
            g.Restore(state);
        }

        /// 程序图标（exe、窗口、任务栏）：深靛蓝到紫色的圆角方块（夜空），上面是 Claude 版的三颗金色小星星
        public static void Logo(SD.Graphics g)
        {
            using (var bg = RoundedRect(1, 1, 30, 30, 7.5f))
            {
                using (var b = new SD.Drawing2D.LinearGradientBrush(new SD.PointF(1, 1), new SD.PointF(31, 31),
                    SD.Color.FromArgb(255, 37, 35, 104), SD.Color.FromArgb(255, 109, 40, 217)))
                {
                    g.FillPath(b, bg);
                }
            }

            using (var dot = new SD.SolidBrush(SD.Color.FromArgb(150, 255, 255, 255)))
            {
                g.FillEllipse(dot, 6, 6.5f, 1.3f, 1.3f);
                g.FillEllipse(dot, 25.5f, 26, 1.2f, 1.2f);
                g.FillEllipse(dot, 7.5f, 26.5f, 1f, 1f);
            }

            Scaled(g, Claude, 3.2f, 3.2f, 0.8f); // 四合一用 Claude 版最早的三颗金色小星星
        }

        static SD.Drawing2D.GraphicsPath RoundedRect(float x, float y, float w, float h, float r)
        {
            var p = new SD.Drawing2D.GraphicsPath();
            float d = r * 2;
            p.AddArc(x, y, d, d, 180, 90);
            p.AddArc(x + w - d, y, d, d, 270, 90);
            p.AddArc(x + w - d, y + h - d, d, d, 0, 90);
            p.AddArc(x, y + h - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        /// 写多尺寸 .ico（每个尺寸一张 PNG），build.ps1 用 /win32icon 把它编进 exe
        public static void WriteIco(string path, Action<SD.Graphics> draw, int[] sizes)
        {
            var pngs = new List<byte[]>();
            foreach (var s in sizes)
            {
                using (var bmp = Render(draw, s))
                {
                    using (var ms = new MemoryStream())
                    {
                        bmp.Save(ms, SD.Imaging.ImageFormat.Png);
                        pngs.Add(ms.ToArray());
                    }
                }
            }

            using (var fs = File.Create(path))
            {
                using (var w = new BinaryWriter(fs))
                {
                    w.Write((short)0);
                    w.Write((short)1);
                    w.Write((short)sizes.Length);
                    int offset = 6 + 16 * sizes.Length;
                    for (int i = 0; i < sizes.Length; i++)
                    {
                        int s = sizes[i];
                        w.Write((byte)(s >= 256 ? 0 : s));
                        w.Write((byte)(s >= 256 ? 0 : s));
                        w.Write((byte)0);
                        w.Write((byte)0);
                        w.Write((short)1);
                        w.Write((short)32);
                        w.Write(pngs[i].Length);
                        w.Write(offset);
                        offset += pngs[i].Length;
                    }

                    foreach (var png in pngs)
                    {
                        w.Write(png);
                    }
                }
            }
        }

        /// 图标按 32×32 设计；size 更大时整体放大重画（不是拉伸位图），高 DPI 屏幕和设置窗口里也清楚
        public static SD.Bitmap Render(Action<SD.Graphics> draw, int size)
        {
            var bmp = new SD.Bitmap(size, size);
            using (var g = SD.Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SD.Drawing2D.SmoothingMode.AntiAlias;
                g.PixelOffsetMode = SD.Drawing2D.PixelOffsetMode.HighQuality;
                g.ScaleTransform(size / 32f, size / 32f);
                draw(g);
            }

            return bmp;
        }

        public static ImageSource ToImageSource(SD.Bitmap bmp)
        {
            using (var ms = new MemoryStream())
            {
                bmp.Save(ms, SD.Imaging.ImageFormat.Png);
                ms.Position = 0;
                var bi = new BitmapImage();
                bi.BeginInit();
                bi.CacheOption = BitmapCacheOption.OnLoad;
                bi.StreamSource = ms;
                bi.EndInit();
                bi.Freeze();
                return bi;
            }
        }
    }
}
