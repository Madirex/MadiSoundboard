using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Drawing.Imaging;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace MadiSoundboard
{
    internal sealed class TrimWaveControl : Control
    {
        private float[] peaks = new float[0];
        private int durationMs;
        private int trimStartMs;
        private int trimEndMs;
        private int positionMs = -1;
        private int drag = 0; // 0 none, 1 start, 2 end, 3 seek
        private readonly Timer anim = new Timer();
        public event EventHandler TrimChanged;
        public event Action<int> SeekRequested;
        public string AudioPath { get; private set; }

        public int DurationMs { get { return durationMs; } }
        public int TrimStartMs { get { return trimStartMs; } set { trimStartMs = Clamp(value); Invalidate(); } }
        public int TrimEndMs { get { return trimEndMs; } set { trimEndMs = Clamp(value); Invalidate(); } }
        public int PositionMs { get { return positionMs; } set { positionMs = value; Invalidate(); } }

        public void SetLivePeaks(float[] values, int milliseconds)
        {
            peaks = values ?? new float[0];
            durationMs = Math.Max(0, milliseconds);
            positionMs = durationMs;
            Invalidate();
        }

        public void MovePlayhead(int deltaMs)
        {
            if (positionMs < 0) positionMs = trimStartMs;
            positionMs = Math.Max(0, Math.Min(durationMs, positionMs + deltaMs));
            if (SeekRequested != null) SeekRequested(positionMs);
            Invalidate();
        }

        public TrimWaveControl()
        {
            DoubleBuffered = true;
            Height = 118;
            BackColor = Color.FromArgb(18, 18, 28);
            ForeColor = Color.FromArgb(246, 245, 255);
            Cursor = Cursors.Hand;
            anim.Interval = 60;
            anim.Tick += (s, e) => Invalidate();
        }

        public void LoadAudio(string path)
        {
            AudioPath = path;
            peaks = new float[0];
            durationMs = 0;
            try
            {
                using (var reader = new NAudio.Wave.AudioFileReader(path))
                {
                    durationMs = (int)reader.TotalTime.TotalMilliseconds;
                    var list = new List<float>(1024);
                    var buf = new float[4096];
                    int read;
                    float max = 0; int count = 0;
                    int step = Math.Max(1, (int)(reader.TotalTime.TotalSeconds * reader.WaveFormat.SampleRate * reader.WaveFormat.Channels / 900));
                    int n = 0;
                    while ((read = reader.Read(buf, 0, buf.Length)) > 0)
                    {
                        for (int i = 0; i < read; i++)
                        {
                            float a = Math.Abs(buf[i]);
                            if (a > max) max = a;
                            count++;
                            if (count >= step)
                            {
                                list.Add(max);
                                max = 0; count = 0;
                                n++;
                            }
                        }
                    }
                    if (count > 0) list.Add(max);
                    peaks = list.ToArray();
                }
            }
            catch { peaks = new float[0]; }
            trimStartMs = Clamp(trimStartMs);
            trimEndMs = Clamp(trimEndMs);
            Invalidate();
        }

        private int Clamp(int ms)
        {
            if (ms < 0) return 0;
            if (durationMs > 0 && ms > durationMs) return durationMs;
            return ms;
        }

        private Rectangle WaveRect { get { return new Rectangle(12, 20, Math.Max(10, Width - 24), Math.Max(10, Height - 44)); } }

        private int MsToX(int ms)
        {
            var r = WaveRect;
            if (durationMs <= 0) return r.Left;
            int x = r.Left + (int)((long)ms * r.Width / durationMs);
            if (x < r.Left) x = r.Left;
            if (x > r.Right) x = r.Right;
            return x;
        }
        private int XToMs(int x)
        {
            var r = WaveRect;
            if (r.Width <= 0 || durationMs <= 0) return 0;
            int v = (int)((long)(x - r.Left) * durationMs / r.Width);
            if (v < 0) v = 0; if (v > durationMs) v = durationMs;
            return v;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(BackColor);
            var r = WaveRect;
            using (var bg = new SolidBrush(Color.FromArgb(30, 30, 46)))
                g.FillRectangle(bg, r);

            // waveform
            if (peaks.Length > 0)
            {
                int mid = r.Top + r.Height / 2;
                float w = r.Width / (float)peaks.Length;
                for (int i = 0; i < peaks.Length; i++)
                {
                    int x = r.Left + (int)(i * w);
                    int x2 = r.Left + (int)((i + 1) * w);
                    if (x2 <= x) x2 = x + 1;
                    float p = peaks[i];
                    int h = Math.Max(2, (int)(p * (r.Height / 2 - 2)));
                    int ms = durationMs <= 0 ? 0 : (int)((long)i * durationMs / peaks.Length);
                    bool cut = ms < trimStartMs || (trimEndMs > 0 && ms > (durationMs - trimEndMs));
                    using (var b = new SolidBrush(cut ? Color.FromArgb(70, 70, 90) : Color.FromArgb(120, 170, 255)))
                        g.FillRectangle(b, x, mid - h, Math.Max(1, x2 - x - 1), h * 2);
                }
            }
            else
            {
                using (var p = new Pen(Color.FromArgb(70, 70, 90)))
                    g.DrawLine(p, r.Left, r.Top + r.Height / 2, r.Right, r.Top + r.Height / 2);
            }

            // dim trimmed regions
            int sx = MsToX(trimStartMs);
            int ex = trimEndMs > 0 ? MsToX(durationMs - trimEndMs) : r.Right;
            if (sx > r.Left)
                using (var b = new SolidBrush(Color.FromArgb(120, 15, 15, 20)))
                    g.FillRectangle(b, r.Left, r.Top, sx - r.Left, r.Height);
            if (ex < r.Right)
                using (var b = new SolidBrush(Color.FromArgb(120, 15, 15, 20)))
                    g.FillRectangle(b, ex, r.Top, r.Right - ex, r.Height);

            // handles
            DrawHandle(g, sx, r, true);
            DrawHandle(g, ex, r, false);

            // playhead
            if (positionMs >= 0 && durationMs > 0)
            {
                int px = MsToX(Math.Max(0, Math.Min(durationMs, positionMs)));
                using (var p = new Pen(Color.FromArgb(255, 220, 120), 2))
                    g.DrawLine(p, px, r.Top - 2, px, r.Bottom + 2);
            }

            // labels
            string left = FormatMs(trimStartMs);
            string right = trimEndMs > 0 ? "-" + FormatMs(trimEndMs) : "0:00";
            string total = FormatMs(durationMs);
            using (var b = new SolidBrush(Color.FromArgb(185, 183, 210)))
            {
                g.DrawString("Inicio: " + left, Font, b, 8, 2);
                var sz = g.MeasureString("Final: " + right, Font);
                g.DrawString("Final: " + right, Font, b, Width - sz.Width - 8, 2);
                var st = g.MeasureString(total, Font);
                g.DrawString(total, Font, b, (Width - st.Width) / 2, Height - 20);
            }
        }

        private void DrawHandle(Graphics g, int x, Rectangle r, bool start)
        {
            int boxW = 10;
            // start handle sits to the LEFT of the cut (inside trimmed area); end handle to the RIGHT
            int bx = start ? x - boxW : x;
            var handle = new Rectangle(bx, r.Top - 2, boxW, r.Height + 4);
            using (var b = new SolidBrush(Color.FromArgb(240, 200, 120)))
                g.FillRectangle(b, handle);
            using (var p = new Pen(Color.FromArgb(40, 30, 10)))
            {
                g.DrawRectangle(p, handle);
                int mid = bx + boxW / 2;
                g.DrawLine(p, mid - 1, r.Top + r.Height / 2 - 6, mid - 1, r.Top + r.Height / 2 + 6);
                g.DrawLine(p, mid + 2, r.Top + r.Height / 2 - 6, mid + 2, r.Top + r.Height / 2 + 6);
            }
            using (var p = new Pen(Color.FromArgb(240, 200, 120), 2))
                g.DrawLine(p, x, r.Top, x, r.Bottom);
        }

        private static string FormatMs(int ms)
        {
            if (ms < 0) ms = 0;
            var ts = TimeSpan.FromMilliseconds(ms);
            if (ts.TotalHours >= 1) return ts.ToString(@"h\:mm\:ss");
            return ts.ToString(@"m\:ss");
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            var r = WaveRect;
            int sx = MsToX(trimStartMs);
            int ex = trimEndMs > 0 ? MsToX(durationMs - trimEndMs) : r.Right;
            if (Math.Abs(e.X - sx) <= 8) drag = 1;
            else if (Math.Abs(e.X - ex) <= 8) drag = 2;
            else { drag = 3; SeekTo(e.X); }
            Capture = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            var r = WaveRect;
            int sx = MsToX(trimStartMs);
            int ex = trimEndMs > 0 ? MsToX(durationMs - trimEndMs) : r.Right;
            if (drag == 0)
            {
                Cursor = (Math.Abs(e.X - sx) <= 8 || Math.Abs(e.X - ex) <= 8) ? Cursors.SizeWE : Cursors.Hand;
                return;
            }
            int ms = XToMs(e.X);
            if (drag == 1)
            {
                int maxStart = (trimEndMs > 0 ? durationMs - trimEndMs : durationMs) - 50;
                trimStartMs = Math.Max(0, Math.Min(ms, Math.Max(0, maxStart)));
                if (TrimChanged != null) TrimChanged(this, EventArgs.Empty);
                Invalidate();
            }
            else if (drag == 2)
            {
                int endFromLeft = Math.Max(trimStartMs + 50, Math.Min(durationMs, ms));
                trimEndMs = Math.Max(0, durationMs - endFromLeft);
                if (TrimChanged != null) TrimChanged(this, EventArgs.Empty);
                Invalidate();
            }
            else if (drag == 3)
            {
                SeekTo(e.X);
            }
        }

        private void SeekTo(int x)
        {
            int ms = XToMs(x);
            positionMs = ms;
            if (SeekRequested != null) SeekRequested(ms);
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            drag = 0;
            Capture = false;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) anim.Dispose();
            base.Dispose(disposing);
        }
    }
}



