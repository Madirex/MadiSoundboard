using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using NAudio.Wave;

namespace MadiSoundboard
{
    internal sealed class RecordPanel : UserControl
    {
        private readonly string path;
        private readonly Label status = new Label();
        private readonly Label time = new Label();
        private readonly Button thirtySeconds;
        private readonly TrimWaveControl waveform = new TrimWaveControl();
        private readonly Button record, stop, play, restart, save;
        private readonly TextBox name = new TextBox();
        private readonly PictureBox coverPreview = new PictureBox();
        private readonly DarkScrollBar panelScroll = new DarkScrollBar();
        private readonly Dictionary<Control, int> originalTop = new Dictionary<Control, int>();
        private int scrollOffset;
        private byte[] cover;
        private readonly Timer timer = new Timer { Interval = 100 };
        private readonly List<float> livePeaks = new List<float>();
        private readonly object gate = new object();
        private WasapiLoopbackCapture capture;
        private WaveFileWriter writer;
        private RollingAudioBuffer rolling;
        private WaveOutEvent playback;
        private AudioFileReader playbackFile;
        private DateTime started;
        private bool capturing;
        private bool limitedCapture;
        private bool hasTake;
        private bool disposing;
        public Action Dismiss;
        public Action<string, string, byte[]> Save;

        public RecordPanel(string path)
        {
            this.path = path;
            Size = new Size(326, 425);
            MinimumSize = new Size(326, 0);
            BackColor = Color.FromArgb(26, 26, 39);
            ForeColor = Color.FromArgb(246, 245, 255);
            Font = new Font("Segoe UI", 10);
            status.SetBounds(16, 13, 242, 25);
            status.ForeColor = Color.FromArgb(123, 227, 188);
            status.Text = "Grabar audio del PC";
            Controls.Add(status);
            AddButton("✕", 274, 7, 34, 30, () => { if (Dismiss != null) Dismiss(); }, false);

            thirtySeconds = AddButton("● Grabar últimos 30 segundos", 16, 42, 293, 30, () => Start(true), false);
            var hint = new Label { Text = "Descarta el audio anterior en tiempo real.", Bounds = new Rectangle(16, 76, 293, 19), ForeColor = Color.FromArgb(178, 181, 202), Font = new Font("Segoe UI", 8.5f) };
            Controls.Add(hint);
            time.SetBounds(16, 94, 293, 27);
            time.Text = "00:00";
            time.TextAlign = ContentAlignment.MiddleCenter;
            time.Font = new Font("Segoe UI", 15, FontStyle.Bold);
            Controls.Add(time);
            waveform.SetBounds(16, 124, 293, 84);
            waveform.SeekRequested += ms => { if (playbackFile != null) playbackFile.CurrentTime = TimeSpan.FromMilliseconds(ms); };
            Controls.Add(waveform);
            restart = AddButton("|◀ Inicio", 16, 217, 87, 36, Restart, false);
            play = AddButton("▶ Reproducir", 110, 217, 99, 36, Play, false);
            stop = AddButton("■ Detener", 216, 217, 93, 36, Stop, false);
            record = AddButton("● Grabar", 16, 261, 138, 39, () => Start(false), true);
            Controls.Add(new Label { Text = "Nombre del sonido", Bounds = new Rectangle(16, 313, 293, 22), ForeColor = ForeColor });
            name.Text = "Grabación " + DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss");
            name.MaxLength = 160;
            name.AccessibleName = "Nombre de la grabación";
            Controls.Add(new Field(name, 16, 339, 293));
            coverPreview.SetBounds(16, 388, 76, 76);
            coverPreview.BackColor = Color.FromArgb(43, 42, 62);
            coverPreview.SizeMode = PictureBoxSizeMode.Zoom;
            coverPreview.Cursor = Cursors.Hand;
            coverPreview.Click += (sender, args) => ChooseCover();
            Controls.Add(coverPreview);
            AddButton("Miniatura", 102, 396, 99, 34, ChooseCover, false);
            AddButton("Quitar", 210, 396, 99, 34, () => { cover = null; ShowCover(); }, false);
            save = AddButton("Guardar sonido", 16, 479, 293, 39, SaveRecording, true);
            play.Enabled = restart.Enabled = stop.Enabled = save.Enabled = false;
            foreach (Control control in Controls.Cast<Control>().ToArray()) originalTop[control] = control.Top;
            panelScroll.SetBounds(Width - 11, 0, 10, Height);
            panelScroll.Anchor = AnchorStyles.Top | AnchorStyles.Right | AnchorStyles.Bottom;
            panelScroll.Scrolled = SetPanelScroll;
            Controls.Add(panelScroll);
            MouseWheel += PanelMouseWheel;
            foreach (Control control in Controls.Cast<Control>().ToArray()) BindWheel(control);
            Resize += (sender, args) => LayoutPanelScroll();
            LayoutPanelScroll();
            timer.Tick += (sender, args) => UpdateDisplay();
            timer.Start();
        }

        private void BindWheel(Control control)
        {
            control.MouseWheel += PanelMouseWheel;
            foreach (Control child in control.Controls) BindWheel(child);
        }

        private void LayoutPanelScroll()
        {
            if (originalTop.Count == 0) return;
            int bottom = originalTop.Max(item => item.Value + item.Key.Height);
            panelScroll.Maximum = Math.Max(0, bottom + 32 - ClientSize.Height);
            panelScroll.Visible = panelScroll.Maximum > 0;
            SetPanelScroll(scrollOffset);
        }

        private void SetPanelScroll(int value)
        {
            scrollOffset = Math.Max(0, Math.Min(panelScroll.Maximum, value));
            foreach (var item in originalTop) item.Key.Top = item.Value - scrollOffset;
            panelScroll.Value = scrollOffset;
        }

        private void PanelMouseWheel(object sender, MouseEventArgs args)
        {
            if (panelScroll.Maximum == 0 || args.Delta == 0) return;
            var handled = args as HandledMouseEventArgs;
            if (handled != null) handled.Handled = true;
            SetPanelScroll(scrollOffset - Math.Sign(args.Delta) * 86);
        }

        private void ChooseCover()
        {
            using (var dialog = new OpenFileDialog { Filter = "Miniatura|*.png;*.jpg;*.jpeg;*.bmp;*.gif" })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                try { cover = Library.ImageBytes(dialog.FileName); ShowCover(); }
                catch (Exception error) { status.Text = "Imagen no válida: " + error.Message; }
            }
        }

        private void ShowCover()
        {
            if (coverPreview.Image != null) coverPreview.Image.Dispose();
            coverPreview.Image = null;
            if (cover == null) return;
            using (var stream = new MemoryStream(cover))
            using (var image = Image.FromStream(stream)) coverPreview.Image = new Bitmap(image);
        }

        private Button AddButton(string label, int x, int y, int width, int height, Action action, bool primary)
        {
            var button = new Button { Text = label, Bounds = new Rectangle(x, y, width, height), FlatStyle = FlatStyle.Flat,
                BackColor = primary ? Color.FromArgb(85, 67, 196) : Color.FromArgb(39, 42, 59), ForeColor = ForeColor };
            button.FlatAppearance.BorderSize = 0;
            button.Click += (sender, args) => action();
            Controls.Add(button);
            return button;
        }

        private void UpdateDisplay()
        {
            if (capturing)
            {
                int elapsed = (int)(DateTime.UtcNow - started).TotalMilliseconds;
                int ms = limitedCapture && rolling != null ? rolling.DurationMs : elapsed;
                time.Text = TimeSpan.FromMilliseconds(ms).ToString(@"mm\:ss");
                float[] peaks;
                if (limitedCapture && rolling != null) peaks = rolling.Peaks;
                else lock (gate) peaks = livePeaks.ToArray();
                waveform.SetLivePeaks(peaks, ms);
            }
            else if (playbackFile != null && playback != null && playback.PlaybackState == PlaybackState.Playing)
            {
                waveform.PositionMs = (int)playbackFile.CurrentTime.TotalMilliseconds;
                int end = waveform.DurationMs - waveform.TrimEndMs;
                if (waveform.PositionMs >= end) StopPlayback();
            }
            else if (playback != null && playback.PlaybackState == PlaybackState.Stopped) StopPlayback();
        }

        private void Start(bool limited)
        {
            try
            {
                StopPlayback();
                if (File.Exists(path)) File.Delete(path);
                lock (gate) livePeaks.Clear();
                hasTake = false;
                waveform.TrimStartMs = waveform.TrimEndMs = 0;
                if (limited)
                {
                    rolling = new RollingAudioBuffer(30);
                    rolling.Failed += error => { if (!IsDisposed && IsHandleCreated) BeginInvoke((Action)(() => { Stop(); status.Text = error.Message; })); };
                    rolling.Start();
                }
                else
                {
                    capture = new WasapiLoopbackCapture();
                    var input = capture;
                    writer = new WaveFileWriter(path, input.WaveFormat);
                    input.DataAvailable += (sender, args) =>
                    {
                        lock (gate)
                        {
                            if (writer != null) writer.Write(args.Buffer, 0, args.BytesRecorded);
                            float peak = 0;
                            if (input.WaveFormat.BitsPerSample == 32)
                                for (int i = 0; i + 4 <= args.BytesRecorded; i += 64)
                                    peak = Math.Max(peak, Math.Abs(BitConverter.ToSingle(args.Buffer, i)));
                            livePeaks.Add(Math.Min(1f, peak));
                            if (livePeaks.Count > 900) livePeaks.RemoveRange(0, livePeaks.Count - 900);
                        }
                    };
                    input.RecordingStopped += (sender, args) =>
                    {
                        lock (gate) { if (writer != null) { writer.Dispose(); writer = null; } }
                        if (args.Exception != null && !IsDisposed && IsHandleCreated)
                            BeginInvoke((Action)(() => { Stop(); status.Text = args.Exception.Message; }));
                    };
                    input.StartRecording();
                }
                capturing = true;
                limitedCapture = limited;
                started = DateTime.UtcNow;
                record.Enabled = false;
                thirtySeconds.Enabled = false;
                stop.Enabled = true;
                save.Enabled = play.Enabled = restart.Enabled = false;
                status.Text = limited ? "Capturando últimos 30 s…" : "Grabando audio del PC…";
            }
            catch (Exception error) { ReleaseCapture(); status.Text = "No se pudo grabar: " + error.Message; }
        }

        private void Stop()
        {
            if (!capturing) { StopPlayback(); return; }
            try
            {
                if (rolling != null)
                {
                    rolling.Stop();
                    rolling.Save(path);
                    rolling.Dispose(); rolling = null;
                }
                else ReleaseCapture();
                hasTake = File.Exists(path) && new FileInfo(path).Length > 44;
                if (hasTake)
                {
                    waveform.LoadAudio(path);
                    waveform.PositionMs = 0;
                    time.Text = TimeSpan.FromMilliseconds(waveform.DurationMs).ToString(@"mm\:ss");
                    status.Text = "Recorta y guarda la grabación";
                }
                else status.Text = "No se capturó audio. Prueba otra vez.";
            }
            catch (Exception error) { hasTake = false; ReleaseCapture(); status.Text = "No se pudo detener: " + error.Message; }
            finally
            {
                capturing = false;
                record.Enabled = true;
                thirtySeconds.Enabled = true;
                stop.Enabled = false;
                save.Enabled = play.Enabled = restart.Enabled = hasTake;
            }
        }

        private void Restart()
        {
            StopPlayback();
            waveform.PositionMs = waveform.TrimStartMs;
        }

        private void Play()
        {
            if (!hasTake || capturing) return;
            try
            {
                if (playback != null && playback.PlaybackState == PlaybackState.Playing)
                {
                    playback.Pause();
                    play.Text = "▶ Reproducir";
                    return;
                }
                if (playback != null && playback.PlaybackState == PlaybackState.Paused)
                {
                    playback.Play();
                    play.Text = "Ⅱ Pausa";
                    return;
                }
                int from = waveform.PositionMs;
                int end = waveform.DurationMs - waveform.TrimEndMs;
                if (from < waveform.TrimStartMs || from >= end) from = waveform.TrimStartMs;
                StopPlayback();
                playbackFile = new AudioFileReader(path);
                playbackFile.CurrentTime = TimeSpan.FromMilliseconds(from);
                playback = new WaveOutEvent();
                playback.Init(playbackFile);
                playback.Play();
                play.Text = "Ⅱ Pausa";
            }
            catch (Exception error) { StopPlayback(); status.Text = error.Message; }
        }

        private void StopPlayback()
        {
            if (playback != null) { playback.Stop(); playback.Dispose(); playback = null; }
            if (playbackFile != null) { playbackFile.Dispose(); playbackFile = null; }
            if (!IsDisposed) play.Text = "▶ Reproducir";
        }

        private void SaveRecording()
        {
            if (!hasTake || capturing || Save == null) return;
            string title = name.Text.Trim();
            if (title.Length == 0) { status.Text = "Escribe un nombre para el sonido."; return; }
            StopPlayback();
            try
            {
                string final = path + ".trim.wav";
                using (var reader = new AudioFileReader(path))
                using (var output = new WaveFileWriter(final, reader.WaveFormat))
                {
                    int channels = reader.WaveFormat.Channels;
                    long start = (long)waveform.TrimStartMs * reader.WaveFormat.SampleRate / 1000 * channels;
                    long end = (long)(waveform.DurationMs - waveform.TrimEndMs) * reader.WaveFormat.SampleRate / 1000 * channels;
                    if (end <= start) throw new InvalidOperationException("Selecciona un tramo de audio para guardar.");
                    reader.Position = start * sizeof(float);
                    var samples = new float[8192];
                    long written = 0;
                    int read;
                    while (written < end - start && (read = reader.Read(samples, 0, (int)Math.Min(samples.Length, end - start - written))) > 0)
                    { output.WriteSamples(samples, 0, read); written += read; }
                }
                File.Delete(path);
                File.Move(final, path);
                Save(path, title, cover);
            }
            catch (Exception error) { status.Text = "No se pudo guardar: " + error.Message; }
        }

        private void ReleaseCapture()
        {
            var input = capture; capture = null;
            if (input != null) { try { input.StopRecording(); } catch { } input.Dispose(); }
            lock (gate) { if (writer != null) { writer.Dispose(); writer = null; } }
            if (rolling != null) { rolling.Dispose(); rolling = null; }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !this.disposing)
            {
                this.disposing = true;
                timer.Stop(); timer.Dispose();
                StopPlayback(); ReleaseCapture();
                if (coverPreview.Image != null) coverPreview.Image.Dispose();
                try { File.Delete(path); File.Delete(path + ".trim.wav"); } catch { }
            }
            base.Dispose(disposing);
        }
    }
}
