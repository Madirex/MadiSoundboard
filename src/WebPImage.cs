using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;

namespace MadiSoundboard
{
    internal static class WebPImage
    {
        // libwebp 1.6 defines this ABI version for its animation decoder.
        private const int DemuxAbiVersion = 0x0107;
        private const int ModeBgra = 3;
        private const long MaxPixels = 32L * 1024 * 1024;
        private const DllImportSearchPath SearchPath = DllImportSearchPath.AssemblyDirectory |
            DllImportSearchPath.UseDllDirectoryForDependencies | DllImportSearchPath.System32;

        [StructLayout(LayoutKind.Sequential)]
        private struct WebPData
        {
            public IntPtr Bytes;
            public UIntPtr Size;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DecoderOptions
        {
            public int ColorMode;
            public int UseThreads;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 7)] public uint[] Padding;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct AnimationInfo
        {
            public uint CanvasWidth, CanvasHeight, LoopCount, BackgroundColor, FrameCount;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 4)] public uint[] Padding;
        }

        [DllImport("libwebp-7.dll", CallingConvention = CallingConvention.Cdecl)]
        [DefaultDllImportSearchPaths(SearchPath)]
        private static extern int WebPGetInfo(byte[] data, UIntPtr size, out int width, out int height);

        [DllImport("libwebpdemux-2.dll", CallingConvention = CallingConvention.Cdecl)]
        [DefaultDllImportSearchPaths(SearchPath)]
        private static extern int WebPAnimDecoderOptionsInitInternal(out DecoderOptions options, int version);

        [DllImport("libwebpdemux-2.dll", CallingConvention = CallingConvention.Cdecl)]
        [DefaultDllImportSearchPaths(SearchPath)]
        private static extern IntPtr WebPAnimDecoderNewInternal(ref WebPData data, ref DecoderOptions options, int version);

        [DllImport("libwebpdemux-2.dll", CallingConvention = CallingConvention.Cdecl)]
        [DefaultDllImportSearchPaths(SearchPath)]
        private static extern int WebPAnimDecoderGetInfo(IntPtr decoder, out AnimationInfo info);

        [DllImport("libwebpdemux-2.dll", CallingConvention = CallingConvention.Cdecl)]
        [DefaultDllImportSearchPaths(SearchPath)]
        private static extern int WebPAnimDecoderGetNext(IntPtr decoder, out IntPtr pixels, out int timestamp);

        [DllImport("libwebpdemux-2.dll", CallingConvention = CallingConvention.Cdecl)]
        [DefaultDllImportSearchPaths(SearchPath)]
        private static extern void WebPAnimDecoderDelete(IntPtr decoder);

        public static bool IsWebP(byte[] source)
        {
            return source.Length >= 12 && source[0] == 'R' && source[1] == 'I' && source[2] == 'F' && source[3] == 'F'
                && source[8] == 'W' && source[9] == 'E' && source[10] == 'B' && source[11] == 'P';
        }

        public static Bitmap Decode(byte[] source)
        {
            UIntPtr size = new UIntPtr((uint)source.Length);
            int width, height;
            if (WebPGetInfo(source, size, out width, out height) == 0 || width <= 0 || height <= 0)
                throw new InvalidDataException("La imagen WebP no es válida.");
            if ((long)width * height > MaxPixels)
                throw new InvalidDataException("La imagen WebP es demasiado grande.");

            DecoderOptions options;
            if (WebPAnimDecoderOptionsInitInternal(out options, DemuxAbiVersion) == 0)
                throw new InvalidOperationException("El decodificador WebP no es compatible.");
            options.ColorMode = ModeBgra;

            // The decoder keeps the original bytes until it is disposed.
            var handle = GCHandle.Alloc(source, GCHandleType.Pinned);
            IntPtr decoder = IntPtr.Zero;
            try
            {
                var data = new WebPData { Bytes = handle.AddrOfPinnedObject(), Size = size };
                decoder = WebPAnimDecoderNewInternal(ref data, ref options, DemuxAbiVersion);
                AnimationInfo info;
                if (decoder == IntPtr.Zero || WebPAnimDecoderGetInfo(decoder, out info) == 0 ||
                    info.CanvasWidth != width || info.CanvasHeight != height)
                    throw new InvalidDataException("La imagen WebP no es válida.");
                IntPtr pixels;
                int timestamp;
                // Use the first composited frame for animated WebP thumbnails, just as for GIFs.
                if (WebPAnimDecoderGetNext(decoder, out pixels, out timestamp) == 0 || pixels == IntPtr.Zero)
                    throw new InvalidDataException("No se pudo leer la imagen WebP.");

                var bitmap = new Bitmap(width, height, PixelFormat.Format32bppArgb);
                try
                {
                    var bounds = new Rectangle(0, 0, width, height);
                    var bits = bitmap.LockBits(bounds, ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                    try
                    {
                        // Copy the pixels into bitmap-owned memory before releasing the decoder.
                        var row = new byte[checked(width * 4)];
                        for (int y = 0; y < height; y++)
                        {
                            Marshal.Copy(IntPtr.Add(pixels, y * row.Length), row, 0, row.Length);
                            Marshal.Copy(row, 0, IntPtr.Add(bits.Scan0, y * bits.Stride), row.Length);
                        }
                    }
                    finally { bitmap.UnlockBits(bits); }
                    return bitmap;
                }
                catch { bitmap.Dispose(); throw; }
            }
            finally
            {
                if (decoder != IntPtr.Zero) WebPAnimDecoderDelete(decoder);
                handle.Free();
            }
        }
    }
}
