using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;

namespace VideoGrab.UI
{
    /// <summary>全局视觉规范：DPI 缩放、配色、字体缓存与圆角路径工具。</summary>
    internal static class Theme
    {
        public static float Scale = 1f;

        public static readonly Color Primary = Color.FromArgb(46, 107, 246);
        public static readonly Color PrimaryHover = Color.FromArgb(36, 92, 224);
        public static readonly Color PrimarySoft = Color.FromArgb(232, 240, 255);
        public static readonly Color PrimaryDisabled = Color.FromArgb(168, 192, 250);

        public static readonly Color TextPrimary = Color.FromArgb(31, 35, 41);
        public static readonly Color TextSecondary = Color.FromArgb(91, 100, 114);
        public static readonly Color TextMuted = Color.FromArgb(154, 161, 174);
        public static readonly Color HintText = Color.FromArgb(156, 163, 175);
        public static readonly Color NavText = Color.FromArgb(43, 49, 57);

        public static readonly Color Border = Color.FromArgb(222, 226, 232);
        public static readonly Color BorderLight = Color.FromArgb(241, 243, 246);
        public static readonly Color PageBg = Color.FromArgb(247, 248, 250);
        public static readonly Color RowHover = Color.FromArgb(246, 249, 255);
        public static readonly Color HoverGray = Color.FromArgb(244, 246, 249);

        public static readonly Color Success = Color.FromArgb(18, 183, 106);
        public static readonly Color Danger = Color.FromArgb(239, 68, 68);

        public const TextFormatFlags LeftVC =
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix |
            TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine;

        public const TextFormatFlags CenterVC =
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix |
            TextFormatFlags.NoPadding | TextFormatFlags.SingleLine;

        public const TextFormatFlags RightVC =
            TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix |
            TextFormatFlags.NoPadding | TextFormatFlags.SingleLine;

        public static void InitScale()
        {
            try
            {
                using (var g = Graphics.FromHwnd(IntPtr.Zero))
                {
                    Scale = g.DpiX / 96f;
                }
            }
            catch
            {
                Scale = 1f;
            }
            if (Scale <= 0.1f || Scale > 4f) Scale = 1f;
        }

        public static int S(float v)
        {
            return (int)Math.Round(v * Scale);
        }

        public static float SF(float v)
        {
            return v * Scale;
        }

        private static string _family;
        private static readonly System.Collections.Generic.Dictionary<string, Font> FontCache =
            new System.Collections.Generic.Dictionary<string, Font>();

        private static string ResolveFamily()
        {
            if (_family != null) return _family;
            string[] candidates = { "Microsoft YaHei UI", "Microsoft YaHei", "Segoe UI" };
            foreach (var name in candidates)
            {
                try
                {
                    using (var ff = new FontFamily(name))
                    {
                        _family = name;
                        return _family;
                    }
                }
                catch
                {
                    // try next
                }
            }
            _family = SystemFonts.MessageBoxFont.FontFamily.Name;
            return _family;
        }

        /// <summary>按磅值取字体（缓存）。字体以 pt 为单位，会随系统 DPI 自动缩放。</summary>
        public static Font F(float pt, bool bold = false)
        {
            string key = pt.ToString("0.##", CultureInfo.InvariantCulture) + (bold ? "b" : "r");
            Font f;
            if (FontCache.TryGetValue(key, out f)) return f;
            try
            {
                f = new Font(ResolveFamily(), pt, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Point);
            }
            catch
            {
                f = new Font(SystemFonts.MessageBoxFont.FontFamily, pt, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Point);
            }
            FontCache[key] = f;
            return f;
        }

        /// <summary>生成圆角矩形路径。</summary>
        public static GraphicsPath Round(RectangleF r, float radius)
        {
            var p = new GraphicsPath();
            float d = Math.Min(radius * 2f, Math.Min(r.Width, r.Height));
            if (d <= 0.5f)
            {
                p.AddRectangle(r);
                return p;
            }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static GraphicsPath Round(Rectangle r, float radius)
        {
            return Round(new RectangleF(r.X, r.Y, r.Width, r.Height), radius);
        }

        public static void FillRound(Graphics g, RectangleF r, float radius, Color color)
        {
            using (var p = Round(r, radius))
            using (var b = new SolidBrush(color))
            {
                g.FillPath(b, p);
            }
        }

        public static void DrawRound(Graphics g, RectangleF r, float radius, Color color, float width = 1f)
        {
            using (var p = Round(r, radius))
            using (var pen = new Pen(color, width))
            {
                pen.Alignment = PenAlignment.Center;
                g.DrawPath(pen, p);
            }
        }

        public static void Text(Graphics g, string text, Font font, Rectangle rect, Color color, Color back, TextFormatFlags flags)
        {
            if (string.IsNullOrEmpty(text)) return;
            TextRenderer.DrawText(g, text, font, rect, color, back, flags);
        }

        public static Size Measure(string text, Font font)
        {
            if (text == null) text = "";
            return TextRenderer.MeasureText(text, font, new Size(int.MaxValue, int.MaxValue),
                TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        }

        public static string FormatSize(long bytes)
        {
            if (bytes <= 0) return "0 B";
            double v = bytes;
            string[] units = { "B", "KB", "MB", "GB", "TB" };
            int i = 0;
            while (v >= 1024 && i < units.Length - 1) { v /= 1024; i++; }
            return i == 0 ? string.Format("{0:0} {1}", v, units[i]) : string.Format("{0:0.0} {1}", v, units[i]);
        }

        public static string FormatSpeed(double bytesPerSec)
        {
            if (bytesPerSec <= 0 || double.IsNaN(bytesPerSec) || double.IsInfinity(bytesPerSec)) return "";
            return FormatSize((long)bytesPerSec) + "/s";
        }
    }
}