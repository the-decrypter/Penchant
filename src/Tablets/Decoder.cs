using System;
using System.Collections.Generic;

namespace Penchant.Tablets
{
    public struct TabletReport
    {
        public bool HasPen, OutOfRange, HasButtons, Eraser;
        public int X, Y, Pressure, TiltX, TiltY;
        public int PenButtons;      // one bit per pen button
        public uint Buttons;        // one bit per tablet button, every held button included
        public int Wheel;           // steps turned, positive is clockwise
    }

    /// <summary>
    /// Reads the raw USB reports of each tablet family. Layouts follow OpenTabletDriver's parsers (LGPL-3.0),
    /// and formats keep the names used there so tablets.json can refer to them.
    /// One decoder belongs to one device, because a few families spread information over several reports.
    /// </summary>
    public class Decoder
    {
        const string WindowsPrefix = "WacomDriver";     // same data, one byte later, when Wacom's driver is installed

        static readonly HashSet<string> Known = new HashSet<string> {
            "TabletReportParser", "AuxReportParser", "SkipByteTabletReportParser",
            "XP_PenReportParser", "XP_PenGen2ReportParser", "XP_PenOffsetPressureReportParser", "XP_PenOffsetAuxReportParser", "XP_PenDedicatedAuxReportParser", "XP_PenDeco03ReportParser",
            "UCLogicReportParser", "UCLogicTiltReportParser", "UCLogicV0ReportParser", "UCLogicV1ReportParser", "UCLogicV2ReportParser",
            "GianoReportParser", "HuionTiltReportParser", "InspiroyReportParser", "KamvasOffsetReportParser",
            "VeikkReportParser", "VeikkA15ReportParser", "VeikkTiltReportParser", "VeikkV1ReportParser",
            "IntuosReportParser", "IntuosV1ReportParser", "IntuosV2ReportParser", "IntuosV3ReportParser", "Intuos3ReportParser", "Intuos3ExtraAuxReportParser", "Intuos4ReportParser",
            "IntuosProReportParser", "CintiqV1ReportParser", "BambooReportParser", "BambooV2AuxReportParser", "BambooPadReportParser", "GraphireReportParser",
            "PLReportParser", "PTUReportParser", "Wacom64bAuxReportParser",
            "GeniusReportParser", "GeniusReportParserV2", "SilvercrestReportParser", "XENXReportParser", "WoodPadReportParser", "BostoReportParser", "AcepenReportParser",
            "LifetecReportParser", "RobotPenReportParser", "FmaReportParser", "XenceLabsReportParser", "TenMoonReportParser" };

        readonly string format;
        readonly int skip;
        byte[] d;
        int start, length;
        TabletReport r;

        // carried between reports
        uint held;
        int lastPressure, lastPenButtons, lastWheel = -1;
        byte lastWheelByte;
        bool plOutOfRange = true, plEraser;

        public Decoder(string format)
        {
            skip = format.StartsWith(WindowsPrefix, StringComparison.Ordinal) || format.StartsWith("SkipByte", StringComparison.Ordinal) ? 1 : 0;
            this.format = Base(format);
        }

        static string Base(string format)
        {
            if (format.StartsWith(WindowsPrefix, StringComparison.Ordinal)) return format.Substring(WindowsPrefix.Length);
            return format == "SkipByteTabletReportParser" ? "TabletReportParser" : format;
        }

        public static bool Supports(string format) { return Known.Contains(Base(format)); }

        int B(int i) { i += start; return i < length ? d[i] : 0; }
        int W(int i) { return B(i) | B(i + 1) << 8; }
        int S(int i) { return (sbyte)B(i); }
        bool Bit(int i, int bit) { return (B(i) >> bit & 1) != 0; }
        int Length { get { return length - start; } }

        /// <summary>Returns false for reports that carry nothing we use.</summary>
        public bool Decode(byte[] data, int count, out TabletReport report)
        {
            d = data; start = skip; length = count;
            r = new TabletReport();
            bool used = Length > 1 && Read();
            report = r;
            return used;
        }

        bool Gone() { r.OutOfRange = true; return true; }

        bool Buttons(long mask) { r.HasButtons = true; r.Buttons = (uint)(mask & 0xFFFFF); return true; }

        bool Pen(int x, int y, int pressure, int buttons, bool eraser, int tiltX, int tiltY)
        {
            r.HasPen = true;
            r.X = x; r.Y = y; r.Pressure = pressure; r.PenButtons = buttons; r.Eraser = eraser; r.TiltX = tiltX; r.TiltY = tiltY;
            return true;
        }

        // The layout most brands share: status, X, Y, pressure.
        bool Plain() { return Pen(W(2), W(4), W(6), B(1) >> 1 & 7, false, 0, 0); }
        bool Tilted(int signY) { return Pen(W(2), W(4), W(6), B(1) >> 1 & 7, false, S(10), signY * S(11)); }

        bool Read()
        {
            int s = B(1);
            switch (format)
            {
                case "TabletReportParser": return Plain();
                case "AuxReportParser": return Buttons(B(3) & 15);

                case "XP_PenReportParser":
                case "XP_PenOffsetPressureReportParser":
                    if (s == 0xC0) return Gone();
                    if (s == 0xB4 || s == 0xF2 || s == 0xF8) return false;
                    if (Bit(1, 4)) return XpPenButtons(2, 4);
                    return XpPen(Length >= 12, format == "XP_PenOffsetPressureReportParser" && Length >= 10 ? 0x1FFF : 0xFFFF);
                case "XP_PenDeco03ReportParser":
                    if (s == 0xC0) return Gone();
                    if (s == 0xF0) return Deco03Buttons();
                    return XpPen(Length >= 12, 0xFFFF);
                case "XP_PenOffsetAuxReportParser":
                    if (s == 0xC0) return Gone();
                    if (Bit(1, 5)) return XpPenButtons(4, 4);
                    return XpPen(false, 0xFFFF);
                case "XP_PenDedicatedAuxReportParser": return XpPenButtons(1, 4);
                case "XP_PenGen2ReportParser":
                    if (s == 0xC0) return Gone();
                    if (s == 0xF0) return XpPenButtons(2, 2);
                    if ((s & 0xF0) != 0xA0) return false;
                    return Pen(W(2) | B(10) << 16, W(4) | B(11) << 16, (W(6) & 0x1FFF) | (B(13) & 1) << 13, s >> 1 & 3, Bit(1, 3), S(8), S(9));
                case "XenceLabsReportParser":
                    if ((s & 0xF0) == 0xF0) return XpPenButtons(2, 4);
                    return Bit(1, 5) && Pen(W(2), W(4), W(6), s >> 1 & 7, Bit(1, 6), S(8), S(9));

                case "UCLogicReportParser":
                    if (s == 0xC0) return Gone();
                    return Bit(1, 6) ? UcLogicButtons() : Plain();
                case "UCLogicTiltReportParser": return Bit(1, 6) ? UcLogicButtons() : Tilted(-1);
                case "UCLogicV0ReportParser":
                case "UCLogicV1ReportParser":
                    if (s == 0xE0 && B(3) == 0x01) return UcLogicButtons();
                    if (s == 0xE0 && B(3) == 0x10) return Turn(S(4));
                    if (format == "UCLogicV0ReportParser") return s == 0xC0 ? Gone() : Plain();
                    return Bit(1, 6) ? Plain() : Gone();
                case "UCLogicV2ReportParser":
                    if (s == 0xE0) return UcLogicButtons();
                    return s != 0xF0 && Tilted(1);

                case "GianoReportParser":
                case "KamvasOffsetReportParser":
                    if (s == 0xF1) return Turn(Step(B(5)));
                    if (s == 0xF0) { Turn(S(5) + S(6)); return Buttons(B(4)); }
                    if (Bit(1, 5) && Bit(1, 6)) return UcLogicButtons();
                    if (format == "GianoReportParser") return Pen(W(2) | (B(8) & 1) << 16, W(4) | (B(9) & 1) << 16, W(6), s >> 1 & 7, false, -S(10), -S(11));
                    return Pen(W(2) | (B(4) & 1) << 16, W(5), W(7), s >> 1 & 7, false, -S(10), -S(11));
                case "HuionTiltReportParser":
                    if (s == 0xE0) return UcLogicButtons();
                    if (s == 0xF0) return Dial(B(5) == 0 ? -1 : B(5) - 1, 6);
                    return Tilted(1);
                case "InspiroyReportParser":
                    if (s == 0xE0 || s == 0xE3) return UcLogicButtons();
                    if (s == 0xF1) return Turn(Step(B(5)));
                    if (s == 0) return Gone();
                    return Bit(1, 7) && Tilted(-1);

                case "VeikkReportParser":
                case "VeikkA15ReportParser":
                case "VeikkTiltReportParser":
                    if (s == 0x43) return false;    // touchpad
                    if (s == 0x41 && B(2) == 0xC0) return Gone();
                    if (Bit(2, 5))
                        return format == "VeikkA15ReportParser" ? Pen(W(3), W(5), W(7), B(2) >> 1 & 3, false, 0, 0)
                            : Pen(W(3) | B(5) << 16, W(6) | B(8) << 16, W(9), B(2) >> 1 & 3, false, S(11), S(12));
                    if (B(2) == 1) return ChangedButtons(W(4) & 0xFFF);
                    return B(2) == 3 && Bit(3, 0) && Turn(Bit(4, 1) ? 1 : Bit(4, 0) ? -1 : 0);
                case "VeikkV1ReportParser":
                    if (B(0) == 3) return VeikkKeys();
                    if (s != 0x41) return false;
                    if (B(2) == 0xC0) return Gone();
                    if ((B(2) & 0xF0) != 0xA0) return false;
                    start++;
                    return Plain();
                case "AcepenReportParser":
                    if (s == 0x42) return ChangedButtons(B(4));
                    return s == 0x41 && (B(2) & 0xF0) == 0xA0 && Pen(W(3), W(5), W(7), B(2) >> 1 & 3, false, B(9), B(10));

                case "GeniusReportParser": return B(0) == 0x10 && Plain();
                case "GeniusReportParserV2":
                case "SilvercrestReportParser":
                    if (B(0) == 2) return Pen(W(1), W(3), Bit(5, 2) ? W(6) : 0, B(5) >> 3 & 3, false, 0, 0);
                    if (format == "SilvercrestReportParser") { if (B(0) != 0x0A) return false; Turn(S(2)); return Buttons(s >> 2 & 7); }
                    return B(0) == 5 && Buttons(B(3) == 0 ? 0 : 1L << (B(3) - 1) / 2);
                case "XENXReportParser":
                    if (B(0) == 1) return s == 0 ? Gone() : Pen(W(2), W(4), W(6), s >> 1 & 3, Bit(1, 6), 0, 0);
                    if (B(0) != 2) return false;
                    long pressed = 0;
                    for (int i = 0; i < 10; i++) if (B(2 + i) != 0) pressed |= 1L << i;
                    return Buttons(pressed);
                case "WoodPadReportParser":
                    return (B(9) & 3) == 3 && Pen(W(1), W(5), Bit(9, 2) ? W(10) : 0, B(9) >> 3 & 3, false, B(12), B(13));
                case "BostoReportParser":
                    if (B(0) == 4) return UcLogicButtons();
                    return B(0) == 1 && Bit(1, 4) ? Pen(W(2), W(4), W(6), (s >> 5 & 1) | (s & 2), false, 0, 0) : Gone();
                case "LifetecReportParser": return B(0) == 2 && Length >= 8 && Pen(W(1), W(3), W(6), B(5) >> 3 & 3, false, 0, 0);
                case "RobotPenReportParser": return s == 0x42 ? Pen(W(6), W(8), W(10), B(11) >> 1 & 1, false, 0, 0) : Gone();
                case "FmaReportParser":
                    if (B(0) != 1 || Length < 12) return false;
                    return Bit(1, 5) ? Pen(W(2), W(4), W(6), s >> 1 & 3, Bit(1, 3), (short)W(8) / 100, (short)W(10) / 100) : Gone();
                case "TenMoonReportParser": return TenMoon();
            }
            return Wacom(s);
        }

        // ---- shared pieces ----

        bool Turn(int steps) { r.Wheel = steps; return true; }

        static int Step(int code) { return code == 1 ? 1 : code == 2 ? -1 : 0; }

        // A touch ring reports where the finger is (-1: nowhere). Turn that into steps, allowing for passing zero.
        bool Dial(int position, int halfTurn)
        {
            if (position >= 0 && lastWheel >= 0 && position != lastWheel)
            {
                int step = position > lastWheel ? 1 : -1;
                r.Wheel = Math.Abs(position - lastWheel) > halfTurn ? -step : step;
            }
            lastWheel = position;
            return true;
        }

        // Some tablets name only the button that changed, others every held button. Tell them apart from what is already held.
        bool ChangedButtons(int named)
        {
            uint mask = (uint)named;
            if (!Bit(3, 0)) held &= ~mask;
            else if ((mask & ~held) != 0) held |= mask;
            else held = mask;
            return Buttons(held);
        }

        bool UcLogicButtons() { return Buttons(B(4) | B(5) << 8 | (B(6) & 15) << 16); }

        // ---- XP-Pen ----

        bool XpPen(bool wide, int pressureMask)
        {
            int s = B(1);
            if (Length < 10) return Pen(W(2), W(4), W(6) & pressureMask, s >> 1 & 3, Bit(1, 3), 0, 0);
            return Pen(W(2) | (wide ? B(10) << 16 : 0), W(4) | (wide ? B(11) << 16 : 0), W(6) & pressureMask, s >> 1 & 3, Bit(1, 3), S(8), S(9));
        }

        bool XpPenButtons(int at, int secondWheelBit)
        {
            Turn(Step(B(7) & 3) + Step(B(7) >> secondWheelBit & 3));
            return Buttons(B(at) | B(at + 1) << 8 | (B(at + 2) & 15) << 16);
        }

        bool Deco03Buttons()
        {
            // quadrature encoder: 00 -> 40 -> C0 -> 80 -> 00 is clockwise
            byte now = (byte)B(7);
            string order = "\u0000\u0040\u00C0\u0080";
            int from = order.IndexOf((char)lastWheelByte), to = order.IndexOf((char)now);
            if (from >= 0 && to >= 0) Turn((to - from + 4) % 4 == 1 ? 1 : (from - to + 4) % 4 == 1 ? -1 : 0);
            lastWheelByte = now;
            return Buttons(B(2) & 0x3F);
        }

        // ---- odd ones out ----

        // Older VEIKK tablets pretend to be a keyboard.
        bool VeikkKeys()
        {
            int[] codes = { 0x3E, 0x0C, 0x2C, -1, 0x06, -1, 0x1D, 0x16, 0x2E, 0x2D, 0x30, 0x2F };
            long mask = 0;
            for (int i = 2; i < Length; i++)
            {
                int code = B(i), button = code == 0x19 ? (B(1) == 0 ? 3 : 5) : Array.IndexOf(codes, code);
                if (button >= 0) mask |= 1L << button;
            }
            return Buttons(mask);
        }

        bool TenMoon()
        {
            if (B(11) == 0xFF)
            {
                bool any = (B(9) & 6) != 0;
                int pressure = 0x0672 - ((B(5) << 8 | B(6)) - (any ? 50 : 0));
                return Pen(B(1) << 8 | B(2), Math.Max(0, (int)(short)(B(3) << 8 | B(4))), Math.Max(0, pressure), (B(9) >> 2 & 1) | ((B(9) & 6) == 6 ? 2 : 0), false, 0, 0);
            }
            int[] bits = { 7, 6, 5, 4, 3, -1, -1, -1, 0, 1, 2 };
            long mask = B(12) == 0x31 ? 1 : B(12) == 0x23 ? 1 << 6 : B(12) == 0x32 ? 1 << 7 : B(12) == 0x13 ? 1 << 8 : 0;
            if (B(12) == 0x33) for (int i = 0; i < bits.Length; i++) if (bits[i] >= 0 && !Bit(11, bits[i])) mask |= 1L << (i + 1);
            return Buttons(mask);
        }

        // ---- Wacom ----

        bool Wacom(int s)
        {
            int id = B(0);
            switch (format)
            {
                case "IntuosReportParser":
                    if (id != 2) return false;
                    if (Bit(1, 6)) return Pen(W(2), W(4), W(6), s >> 1 & 3, Bit(1, 3), 0, 0);
                    return s == 0x80 && Gone();
                case "PTUReportParser": return Pen(W(2), W(4), W(6), (s >> 1 & 1) | (s >> 3 & 2), Bit(1, 2), 0, 0);
                case "PLReportParser":
                    if (!Bit(1, 6)) { plOutOfRange = true; return Gone(); }
                    if (plOutOfRange) { plEraser = Bit(4, 5); plOutOfRange = false; }
                    return Pen(((s & 3) << 14) + (B(2) << 7) + B(3), ((B(4) & 3) << 14) + (B(5) << 7) + B(6),
                        ((B(7) ^ 0x40) << 2) + ((B(4) & 0x40) >> 5) + ((B(4) & 4) >> 2), (B(4) >> 4 & 1) | (Bit(4, 5) && !plEraser ? 2 : 0), Bit(4, 5) && plEraser, 0, 0);

                case "BambooReportParser":
                case "GraphireReportParser":
                    if (id != 2) return false;
                    bool bamboo = format == "BambooReportParser";
                    int thin = B(6) | (B(7) & 3) << 8;
                    Buttons(bamboo ? B(7) >> 3 & 15 : B(7) >> 6 & 3);
                    if (bamboo && Length > 8) Dial(Bit(8, 7) ? B(8) & 0x7F : -1, 36);
                    if (Bit(1, 7) || W(2) != 0 || W(4) != 0 || thin != 0)
                        return Bit(1, 6) || Pen(W(2), W(4), Bit(1, 0) ? thin : 0, s >> 1 & 3, Bit(1, 5), 0, 0);  // bit 6: the puck, which we ignore
                    return true;
                case "BambooPadReportParser":
                    if (id != 0x10) return false;
                    if (s == 6) return Buttons(B(23) == 1 ? 1 : B(23) == 2 ? 2 : 0);
                    return s == 1 && Pen(W(3), W(5), W(7), B(2) >> 1 & 1, Bit(2, 3), 0, 0);
                case "BambooV2AuxReportParser": return id == 2 && IntuosV2Buttons();
                case "Wacom64bAuxReportParser":
                    if (B(2) == 0x81) return false;
                    for (int i = 0; i < B(1); i++) if (B(i * 8 + 2) == 0x80) return Buttons(B(i * 8 + 3) & 15);
                    return false;

                case "IntuosV2ReportParser":
                    if (id == 0x10) return Pen(W(2) | B(4) << 16, W(5) | B(7) << 16, W(8), s >> 1 & 3, Bit(1, 4), S(10), S(11));
                    if (id == 0x1E) return Pen(W(3) | B(5) << 16, W(6) | B(8) << 16, W(9), B(2) >> 1 & 7, Bit(2, 4), S(11), S(12));
                    return id == 0x11 && IntuosV2Buttons();
                case "IntuosV3ReportParser":
                    if (id == 0x1E) return Pen(W(3) | B(5) << 16, W(6) | B(8) << 16, W(9), B(2) >> 1 & 7, Bit(2, 5), (short)W(11), (short)W(13));
                    if (id == 0x1F) return s == 1 && Pen(W(3), W(5), W(7), B(2) >> 1 & 3, Bit(2, 5), S(9), S(11));
                    if (id != 0x11) return false;
                    Turn(SevenBit(B(4)) + SevenBit(B(5)));
                    return Buttons((s & 15) | (B(3) & 1) << 4 | (s >> 4) << 5 | (B(3) >> 1 & 1) << 9);
            }

            // Intuos 3 to 5, Intuos Pro and Cintiqs share their pen reports.
            if (id == 0x0C)
            {
                if (format == "Intuos3ReportParser") return Buttons((B(5) & 15) | (B(6) & 15) << 4);
                if (format == "Intuos3ExtraAuxReportParser") return Buttons((B(5) & 31) | (B(6) & 31) << 5);
                if (format == "Intuos4ReportParser") { Dial(Bit(1, 7) ? s & 0x7F : -1, 36); return Buttons(B(3) | (B(2) & 1) << 8); }
                if (format == "CintiqV1ReportParser") return Buttons((B(5) & 1) + (B(6) << 1) + ((B(7) & 1) << 10) + (B(8) << 11) + ((B(9) & 1) << 19));
                return false;
            }
            if (id == 3)
            {
                if (format == "IntuosProReportParser") { Dial(Bit(2, 7) ? B(2) & 0x7F : -1, 36); return Buttons(B(4) | (B(3) & 1) << 8); }
                return format != "CintiqV1ReportParser" && format != "Intuos4ReportParser" && Buttons(B(4));
            }
            if (id != 2 && id != 0x10) return false;
            if (id == 0x10 && s == 0x20) return false;
            if (s == 0x80) return Gone();
            if (format == "Intuos4ReportParser" && (s == 0xEC || s == 0xAC)) return false;                      // puck
            if (format.StartsWith("Intuos3", StringComparison.Ordinal) && id == 2 && (s & 0xB0) == 0xB0) return false;    // puck
            if (!Bit(1, 5)) return false;

            int x = (B(3) | B(2) << 8) << 1 | (B(9) >> 1 & 1), y = (B(5) | B(4) << 8) << 1 | (B(9) & 1);
            if (Bit(1, 1) && Bit(1, 3)) return Pen(x, y, lastPressure, lastPenButtons, false, 0, 0);     // rotation report, no pressure of its own
            lastPressure = B(6) << 3 | (B(7) & 0xC0) >> 5 | (s & 1);
            lastPenButtons = s >> 1 & 3;
            return Pen(x, y, lastPressure, lastPenButtons, false, ((B(7) << 1 & 0x7E) | B(8) >> 7) - 64, (B(8) & 0x7F) - 64);
        }

        bool IntuosV2Buttons() { Dial(Bit(4, 7) ? B(4) & 0x7F : -1, 36); return Buttons(B(1) | (B(3) & 1) << 8); }

        static int SevenBit(int b) { return (b & 0x7F) == 0 ? 0 : (sbyte)(b << 1) >> 1; }
    }
}
