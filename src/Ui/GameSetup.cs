using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Penchant.Core;

namespace Penchant.Ui
{
    /// <summary>Matches game mode to a game and a hand, then lets the aim trainer pick the best speed.</summary>
    class GameSetup : StepWindow
    {
        const int Sweeps = 3, Presses = 4;

        static readonly Dictionary<string, string> Programs = new Dictionary<string, string> {
            { "Fortnite", "FortniteClient-Win64-Shipping" }, { "Valorant", "VALORANT-Win64-Shipping" }, { "Counter-Strike 2", "cs2" }, { "Apex Legends", "r5apex" }, { "Overwatch 2", "Overwatch" } };

        readonly List<double> sweeps = new List<double>(), presses = new List<double>(), slides = new List<double>();
        readonly Profile game, before;
        readonly int activeBefore;
        readonly bool isNew;
        double sweepFrom, sweepTo, peak, found;
        bool sweeping, finished, wantsSqueeze;

        public GameSetup(Host host) : base(host, "Game mode setup", "Cancel", "Turn game mode on")
        {
            activeBefore = S.Active;
            var existing = host.GameProfile ?? S.ParkedGame;
            isNew = host.GameProfile == null;
            game = existing ?? Settings.GameProfile();
            before = new Profile { GameName = game.GameName, GameSens = game.GameSens, GameTurn = game.GameTurn, GameSqueeze = game.GameSqueeze };
            if (isNew) host.SetGameMode(game);      // the trainer needs it; taken away again if this is cancelled
            Steps = Build();
            Watch = delegate { if (sweeping && Host.Now - last.Time > 0.12) EndSweep(); };
            Closed += delegate
            {
                if (finished) return;
                game.GameName = before.GameName; game.GameSens = before.GameSens; game.GameTurn = before.GameTurn; game.GameSqueeze = before.GameSqueeze;
                if (isNew) { host.SetGameMode(null); if (existing == null) S.ParkedGame = null; }
                host.Save();
            };
            Show(0);
        }

        List<Step> Build()
        {
            return new List<Step> {
                new Step { Title = "Game mode", Text = "The pen turns your view the way a mouse does. Touch to aim, lift and it stops dead, so you can put the pen back in the middle without your view moving.", Show = Overview, Done = () => Host.Tablet.State == Tablets.TabletState.Connected },
                new Step { Title = "Which game?", Text = "Type the sensitivity exactly as it is in the game's own settings, and leave it like that there. Penchant does the matching.", Show = Choose, Done = () => true },
                new Step { Title = "Turn around", Text = "Touch down on the left and sweep right as far as feels easy, then lift. Three times. One sweep will turn you halfway round.", Show = () => { sweeps.Clear(); return Counter(Sweeps, () => sweeps.Count); }, Sample = Sweep, Done = () => sweeps.Count >= Sweeps, Taps = true, Needed = true },
                new Step { Title = "Squeeze to shoot", Text = "Optional. Slide the pen around, and press hard four times while it's still sliding. If the difference is clear you can shoot without a button, which is quicker on tablets that lag when a pen button is pressed.", Show = () => { presses.Clear(); slides.Clear(); return Counter(Presses, () => presses.Count); }, Sample = Squeeze, Done = () => presses.Count >= Presses, Taps = true },
                new Step { Title = "Find your speed", Text = "Three short rounds in the shooting range, each at a different speed. Your scores decide.", Show = Range, Done = () => found > 0 },
                new Step { Title = "Your game settings", Text = "Compared with the ones everyone starts with. They're under Pointer whenever game mode is active.", Show = Compare, Done = () => true } };
        }

        protected override string Praise { get { return index > 1 && index < Steps.Count - 1 ? "Got it." : ""; } }

        protected override void Completed()
        {
            finished = true;
            string program;
            if (Programs.TryGetValue(game.GameName, out program) && !game.Apps.Contains(program))
            {
                foreach (string other in Programs.Values) game.Apps.Remove(other);
                game.Apps.Add(program);
            }
            Host.Save();
            Host.Notice.Say("\uE7FC", "Game mode is on" + (program != null ? ". It starts by itself in " + game.GameName : ". Choose it under Modes in the circle menu"), 4);
        }

        void Sweep(Sample s)
        {
            if (s.RawPressure == 0) { if (sweeping) EndSweep(); return; }
            if (!sweeping) { sweeping = true; sweepFrom = sweepTo = s.X; }
            sweepFrom = Math.Min(sweepFrom, s.X);
            sweepTo = Math.Max(sweepTo, s.X);
        }

        void EndSweep()
        {
            sweeping = false;
            if (sweepTo - sweepFrom > 12 && sweeps.Count < Sweeps) sweeps.Add(sweepTo - sweepFrom);
            if (sweeps.Count == Sweeps) game.GameTurn = Math.Round(Math.Max(5, sweeps.Average() * 2 / 10), 1);
        }

        void Squeeze(Sample s)
        {
            if (s.RawPressure == 0) { peak = 0; return; }
            double usual = slides.Count < 60 ? 100 : slides.OrderBy(p => p).ElementAt(slides.Count / 2);
            bool high = s.Pressure > Math.Max(usual * 1.7, 35);
            if (!high) { if (peak > 0 && presses.Count < Presses) presses.Add(peak); peak = 0; if (slides.Count < 3000) slides.Add(s.Pressure); }
            else peak = Math.Max(peak, s.Pressure);
            if (presses.Count == Presses) { game.GameSqueeze = Fit(slides, presses); wantsSqueeze = game.GameSqueeze > 0; }
        }

        internal static double Fit(IList<double> slides, IList<double> presses)
        {
            double usual = slides.OrderBy(p => p).ElementAt((int)(slides.Count * 0.95)), firm = presses.Min();
            return firm > usual * 1.2 ? Math.Round(usual + (firm - usual) * 0.5) : 0;
        }

        // ---- showing ----

        UIElement Overview()
        {
            frame = null;
            return Centre(new StackPanel
            {
                Width = 500,
                Children = {
                    Kit.Card(Kit.Row("Aim", "Touch and slide. No acceleration, no dead zone", null, "\uE7FC")),
                    Kit.Card(Kit.Row("Shoot and zoom", "Pen button 1 and 2, or squeeze to shoot", null, "\uE962")),
                    Kit.Card(Kit.Row("Menus", "When the game shows a cursor, the pen is a touchpad again", null, "\uE700")),
                    Kit.Note("Some competitive games ignore or don't allow input from tablet software. Check your game's rules before playing ranked.") }
            });
        }

        UIElement Choose()
        {
            frame = null;
            var names = GameInfo.All.Select(g => (object)g.Name).ToArray();
            var box = new TextBox { Text = game.GameSens.ToString(CultureInfo.CurrentCulture), Width = 120 };
            box.TextChanged += delegate { double v; if (double.TryParse(box.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out v) && v > 0) game.GameSens = v; };
            string unit = game.GameName == "Fortnite" ? "The X-axis percentage, for example 8" : game.GameName == "Another game" ? "Leave it at 1 and adjust the turn distance if you're not sure" : "The number from the game's mouse settings";
            var stack = Kit.Stack(
                Kit.Choice("Game", null, names, Array.IndexOf(names, game.GameName), i => { game.GameName = (string)names[i]; game.GameSens = GameInfo.All[i].Usual; stage.Content = Choose(); }),
                Kit.Card(Kit.Row("Sensitivity in the game", unit, box)));
            stack.Width = 460;
            return Centre(stack);
        }

        UIElement Range()
        {
            frame = null;
            var status = Kit.Text(found > 0 ? "Best for you: " + game.GameTurn.ToString("0.0") + " cm for a full turn." : "About a minute and a half. Click with pen button 1" + (wantsSqueeze ? ", or squeeze." : "."), 14);
            status.TextAlignment = TextAlignment.Center;
            status.Margin = new Thickness(0, 0, 0, 14);
            var go = Kit.Button(found > 0 ? "Play again" : "Open the shooting range", () => Host.RunTrainer(true, gain =>
            {
                found = gain;
                game.GameTurn = Math.Round(Math.Max(3, game.GameTurn / gain), 1);
                if (index == 4) stage.Content = Range();
            }), found == 0);
            go.HorizontalAlignment = HorizontalAlignment.Center;
            return Centre(Kit.Stack(status, go));
        }

        UIElement Compare()
        {
            frame = null;
            var basic = new Profile();
            var grid = new Grid { Width = 560 };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
            Line(grid, "", null, new[] { "Basic", "Yours" }, 1, true);
            Line(grid, "Full turn", sweeps.Count == 0 ? "not measured" : "you sweep " + sweeps.Average().ToString("0") + " mm" + (found > 0 ? ", then tuned in the range" : ""), new[] { basic.GameTurn.ToString("0.0") + " cm", game.GameTurn.ToString("0.0") + " cm" }, 1, false);
            Line(grid, "Game", "sensitivity " + game.GameSens.ToString("0.###"), new[] { "", game.GameName }, 1, false);
            Line(grid, "Squeeze to shoot", presses.Count < Presses ? "not measured" : game.GameSqueeze == 0 ? "too close to your normal pressure" : "above your normal pressure", new[] { "Off", game.GameSqueeze == 0 ? "Off" : game.GameSqueeze.ToString("0") + "%" }, 1, false);
            var stack = Kit.Stack(grid);
            if (game.GameSqueeze > 0)
            {
                double level = game.GameSqueeze;
                var use = Kit.Switch("Use squeeze to shoot", null, true, v => game.GameSqueeze = v ? level : 0);
                use.Margin = new Thickness(0, 14, 0, 0);
                stack.Children.Add(use);
            }
            return Centre(stack);
        }

        /// <summary>For screenshots.</summary>
        internal void Pretend()
        {
            sweeps.AddRange(new[] { 58.0, 63, 61 });
            presses.AddRange(new[] { 80.0, 85, 88, 90 });
            game.GameTurn = 11.4; game.GameSqueeze = 66; found = 1.07;
        }
    }
}
