using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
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
        public Action<string> Save;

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
            save = AddButton("Guardar", 164, 261, 145, 39, SaveRecording, true);
            play.Enabled = restart.Enabled = stop.Enabled = save.Enabled = false;
            timer.Tick += (sender, args) => UpdateDisplay();
            timer.Start();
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
                time.Text = TimeSpan.FromMilliseconds(elapsed).ToString(@"mm\:ss");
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
                Save(path);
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
                try { File.Delete(path); File.Delete(path + ".trim.wav"); } catch { }
            }
            base.Dispose(disposing);
        }
    }
}
