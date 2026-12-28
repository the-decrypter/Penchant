using System;
using System.Reflection;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Media;
using Microsoft.Win32;

namespace Penchant.Ui
{
    /// <summary>Colours that follow the user's Windows theme and accent.</summary>
    static class Theme
    {
        const string Personalize = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

        public static bool Dark { get; private set; }

        public static void Load(ResourceDictionary resources)
        {
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Theme.xaml"))
                resources.MergedDictionaries.Add((ResourceDictionary)XamlReader.Load(stream));
            Apply(resources);
        }

        public static void Apply(ResourceDictionary r)
        {
            // The taskbar has its own light/dark setting, and this panel belongs to the taskbar.
            Dark = !Equals(Registry.GetValue(Personalize, "SystemUsesLightTheme", 1), 1);
            var accent = Accent();
            if (Dark) accent = Mix(accent, Colors.White, 0.35);
            Set(r, "Accent", accent);
            Set(r, "AccentFg", accent.R * 0.3 + accent.G * 0.59 + accent.B * 0.11 > 140 ? Colors.Black : Colors.White);
            Set(r, "Fg", Dark ? Colors.White : Rgb(0x1B1B1B));
            Set(r, "FgDim", Dark ? Rgb(0xB4B4B4) : Rgb(0x5E5E5E));
            Set(r, "Back", Dark ? Rgb(0x242424) : Rgb(0xF3F3F3));
            Set(r, "BackClear", Dark ? Color.FromArgb(0xB8, 0x20, 0x20, 0x20) : Color.FromArgb(0xB8, 0xF3, 0xF3, 0xF3));
            Set(r, "Card", Dark ? Color.FromArgb(0x10, 255, 255, 255) : Color.FromArgb(0xB0, 255, 255, 255));
            Set(r, "Control", Dark ? Color.FromArgb(0x14, 255, 255, 255) : Color.FromArgb(0xC0, 255, 255, 255));
            Set(r, "ControlHover", Dark ? Color.FromArgb(0x20, 255, 255, 255) : Color.FromArgb(0x12, 0, 0, 0));
            Set(r, "Stroke", Dark ? Color.FromArgb(0x1C, 255, 255, 255) : Color.FromArgb(0x1C, 0, 0, 0));
            Set(r, "Groove", Dark ? Rgb(0x8A8A8A) : Rgb(0x8E8E8E));
            Set(r, "Knob", Dark ? Rgb(0x454545) : Colors.White);
            Set(r, "Menu", Dark ? Rgb(0x2C2C2C) : Rgb(0xF9F9F9));
            Set(r, "Good", Dark ? Rgb(0x6CCB5F) : Rgb(0x0F7B0F));
            Set(r, "Caution", Dark ? Rgb(0xFCB040) : Rgb(0xB06000));
            Set(r, "Bad", Dark ? Rgb(0xFF7A70) : Rgb(0xC42B1C));
        }

        static Color Accent()
        {
            object value = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\DWM", "AccentColor", null);
            if (!(value is int)) return Rgb(0x0067C0);
            int abgr = (int)value;
            return Color.FromRgb((byte)abgr, (byte)(abgr >> 8), (byte)(abgr >> 16));
        }

        static Color Rgb(int v) { return Color.FromRgb((byte)(v >> 16), (byte)(v >> 8), (byte)v); }
        static Color Mix(Color a, Color b, double t) { return Color.FromRgb((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t)); }

        static void Set(ResourceDictionary r, string key, Color c)
        {
            var brush = new SolidColorBrush(c);
            brush.Freeze();
            r[key] = brush;
        }
    }
}
