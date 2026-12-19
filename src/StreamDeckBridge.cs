using System;
using System.IO;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading.Tasks;

namespace MadiSoundboard
{
    internal sealed class StreamDeckBridge : IDisposable
    {
        private readonly object gate = new object();
        private NamedPipeServerStream pipe;
        private volatile bool disposed;
        private readonly Func<string, string> handle;
        private readonly Action disconnected;

        public StreamDeckBridge(Func<string, string> handle, Action disconnected)
        {
            this.handle = handle;
            this.disconnected = disconnected;
            Task.Run((Action)Run);
        }

        private void Run()
        {
            var security = new PipeSecurity();
            security.AddAccessRule(new PipeAccessRule(WindowsIdentity.GetCurrent().User,
                PipeAccessRights.FullControl, AccessControlType.Allow));
            while (!disposed)
            {
                try
                {
                    using (var server = new NamedPipeServerStream("Madirex.MadiSoundboard.StreamDeck", PipeDirection.InOut,
                        1, PipeTransmissionMode.Byte, PipeOptions.None, 4096, 4096, security))
                    {
                        lock (gate)
                        {
                            if (disposed) return;
                            pipe = server;
                        }
                        server.WaitForConnection();
                        using (var reader = new StreamReader(server, new UTF8Encoding(false)))
                        using (var writer = new StreamWriter(server, new UTF8Encoding(false)) { AutoFlush = true })
                        {
                            string line;
                            while (!disposed && (line = reader.ReadLine()) != null)
                                writer.WriteLine(handle(line));
                        }
                    }
                }
                catch (Exception)
                {
                    if (!disposed) System.Threading.Thread.Sleep(250);
                }
                finally
                {
                    lock (gate) pipe = null;
                    if (!disposed) disconnected();
                }
            }
        }

        public void Dispose()
        {
            lock (gate)
            {
                disposed = true;
                if (pipe != null) pipe.Dispose();
            }
        }
    }
}
