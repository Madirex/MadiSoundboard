using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace MadiSoundboard
{
    internal static class Hotkeys
    {
        public const int Message = 0x0312;
        public const uint Alt = 1, Control = 2, Shift = 4;
        private const uint NoRepeat = 0x4000;

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool UnregisterHotKey(IntPtr window, int id);

        public static bool Register(IntPtr window, int id, uint modifiers, uint key)
        {
            return RegisterHotKey(window, id, modifiers | NoRepeat, key);
        }

        public static string Describe(uint modifiers, uint key)
        {
            if (key == 0)
                return "—";
            string name = (modifiers & Control) != 0 ? "Ctrl + " : "";
            name += (modifiers & Alt) != 0 ? "Alt + " : "";
            name += (modifiers & Shift) != 0 ? "Mayús + " : "";
            if (key >= (uint)Keys.D0 && key <= (uint)Keys.D9)
                return name + (key - (uint)Keys.D0);
            return name + ((Keys)key).ToString();
        }
    }
}
