using System;
using System.Security;
using System.Windows.Forms;
using Microsoft.Win32;

namespace MadiSoundboard
{
    internal static class Startup
    {
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string Name = "MadiSoundboard";
        private static string Command { get { return "\"" + Application.ExecutablePath + "\" --startup"; } }

        public static bool Enabled
        {
            get
            {
                try
                {
                    using (var key = Registry.CurrentUser.OpenSubKey(RunKey))
                        return key != null && string.Equals(key.GetValue(Name) as string, Command, StringComparison.OrdinalIgnoreCase);
                }
                catch (SecurityException) { return false; }
                catch (UnauthorizedAccessException) { return false; }
            }
        }

        public static void SetEnabled(bool enabled)
        {
            using (var key = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (enabled)
                    key.SetValue(Name, Command, RegistryValueKind.String);
                else if (string.Equals(key.GetValue(Name) as string, Command, StringComparison.OrdinalIgnoreCase))
                    key.DeleteValue(Name, false);
            }
        }
    }
}
