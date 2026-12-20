using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;

namespace MadiSoundboard
{
    internal sealed class DeckFrame
    {
        public int remainingMs { get; set; }
        public float peak { get; set; }
        public bool paused { get; set; }
        public int frame { get; set; }
        public bool overlayTop { get; set; }
        public string fallback { get; set; }
        public DeckTitle title { get; set; }
    }

    internal sealed class DeckTitle
    {
        public string text { get; set; }
        public string fontFamily { get; set; }
        public float fontSize { get; set; }
        public string fontStyle { get; set; }
        public bool fontUnderline { get; set; }
        public string titleAlignment { get; set; }
        public string titleColor { get; set; }
    }

    internal static class DeckArtwork
    {
        private const int Size = 144;

        public static string Render(byte[] cover, DeckFrame frame)
        {
            if (cover == null) return "";
            using (var source = new MemoryStream(cover))
            using (var original = Image.FromStream(source))
            using (var square = new Bitmap(Size, Size, PixelFormat.Format32bppArgb))
            using (var graphics = Graphics.FromImage(square))
            using (var output = new MemoryStream())
            {
                graphics.Clear(Color.Transparent);
                graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
                graphics.SmoothingMode = SmoothingMode.AntiAlias;
                graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

                // Scale both dimensions by the same factor. Never stretch a rectangular cover.
                float scale = Math.Min((float)Size / original.Width, (float)Size / original.Height);
                float width = original.Width * scale;
                float height = original.Height * scale;
                graphics.DrawImage(original, new RectangleF((Size - width) / 2, (Size - height) / 2, width, height));

                if (frame != null)
                {
                    DrawTitle(graphics, frame.title);
                    DrawPlayback(graphics, frame);
                }
                square.Save(output, ImageFormat.Png);
                return Convert.ToBase64String(output.ToArray());
            }
        }

        private static void DrawTitle(Graphics graphics, DeckTitle title)
        {
            if (title == null || string.IsNullOrWhiteSpace(title.text)) return;
            string text = title.text.Length > 256 ? title.text.Substring(0, 256) : title.text;
            float size = Math.Max(12f, Math.Min(64f, title.fontSize > 0 ? title.fontSize * 2 : 24f));
            FontStyle style = FontStyle.Regular;
            if ((title.fontStyle ?? "").Contains("Bold")) style |= FontStyle.Bold;
            if ((title.fontStyle ?? "").Contains("Italic")) style |= FontStyle.Italic;
            if (title.fontUnderline) style |= FontStyle.Underline;
            Color color = Color.White;
            try { if (!string.IsNullOrEmpty(title.titleColor)) color = ColorTranslator.FromHtml(title.titleColor); }
            catch (Exception) { }

            using (var font = new Font(string.IsNullOrEmpty(title.fontFamily) ? "Segoe UI" : title.fontFamily, size, FontStyle.Regular, GraphicsUnit.Pixel))
            using (var format = new StringFormat { Alignment = StringAlignment.Center,
                LineAlignment = title.titleAlignment == "top" ? StringAlignment.Near :
                    title.titleAlignment == "middle" ? StringAlignment.Center : StringAlignment.Far,
                Trimming = StringTrimming.EllipsisCharacter })
            using (var path = new GraphicsPath())
            using (var outline = new Pen(Color.FromArgb(220, 0, 0, 0), 3f) { LineJoin = LineJoin.Round })
            using (var brush = new SolidBrush(color))
            {
                if (!font.FontFamily.IsStyleAvailable(style)) style = FontStyle.Regular;
                path.AddString(text, font.FontFamily, (int)style, size, new RectangleF(5, 5, Size - 10, Size - 10), format);
                graphics.DrawPath(outline, path);
                graphics.FillPath(brush, path);
            }
        }

        private static void DrawPlayback(Graphics graphics, DeckFrame frame)
        {
            float top = frame.overlayTop ? 4 : 84;
            using (var background = new SolidBrush(Color.FromArgb(232, 9, 10, 20)))
            using (var meter = new SolidBrush(Color.FromArgb(82, 240, 215)))
            using (var panel = RoundedRectangle(new RectangleF(6, top, 132, 56), 14))
            {
                graphics.FillPath(background, panel);
                double energy = Math.Min(1, Math.Sqrt(Math.Max(0, frame.peak) * 1.8));
                for (int i = 0; i < 5; i++)
                {
                    float height = frame.paused ? 8 : 2 * (float)Math.Round(3 + energy * (5 + 13 * Math.Abs(Math.Sin(frame.frame * .7 + i * 1.6))));
                    using (var bar = RoundedRectangle(new RectangleF(16 + i * 10, top + 44 - height, 6, height), 3))
                        graphics.FillPath(meter, bar);
                }
            }
            int seconds = (int)Math.Min(int.MaxValue, Math.Max(0, Math.Ceiling(frame.remainingMs / 1000.0)));
            string label = (seconds / 60) + ":" + (seconds % 60).ToString("00");
            using (var baseFont = new Font("Segoe UI", 28, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var format = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center,
                FormatFlags = StringFormatFlags.NoWrap })
            {
                var bounds = new RectangleF(66, top + 2, 64, 52);
                float measuredWidth = graphics.MeasureString(label, baseFont).Width;
                float size = Math.Min(baseFont.Size, baseFont.Size * (bounds.Width - 2) / measuredWidth);
                using (var font = new Font(baseFont.FontFamily, size, FontStyle.Bold, GraphicsUnit.Pixel))
                    graphics.DrawString(label, font, Brushes.White, bounds, format);
            }
        }

        private static GraphicsPath RoundedRectangle(RectangleF bounds, float radius)
        {
            float diameter = Math.Min(radius * 2, Math.Min(bounds.Width, bounds.Height));
            var path = new GraphicsPath();
            path.AddArc(bounds.Left, bounds.Top, diameter, diameter, 180, 90);
            path.AddArc(bounds.Right - diameter, bounds.Top, diameter, diameter, 270, 90);
            path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
            path.AddArc(bounds.Left, bounds.Bottom - diameter, diameter, diameter, 90, 90);
            path.CloseFigure();
            return path;
        }
    }
}
