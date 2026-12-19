using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace MadiSoundboard
{
    internal sealed class LoadingOverlay : Control
    {
        private readonly Timer anim = new Timer();
        private int tick;
        private string message = "Preparando Madi Soundboard";

        public string Message
        {
            get { return message; }
            set { message = value ?? ""; Invalidate(); }
        }

        public LoadingOverlay()
        {
            DoubleBuffered = true;
            BackColor = Color.FromArgb(18, 18, 28);
            Dock = DockStyle.Fill;
            Cursor = Cursors.WaitCursor;
            anim.Interval = 16;
            anim.Tick += (sender, args) => { tick++; Invalidate(); };
        }

        protected override void OnCreateControl()
        {
            base.OnCreateControl();
            anim.Start();
        }

        public void FadeOut(Action done)
        {
            anim.Stop();
            var fade = new Timer { Interval = 24 };
            int step = 0;
            fade.Tick += (sender, args) =>
            {
                step++;
                if (step >= 10)
                {
                    fade.Stop();
                    fade.Dispose();
                    if (done != null) done();
                    return;
                }
                Opacity = 1f - step / 10f;
            };
            fade.Start();
        }

        private float Opacity
        {
            get { return opacity; }
            set { opacity = value; Invalidate(); }
        }
        private float opacity = 1f;

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int alpha = (int)(255 * Math.Max(0f, Math.Min(1f, Opacity)));
            using (var bg = new SolidBrush(Color.FromArgb(alpha, 18, 18, 28)))
                g.FillRectangle(bg, ClientRectangle);

            int cx = ClientSize.Width / 2;
            int cy = ClientSize.Height / 2 - 18;
            int ring = 38;
            for (int i = 0; i < 12; i++)
            {
                float angle = (tick * 7f + i * 30f) * (float)Math.PI / 180f;
                int a = (int)(200 * (i + 1) / 12f * alpha / 255f);
                using (var pen = new Pen(Color.FromArgb(a, 123, 227, 188), 3))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    g.DrawArc(pen, cx - ring, cy - ring, ring * 2, ring * 2, angle * 180f / (float)Math.PI, 20);
                }
            }
            using (var mark = new SolidBrush(Color.FromArgb(alpha, 246, 245, 255)))
                g.FillEllipse(mark, cx - 5, cy - 5, 10, 10);

            var font = new Font("Segoe UI", 13, FontStyle.Bold);
            string text = message + new string('.', tick / 12 % 4);
            var size = g.MeasureString(text, font);
            using (var textBrush = new SolidBrush(Color.FromArgb(alpha, 246, 245, 255)))
                g.DrawString(text, font, textBrush, cx - size.Width / 2, cy + 58);
            font.Dispose();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) anim.Dispose();
            base.Dispose(disposing);
        }
    }
}
