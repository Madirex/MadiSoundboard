using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace MadiSoundboard
{
    internal sealed class DarkMenuItem
    {
        public readonly string Text;
        public readonly string Icon;
        public readonly bool Danger;
        public readonly Action Action;

        public DarkMenuItem(string text, string icon, Action action, bool danger = false)
        {
            Text = text;
            Icon = icon;
            Action = action;
            Danger = danger;
        }
    }

    internal sealed class DarkMenu : Form
    {
        private static DarkMenu open;
        private const int RowHeight = 38;
        private const int MenuPadding = 8;

        private DarkMenu(IEnumerable<DarkMenuItem> entries)
        {
            DoubleBuffered = true;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            BackColor = Color.FromArgb(30, 30, 45);
            ForeColor = Color.FromArgb(246, 245, 255);
            KeyPreview = true;

            var items = new List<DarkMenuItem>(entries);
            if (items.Count == 0) items.Add(new DarkMenuItem("Sin opciones", "", () => { }));
            Width = 214;
            Height = MenuPadding * 2 + items.Count * RowHeight;
            using (var path = Tile.Round(new Rectangle(0, 0, Width - 1, Height - 1), 10))
                Region = new Region(path);

            int y = MenuPadding;
            foreach (var item in items)
            {
                var row = new DarkMenuRow(item, CloseMenu);
                row.SetBounds(0, y, Width, RowHeight);
                Controls.Add(row);
                y += RowHeight;
            }
            KeyDown += (sender, args) => { if (args.KeyCode == Keys.Escape) CloseMenu(); };
            Deactivate += (sender, args) => CloseMenu();
        }

        public static void Show(Point screen, params DarkMenuItem[] entries)
        {
            if (open != null) open.CloseMenu();
            var menu = new DarkMenu(entries);
            open = menu;
            var area = Screen.FromPoint(screen).WorkingArea;
            int x = Math.Min(screen.X, area.Right - menu.Width - 8);
            int y = Math.Min(screen.Y, area.Bottom - menu.Height - 8);
            menu.Location = new Point(Math.Max(area.Left + 8, x), Math.Max(area.Top + 8, y));
            menu.Show();
            menu.BringToFront();
        }

        private void CloseMenu()
        {
            if (IsDisposed) return;
            if (open == this) open = null;
            Close();
            Dispose();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var pen = new Pen(Color.FromArgb(88, 82, 125)))
                g.DrawPath(pen, Tile.Round(new Rectangle(0, 0, Width - 1, Height - 1), 10));
        }

        protected override bool ShowWithoutActivation { get { return false; } }

        private sealed class DarkMenuRow : Control
        {
            private readonly DarkMenuItem item;
            private readonly Action close;
            private bool hover;

            public DarkMenuRow(DarkMenuItem item, Action close)
            {
                this.item = item;
                this.close = close;
                DoubleBuffered = true;
                SetStyle(ControlStyles.SupportsTransparentBackColor, true);
                Cursor = Cursors.Hand;
                BackColor = Color.Transparent;
                Font = new Font("Segoe UI", 10);
                MouseEnter += (sender, args) => { hover = true; Invalidate(); };
                MouseLeave += (sender, args) => { hover = false; Invalidate(); };
                Click += (sender, args) =>
                {
                    close();
                    if (item.Action != null) item.Action();
                };
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                if (hover)
                    using (var brush = new SolidBrush(Color.FromArgb(55, 48, 92)))
                        g.FillRectangle(brush, ClientRectangle);
                Color color = item.Danger ? Color.FromArgb(255, 170, 170) : Color.FromArgb(246, 245, 255);
                if (!string.IsNullOrEmpty(item.Icon))
                    TextRenderer.DrawText(g, item.Icon, Font, new Rectangle(14, 0, 26, Height), color,
                        TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix);
                TextRenderer.DrawText(g, item.Text, Font, new Rectangle(42, 0, Width - 50, Height), color,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing) Font.Dispose();
                base.Dispose(disposing);
            }
        }
    }
}

