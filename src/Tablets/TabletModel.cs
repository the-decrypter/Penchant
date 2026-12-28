using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Web.Script.Serialization;

namespace Penchant.Tablets
{
    /// <summary>How to recognise one variant of a tablet over USB, and how to wake it up.</summary>
    public class TabletId
    {
        public int Vid, Pid;
        public string Format;               // which Decoder format its reports use
        public int? In, Out, Interface;     // report lengths and USB interface, when they matter
        public List<string> Feature, Output;    // start-up commands, base64
        public List<int> Wake;              // USB strings that must be read to switch the tablet on
        public Dictionary<string, string> Strings;  // USB string index -> pattern it must match
        public int Delay;
        public bool ButtonsOnly;            // a second interface that only carries the buttons
    }

    public class TabletModel
    {
        public string Name = "Tablet";
        public double Width = 100, Height = 75, MaxX = 10000, MaxY = 7500, MaxPressure = 8191;
        public int PenButtons = 2, Buttons, Wheels;
        public List<TabletId> Ids = new List<TabletId>();

        public static readonly TabletModel Unknown = new TabletModel();

        static List<TabletModel> all;

        /// <summary>Every known tablet, from tablets.json.</summary>
        public static List<TabletModel> All
        {
            get
            {
                if (all != null) return all;
                using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("tablets.json"))
                using (var reader = new StreamReader(stream))
                    all = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<List<TabletModel>>(reader.ReadToEnd());
                return all;
            }
        }
    }
}
