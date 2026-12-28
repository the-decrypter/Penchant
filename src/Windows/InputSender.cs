using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Penchant.Windows
{
    /// <summary>Mouse and keyboard input, sent the way Windows provides for it (SendInput).</summary>
    static class InputSender
    {
        public static void Move(int x, int y)
        {
            int left = Native.GetSystemMetrics(76), top = Native.GetSystemMetrics(77), w = Native.GetSystemMetrics(78), h = Native.GetSystemMetrics(79);
            Mouse(0x0001 | 0x8000 | 0x4000, (int)(((long)(x - left) * 65536 + w - 1) / w), (int)(((long)(y - top) * 65536 + h - 1) / h), 0);
        }

        public static void Button(string button, bool down)
        {
            switch (button)
            {
                case "left": Mouse(down ? 0x0002u : 0x0004u, 0, 0, 0); break;
                case "right": Mouse(down ? 0x0008u : 0x0010u, 0, 0, 0); break;
                case "middle": Mouse(down ? 0x0020u : 0x0040u, 0, 0, 0); break;
                case "back": Mouse(down ? 0x0080u : 0x0100u, 0, 0, 1); break;
                case "forward": Mouse(down ? 0x0080u : 0x0100u, 0, 0, 2); break;
            }
        }

        public static void Wheel(int delta) { Mouse(0x0800, 0, 0, delta); }
        public static void WheelSide(int delta) { Mouse(0x1000, 0, 0, delta); }
        public static void Turn(int x, int y) { Mouse(0x0001, x, y, 0); }

        public static void Keys(string shortcut, bool down)
        {
            var keys = Parse(shortcut);
            if (keys == null) return;
            if (!down) keys.Reverse();
            foreach (ushort key in keys)
            {
                var i = new Input { Type = 1 };
                i.Data.Keyboard.Key = key;
                i.Data.Keyboard.Scan = (ushort)MapVirtualKey(key, 0);
                bool extended = (key >= 0x21 && key <= 0x2E) || key == 0x5B;     // arrows, Insert to PageDown, Win
                i.Data.Keyboard.Flags = (down ? 0u : 2u) | (extended ? 1u : 0u);
                Send(i);
            }
        }

        /// <summary>Types text as it is, whatever keyboard layout is active.</summary>
        public static void Text(string text)
        {
            foreach (char c in text)
                foreach (uint up in new uint[] { 0, 2 })
                {
                    var i = new Input { Type = 1 };
                    i.Data.Keyboard.Scan = c;
                    i.Data.Keyboard.Flags = 4 | up;
                    Send(i);
                }
        }

        static readonly Dictionary<string, ushort> Names = new Dictionary<string, ushort>(StringComparer.OrdinalIgnoreCase) {
            { "Ctrl", 0x11 }, { "Control", 0x11 }, { "Shift", 0x10 }, { "Alt", 0x12 }, { "Win", 0x5B }, { "Esc", 0x1B }, { "Enter", 0x0D },
            { "Del", 0x2E }, { "Backspace", 0x08 }, { "Plus", 0xBB }, { "Minus", 0xBD },
            { "PlayPause", 0xB3 }, { "NextTrack", 0xB0 }, { "PreviousTrack", 0xB1 }, { "Mute", 0xAD }, { "VolumeUp", 0xAF }, { "VolumeDown", 0xAE } };

        /// <summary>"Ctrl+Shift+Z" to key codes, or null if any part isn't a key.</summary>
        public static List<ushort> Parse(string shortcut)
        {
            var keys = new List<ushort>();
            foreach (string part in shortcut.Split(new[] { '+' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string k = part.Trim();
                ushort known;
                Keys parsed;
                if (k.Length == 0) return null;
                if (Names.TryGetValue(k, out known)) keys.Add(known);
                else if (k.Length == 1)
                {
                    short scan = VkKeyScan(char.ToLowerInvariant(k[0]));
                    if (scan == -1) return null;
                    keys.Add((ushort)(scan & 0xFF));
                }
                else if (!char.IsDigit(k[0]) && Enum.TryParse(k, true, out parsed)) keys.Add((ushort)parsed);
                else return null;
            }
            return keys.Count > 0 ? keys : null;
        }

        static void Mouse(uint flags, int dx, int dy, int data)
        {
            var i = new Input();
            i.Data.Mouse.Flags = flags; i.Data.Mouse.X = dx; i.Data.Mouse.Y = dy; i.Data.Mouse.Data = data;
            Send(i);
        }

        static void Send(Input i) { SendInput(1, new[] { i }, Marshal.SizeOf(typeof(Input))); }

        [StructLayout(LayoutKind.Sequential)] struct MouseInput { public int X, Y, Data; public uint Flags, Time; public IntPtr Extra; }
        [StructLayout(LayoutKind.Sequential)] struct KeyboardInput { public ushort Key, Scan; public uint Flags, Time; public IntPtr Extra; }
        [StructLayout(LayoutKind.Explicit)] struct InputData { [FieldOffset(0)] public MouseInput Mouse; [FieldOffset(0)] public KeyboardInput Keyboard; }
        [StructLayout(LayoutKind.Sequential)] struct Input { public uint Type; public InputData Data; }

        [DllImport("user32.dll")] static extern uint SendInput(uint count, Input[] inputs, int size);
        [DllImport("user32.dll")] static extern uint MapVirtualKey(uint code, uint type);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern short VkKeyScan(char c);
    }
}
