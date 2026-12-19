using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace MadiSoundboard
{
    internal sealed class Hotkeys : IDisposable
    {
        private const int KeyboardHook = 13;
        private readonly HookProc callback;
        private readonly IntPtr hook;
        private readonly HashSet<int> physical = new HashSet<int>();
        private readonly HashSet<Clip> latched = new HashSet<Clip>();
        private readonly Timer timer = new Timer { Interval = 140 };
        private Clip deferred;
        public readonly List<Clip> Registered = new List<Clip>();
        public Func<bool> Capturing;
        public Action<int[], bool> CaptureChanged;
        public Action<Clip> Triggered;

        public Hotkeys()
        {
            callback = OnKey;
            hook = SetWindowsHookEx(KeyboardHook, callback, GetModuleHandle(null), 0);
            if (hook == IntPtr.Zero)
                throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            timer.Tick += (s, e) => FireDeferred();
        }

        public static int Normalize(int key)
        {
            if (key == 0xA0 || key == 0xA1) return 0x10;
            if (key == 0xA2 || key == 0xA3) return 0x11;
            if (key == 0xA4 || key == 0xA5) return 0x12;
            if (key == 0x5C) return 0x5B;
            return key;
        }

        public static int[] KeysFor(Clip clip)
        {
            if (clip.HotkeyKeys != null) return clip.HotkeyKeys;
            if (clip.HotkeyKey == 0) return new int[0];
            var keys = new List<int> { Normalize((int)clip.HotkeyKey) };
            if ((clip.HotkeyModifiers & 1) != 0) keys.Add(0x12);
            if ((clip.HotkeyModifiers & 2) != 0) keys.Add(0x11);
            if ((clip.HotkeyModifiers & 4) != 0) keys.Add(0x10);
            if ((clip.HotkeyModifiers & 8) != 0) keys.Add(0x5B);
            return keys.Distinct().OrderBy(k => k).ToArray();
        }

        public static string Describe(int[] keys)
        {
            if (keys.Length == 0) return "—";
            return string.Join(" + ", keys.OrderBy(k => k == 0x11 ? 0 : k == 0x12 ? 1 :
                k == 0x10 ? 2 : k == 0x5B ? 3 : 4).Select(k =>
            {
                if (k == 0x11) return "Ctrl";
                if (k == 0x12) return "Alt";
                if (k == 0x10) return "Mayús";
                if (k == 0x5B) return "Win";
                if (k >= 0x30 && k <= 0x39) return ((char)k).ToString();
                return ((Keys)k).ToString();
            }));
        }

        public static bool IsModifier(int key)
        {
            return key == 0x10 || key == 0x11 || key == 0x12 || key == 0x5B;
        }

        private IntPtr OnKey(int code, IntPtr message, IntPtr data)
        {
            if (code < 0) return CallNextHookEx(hook, code, message, data);
            int kind = message.ToInt32();
            bool down = kind == 0x100 || kind == 0x104;
            if (!down && kind != 0x101 && kind != 0x105)
                return CallNextHookEx(hook, code, message, data);
            int key = Marshal.ReadInt32(data);
            bool changed = down ? physical.Add(key) : physical.Remove(key);
            var held = new HashSet<int>(physical.Select(Normalize));
            if (Capturing != null && Capturing())
            {
                timer.Stop();
                deferred = null;
                if (changed && CaptureChanged != null) CaptureChanged(held.OrderBy(k => k).ToArray(), down);
                return new IntPtr(1);
            }
            if (changed) Match(held, down);
            return CallNextHookEx(hook, code, message, data);
        }

        private void Match(HashSet<int> held, bool down)
        {
            latched.RemoveWhere(clip => !KeysFor(clip).All(held.Contains));
            if (!down)
            {
                if (deferred != null && !KeysFor(deferred).All(held.Contains)) FireDeferred();
                return;
            }

            var matches = Registered.Where(clip =>
            {
                int[] keys = KeysFor(clip);
                return keys.Length > 0 && keys.All(held.Contains) &&
                    held.Where(IsModifier).All(keys.Contains);
            }).OrderByDescending(clip => KeysFor(clip).Length).ToArray();
            if (matches.Length == 0) return;
            var best = matches[0];
            if (latched.Contains(best)) return;
            var chord = KeysFor(best);
            if (deferred != null)
            {
                if (KeysFor(deferred).All(chord.Contains))
                {
                    deferred = null;
                    timer.Stop();
                }
                else FireDeferred();
            }
            foreach (var clip in matches) latched.Add(clip);
            if (Registered.Any(clip => clip != best && KeysFor(clip).Length > chord.Length && chord.All(KeysFor(clip).Contains)))
            {
                deferred = best;
                timer.Start();
            }
            else if (Triggered != null) Triggered(best);
        }

        private void FireDeferred()
        {
            timer.Stop();
            var clip = deferred;
            deferred = null;
            if (clip != null && Registered.Contains(clip) && Triggered != null) Triggered(clip);
        }

        public void Dispose()
        {
            timer.Stop();
            timer.Dispose();
            if (hook != IntPtr.Zero) UnhookWindowsHookEx(hook);
        }

        private delegate IntPtr HookProc(int code, IntPtr message, IntPtr data);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetWindowsHookEx(int type, HookProc proc, IntPtr module, uint thread);
        [DllImport("user32.dll")]
        private static extern bool UnhookWindowsHookEx(IntPtr handle);
        [DllImport("user32.dll")]
        private static extern IntPtr CallNextHookEx(IntPtr handle, int code, IntPtr message, IntPtr data);
        [DllImport("kernel32.dll", CharSet = CharSet.Auto)]
        private static extern IntPtr GetModuleHandle(string name);
    }
}
