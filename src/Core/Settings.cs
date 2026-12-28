using System;
using System.Collections.Generic;

namespace Penchant.Core
{
    /// <summary>What a button does. Value holds the shortcut or file for actions that need one.</summary>
    public class Binding
    {
        public string Action = Actions.None;
        public string Value = "";
        public Binding() { }
        public Binding(string action) { Action = action; }
        public Binding(string action, string value) { Action = action; Value = value; }
        public static Binding Key(string shortcut) { return new Binding(Actions.Shortcut, shortcut); }
    }

    /// <summary>Action names. They are stored in settings files, so existing ones must not be renamed.</summary>
    public static class Actions
    {
        public const string None = "None", LeftClick = "Left click", RightClick = "Right click", MiddleClick = "Middle click",
            DoubleClick = "Double click", Back = "Back", Forward = "Forward", Scroll = "Scroll (hold + move pen)",
            ScrollUp = "Scroll up", ScrollDown = "Scroll down", Shortcut = "Keyboard shortcut",
            HoldCtrl = "Hold Ctrl", HoldShift = "Hold Shift", HoldAlt = "Hold Alt",
            Menu = "Circle menu", Layer = "Tablet Control", Precision = "Precision (hold)",
            SwitchMode = "Switch mouse / tablet mode", NextProfile = "Next profile", Pause = "Pause / resume",
            OpenPanel = "Open settings", OpenFile = "Open program or file",
            Keyboard = "On-screen keyboard", Dictate = "Voice typing", ReadAloud = "Read selection aloud", Touchpad = "Touchpad mode on / off", Modes = "Modes";

        /// <summary>Only used inside the Modes ring. Value is the profile's number.</summary>
        internal const string UseProfile = "Use profile";

        public static readonly string[] All = {
            None, LeftClick, RightClick, MiddleClick, DoubleClick, Back, Forward, Scroll, ScrollUp, ScrollDown, Shortcut,
            HoldCtrl, HoldShift, HoldAlt, Menu, Modes, Keyboard, Dictate, ReadAloud, Layer, Precision, Touchpad, SwitchMode, NextProfile, Pause, OpenPanel, OpenFile };

        /// <summary>What a circle menu choice can do.</summary>
        public static readonly string[] ForMenu = { Shortcut, Modes, Keyboard, Dictate, ReadAloud, Touchpad, DoubleClick, RightClick, MiddleClick, NextProfile, Pause, OpenPanel };
    }

    /// <summary>Everything on a pen or tablet that can be pressed, turned or tapped.</summary>
    public static class Inputs
    {
        public const int Tip = 0, Pen1 = 1, Pen2 = 2, Pen3 = 3, Eraser = 4, Button1 = 5, MaxButtons = 20, WheelUp = 25, WheelDown = 26, Count = 27;

        public static string Key(int input)
        {
            if (input == Tip) return "tip";
            if (input <= Pen3) return "pen" + input;
            if (input == Eraser) return "eraser";
            if (input == WheelUp) return "wheelup";
            if (input == WheelDown) return "wheeldown";
            return "button" + (input - Button1 + 1);
        }

        public static string Name(int input)
        {
            if (input == Tip) return "Pen tip";
            if (input <= Pen3) return "Pen button " + input;
            if (input == Eraser) return "Eraser";
            if (input == WheelUp) return "Dial, clockwise";
            if (input == WheelDown) return "Dial, counterclockwise";
            return "Tablet button " + (input - Button1 + 1);
        }

        public static bool IsOnPen(int input) { return input <= Eraser; }
    }

    public class Profile
    {
        public string Name = "Profile";
        public bool Absolute = false;       // false: moves like a mouse. true: a spot on the tablet is a spot on the screen.
        public bool Touchpad = true;        // when not Absolute: only track while the pen touches, tap to click
        public double TapDrag = 0.22;       // touchpad: seconds after a tap in which touching again starts a drag
        public bool EdgeScroll = true;      // touchpad: slide along the right edge to scroll
        public bool EdgeGlide = true;       // touchpad: keep dragging when the tablet runs out
        public double Speed = 20;           // screen pixels per mm
        public double Acceleration = 35;    // 0..100
        public double Smoothing = 30;       // 0..100
        public double Steadiness = 0.8;     // mm the pen may wander during a click before it becomes a drag
        public double TipPressure = 4;      // percent
        public double ScrollSpeed = 40;     // wheel units per mm
        public bool InvertScroll = false;
        public int Rotation = 0;            // 0, 90, 180, 270
        public int Monitor = 0;             // 0: main, 1..: that monitor, -1: all
        public double Area = 100;           // percent of the tablet used in tablet mode
        public bool KeepShape = true;       // tablet mode: match the screen's proportions
        public List<string> Apps = new List<string>();  // switch to this profile while one of these is in front
        public Dictionary<string, Binding> Normal = new Dictionary<string, Binding>();
        public Dictionary<string, Binding> Layer = new Dictionary<string, Binding>();   // while Tablet Control is held; missing means same as normal
        public Dictionary<string, Binding> Double = new Dictionary<string, Binding>();  // pressed twice quickly; missing means nothing special

        public Binding Get(int input, bool layer)
        {
            Binding b;
            string key = Inputs.Key(input);
            if (layer && Layer.TryGetValue(key, out b)) return b;
            return Normal.TryGetValue(key, out b) ? b : new Binding();
        }

        internal Profile With(string key, Binding normal, Binding layer)
        {
            Normal[key] = normal;
            if (layer != null) Layer[key] = layer;
            return this;
        }
    }

    public class MenuEntry
    {
        public string Label = "";
        public string Action = Actions.Shortcut;
        public string Keys = "";
        public MenuEntry() { }
        public MenuEntry(string label, Binding does) { Label = label; Action = does.Action; Keys = does.Value; }
        public MenuEntry(string label, string keys) { Label = label; Keys = keys; }
    }

    /// <summary>How far a tablet really reaches, in raw units, when that is more than listed.</summary>
    public class Surface
    {
        public double MaxX, MaxY, MaxPressure;
    }

    public class Settings
    {
        public const int CurrentVersion = 11;
        public int Version = 0;
        public int Active = 0;
        public List<Profile> Profiles = new List<Profile>();
        public Dictionary<string, Surface> Surfaces = new Dictionary<string, Surface>();   // by tablet name

        // Circle menu, clockwise from the top.
        public List<MenuEntry> Menu = new List<MenuEntry>();
        public double MenuSize = 100;       // percent

        public double DoublePress = 0.35;   // seconds between two presses of a button
        public double KeyboardSize = 100;   // percent
        public bool KeyboardTop = false;
        public bool KeyboardPen = true;     // while the keyboard is open, the tablet is the keyboard
        public bool Suggestions = true;
        public string Voice = "";           // empty: Windows' own choice
        public double VoiceSpeed = 0;       // -5..5

        public bool EdgeWarning = true;
        public double EdgeMargin = 6;       // mm
        public double HintSize = 100;       // percent
        public bool AdminWarning = true;
        public bool SignalWarning = true;
        public bool DriverWarning = true;
        public bool ConnectionNotice = true;
        public bool AutoUpdate = true;
        public string LastSeenVersion = "";

        public Profile Current { get { return Profiles[Math.Max(0, Math.Min(Active, Profiles.Count - 1))]; } }

        public static List<MenuEntry> DefaultMenu()
        {
            return new List<MenuEntry> {
                new MenuEntry("Copy", "Ctrl+C"), new MenuEntry("Paste", "Ctrl+V"), new MenuEntry("Redo", "Ctrl+Y"), new MenuEntry("Cut", "Ctrl+X"),
                new MenuEntry("Select all", "Ctrl+A"), new MenuEntry("Screenshot", "Win+Shift+S"), new MenuEntry("Undo", "Ctrl+Z"), new MenuEntry("Modes", new Binding(Actions.Modes)) };
        }

        public static Settings Default()
        {
            var s = new Settings { Version = CurrentVersion, Menu = DefaultMenu() };
            s.Profiles.Add(Mouse());
            s.Profiles.Add(Osu());
            s.Profiles.Add(ScreenPen());
            return s;
        }

        static Profile Buttons(Profile p)
        {
            AddDoubles(p);
            return p.With("tip", new Binding(Actions.LeftClick), null)
                .With("eraser", new Binding(Actions.LeftClick), null)
                .With("pen1", new Binding(Actions.LeftClick), new Binding(Actions.Back))
                .With("pen2", new Binding(Actions.RightClick), new Binding(Actions.Forward))
                .With("pen3", new Binding(Actions.MiddleClick), null)
                .With("button1", new Binding(Actions.Layer), null)
                .With("button2", Binding.Key("Ctrl+Z"), Binding.Key("Ctrl+Y"))
                .With("button3", new Binding(Actions.Scroll), Binding.Key("Ctrl+C"))
                .With("button4", new Binding(Actions.Menu), Binding.Key("Ctrl+V"))
                .With("button5", new Binding(Actions.Precision), null)
                .With("button6", new Binding(Actions.NextProfile), null)
                .With("wheelup", new Binding(Actions.ScrollDown), null)
                .With("wheeldown", new Binding(Actions.ScrollUp), null);
        }

        static void AddDoubles(Profile p)
        {
            p.Double["pen1"] = new Binding(Actions.Keyboard);
            p.Double["pen2"] = new Binding(Actions.Keyboard);
        }

        static Profile Mouse() { return Buttons(new Profile { Name = "Everyday mouse" }); }

        static Profile ScreenPen() { return Buttons(new Profile { Name = "Screen pen", Absolute = true, Acceleration = 0, Smoothing = 15 }); }

        static Profile Osu()
        {
            var p = new Profile { Name = "osu!", Absolute = true, Acceleration = 0, Smoothing = 0, Steadiness = 0, Area = 80 };
            p.Apps.Add("osu!");
            return p.With("button1", new Binding(Actions.Layer), null)
                .With("button2", Binding.Key("Z"), new Binding(Actions.NextProfile))
                .With("button3", Binding.Key("X"), Binding.Key("F2"))
                .With("button4", Binding.Key("Esc"), Binding.Key("`"));
        }

        /// <summary>Fixes anything a hand-edited or half-written file could be missing.</summary>
        public void Repair()
        {
            if (Profiles == null) Profiles = new List<Profile>();
            Profiles.RemoveAll(p => p == null);
            if (Profiles.Count == 0) Profiles = Default().Profiles;
            foreach (var p in Profiles)
            {
                if (p.Normal == null) p.Normal = new Dictionary<string, Binding>();
                if (p.Layer == null) p.Layer = new Dictionary<string, Binding>();
                if (p.Double == null) p.Double = new Dictionary<string, Binding>();
                if (Version < 11 && p.Double.Count == 0 && p.Get(Inputs.Pen1, false).Action != Actions.None) AddDoubles(p);
                p.TapDrag = Clamp(p.TapDrag, 0.1, 0.5);
                if (p.Apps == null) p.Apps = new List<string>();
                if (string.IsNullOrEmpty(p.Name)) p.Name = "Profile";
                p.Rotation = ((p.Rotation / 90 % 4) + 4) % 4 * 90;
                p.Area = Clamp(p.Area, 5, 100);
                p.Speed = Clamp(p.Speed, 1, 300);
                p.Smoothing = Clamp(p.Smoothing, 0, 100);
            }
            if (Menu == null || Menu.Count < 2) Menu = DefaultMenu();
            DoublePress = Clamp(DoublePress, 0.2, 0.8);
            KeyboardSize = Clamp(KeyboardSize, 70, 150);
            if (Version < 11 && !Menu.Exists(m => m.Action == Actions.Modes))
            {
                // 1.1 added Modes. It takes Enter's place, which the new keyboard has anyway, or an extra slice.
                var modes = new MenuEntry("Modes", new Binding(Actions.Modes));
                int enter = Menu.FindIndex(m => m.Keys == "Enter");
                if (enter >= 0) Menu[enter] = modes; else if (Menu.Count < 10) Menu.Add(modes);
            }
            if (Surfaces == null) Surfaces = new Dictionary<string, Surface>();
            Active = Math.Max(0, Math.Min(Active, Profiles.Count - 1));
            Version = CurrentVersion;
        }

        public static double Clamp(double v, double min, double max) { return double.IsNaN(v) ? min : Math.Max(min, Math.Min(max, v)); }
    }
}
