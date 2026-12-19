using System;
using NAudio.Wave;

namespace MadiSoundboard
{
    internal sealed class NoiseGate : ISampleProvider
    {
        private readonly ISampleProvider source;
        private volatile bool enabled;
        private volatile float threshold;
        private float gain = 1f;
        private int hold;

        public WaveFormat WaveFormat { get { return source.WaveFormat; } }

        public NoiseGate(ISampleProvider source, bool enabled, int thresholdDb)
        {
            this.source = source;
            Configure(enabled, thresholdDb);
        }

        public void Configure(bool active, int thresholdDb)
        {
            threshold = (float)Math.Pow(10, Math.Max(-60, Math.Min(0, thresholdDb)) / 20d);
            enabled = active;
        }

        public int Read(float[] buffer, int offset, int count)
        {
            int read = source.Read(buffer, offset, count);
            if (!enabled)
            {
                gain = 1f;
                hold = 0;
                return read;
            }
            int sampleRate = WaveFormat.SampleRate;
            float attack = 1f / Math.Max(1, sampleRate / 200);  // 5 ms
            float release = 1f / Math.Max(1, sampleRate / 10);  // 100 ms
            for (int i = offset; i < offset + read; i++)
            {
                if (Math.Abs(buffer[i]) >= threshold) hold = sampleRate / 10;
                else if (hold > 0) hold--;
                float target = hold > 0 ? 1f : 0f;
                gain += (target - gain) * (target > gain ? attack : release);
                buffer[i] *= gain;
            }
            return read;
        }
    }
}
