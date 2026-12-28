using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;

namespace Penchant.Tablets
{
    public enum TabletState { NotFound, Unrecognised, Busy, Connected }

    /// <summary>Finds a tablet, wakes it up and reads it until it is unplugged.</summary>
    public class TabletService
    {
        const int SearchInterval = 1200;    // ms

        public TabletState State { get; private set; }
        public TabletModel Model { get; private set; }
        /// <summary>For an unrecognised tablet, what someone would need to add it.</summary>
        public string Details { get; private set; }
        public string Firmware { get; private set; }

        // Raised on the tablet thread.
        public event Action StateChanged;
        public event Action<TabletReport> Report;

        static readonly HashSet<int> Vendors = new HashSet<int>(TabletModel.All.SelectMany(t => t.Ids).Select(i => i.Vid));

        /// <summary>Acts as if this tablet were plugged in. For screenshots.</summary>
        internal void Pretend(TabletModel model) { Model = model; State = TabletState.Connected; }

        public void Start()
        {
            new Thread(Run) { IsBackground = true, Name = "Tablet", Priority = ThreadPriority.Highest }.Start();
        }

        public class Match
        {
            public TabletModel Model;
            public TabletId Id;
            public HidInterface Device;
        }

        void Run()
        {
            while (true)
            {
                var devices = HidInterface.Paths().Where(p => p.IndexOf("vid_", StringComparison.OrdinalIgnoreCase) >= 0)
                    .Select(HidInterface.Inspect).Where(d => d != null).ToList();
                var match = Find(devices, TabletModel.All, (d, i) => d.ReadString(i));
                if (match != null) Use(match, devices);
                else
                {
                    var pen = devices.FirstOrDefault(d => d.UsagePage == 0x0D && (d.Usage == 1 || d.Usage == 2)) ?? devices.FirstOrDefault(d => Vendors.Contains(d.Vid) && d.UsagePage >= 0xFF00);
                    Details = pen == null ? null : Describe(pen, devices);
                    SetState(pen == null ? TabletState.NotFound : TabletState.Unrecognised);
                }
                Thread.Sleep(SearchInterval);
            }
        }

        /// <summary>Picks the tablet whose IDs, report lengths and firmware strings all fit.</summary>
        public static Match Find(List<HidInterface> devices, List<TabletModel> models, Func<HidInterface, int, string> readString)
        {
            var near = new List<Match>();
            foreach (var device in devices)
                foreach (var model in models)
                    foreach (var id in model.Ids)
                    {
                        if (id.ButtonsOnly || !Fits(device, id)) continue;
                        var match = new Match { Model = model, Id = id, Device = device };
                        if (id.Strings == null || id.Strings.All(s => Regex.IsMatch(readString(device, int.Parse(s.Key)) ?? "", s.Value))) return match;
                        near.Add(match);
                    }
            // New firmware changes the version string, usually nothing else. Accept it if everything it could be is the same
            // tablet apart from its resolution, and take the lowest: the engine widens the range when it sees more.
            bool alike = near.Select(m => new { m.Model.Width, m.Model.Height, m.Model.Buttons, m.Model.PenButtons, m.Id.Format }).Distinct().Count() == 1;
            return alike ? near.OrderBy(m => m.Model.MaxX).First() : null;
        }

        static bool Fits(HidInterface device, TabletId id)
        {
            return device.Vid == id.Vid && device.Pid == id.Pid && Decoder.Supports(id.Format)
                && (id.In == null || id.In == device.In) && (id.Out == null || id.Out == device.Out)
                && (id.Interface == null || device.Path.IndexOf("mi_" + id.Interface.Value.ToString("00"), StringComparison.OrdinalIgnoreCase) >= 0);
        }

        void Use(Match match, List<HidInterface> devices)
        {
            using (var stream = match.Device.Open())
            {
                Model = match.Model;
                if (stream == null) { SetState(TabletState.Busy); return; }
                WakeUp(stream, match.Device, match.Id);
                Firmware = Enumerable.Range(20, 5).Select(match.Device.ReadString).FirstOrDefault(s => s != null && Regex.IsMatch(s, @"^20\d\d/\d+/\d+$"));

                var extra = new List<HidStream>();
                foreach (var id in match.Model.Ids.Where(i => i.ButtonsOnly))
                {
                    var device = devices.FirstOrDefault(d => d.Path != match.Device.Path && Fits(d, id));
                    var buttons = device == null ? null : device.Open();
                    if (buttons == null) continue;
                    extra.Add(buttons);
                    WakeUp(buttons, device, id);
                    string format = id.Format;
                    int length = device.In;
                    new Thread(() => ReadAll(buttons, format, length)) { IsBackground = true, Name = "Tablet buttons" }.Start();
                }

                SetState(TabletState.Connected);
                ReadAll(stream, match.Id.Format, match.Device.In);
                foreach (var s in extra) s.Dispose();
                SetState(TabletState.NotFound);
            }
        }

        static void WakeUp(HidStream stream, HidInterface device, TabletId id)
        {
            foreach (int index in id.Wake ?? new List<int>()) device.ReadString(index);
            foreach (string command in id.Feature ?? new List<string>())
            {
                if (id.Delay > 0) Thread.Sleep(id.Delay);
                stream.SetFeature(Convert.FromBase64String(command));
            }
            foreach (string command in id.Output ?? new List<string>()) { stream.Write(Convert.FromBase64String(command)); Thread.Sleep(15); }
        }

        void ReadAll(HidStream stream, string format, int length)
        {
            var decoder = new Decoder(format);
            var buffer = new byte[Math.Max(length, 1)];
            int count;
            TabletReport report;
            while (stream.Read(buffer, out count))
                if (decoder.Decode(buffer, count, out report) && Report != null) Report(report);
        }

        void SetState(TabletState state)
        {
            if (State == state) return;
            State = state;
            if (StateChanged != null) StateChanged();
        }

        static string Describe(HidInterface pen, List<HidInterface> devices)
        {
            var lines = new List<string> { string.Format("USB {0:X4}:{1:X4}  {2}  {3}", pen.Vid, pen.Pid, pen.ReadString(1), pen.ReadString(2)) };
            foreach (var d in devices.Where(d => d.Vid == pen.Vid && d.Pid == pen.Pid))
                lines.Add(string.Format("usage {0:X4}/{1:X4}  in {2}  out {3}  feature {4}", d.UsagePage, d.Usage, d.In, d.Out, d.Feature));
            return string.Join(Environment.NewLine, lines);
        }
    }
}
