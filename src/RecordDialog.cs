using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using NAudio.Wave;

namespace MadiSoundboard
{
    internal sealed class RecordDialog : Form
    {
        private readonly string outputPath;
        private WasapiLoopbackCapture capture;
        private WaveFileWriter writer;
        private readonly Label status = new Label();
        private readonly TrimWaveControl waveform = new TrimWaveControl();
        private readonly Button record, stop, save;
        public Func<string> LastMinute;
        public string ResultPath { get; private set; }
        private bool capturing;

        public RecordDialog(string path)
        {
            outputPath = path;
            Text = "Grabar audio del PC";
            ClientSize = new Size(540, 306);
            MinimumSize = new Size(556, 345);
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Color.FromArgb(25, 25, 38);
            ForeColor = Color.White;
            Font = new Font("Segoe UI", 10);
            status.SetBounds(20, 18, 490, 28);
            status.Text = "Pulsa Grabar para capturar todo el audio que se oye en el PC.";
            Controls.Add(status);
            waveform.SetBounds(20, 54, 500, 118);
            waveform.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            Controls.Add(waveform);
            record = Button("● Grabar", 20, 245, StartCapture, true);
            stop = Button("■ Detener", 155, 245, StopCapture, false);
            save = Button("Editar grabación", 360, 245, SaveRecording, true);
            var recent = Button("Usar últimos 60 s", 20, 214, UseLastMinute, false);
            recent.Width = 210;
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
                writer = new WaveFileWriter(outputPath, capture.WaveFormat);
                capture.DataAvailable += (sender, args) => { if (writer != null) writer.Write(args.Buffer, 0, args.BytesRecorded); };
                capture.RecordingStopped += (sender, args) =>
                {
                    if (writer != null) { writer.Dispose(); writer = null; }
                    if (args.Exception != null && !IsDisposed) BeginInvoke((Action)(() => status.Text = args.Exception.Message));
                };
                capture.StartRecording();
                capturing = true;
                record.Enabled = false; stop.Enabled = true; status.Text = "Grabando el audio del PC…";
            }
            catch (Exception error) { Release(); status.Text = "No se pudo iniciar: " + error.Message; }
        }

        private void StopCapture()
        {
            if (capture != null)
            {
                try { capture.StopRecording(); } catch { }
                capture.Dispose(); capture = null;
            }
            if (writer != null) { writer.Dispose(); writer = null; }
            capturing = false;
            bool exists = File.Exists(outputPath) && new FileInfo(outputPath).Length > 44;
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
            if (capture != null) { try { capture.StopRecording(); } catch { } capture.Dispose(); capture = null; }
            if (writer != null) { writer.Dispose(); writer = null; }
            if (DialogResult != DialogResult.OK) { try { File.Delete(outputPath); } catch { } }
        }
    }
}
