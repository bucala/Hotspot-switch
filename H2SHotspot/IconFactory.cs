using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace H2SHotspot
{
    /// <summary>Draws the Wi-Fi status icon at runtime so the tray icon can change color with the hotspot state.</summary>
    internal static class IconFactory
    {
        public static Bitmap Draw(int size, Color background)
        {
            var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);

                float radius = size * 0.22f;
                using (var path = RoundedRect(new RectangleF(0, 0, size - 1, size - 1), radius))
                using (var brush = new SolidBrush(background))
                    g.FillPath(brush, path);

                float cx = size / 2f;
                float cy = size * 0.74f;
                float stroke = Math.Max(1.4f, size * 0.085f);
                using (var pen = new Pen(Color.White, stroke) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                {
                    for (int i = 0; i < 3; i++)
                    {
                        float r = size * (0.16f + 0.14f * i);
                        g.DrawArc(pen, cx - r, cy - r, 2 * r, 2 * r, 225, 90);
                    }
                }
                float dot = Math.Max(1.6f, size * 0.07f);
                using (var white = new SolidBrush(Color.White))
                    g.FillEllipse(white, cx - dot, cy - dot, 2 * dot, 2 * dot);
            }
            return bmp;
        }

        /// <summary>Creates an Icon; the caller must release <paramref name="handle"/> with <see cref="DestroyIcon"/>.</summary>
        public static Icon CreateIcon(int size, Color background, out IntPtr handle)
        {
            using (var bmp = Draw(size, background))
            {
                handle = bmp.GetHicon();
                return Icon.FromHandle(handle);
            }
        }

        private static GraphicsPath RoundedRect(RectangleF r, float radius)
        {
            float d = radius * 2;
            var path = new GraphicsPath();
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool DestroyIcon(IntPtr handle);
    }
}
