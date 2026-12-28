using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Penchant.Tablets
{
    /// <summary>One HID interface of a USB device, through the HID driver that comes with Windows.</summary>
    public class HidInterface
    {
        public string Path;
        public int Vid, Pid, In, Out, Feature, UsagePage, Usage;

        public static List<string> Paths()
        {
            var paths = new List<string>();
            Guid guid;
            HidD_GetHidGuid(out guid);
            IntPtr set = SetupDiGetClassDevs(ref guid, IntPtr.Zero, IntPtr.Zero, 0x12);
            try
            {
                var data = new InterfaceData();
                data.Size = Marshal.SizeOf(data);
                for (int i = 0; SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref guid, i, ref data); i++)
                {
                    int needed;
                    SetupDiGetDeviceInterfaceDetail(set, ref data, IntPtr.Zero, 0, out needed, IntPtr.Zero);
                    IntPtr detail = Marshal.AllocHGlobal(needed);
                    try
                    {
                        Marshal.WriteInt32(detail, IntPtr.Size == 8 ? 8 : 6);
                        if (SetupDiGetDeviceInterfaceDetail(set, ref data, detail, needed, out needed, IntPtr.Zero))
                            paths.Add(Marshal.PtrToStringUni(new IntPtr(detail.ToInt64() + 4)));
                    }
                    finally { Marshal.FreeHGlobal(detail); }
                }
            }
            finally { SetupDiDestroyDeviceInfoList(set); }
            return paths;
        }

        /// <summary>Asks for no access rights, so it works on devices Windows or another program is using.</summary>
        public static HidInterface Inspect(string path)
        {
            using (var h = CreateFile(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
            {
                IntPtr pre;
                var a = new Attributes { Size = Marshal.SizeOf(typeof(Attributes)) };
                if (h.IsInvalid || !HidD_GetAttributes(h, ref a) || !HidD_GetPreparsedData(h, out pre)) return null;
                Caps c;
                HidP_GetCaps(pre, out c);
                HidD_FreePreparsedData(pre);
                return new HidInterface { Path = path, Vid = a.Vid, Pid = a.Pid, In = c.In, Out = c.Out, Feature = c.Feature, UsagePage = c.UsagePage, Usage = c.Usage };
            }
        }

        public string ReadString(int index)
        {
            using (var h = CreateFile(Path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
            {
                var text = new StringBuilder(126);
                return !h.IsInvalid && HidD_GetIndexedString(h, index, text, 252) ? text.ToString() : null;
            }
        }

        public HidStream Open()
        {
            var h = CreateFile(Path, 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
            if (!h.IsInvalid) return new HidStream(h, this);
            h.Dispose();
            h = CreateFile(Path, 0x80000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);    // some only allow reading
            if (!h.IsInvalid) return new HidStream(h, this);
            h.Dispose();
            return null;
        }

        [StructLayout(LayoutKind.Sequential)] struct InterfaceData { public int Size; public Guid Class; public int Flags; public IntPtr Reserved; }
        [StructLayout(LayoutKind.Sequential)] struct Attributes { public int Size; public ushort Vid, Pid, Version; }
        [StructLayout(LayoutKind.Sequential)]
        struct Caps { public ushort Usage, UsagePage, In, Out, Feature; [MarshalAs(UnmanagedType.ByValArray, SizeConst = 27)] public ushort[] Rest; }

        [DllImport("hid.dll")] static extern void HidD_GetHidGuid(out Guid guid);
        [DllImport("hid.dll")] static extern bool HidD_GetAttributes(SafeFileHandle h, ref Attributes a);
        [DllImport("hid.dll")] static extern bool HidD_GetPreparsedData(SafeFileHandle h, out IntPtr data);
        [DllImport("hid.dll")] static extern bool HidD_FreePreparsedData(IntPtr data);
        [DllImport("hid.dll")] static extern int HidP_GetCaps(IntPtr data, out Caps caps);
        [DllImport("hid.dll", CharSet = CharSet.Unicode)] static extern bool HidD_GetIndexedString(SafeFileHandle h, int index, StringBuilder text, int bytes);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] static extern IntPtr SetupDiGetClassDevs(ref Guid g, IntPtr e, IntPtr hwnd, int flags);
        [DllImport("setupapi.dll")] static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr info, ref Guid g, int index, ref InterfaceData data);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr set, ref InterfaceData data, IntPtr detail, int size, out int needed, IntPtr info);
        [DllImport("setupapi.dll")] static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);
    }

    public class HidStream : IDisposable
    {
        readonly SafeFileHandle handle;
        readonly HidInterface device;
        public HidStream(SafeFileHandle handle, HidInterface device) { this.handle = handle; this.device = device; }

        public bool Read(byte[] buffer, out int count) { return ReadFile(handle, buffer, buffer.Length, out count, IntPtr.Zero); }

        public bool Write(byte[] command)
        {
            int written;
            var padded = Pad(command, device.Out);
            return WriteFile(handle, padded, padded.Length, out written, IntPtr.Zero);
        }

        public bool SetFeature(byte[] command)
        {
            var padded = Pad(command, device.Feature);
            return HidD_SetFeature(handle, padded, padded.Length);
        }

        static byte[] Pad(byte[] command, int length)
        {
            var padded = new byte[Math.Max(command.Length, length)];
            command.CopyTo(padded, 0);
            return padded;
        }

        public void Dispose() { handle.Dispose(); }

        [DllImport("hid.dll")] static extern bool HidD_SetFeature(SafeFileHandle h, byte[] data, int length);
        [DllImport("kernel32.dll")] static extern bool ReadFile(SafeFileHandle h, byte[] buffer, int length, out int read, IntPtr overlapped);
        [DllImport("kernel32.dll")] static extern bool WriteFile(SafeFileHandle h, byte[] buffer, int length, out int written, IntPtr overlapped);
    }
}
