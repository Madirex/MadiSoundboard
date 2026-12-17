using System;
using System.Collections.Generic;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace MadiSoundboard
{
    internal sealed class AudioEngine : IDisposable
    {
        private readonly AudioMix monitor = new AudioMix();
        private readonly AudioMix broadcast = new AudioMix();
        private readonly MMDeviceEnumerator devices = new MMDeviceEnumerator();
        private WasapiOut headphones;
        private WasapiOut virtualOutput;
        private WasapiCapture capture;
        private NoiseReduction noiseReduction;
        private MMDevice headphonesDevice, outputDevice, microphoneDevice;

        public event Action<Exception> Failed;
        public bool SendsToDiscord { get { return virtualOutput != null; } }

        public void Start(string headphonesId, string outputId, string micId, int noiseStrength = 2)
        {
            if (string.IsNullOrEmpty(headphonesId))
                throw new InvalidOperationException("Selecciona tus auriculares.");
            if (headphonesId == outputId)
                throw new InvalidOperationException("Selecciona dispositivos distintos para los auriculares y Discord.");

            headphonesDevice = devices.GetDevice(headphonesId);
            headphones = OpenOutput(headphonesDevice, monitor);
            if (string.IsNullOrEmpty(outputId))
            {
                headphones.Play();
                return;
            }

            if (string.IsNullOrEmpty(micId))
                throw new InvalidOperationException("Selecciona tu micrófono físico.");
            outputDevice = devices.GetDevice(outputId);
            virtualOutput = OpenOutput(outputDevice, broadcast);
            microphoneDevice = devices.GetDevice(micId);
            capture = new WasapiCapture(microphoneDevice, true, 30);
            var input = new MicrophoneBuffer(capture.WaveFormat);
            var voice = input.ToSampleProvider();
            if (voice.WaveFormat.Channels != 1)
                voice = new DownmixMicrophone(voice);
            if (voice.WaveFormat.SampleRate != AudioMix.SampleRate)
                voice = new WdlResamplingSampleProvider(voice, AudioMix.SampleRate);
            noiseReduction = new NoiseReduction(voice, noiseStrength);
            broadcast.Voice = new MonoToStereoSampleProvider(noiseReduction);
            capture.DataAvailable += (sender, args) => input.AddSamples(args.Buffer, args.BytesRecorded);
            capture.RecordingStopped += (sender, args) => Report(args.Exception);
            capture.StartRecording();
            virtualOutput.Play();
            headphones.Play();
        }

        public void SetLevels(int sounds, int voice, bool muted)
        {
            monitor.SoundsLevel = broadcast.SoundsLevel = sounds / 100f;
            broadcast.VoiceLevel = muted ? 0f : voice / 100f;
        }

        public void SetNoiseReduction(int strength)
        {
            if (noiseReduction != null)
                noiseReduction.Strength = strength;
        }

        public void Play(string path, int volume)
        {
            var local = new PlayingClip(path, volume);
            PlayingClip remote = null;
            try
            {
                if (SendsToDiscord)
                    remote = new PlayingClip(path, volume);
            }
            catch
            {
                local.Dispose();
                throw;
            }
            if (remote != null)
                broadcast.Add(remote);
            monitor.Add(local);
        }

        public static void ValidateClip(string path)
        {
            using (var clip = new PlayingClip(path, 100))
            {
                var sample = new float[1024];
                if (clip.Read(sample, sample.Length) == 0)
                    throw new InvalidOperationException("El archivo no contiene audio reproducible.");
            }
        }

        public void StopClips()
        {
            monitor.Clear();
            broadcast.Clear();
        }

        private WasapiOut OpenOutput(MMDevice device, AudioMix source)
        {
            var output = new WasapiOut(device, AudioClientShareMode.Shared, true, 40);
            try
            {
                output.Init(source.ToWaveProvider());
                output.PlaybackStopped += (sender, args) => Report(args.Exception);
                return output;
            }
            catch
            {
                output.Dispose();
                throw;
            }
        }

        private void Report(Exception error)
        {
            var handler = Failed;
            if (error != null && handler != null)
                handler(error);
        }

        public void Dispose()
        {
            if (headphones != null) headphones.Dispose();
            if (virtualOutput != null) virtualOutput.Dispose();
            if (capture != null) capture.Dispose();
            if (noiseReduction != null) noiseReduction.Dispose();
            StopClips();
            if (headphonesDevice != null) headphonesDevice.Dispose();
            if (outputDevice != null) outputDevice.Dispose();
            if (microphoneDevice != null) microphoneDevice.Dispose();
            devices.Dispose();
        }
    }

    internal sealed class PlayingClip : IDisposable
    {
        private readonly AudioFileReader reader;
        private readonly ISampleProvider source;
        public readonly float Level;

        public PlayingClip(string path, int volume)
        {
            reader = new AudioFileReader(path);
            try
            {
                source = AudioMix.ConvertClip(reader);
                Level = volume / 100f;
            }
            catch
            {
                reader.Dispose();
                throw;
            }
        }

        public int Read(float[] buffer, int count) { return source.Read(buffer, 0, count); }
        public void Dispose() { reader.Dispose(); }
    }

    internal sealed class AudioMix : ISampleProvider
    {
        public const int SampleRate = 48000;
        private readonly List<PlayingClip> clips = new List<PlayingClip>();
        private readonly object gate = new object();
        private float[] scratch = new float[0];
        public ISampleProvider Voice;
        public volatile float VoiceLevel = 1f;
        public volatile float SoundsLevel = 0.75f;
        public WaveFormat WaveFormat { get; private set; }

        public AudioMix()
        {
            WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(SampleRate, 2);
        }

        public static ISampleProvider ConvertClip(ISampleProvider source)
        {
            if (source.WaveFormat.Channels > 2)
                throw new NotSupportedException("Importa el sonido en mono o estéreo.");
            if (source.WaveFormat.SampleRate != SampleRate)
                source = new WdlResamplingSampleProvider(source, SampleRate);
            if (source.WaveFormat.Channels == 1)
                source = new MonoToStereoSampleProvider(source);
            return source;
        }

        public void Add(PlayingClip clip)
        {
            lock (gate)
            {
                if (clips.Count >= 16)
                {
                    clips[0].Dispose();
                    clips.RemoveAt(0);
                }
                clips.Add(clip);
            }
        }

        public void Clear()
        {
            lock (gate)
            {
                foreach (var clip in clips)
                    clip.Dispose();
                clips.Clear();
            }
        }

        public int Read(float[] buffer, int offset, int count)
        {
            Array.Clear(buffer, offset, count);
            if (scratch.Length < count)
                scratch = new float[count];

            if (Voice != null)
            {
                int read = Voice.Read(scratch, 0, count);
                float level = VoiceLevel;
                for (int i = 0; i < read; i++)
                    buffer[offset + i] = scratch[i] * level;
            }

            float sounds = SoundsLevel;
            lock (gate)
            {
                for (int index = clips.Count - 1; index >= 0; index--)
                {
                    var clip = clips[index];
                    float level = clip.Level * sounds;
                    int read = clip.Read(scratch, count);
                    for (int i = 0; i < read; i++)
                        buffer[offset + i] += scratch[i] * level;
                    if (read < count)
                    {
                        clip.Dispose();
                        clips.RemoveAt(index);
                    }
                }
            }

            for (int i = offset; i < offset + count; i++)
                buffer[i] = Math.Max(-1f, Math.Min(1f, buffer[i]));
            return count;
        }
    }

    internal sealed class MicrophoneBuffer : IWaveProvider
    {
        private readonly BufferedWaveProvider buffer;
        private readonly byte[] discard;
        private readonly int target;
        private readonly object gate = new object();
        private bool primed;

        public MicrophoneBuffer(WaveFormat format)
        {
            buffer = new BufferedWaveProvider(format)
            {
                BufferDuration = TimeSpan.FromMilliseconds(240),
                DiscardOnBufferOverflow = true
            };
            target = format.SampleRate * 35 / 1000 * format.BlockAlign;
            discard = new byte[buffer.BufferLength];
        }

        public WaveFormat WaveFormat { get { return buffer.WaveFormat; } }

        public void AddSamples(byte[] data, int bytes)
        {
            lock (gate)
            {
                // Keep latency bounded when the capture and render clocks drift.
                if (buffer.BufferedBytes + bytes > 3 * target && buffer.BufferedBytes > target)
                    buffer.Read(discard, 0, buffer.BufferedBytes - target);
                buffer.AddSamples(data, 0, bytes);
            }
        }

        public int Read(byte[] data, int offset, int count)
        {
            lock (gate)
            {
                if (!primed && buffer.BufferedBytes < target)
                {
                    Array.Clear(data, offset, count);
                    return count;
                }
                primed = buffer.BufferedBytes >= count;
                return buffer.Read(data, offset, count);
            }
        }
    }

    internal sealed class DownmixMicrophone : ISampleProvider
    {
        private readonly ISampleProvider source;
        private float[] samples = new float[0];
        public WaveFormat WaveFormat { get; private set; }

        public DownmixMicrophone(ISampleProvider source)
        {
            this.source = source;
            WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(source.WaveFormat.SampleRate, 1);
        }

        public int Read(float[] buffer, int offset, int count)
        {
            int channels = source.WaveFormat.Channels;
            int needed = count * channels;
            if (samples.Length < needed)
                samples = new float[needed];
            int frames = source.Read(samples, 0, needed) / channels;
            for (int frame = 0; frame < frames; frame++)
            {
                float sum = 0;
                for (int channel = 0; channel < channels; channel++)
                    sum += samples[frame * channels + channel];
                buffer[offset + frame] = sum / channels;
            }
            return frames;
        }
    }
}
