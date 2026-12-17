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
        public event EventHandler ValueChanged;
        public int Value
        {
            get { return value; }
            set
            {
                int previous = this.value;
                this.value = Math.Max(0, Math.Min(100, value));
                number.Text = this.value.ToString();
                if (previous != this.value && ValueChanged != null) ValueChanged(this, EventArgs.Empty);
            }
        }

        public LevelField()
        {
            Size = new Size(98, 34);
            number.BorderStyle = BorderStyle.None;
            number.TextAlign = HorizontalAlignment.Center;
            number.ForeColor = Color.White;
            number.BackColor = Fill;
            number.MaxLength = 3;
            number.SetBounds(29, 7, 40, 20);
            number.Leave += (sender, args) => Commit();
            number.KeyDown += (sender, args) =>
            {
                if (args.KeyCode == Keys.Enter) Commit();
                else if (args.KeyCode == Keys.Up) Value += 5;
                else if (args.KeyCode == Keys.Down) Value -= 5;
                else return;
                args.SuppressKeyPress = true;
            };
            Controls.Add(number);
            AddStep("−", 3, -5);
            AddStep("+", 69, 5);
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
            step.Click += (s, e) => { Commit(); Value += amount; };
            Controls.Add(step);
        }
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
}
