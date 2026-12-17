using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace MadiSoundboard
{
    internal static class Program
    {
        public const int RestoreMessage = 0x8000 + 73;

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindow(string className, string title);

        [DllImport("user32.dll")]
        private static extern bool PostMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr window);

        [STAThread]
        private static int Main(string[] args)
        {
            if (args.Length == 1 && args[0] == "--configure-cable")
            {
                try
                {
                    using (var devices = new NAudio.CoreAudioApi.MMDeviceEnumerator())
                        DriverInstaller.ConfigureCable(devices);
                    return 0;
                }
                catch (Exception error) { return error.HResult; }
            }
            if (args.Length == 2 && args[0] == "--install-audio")
                return DriverInstaller.Install(args[1]);
            if (args.Length == 1 && (args[0] == "--enable-startup" || args[0] == "--disable-startup"))
            {
                try
                {
                    Startup.SetEnabled(args[0] == "--enable-startup");
                    return 0;
                }
                catch (Exception)
                {
                    return 1;
                }
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            bool firstInstance;
            using (var instance = new Mutex(true, @"Local\MadiSoundboard", out firstInstance))
            {
                if (!firstInstance)
                {
                    if (args.Length == 0)
                    {
                        IntPtr window = FindWindow(null, "Madi Soundboard");
                        if (window != IntPtr.Zero)
                        {
                            PostMessage(window, RestoreMessage, IntPtr.Zero, IntPtr.Zero);
                            SetForegroundWindow(window);
                        }
                    }
                    return 0;
                }

                try
                {
                    var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MadiSoundboard");
                    var form = new MainForm(new Library(folder));
                    form.StartInTray = Array.IndexOf(args, "--startup") >= 0;
                    if (form.StartInTray)
                        form.WindowState = FormWindowState.Minimized;
                    Application.Run(form);
                }
                catch (Exception error)
                {
                    MessageBox.Show(error.Message, "Madi Soundboard", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return 1;
                }
            }
            return 0;
        }
    }
}
