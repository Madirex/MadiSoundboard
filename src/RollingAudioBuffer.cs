using System;
using System.IO;
using System.Collections.Generic;
using NAudio.Wave;

namespace MadiSoundboard
{
    internal sealed class RollingAudioBuffer : IDisposable
    {
        private readonly object gate = new object();
        private WasapiLoopbackCapture capture;
        private byte[] ring;
        private int write;
        private int length;
        private readonly int seconds;
        private WaveFormat format;
        private readonly Queue<float> peaks = new Queue<float>();
        public float[] Peaks { get { lock (gate) return peaks.ToArray(); } }
        public event Action<Exception> Failed;
        public bool Running { get { return capture != null; } }
        public int DurationMs { get { lock (gate) return format == null ? 0 : (int)(1000L * length / format.AverageBytesPerSecond); } }

        public RollingAudioBuffer(int seconds) { this.seconds = seconds; }

        public void Start()
        {
            if (capture != null) return;
            var input = new WasapiLoopbackCapture();
            format = input.WaveFormat;
            int capacity = format.AverageBytesPerSecond * seconds;
            capacity -= capacity % format.BlockAlign;
            ring = new byte[capacity];
            write = length = 0;
            input.DataAvailable += (sender, args) => Add(args.Buffer, args.BytesRecorded);
            input.RecordingStopped += (sender, args) => { if (args.Exception != null && Failed != null) Failed(args.Exception); };
            capture = input;
            try { input.StartRecording(); }
            catch { capture = null; input.Dispose(); throw; }
        }

        private void Add(byte[] data, int bytes)
        {
            lock (gate)
            {
                if (ring == null) return;
                if (bytes >= ring.Length) { data = CopyTail(data, bytes, ring.Length); bytes = ring.Length; }
                int first = Math.Min(bytes, ring.Length - write);
                Buffer.BlockCopy(data, 0, ring, write, first);
                if (bytes > first) Buffer.BlockCopy(data, first, ring, 0, bytes - first);
                write = (write + bytes) % ring.Length;
                length = Math.Min(ring.Length, length + bytes);
                float peak = 0;
                if (format.BitsPerSample == 32)
                    for (int i = 0; i + 4 <= bytes; i += 64)
                        peak = Math.Max(peak, Math.Abs(BitConverter.ToSingle(data, i)));
                peaks.Enqueue(Math.Min(1f, peak));
                while (peaks.Count > seconds * 10) peaks.Dequeue();
            }
        }

        private static byte[] CopyTail(byte[] source, int length, int take)
        {
            var tail = new byte[take];
            Buffer.BlockCopy(source, length - take, tail, 0, take);
            return tail;
        }

        public void Save(string path)
        {
            byte[] data;
            WaveFormat wave;
            lock (gate)
            {
                if (ring == null || length == 0) throw new InvalidOperationException("Todavía no hay audio capturado.");
                wave = format;
                data = new byte[length];
                int start = (write - length + ring.Length) % ring.Length;
                int first = Math.Min(length, ring.Length - start);
                Buffer.BlockCopy(ring, start, data, 0, first);
                if (length > first) Buffer.BlockCopy(ring, 0, data, first, length - first);
            }
            using (var writer = new WaveFileWriter(path, wave)) writer.Write(data, 0, data.Length);
        }

        public void Stop()
        {
            var input = capture; capture = null;
            if (input != null) { try { input.StopRecording(); } catch { } input.Dispose(); }
        }

        public void Dispose()
        {
            Stop();
            lock (gate) { ring = null; length = 0; peaks.Clear(); }
        }
    }
}
