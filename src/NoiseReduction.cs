using System;
using System.Runtime.InteropServices;
using NAudio.Wave;

namespace MadiSoundboard
{
    internal sealed class NoiseReduction : ISampleProvider, IDisposable
    {
        private const int FrameSize = 480;
        private const float PcmScale = 32768f;
        private readonly ISampleProvider source;
        private readonly float[] dry = new float[FrameSize];
        private readonly float[] input = new float[FrameSize];
        private readonly float[] output = new float[FrameSize];
        private readonly float[][] dryDelay = { new float[FrameSize], new float[FrameSize] };
        private int dryFrame;
        private IntPtr state;
        private int framePosition = FrameSize;
        public volatile int Strength;

        public WaveFormat WaveFormat { get { return source.WaveFormat; } }

        public NoiseReduction(ISampleProvider source, int strength)
        {
            this.source = source;
            Strength = strength;
            state = rnnoise_create(IntPtr.Zero);
            if (state == IntPtr.Zero)
                throw new InvalidOperationException("No se pudo iniciar la reducción de ruido.");
            if (rnnoise_get_frame_size() != FrameSize)
            {
                Dispose();
                throw new InvalidOperationException("La versión de RNNoise no es compatible.");
            }
        }

        public int Read(float[] buffer, int offset, int count)
        {
            int written = 0;
            while (written < count)
            {
                if (framePosition == FrameSize)
                    ReadFrame();
                int copy = Math.Min(FrameSize - framePosition, count - written);
                Array.Copy(output, framePosition, buffer, offset + written, copy);
                framePosition += copy;
                written += copy;
            }
            return written;
        }

        private void ReadFrame()
        {
            int read = source.Read(dry, 0, FrameSize);
            Array.Clear(dry, read, FrameSize - read);
            for (int i = 0; i < FrameSize; i++)
                input[i] = Math.Max(-1f, Math.Min(1f, dry[i])) * PcmScale;
            rnnoise_process_frame(state, output, input);
            // RNNoise 0.2 synthesizes the frame from two hops earlier.
            float[] delayed = dryDelay[dryFrame];
            int strength = Strength;
            float blend = strength == 2 ? 1f : strength == 1 ? 0.6f : 0f;
            for (int i = 0; i < FrameSize; i++)
            {
                output[i] = output[i] / PcmScale * blend + delayed[i] * (1f - blend);
                delayed[i] = dry[i];
            }
            dryFrame = (dryFrame + 1) % dryDelay.Length;
            framePosition = 0;
        }

        public void Dispose()
        {
            if (state == IntPtr.Zero)
                return;
            rnnoise_destroy(state);
            state = IntPtr.Zero;
        }

        [DllImport("librnnoise-0.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int rnnoise_get_frame_size();

        [DllImport("librnnoise-0.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern IntPtr rnnoise_create(IntPtr model);

        [DllImport("librnnoise-0.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern void rnnoise_destroy(IntPtr denoiser);

        [DllImport("librnnoise-0.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern float rnnoise_process_frame(IntPtr denoiser, [Out] float[] filtered, [In] float[] frame);
    }
}
