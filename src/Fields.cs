using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace MadiSoundboard
{
    internal class Field : Panel
    {
        public static readonly Color Fill = Color.FromArgb(43, 43, 63);
        public static readonly Color Accent = Color.FromArgb(151, 134, 255);

        public Field()
        {
            DoubleBuffered = true;
            Enter += (s, e) => Invalidate();
            Leave += (s, e) => Invalidate();
        }

        public Field(TextBox input, int x, int y, int width) : this()
        {
            SetBounds(x, y, width, 34);
            input.BorderStyle = BorderStyle.None;
            input.BackColor = Fill;
            input.ForeColor = Color.White;
            input.SetBounds(10, 7, width - 20, 20);
            input.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top;
            Controls.Add(input);
            Cursor = input.Cursor;
            Click += (s, e) => input.Focus();
        }

        public static void PaintSurface(Graphics g, Control control)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(control.Parent.BackColor);
            using (var shape = Tile.Round(new Rectangle(1, 1, control.Width - 2, control.Height - 2), 9))
            using (var brush = new SolidBrush(Fill))
            using (var pen = new Pen(control.ContainsFocus ? Accent : Color.FromArgb(60, 60, 85)))
            {
                g.FillPath(brush, shape);
                g.DrawPath(pen, shape);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            PaintSurface(e.Graphics, this);
            base.OnPaint(e);
        }
    }

    internal sealed class Choice : Button
    {
        public readonly List<object> Items = new List<object>();
        private readonly ContextMenuStrip menu = new ContextMenuStrip
        {
            BackColor = Field.Fill, ShowImageMargin = false,
            Padding = new Padding(4), Renderer = new MenuRenderer()
        };
        private int index = -1;
        public event EventHandler SelectedIndexChanged;
        public int SelectedIndex
        {
            get { return index; }
            set
            {
                index = value;
                Text = SelectedItem == null ? "Seleccionar" : SelectedItem.ToString();
                Invalidate();
                if (SelectedIndexChanged != null) SelectedIndexChanged(this, EventArgs.Empty);
            }
        }
        public object SelectedItem
        {
            get { return index >= 0 && index < Items.Count ? Items[index] : null; }
            set { SelectedIndex = Items.IndexOf(value); }
        }

        public Choice()
        {
            Cursor = Cursors.Hand;
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            AccessibleRole = AccessibleRole.ComboBox;
        }

        protected override void OnClick(EventArgs e)
        {
            base.OnClick(e);
            if (Items.Count == 0) return;
            if (menu.Visible) return;
            while (menu.Items.Count > 0) menu.Items[0].Dispose();
            menu.ForeColor = ForeColor;
            menu.Font = Font;
            menu.MinimumSize = new Size(Width, 0);
            for (int i = 0; i < Items.Count; i++)
            {
                int choice = i;
                var option = menu.Items.Add(Items[i].ToString().Replace("&", "&&"));
                option.ForeColor = choice == index ? Color.FromArgb(160, 237, 209) : ForeColor;
                option.Padding = new Padding(10, 7, 10, 7);
                option.Click += (sender, args) => SelectedIndex = choice;
            }
            menu.Show(this, new Point(0, Height + 3));
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) menu.Dispose();
            base.Dispose(disposing);
        }

        private sealed class MenuRenderer : ToolStripProfessionalRenderer
        {
            protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
            {
                using (var brush = new SolidBrush(e.Item.Selected ? Color.FromArgb(76, 65, 140) : Field.Fill))
                    e.Graphics.FillRectangle(brush, new Rectangle(Point.Empty, e.Item.Size));
            }

            protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e) { }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Field.PaintSurface(e.Graphics, this);
            Color color = Enabled ? ForeColor : Color.FromArgb(171, 170, 192);
            TextRenderer.DrawText(e.Graphics, Text, Font, new Rectangle(10, 0, Width - 40, Height), color,
                TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            int x = Width - 19, y = Height / 2;
            using (var pen = new Pen(color, 1.6f))
                e.Graphics.DrawLines(pen, new[] { new Point(x - 5, y - 2), new Point(x, y + 3), new Point(x + 5, y - 2) });
        }
    }

    internal sealed class LevelField : Field
    {
        private readonly TextBox number = new TextBox();
        private int value;
        public int Minimum { get; set; }
        public int Maximum { get; set; }
        public int Step { get; set; }
        public event EventHandler ValueChanged;
        public int Value
        {
            get { return value; }
            set
            {
                int previous = this.value;
                this.value = Math.Max(Minimum, Math.Min(Maximum, value));
                number.Text = this.value.ToString();
                if (previous != this.value && ValueChanged != null) ValueChanged(this, EventArgs.Empty);
            }
        }

        public LevelField()
        {
            Minimum = 0;
            Maximum = 100;
            Step = 5;
            Size = new Size(98, 34);
            number.BorderStyle = BorderStyle.None;
            number.TextAlign = HorizontalAlignment.Center;
            number.ForeColor = Color.White;
            number.BackColor = Fill;
            number.MaxLength = 5;
            number.SetBounds(29, 7, 40, 20);
            number.Leave += (sender, args) => Commit();
            number.KeyDown += (sender, args) =>
            {
                if (args.KeyCode == Keys.Enter) Commit();
                else if (args.KeyCode == Keys.Up) Value += Step;
                else if (args.KeyCode == Keys.Down) Value -= Step;
                else return;
                args.SuppressKeyPress = true;
            };
            Controls.Add(number);
            AddStep("-", 3, -1);
            AddStep("+", 69, 1);
        }

        private void Commit()
        {
            int parsed;
            Value = int.TryParse(number.Text, out parsed) ? parsed : value;
        }

        private void AddStep(string text, int x, int amount)
        {
            var step = new Label
            {
                Text = text, Cursor = Cursors.Hand, BackColor = Fill,
                TextAlign = ContentAlignment.MiddleCenter, ForeColor = Color.Lavender
            };
            step.SetBounds(x, 6, 25, 22);
            step.Click += (s, e) => { Commit(); Value += amount * Step; };
            Controls.Add(step);
        }
    }

    internal sealed class GateSlider : Control
    {
        private int value = -57;
        public event EventHandler ValueChanged;
        public int Value
        {
            get { return value; }
            set
            {
                int next = Math.Max(-60, Math.Min(0, value));
                if (this.value == next) return;
                this.value = next;
                Invalidate();
                if (ValueChanged != null) ValueChanged(this, EventArgs.Empty);
            }
        }

        public GateSlider()
        {
            DoubleBuffered = true;
            Cursor = Cursors.Hand;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            int left = 10, right = Width - 10, y = Height / 2;
            int x = left + (int)Math.Round((right - left) * (value + 60) / 60d);
            using (var rail = new Pen(Color.FromArgb(74, 73, 97), 5))
            using (var fill = new Pen(Enabled ? Color.FromArgb(151, 134, 255) : Color.FromArgb(91, 87, 115), 5))
            using (var knob = new SolidBrush(Enabled ? Color.White : Color.FromArgb(151, 151, 166)))
            {
                rail.StartCap = rail.EndCap = System.Drawing.Drawing2D.LineCap.Round;
                fill.StartCap = fill.EndCap = System.Drawing.Drawing2D.LineCap.Round;
                e.Graphics.DrawLine(rail, left, y, right, y);
                e.Graphics.DrawLine(fill, left, y, x, y);
                e.Graphics.FillEllipse(knob, x - 8, y - 8, 16, 16);
            }
        }

        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (Enabled) { Capture = true; MoveTo(e.X); } }
        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); if (Enabled && Capture) MoveTo(e.X); }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); Capture = false; }
        private void MoveTo(int x) { Value = -60 + (int)Math.Round(60d * Math.Max(0, Math.Min(Width - 20, x - 10)) / Math.Max(1, Width - 20)); }
    }

    internal sealed class Switch : CheckBox
    {
        public Switch()
        {
            Cursor = Cursors.Hand;
            FlatStyle = FlatStyle.Flat;
            SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent.BackColor);
            int y = (Height - 18) / 2;
            using (var path = Tile.Round(new Rectangle(1, y, 34, 18), 9))
            using (var brush = new SolidBrush(Checked && Enabled ? Color.FromArgb(120, 98, 242) : Color.FromArgb(76, 76, 97)))
                g.FillPath(brush, path);
            g.FillEllipse(Enabled ? Brushes.White : Brushes.Gray, Checked ? 19 : 4, y + 3, 12, 12);
            TextRenderer.DrawText(g, Text, Font, new Rectangle(44, 0, Width - 44, Height),
                !Enabled ? Color.Gray : Focused ? Field.Accent : ForeColor, TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
        }
    }

    internal sealed class DarkScrollBar : Control
    {
        private int maximum;
        private int value;
        private bool dragging;
        public Action<int> Scrolled;
        public int Maximum { get { return maximum; } set { maximum = Math.Max(0, value); Invalidate(); } }
        public int Value { get { return value; } set { this.value = Math.Max(0, Math.Min(Maximum, value)); Invalidate(); } }

        public DarkScrollBar()
        {
            DoubleBuffered = true;
            Cursor = Cursors.Hand;
        }

        private Rectangle Thumb
        {
            get
            {
                int height = Math.Max(34, Height * Height / Math.Max(Height, Height + maximum));
                int top = maximum == 0 ? 0 : (Height - height) * value / maximum;
                return new Rectangle(2, top, Math.Max(4, Width - 4), height);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Parent.BackColor);
            using (var track = new SolidBrush(Color.FromArgb(34, 35, 51)))
                e.Graphics.FillRectangle(track, new Rectangle(1, 0, Width - 2, Height));
            using (var thumb = new SolidBrush(Color.FromArgb(127, 110, 228)))
                e.Graphics.FillRectangle(thumb, Thumb);
        }

        private void Seek(int y)
        {
            var thumb = Thumb;
            int range = Height - thumb.Height;
            if (range > 0 && Scrolled != null)
                Scrolled((int)Math.Round(maximum * Math.Max(0, Math.Min(range, y - thumb.Height / 2)) / (double)range));
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left) { dragging = true; Capture = true; Seek(e.Y); }
            base.OnMouseDown(e);
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (dragging) Seek(e.Y);
            base.OnMouseMove(e);
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            dragging = false;
            Capture = false;
            base.OnMouseUp(e);
        }
    }
}




