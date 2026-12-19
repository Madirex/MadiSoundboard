using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Forms;

namespace MadiSoundboard
{
    internal sealed class Pill : Button
    {
        public Pill()
        {
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            Cursor = Cursors.Hand;
            UseVisualStyleBackColor = false;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent.BackColor);
            Color fill = ClientRectangle.Contains(PointToClient(MousePosition)) ? ControlPaint.Light(BackColor, .18f) : BackColor;
            using (var shape = Tile.Round(new Rectangle(0, 0, Width - 1, Height - 1), 10))
            using (var brush = new SolidBrush(fill))
                g.FillPath(brush, shape);
            if (Image != null)
            {
                g.DrawImage(Image, new Rectangle(8, (Height - 25) / 2, 25, 25));
                TextRenderer.DrawText(g, Text, Font, new Rectangle(36, 0, Width - 39, Height), Enabled ? ForeColor : Color.Gray,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
            }
            else TextRenderer.DrawText(g, Text, Font, ClientRectangle, Enabled ? ForeColor : Color.Gray,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            if (Focused && ShowFocusCues)
                ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle, -5, -5));
        }
    }

    internal sealed class Tile : Control
    {
        private readonly Clip clip;
        private readonly string shortcut;
        private readonly Action<int> play;
        private bool keyDown;
        private bool playing;
        private bool heldClick;
        private readonly Action<Point> menu;
        private readonly Bitmap cover;
        private readonly Color tint;
        private bool hover;
        private readonly Font nameFont = new Font("Segoe UI", 10, FontStyle.Bold);
        private readonly Font small = new Font("Segoe UI", 9);
        private static readonly Color[] Tints = {
            Color.FromArgb(97, 88, 229), Color.FromArgb(216, 79, 125),
            Color.FromArgb(23, 153, 145), Color.FromArgb(218, 112, 52),
            Color.FromArgb(63, 117, 219), Color.FromArgb(166, 69, 196)
        };

        public Tile(Clip item, string key, Action<int> onPlay, Action<Point> onMenu)
        {
            DoubleBuffered = true;
            SetStyle(ControlStyles.StandardDoubleClick, false);
            Size = new Size(148, 192);
            Margin = new Padding(0, 0, 9, 14);
            Cursor = Cursors.Hand;
            TabStop = true;
            AccessibleRole = AccessibleRole.PushButton;
            AccessibleName = item == null ? "Añadir sonido" : item.Name;
            clip = item;
            shortcut = key;
            play = onPlay;
            menu = onMenu;
            if (item == null)
                return;
            tint = Tints[(item.FileName.GetHashCode() & int.MaxValue) % Tints.Length];
            if (item.Cover != null)
                using (var stream = new MemoryStream(item.Cover))
                using (var image = Image.FromStream(stream))
                    cover = new Bitmap(image);
        }

        public static GraphicsPath Round(Rectangle r, int radius)
        {
            var shape = new GraphicsPath();
            int d = radius * 2;
            shape.AddArc(r.Left, r.Top, d, d, 180, 90);
            shape.AddArc(r.Right - d, r.Top, d, d, 270, 90);
            shape.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            shape.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
            shape.CloseFigure();
            return shape;
        }

        private void Caption(Graphics g, string value, Font font, Color color, int y)
        {
            TextRenderer.DrawText(g, value, font, new Rectangle(4, y, 140, 23), color,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis |
                TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        }

        public void SetPlaying(bool active)
        {
            if (playing == active) return;
            playing = active;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var bounds = new Rectangle(8, 3, 132, 132);
            using (var shape = Round(bounds, 19))
            {
                if (clip == null)
                {
                    using (var fill = new SolidBrush(Color.FromArgb(32, 33, 48)))
                        g.FillPath(fill, shape);
                    using (var pen = new Pen(Color.FromArgb(145, 137, 242), 2))
                    {
                        pen.DashStyle = DashStyle.Dash;
                        g.DrawPath(pen, shape);
                        pen.DashStyle = DashStyle.Solid;
                        g.DrawLine(pen, 58, 69, 90, 69);
                        g.DrawLine(pen, 74, 53, 74, 85);
                    }
                    Caption(g, "Añadir sonido", nameFont, Color.White, 142);
                    return;
                }
                var state = g.Save();
                g.SetClip(shape);
                if (cover != null)
                {
                    int side = Math.Min(cover.Width, cover.Height);
                    g.DrawImage(cover, bounds, new Rectangle((cover.Width - side) / 2, (cover.Height - side) / 2, side, side), GraphicsUnit.Pixel);
                }
                else
                {
                    using (var gradient = new LinearGradientBrush(bounds, ControlPaint.Light(tint, .36f), ControlPaint.Dark(tint, .42f), 55f))
                        g.FillRectangle(gradient, bounds);
                    using (var wave = new Pen(Color.FromArgb(210, Color.White), 4))
                    {
                        wave.StartCap = wave.EndCap = LineCap.Round;
                        var random = new Random(clip.FileName.GetHashCode());
                        for (int i = 0; i < 13; i++)
                        {
                            int h = random.Next(4, 33 - Math.Abs(6 - i) * 4);
                            g.DrawLine(wave, 26 + i * 8, 69 - h, 26 + i * 8, 69 + h);
                        }
                    }
                }
                if (hover || Focused || playing)
                {
                    using (var shade = new SolidBrush(Color.FromArgb(105, Color.Black)))
                        g.FillRectangle(shade, bounds);
                    if (playing && clip.Mode == PlaybackMode.Pause)
                    {
                        g.FillRectangle(Brushes.White, 62, 55, 8, 28);
                        g.FillRectangle(Brushes.White, 78, 55, 8, 28);
                    }
                    else if (playing && clip.Mode == PlaybackMode.Stop)
                        g.FillRectangle(Brushes.White, 62, 57, 24, 24);
                    else
                        g.FillPolygon(Brushes.White, new[] { new Point(64, 54), new Point(88, 69), new Point(64, 84) });
                }
                g.Restore(state);
                if (playing)
                    using (var outline = new Pen(Color.MediumAquamarine, 3)) g.DrawPath(outline, shape);
                using (var dark = new SolidBrush(Color.FromArgb(155, Color.Black)))
                    g.FillEllipse(dark, 102, 10, 30, 30);
                for (int i = 0; i < 3; i++)
                    g.FillEllipse(Brushes.White, 109 + 6 * i, 23, 4, 4);
            }
            Caption(g, clip.Name, nameFont, Color.White, 141);
            Caption(g, shortcut, small, hover ? Color.White : Color.FromArgb(175, 172, 208), 164);
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            heldClick = clip != null && clip.Mode == PlaybackMode.Hold && e.Button == MouseButtons.Left
                && e.Y < 136 && !(e.X >= 98 && e.Y < 46);
            if (heldClick) play((int)Keys.LButton);
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            if (heldClick) return;
            if (clip == null)
            {
                if (e.Button == MouseButtons.Left) play(0);
                return;
            }
            bool dots = e.X >= 98 && e.Y < 46;
            if (e.Button == MouseButtons.Right || dots)
            {
                if (menu != null) menu(PointToScreen(e.Location));
            }
            else if (e.Button == MouseButtons.Left)
                play(0);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space)
            {
                if (!keyDown) play((int)e.KeyCode);
                keyDown = true;
            }
            else if ((e.KeyCode == Keys.F2 || e.KeyCode == Keys.Apps) && clip != null)
            {
                if (menu != null) menu(PointToScreen(new Point(Width / 2, Height / 2)));
            }
            else
                base.OnKeyDown(e);
        }

        protected override void OnKeyUp(KeyEventArgs e) { keyDown = false; base.OnKeyUp(e); }
        protected override void OnLostFocus(EventArgs e) { keyDown = false; base.OnLostFocus(e); }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (cover != null) cover.Dispose();
                nameFont.Dispose();
                small.Dispose();
            }
            base.Dispose(disposing);
        }
    }

        internal sealed class FolderTile : Control
    {
        private readonly Bitmap icon;
        private readonly SoundGroup group;
        private readonly bool back;
        private readonly Action open;
        private readonly Action<Point> menu;
        private bool hover;
        private bool dropTarget;
        private readonly Font caption = new Font("Segoe UI", 10, FontStyle.Bold);
        private readonly Font detail = new Font("Segoe UI", 9);

        public FolderTile(SoundGroup group, bool back, Action open, Action<Point> menu)
        {
            this.group = group;
            this.back = back;
            this.open = open;
            this.menu = menu;
            DoubleBuffered = true;
            SetStyle(ControlStyles.StandardDoubleClick, false);
            Size = new Size(148, 192);
            Margin = new Padding(0, 0, 9, 14);
            Cursor = Cursors.Hand;
            TabStop = true;
            AccessibleRole = AccessibleRole.PushButton;
            AccessibleName = back ? "Volver a la carpeta anterior" : "Abrir carpeta " + group.Name;
            if (group != null && group.Icon != null)
                using (var stream = new MemoryStream(group.Icon))
                using (var source = Image.FromStream(stream)) icon = new Bitmap(source);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var bounds = new Rectangle(8, 3, 132, 132);
            using (var shape = Tile.Round(bounds, 19))
            {
                var fill = back ? Color.FromArgb(42, 44, 64) : Color.FromArgb(67, 55, 139);
                using (var brush = new SolidBrush(fill)) g.FillPath(brush, shape);
                var state = g.Save();
                g.SetClip(shape);
                if (icon != null)
                {
                    int side = Math.Min(icon.Width, icon.Height);
                    g.DrawImage(icon, bounds, new Rectangle((icon.Width - side) / 2, (icon.Height - side) / 2, side, side), GraphicsUnit.Pixel);
                }
                else if (back)
                {
                    using (var pen = new Pen(Color.White, 7) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                        g.DrawLines(pen, new[] { new Point(87, 67), new Point(54, 67), new Point(69, 52) });
                    using (var pen = new Pen(Color.White, 7) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                        g.DrawLine(pen, 54, 67, 69, 82);
                }
                else
                {
                    using (var brush = new SolidBrush(Color.FromArgb(235, 208, 170, 255)))
                    {
                        g.FillRectangle(brush, 39, 50, 37, 13);
                        g.FillRectangle(brush, 39, 58, 72, 47);
                    }
                }
                if (!back)
                {
                    var badge = new Rectangle(bounds.Right - 29, bounds.Bottom - 29, 24, 21);
                    using (var badgePath = Tile.Round(badge, 5))
                    using (var badgeBrush = new SolidBrush(Color.FromArgb(230, 21, 21, 32)))
                        g.FillPath(badgeBrush, badgePath);
                    using (var folderBrush = new SolidBrush(Color.FromArgb(245, 220, 199, 255)))
                    {
                        g.FillRectangle(folderBrush, badge.X + 4, badge.Y + 6, 7, 4);
                        g.FillRectangle(folderBrush, badge.X + 3, badge.Y + 9, 17, 8);
                    }
                }
                if (hover || Focused)
                    using (var shade = new SolidBrush(Color.FromArgb(35, Color.White))) g.FillRectangle(shade, bounds);
                g.Restore(state);
                using (var pen = new Pen(dropTarget ? Color.MediumAquamarine : hover ? Color.FromArgb(178, 160, 255) : Color.FromArgb(88, 82, 125), dropTarget ? 3 : 2)) g.DrawPath(pen, shape);
            }
            TextRenderer.DrawText(g, back ? "Volver" : group.Name, caption, new Rectangle(4, 141, 140, 23), Color.White,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
            TextRenderer.DrawText(g, back ? "Carpeta anterior" : "Abrir carpeta", detail, new Rectangle(4, 164, 140, 23), Color.FromArgb(175, 172, 208),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseClick(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left) open();
            else if (e.Button == MouseButtons.Right && menu != null) menu(PointToScreen(e.Location));
            base.OnMouseClick(e);
        }
        public void SetDropTarget(bool value)
        {
            if (dropTarget == value) return;
            dropTarget = value;
            Invalidate();
        }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space) { open(); e.Handled = true; }
            else base.OnKeyDown(e);
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing) { if (icon != null) icon.Dispose(); caption.Dispose(); detail.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
