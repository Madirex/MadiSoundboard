using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Linq;
using System.Threading.Tasks;
using System.Collections.Generic;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace MadiSoundboard
{
    internal sealed class Playback
    {
        public readonly Clip Clip;
        public readonly int HeldKey;
        public volatile bool Paused;
        public volatile int DurationMs;
        public volatile int RemainingMs;
        public volatile float Peak;
        public Playback(Clip clip, int heldKey)
        {
            Clip = clip;
            HeldKey = heldKey;
        }
    }

    internal sealed class AudioEngine : IDisposable
    {
        private readonly AudioMix monitor = new AudioMix() { VoiceLevel = 0f };
        private readonly AudioMix broadcast = new AudioMix();
        private readonly MMDeviceEnumerator devices = new MMDeviceEnumerator();
        private WaveOutEvent headphones;
        private WaveOutEvent virtualOutput;
        private WasapiCapture capture;
        private NoiseReduction noiseReduction;
        private NoiseGate noiseGate;
        private bool gateEnabled;
        private int gateThresholdDb = -57;
        private MMDevice microphoneDevice;
        private string micId;
        private int noiseStrength;
        private bool listening;

        public event Action<Exception> Failed;
        public bool HasVirtualMic { get { return virtualOutput != null; } }

        public void Start(string headphonesId, string outputId, string micId, int noiseStrength = 2)
        {
            if (string.IsNullOrEmpty(headphonesId))
                throw new InvalidOperationException("Selecciona tus auriculares.");
            if (headphonesId == outputId)
                throw new InvalidOperationException("Selecciona dispositivos distintos para los auriculares y el micrófono virtual.");

            this.micId = micId;
            this.noiseStrength = noiseStrength;
            headphones = OpenOutput(headphonesId, monitor);
            if (string.IsNullOrEmpty(outputId))
            {
                headphones.Play();
                return;
            }

            virtualOutput = OpenOutput(outputId, broadcast);
            StartMicrophone();
            virtualOutput.Play();
            headphones.Play();
        }

        private void StartMicrophone()
        {
            if (string.IsNullOrEmpty(micId))
                throw new InvalidOperationException("Selecciona tu micrófono físico.");
            microphoneDevice = devices.GetDevice(micId);
            capture = new WasapiCapture(microphoneDevice, true, 30);
            var input = new MicrophoneBuffer(capture.WaveFormat);
            var voice = input.ToSampleProvider();
            if (voice.WaveFormat.Channels != 1)
                voice = new DownmixMicrophone(voice);
            if (voice.WaveFormat.SampleRate != AudioMix.SampleRate)
                voice = new WdlResamplingSampleProvider(voice, AudioMix.SampleRate);
            noiseReduction = new NoiseReduction(voice, noiseStrength);
            noiseGate = new NoiseGate(noiseReduction, gateEnabled, gateThresholdDb);
            var processed = new MonoToStereoSampleProvider(noiseGate);
            if (HasVirtualMic)
            {
                var copy = new BufferedWaveProvider(processed.WaveFormat)
                {
                    BufferDuration = TimeSpan.FromMilliseconds(150),
                    DiscardOnBufferOverflow = true
                };
                broadcast.Voice = processed;
                broadcast.MonitorCopy = copy;
                monitor.Voice = copy.ToSampleProvider();
            }
            else
                monitor.Voice = processed;
            capture.DataAvailable += (sender, args) => input.AddSamples(args.Buffer, args.BytesRecorded);
            capture.RecordingStopped += (sender, args) => Report(args.Exception);
            try
            {
                // WasapiCapture uses the default audio session for this process and endpoint.
                microphoneDevice.AudioSessionManager.AudioSessionControl.DisplayName = "Madi Soundboard";
            }
            catch (Exception error)
            {
                // A missing session name must not prevent microphone capture.
                System.Diagnostics.Debug.WriteLine(error);
            }
            capture.StartRecording();
        }

        public void SetListening(bool enabled)
        {
            if (enabled == listening) return;
            if (!HasVirtualMic)
            {
                if (enabled)
                {
                    try { StartMicrophone(); }
                    catch { StopMicrophone(); throw; }
                }
                else StopMicrophone();
            }
            listening = enabled;
            monitor.VoiceLevel = enabled ? broadcast.VoiceLevel : 0f;
        }

        private void StopMicrophone()
        {
            monitor.Voice = null;
            if (capture != null) capture.Dispose();
            if (noiseReduction != null) noiseReduction.Dispose();
            if (microphoneDevice != null) microphoneDevice.Dispose();
            capture = null;
            noiseReduction = null;
            noiseGate = null;
            microphoneDevice = null;
        }

        public void SetLevels(int monitorSounds, int broadcastSounds, int voice, bool muted)
        {
            monitor.SoundsLevel = AudioMix.SoundGain(monitorSounds);
            broadcast.SoundsLevel = AudioMix.SoundGain(broadcastSounds);
            broadcast.VoiceLevel = muted ? 0f : Math.Max(0, Math.Min(voice, 250)) / 100f;
            monitor.VoiceLevel = listening ? broadcast.VoiceLevel : 0f;
        }

        public void SetNoiseReduction(int strength)
        {
            noiseStrength = strength;
            if (noiseReduction != null)
                noiseReduction.Strength = strength;
        }

        public void SetNoiseGate(bool enabled, int thresholdDb)
        {
            gateEnabled = enabled;
            gateThresholdDb = Math.Max(-60, Math.Min(0, thresholdDb));
            if (noiseGate != null) noiseGate.Configure(gateEnabled, gateThresholdDb);
        }

        private readonly List<Playback> pending = new List<Playback>();
        private Clip cachedItem;
        private PlayingClip cached;

        public Playback Current(Clip clip)
        {
            return pending.LastOrDefault(p => p.Clip == clip) ?? monitor.Current(clip) ?? broadcast.Current(clip);
        }

        public Playback Track(int deltaMs)
        {
            return monitor.Track(deltaMs, broadcast);
        }

        public void Stop(Clip clip)
        {
            pending.RemoveAll(p => p.Clip == clip);
            monitor.Remove(clip, false);
            broadcast.Remove(clip, false);
        }

        private void StopOtherClips(Clip clip)
        {
            pending.RemoveAll(p => p.Clip != clip);
            monitor.Remove(clip, true);
            broadcast.Remove(clip, true);
        }

        public async Task Play(string path, Clip clip, int key)
        {
            var current = Current(clip);
            if (current != null && clip.Mode != PlaybackMode.Overlay)
            {
                if (clip.Mode == PlaybackMode.Pause)
                {
                    if (current.Paused && clip.StopOthers) StopOtherClips(clip);
                    current.Paused = !current.Paused;
                    return;
                }
                Stop(clip);
                if (clip.Mode != PlaybackMode.Restart)
                    return;
            }

            if (clip.StopOthers) StopOtherClips(clip);
            if (pending.Count >= 16) return;
            var playback = new Playback(clip, clip.Mode == PlaybackMode.Hold ? key : 0);
            pending.Add(playback);
            try
            {
                bool dual = HasVirtualMic;
                PlayingClip[] pair;
                bool hasEffects = clip.TrimStartMs > 0 || clip.TrimEndMs > 0 || clip.Pitch != 0 || (clip.Speed != 100 && clip.Speed > 0);
                if (cached != null && clip == cachedItem && !hasEffects)
                {
                    pair = dual ? new[] { cached.Restart(clip), cached.Restart(clip) }
                                : new[] { cached.Restart(clip) };
                }
                else
                    pair = await Task.Run(() => PlayingClip.Prepare(path, clip, dual));

                if (!pending.Contains(playback))
                {
                    foreach (var reader in pair) reader.Dispose();
                    return;
                }
                if (pair[0].IsBuffered && !hasEffects)
                {
                    cached = pair[0].Restart(100);
                    cachedItem = clip;
                }
                else if (hasEffects)
                {
                    cached = null;
                    cachedItem = null;
                }
                if (dual) broadcast.Add(pair[1], playback);
                monitor.Add(pair[0], playback);
            }
            finally
            {
                pending.Remove(playback);
            }
        }

        public static void ValidateClip(string path)
        {
            var dummy = new Clip { Volume = 100, Speed = 100 };
            using (var clip = new PlayingClip(path, dummy))
            {
                var sample = new float[1024];
                if (clip.Read(sample, sample.Length) == 0)
                    throw new InvalidOperationException("El archivo no contiene audio reproducible.");
            }
        }

        public void StopClips()
        {
            pending.Clear();
            monitor.Clear();
            broadcast.Clear();
        }

        [DllImport("winmm.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern uint waveOutMessage(IntPtr device, uint message, StringBuilder value, IntPtr size);

        internal static int OutputIndex(string endpoint)
        {
            const uint QueryFunctionInstanceId = 0x0800 + 17;
            var id = new StringBuilder(1024);
            for (int i = 0; i < WaveOut.DeviceCount; i++)
            {
                id.Clear();
                if (waveOutMessage(new IntPtr(i), QueryFunctionInstanceId, id, new IntPtr(id.Capacity * 2)) == 0
                    && string.Equals(id.ToString(), endpoint, StringComparison.OrdinalIgnoreCase))
                    return i;
            }
            throw new InvalidOperationException("La salida de audio ha cambiado. Actualiza los dispositivos.");
        }

        private WaveOutEvent OpenOutput(string endpoint, AudioMix source)
        {
            var output = new WaveOutEvent
            {
                DeviceNumber = OutputIndex(endpoint),
                DesiredLatency = 90,
                NumberOfBuffers = 3
            };
            try
            {
                output.Init(source.ToWaveProvider16());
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
            StopMicrophone();
            StopClips();
            devices.Dispose();
        }
    }

    internal sealed class PlayingClip : IDisposable
    {
        private readonly AudioFileReader reader;
        private ISampleProvider source;
        public Playback Playback;
        public readonly float Level;

        public PlayingClip(string path, Clip clip)
        {
            reader = new AudioFileReader(path);
            try
            {
                source = BuildSource(reader, clip);
                Level = AudioMix.SoundGain(clip.Volume);
            }
            catch
            {
                reader.Dispose();
                throw;
            }
        }

        public static ISampleProvider BuildSource(AudioFileReader reader, Clip clip)
        {
            ISampleProvider s = reader;
            int startMs = Math.Max(0, clip.TrimStartMs);
            int endMs = Math.Max(0, clip.TrimEndMs);
            if (startMs > 0 || endMs > 0)
            {
                var offset = new OffsetSampleProvider(s);
                if (startMs > 0) offset.SkipOver = TimeSpan.FromMilliseconds(startMs);
                if (endMs > 0)
                {
                    var total = reader.TotalTime - TimeSpan.FromMilliseconds(startMs) - TimeSpan.FromMilliseconds(endMs);
                    if (total < TimeSpan.Zero) total = TimeSpan.Zero;
                    offset.Take = total;
                }
                s = offset;
            }
            s = AudioMix.ConvertClip(s);
            if (clip.Pitch != 0)
            {
                var pitch = new SmbPitchShiftingSampleProvider(s);
                pitch.PitchFactor = (float)Math.Pow(2.0, clip.Pitch / 12.0);
                s = pitch;
            }
            return s;
        }

        private readonly float[] samples;
        private readonly int length;
        public bool IsBuffered { get { return samples != null; } }

        public PlayingClip Restart(Clip clip)
        {
            return new PlayingClip(samples, length, AudioMix.SoundGain(clip.Volume));
        }

        public PlayingClip Restart(int volume)
        {
            return new PlayingClip(samples, length, AudioMix.SoundGain(volume));
        }

        private int position;
        private long playedSamples;
        public int DurationMs
        {
            get
            {
                double count = samples == null ? reader.TotalTime.TotalSeconds * AudioMix.SampleRate * 2 : length;
                return (int)Math.Min(int.MaxValue, Math.Ceiling(count / (AudioMix.SampleRate * 2.0) * 1000));
            }
        }
        public int RemainingMs
        {
            get { return Math.Max(0, DurationMs - (int)(playedSamples / (AudioMix.SampleRate * 2.0) * 1000)); }
        }

        private PlayingClip(float[] data, int count, float level)
        {
            samples = data;
            length = count;
            Level = level;
        }

        public static PlayingClip[] Prepare(string path, Clip clip, bool dual)
        {
            const int limit = AudioMix.SampleRate * 2 * 120;
            var first = new PlayingClip(path, clip);
            try
            {
                bool hasEffects = clip.TrimStartMs > 0 || clip.TrimEndMs > 0 || clip.Pitch != 0 || (clip.Speed != 100 && clip.Speed > 0);
                if (hasEffects || first.reader.TotalTime.TotalSeconds <= 90)
                {
                    int estimate = (int)(Math.Max(1, first.reader.TotalTime.TotalSeconds) * AudioMix.SampleRate) * 2;
                    var data = new float[Math.Min(limit, Math.Max(8192, estimate + 8192))];
                    int size = 0;
                    var block = new float[8192];
                    int read;
                    while ((read = first.source.Read(block, 0, block.Length)) > 0)
                    {
                        if (size + read > limit)
                        {
                            if (!hasEffects)
                            {
                                first.Dispose();
                                first = new PlayingClip(path, clip);
                                return dual ? new[] { first, new PlayingClip(path, clip) } : new[] { first };
                            }
                            break;
                        }
                        if (size + read > data.Length)
                            Array.Resize(ref data, Math.Min(limit, size + read + 96000));
                        Array.Copy(block, 0, data, size, read);
                        size += read;
                    }
                    if (read == 0 || hasEffects)
                    {
                        first.Dispose();
                        if (hasEffects && clip.Speed != 100 && clip.Speed > 0)
                        {
                            data = ApplySpeed(data, size, clip.Speed);
                            size = data.Length;
                        }
                        var local = new PlayingClip(data, size, AudioMix.SoundGain(clip.Volume));
                        return dual ? new[] { local, new PlayingClip(data, size, AudioMix.SoundGain(clip.Volume)) } : new[] { local };
                    }
                }
                return dual ? new[] { first, new PlayingClip(path, clip) } : new[] { first };
            }
            catch
            {
                first.Dispose();
                throw;
            }
        }

        private static float[] ApplySpeed(float[] data, int size, int speedPercent)
        {
            if (speedPercent <= 0) speedPercent = 100;
            double factor = speedPercent / 100.0; // >1 faster (shorter)
            int channels = 2;
            int frames = size / channels;
            int outFrames = Math.Max(1, (int)(frames / factor));
            var output = new float[outFrames * channels];
            for (int i = 0; i < outFrames; i++)
            {
                double src = i * factor;
                int i0 = (int)src;
                int i1 = Math.Min(frames - 1, i0 + 1);
                float t = (float)(src - i0);
                for (int ch = 0; ch < channels; ch++)
                {
                    float a = data[Math.Min(frames - 1, i0) * channels + ch];
                    float b = data[i1 * channels + ch];
                    output[i * channels + ch] = a + (b - a) * t;
                }
            }
            return output;
        }

        public int Read(float[] buffer, int count)
        {
            int total = 0;
            bool rewound = false;
            while (total < count)
            {
                int read = samples == null ? source.Read(buffer, total, count - total)
                    : ReadBuffered(buffer, total, count - total);
                total += read;
                playedSamples += read;
                if (total == count || Playback == null || !(Playback.Clip.Loop || Playback.HeldKey != 0))
                    break;
                if (read == 0 && rewound) break;
                rewound = true;
                position = 0;
                playedSamples = 0;
                if (reader != null)
                {
                    reader.Position = 0;
                    source = BuildSource(reader, Playback.Clip);
                }
            }
            return total;
        }

        public void Seek(int targetMs)
        {
            long frame = (long)targetMs * AudioMix.SampleRate / 1000;
            if (samples != null)
                position = (int)Math.Min(length, frame * 2);
            else
            {
                // Long tracks stream from disk. Discard any resampler history.
                reader.CurrentTime = TimeSpan.FromMilliseconds(targetMs);
                source = BuildSource(reader, Playback.Clip);
            }
            playedSamples = frame * 2;
        }

        private int ReadBuffered(float[] buffer, int offset, int count)
        {
            int read = Math.Min(count, length - position);
            Array.Copy(samples, position, buffer, offset, read);
            const int fade = 192;
            for (int i = 0; i < read; i++)
            {
                int distance = Math.Min(position + i, length - 1 - position - i);
                if (distance < fade)
                    buffer[offset + i] *= distance / (float)fade;
            }
            position += read;
            return read;
        }

        public void Dispose()
        {
            if (reader != null)
                reader.Dispose();
        }
    }
    internal sealed class BufferSampleProvider : ISampleProvider
    {
        private readonly float[] data;
        private int pos;
        public WaveFormat WaveFormat { get; private set; }
        public BufferSampleProvider(float[] data, int sampleRate)
        {
            this.data = data;
            WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, 2);
        }
        public int Read(float[] buffer, int offset, int count)
        {
            int available = Math.Min(count, data.Length - pos);
            Array.Copy(data, pos, buffer, offset, available);
            pos += available;
            return available;
        }
    }

    internal sealed class AudioMix : ISampleProvider
    {
        public const int SampleRate = 48000;
        public const int MaxSoundVolume = 250;

        public static float SoundGain(int percent)
        {
            return Math.Max(0, Math.Min(MaxSoundVolume, percent)) / 100f;
        }

        public static float LimitSample(float sample)
        {
            float peak = Math.Abs(sample);
            if (float.IsNaN(peak) || float.IsInfinity(peak)) return 0f;
            if (peak > 0.9f)
                return Math.Sign(sample) * (1f - 0.1f / (1f + 10f * (peak - 0.9f)));
            return sample;
        }
        private readonly List<PlayingClip> clips = new List<PlayingClip>();
        private readonly object gate = new object();
        private float[] scratch = new float[0];
        private ISampleProvider voice;
        private byte[] copyBytes = new byte[0];
        public BufferedWaveProvider MonitorCopy;
        public ISampleProvider Voice
        {
            get { return voice; }
            set { lock (gate) voice = value; }
        }
        public volatile float VoiceLevel = 1f;
        public volatile float SoundsLevel = 0.75f;
        public WaveFormat WaveFormat { get; private set; }

        private readonly float outputGain;

        public AudioMix(float outputGain = 1f)
        {
            this.outputGain = outputGain;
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

        public Playback Current(Clip item)
        {
            lock (gate)
            {
                for (int i = clips.Count - 1; i >= 0; i--)
                    if (clips[i].Playback.Clip == item) return clips[i].Playback;
                return null;
            }
        }

        public Playback Track(int deltaMs, AudioMix broadcast)
        {
            lock (gate)
            {
                if (clips.Count == 0) return null;
                var local = clips[clips.Count - 1];
                var state = local.Playback;
                if (deltaMs == 0) return state;
                // Both outputs share Playback but have independent read cursors.
                lock (broadcast.gate)
                {
                    int elapsed = local.DurationMs - local.RemainingMs;
                    int target = (int)Math.Max(0L, Math.Min(local.DurationMs - 100L, (long)elapsed + deltaMs));
                    var remote = broadcast.clips.Find(c => c.Playback == state);
                    local.Seek(target);
                    if (remote != null) remote.Seek(target);
                    state.RemainingMs = local.RemainingMs;
                    state.Peak = 0;
                }
                return state;
            }
        }

        public void Remove(Clip item, bool others)
        {
            lock (gate)
            {
                for (int i = clips.Count - 1; i >= 0; i--)
                {
                    bool sameClip = clips[i].Playback.Clip == item;
                    if (others == sameClip) continue;
                    clips[i].Dispose();
                    clips.RemoveAt(i);
                }
            }
        }

        public void Add(PlayingClip clip, Playback playback)
        {
            lock (gate)
            {
                if (clips.Count >= 16)
                {
                    clips[0].Dispose();
                    clips.RemoveAt(0);
                }
                clip.Playback = playback;
                playback.DurationMs = clip.DurationMs;
                playback.RemainingMs = clip.RemainingMs;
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

            float sounds = SoundsLevel;
            lock (gate)
            {
                Clip solo = null;
                bool muteVoice = false;
                for (int i = clips.Count - 1; i >= 0; i--)
                {
                    var p = clips[i].Playback;
                    if (p.Paused) continue;
                    if (solo == null && p.Clip.MuteOthers) solo = p.Clip;
                    muteVoice |= p.Clip.MuteVoice;
                }
                // Always drain capture, including when a sound temporarily mutes the voice.
                if (Voice != null)
                {
                    int read = Voice.Read(scratch, 0, count);
                    // Only one output advances RNNoise. The headphones drain a bounded copy.
                    if (MonitorCopy != null)
                    {
                        int bytes = read * sizeof(float);
                        if (copyBytes.Length < bytes) copyBytes = new byte[bytes];
                        Buffer.BlockCopy(scratch, 0, copyBytes, 0, bytes);
                        MonitorCopy.AddSamples(copyBytes, 0, bytes);
                    }
                    float level = muteVoice ? 0f : VoiceLevel;
                    for (int i = 0; i < read; i++)
                        buffer[offset + i] = scratch[i] * level;
                }
                for (int index = clips.Count - 1; index >= 0; index--)
                {
                    var clip = clips[index];
                    if (clip.Playback.Paused) continue;
                    var item = clip.Playback.Clip;
                    float level = solo != null && solo != item ? 0 : sounds * SoundGain(item.Volume);
                    int read = clip.Read(scratch, count);
                    float peak = 0f;
                    for (int i = 0; i < read; i += 16)
                        if (!float.IsNaN(scratch[i]) && !float.IsInfinity(scratch[i]))
                            peak = Math.Max(peak, Math.Abs(scratch[i]));
                    clip.Playback.Peak = peak;
                    clip.Playback.RemainingMs = clip.RemainingMs;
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
                buffer[i] = LimitSample(buffer[i]) * outputGain;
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







