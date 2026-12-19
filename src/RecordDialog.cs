using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using NAudio.Wave;

namespace MadiSoundboard
{
    internal sealed class InstantAudioState { public int DurationMs; public float[] Peaks; }
    internal sealed class RecordDialog : Form
    {
        private readonly string outputPath;
        private WasapiLoopbackCapture capture;
        private WaveFileWriter writer;
        private readonly Label status = new Label();
        private readonly TrimWaveControl waveform = new TrimWaveControl();
        private readonly Button record, stop, save;
        public Func<string> LastMinute;
        public Func<InstantAudioState> InstantState;
        private readonly Timer displayTimer = new Timer { Interval = 100 };
        private readonly System.Collections.Generic.List<float> livePeaks = new System.Collections.Generic.List<float>();
        private readonly object peakGate = new object();
        private readonly object captureGate = new object();
        private bool hasTake;
        private readonly Label time = new Label();
        private WaveOutEvent playback;
        private AudioFileReader playbackFile;
        private DateTime started;
        public string ResultPath { get; private set; }
        private bool capturing;

        public RecordDialog(string path)
        {
            outputPath = path;
            Text = "Grabar audio del PC";
            ClientSize = new Size(540, 350);
            MinimumSize = new Size(556, 389);
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Color.FromArgb(25, 25, 38);
            ForeColor = Color.White;
            Font = new Font("Segoe UI", 10);
            status.SetBounds(20, 18, 490, 28);
            status.Text = "Pulsa Grabar para capturar todo el audio que se oye en el PC.";
            Controls.Add(status);
            time.SetBounds(20, 48, 500, 29);
            time.TextAlign = ContentAlignment.MiddleCenter;
            time.Font = new Font("Segoe UI", 14, FontStyle.Bold);
            time.Text = "00:00";
            Controls.Add(time);
            waveform.SetBounds(20, 80, 500, 118);
            waveform.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            Controls.Add(waveform);
            record = Button("● Grabar", 20, 268, StartCapture, true);
            stop = Button("■ Detener", 160, 268, StopCapture, false);
            save = Button("Editar grabación", 360, 268, SaveRecording, true);
            var play = Button("▶ Reproducir", 160, 308, PlayRecording, false);
            var restart = Button("|◀ Inicio", 20, 308, () => { StopPlayback(); waveform.PositionMs = 0; }, false);
            var recent = Button("Recuperar últimos 60 segundos", 20, 230, UseLastMinute, true);
            recent.Width = 265;
            displayTimer.Tick += (sender, args) => UpdateDisplay();
            displayTimer.Start();
            record.Enabled = true; stop.Enabled = false; save.Enabled = false;
            FormClosing += (sender, args) => Release();
        }

        private void UseLastMinute()
        {
            try
            {
                ResultPath = LastMinute == null ? null : LastMinute();
                if (ResultPath == null) return;
                DialogResult = DialogResult.OK;
                Close();
            }
            catch (Exception error) { status.Text = error.Message; }
        }

        private void UpdateDisplay()
        {
            if (capturing)
            {
                int ms = (int)(DateTime.UtcNow - started).TotalMilliseconds;
                time.Text = TimeSpan.FromMilliseconds(ms).ToString(@"mm\:ss");
                float[] values;
                lock (peakGate) values = livePeaks.ToArray();
                waveform.SetLivePeaks(values, ms);
            }
            else if (playback != null && playback.PlaybackState == PlaybackState.Playing)
                waveform.PositionMs = (int)playbackFile.CurrentTime.TotalMilliseconds;
            else if (!hasTake)
            {
                var state = InstantState == null ? null : InstantState();
                if (state != null && state.DurationMs > 0)
                {
                    waveform.SetLivePeaks(state.Peaks, state.DurationMs);
                    time.Text = TimeSpan.FromMilliseconds(state.DurationMs).ToString(@"mm\:ss");
                }
            }
        }

        private void PlayRecording()
        {
            try
            {
                if (capturing) return;
                StopPlayback();
                if (!File.Exists(outputPath)) return;
                playbackFile = new AudioFileReader(outputPath);
                playback = new WaveOutEvent();
                playback.Init(playbackFile);
                playback.Play();
                status.Text = "Reproduciendo. Pulsa Detener para parar.";
            }
            catch (Exception error) { status.Text = error.Message; StopPlayback(); }
        }

        private void StopPlayback()
        {
            if (playback != null) { playback.Stop(); playback.Dispose(); playback = null; }
            if (playbackFile != null) { playbackFile.Dispose(); playbackFile = null; }
        }

        private Button Button(string text, int x, int y, Action action, bool primary)
        {
            var button = new Button { Text = text, Bounds = new Rectangle(x, y, 135, 36), FlatStyle = FlatStyle.Flat,
                BackColor = primary ? Color.FromArgb(85, 67, 196) : Color.FromArgb(39, 42, 59), ForeColor = ForeColor };
            button.FlatAppearance.BorderSize = 0;
            button.Click += (sender, args) => action();
            Controls.Add(button);
            return button;
        }

        private void StartCapture()
        {
            try
            {
                if (File.Exists(outputPath)) File.Delete(outputPath);
                capture = new WasapiLoopbackCapture();
                var input = capture;
                lock (peakGate) livePeaks.Clear();
                hasTake = false;
                writer = new WaveFileWriter(outputPath, input.WaveFormat);
                input.DataAvailable += (sender, args) =>
                {
                    lock (captureGate) if (writer != null) writer.Write(args.Buffer, 0, args.BytesRecorded);
                    float peak = 0;
                    if (input.WaveFormat.BitsPerSample == 32)
                        for (int i = 0; i + 4 <= args.BytesRecorded; i += 64)
                            peak = Math.Max(peak, Math.Abs(BitConverter.ToSingle(args.Buffer, i)));
                    lock (peakGate) livePeaks.Add(Math.Min(1f, peak));
                };
                input.RecordingStopped += (sender, args) =>
                {
                    lock (captureGate) if (writer != null) { writer.Dispose(); writer = null; }
                    if (args.Exception != null && !IsDisposed) BeginInvoke((Action)(() => status.Text = args.Exception.Message));
                };
                capture.StartRecording();
                capturing = true;
                started = DateTime.UtcNow;
                record.Enabled = false; stop.Enabled = true; status.Text = "Grabando el audio del PC…";
            }
            catch (Exception error) { Release(); status.Text = "No se pudo iniciar: " + error.Message; }
        }

        private void StopCapture()
        {
            if (!capturing) { StopPlayback(); return; }
            if (capture != null)
            {
                try { capture.StopRecording(); } catch { }
                capture.Dispose(); capture = null;
            }
            lock (captureGate) if (writer != null) { writer.Dispose(); writer = null; }
            capturing = false;
            time.Text = TimeSpan.FromMilliseconds((DateTime.UtcNow - started).TotalMilliseconds).ToString(@"mm\:ss");
            bool exists = File.Exists(outputPath) && new FileInfo(outputPath).Length > 44;
            hasTake = exists;
            record.Enabled = true; stop.Enabled = false; save.Enabled = exists;
            if (exists)
            {
                waveform.LoadAudio(outputPath);
                status.Text = "Grabación lista. Ajusta los bordes para recortar y pulsa Editar grabación.";
            }
        }

        private void SaveRecording()
        {
            if (capturing) StopCapture();
            try
            {
                string final = outputPath + ".trim.wav";
                using (var reader = new AudioFileReader(outputPath))
                using (var writer = new WaveFileWriter(final, reader.WaveFormat))
                {
                    int channels = reader.WaveFormat.Channels;
                    long start = (long)waveform.TrimStartMs * reader.WaveFormat.SampleRate / 1000 * channels;
                    long end = waveform.TrimEndMs > 0
                        ? (long)(waveform.DurationMs - waveform.TrimEndMs) * reader.WaveFormat.SampleRate / 1000 * channels
                        : long.MaxValue;
                    reader.Position = start * sizeof(float);
                    var buffer = new float[8192];
                    long written = 0;
                    int read;
                    while (written < end - start && (read = reader.Read(buffer, 0, (int)Math.Min(buffer.Length, end - start - written))) > 0)
                    {
                        writer.WriteSamples(buffer, 0, read);
                        written += read;
                    }
                }
                File.Delete(outputPath); File.Move(final, outputPath);
                ResultPath = outputPath;
            }
            catch (Exception error) { status.Text = "No se pudo preparar el recorte: " + error.Message; return; }
            DialogResult = DialogResult.OK;
            Close();
        }

        private void Release()
        {
            displayTimer.Stop(); displayTimer.Dispose(); StopPlayback();
            if (capture != null) { try { capture.StopRecording(); } catch { } capture.Dispose(); capture = null; }
            lock (captureGate) if (writer != null) { writer.Dispose(); writer = null; }
            if (DialogResult != DialogResult.OK) { try { File.Delete(outputPath); } catch { } }
        }
    }
}
