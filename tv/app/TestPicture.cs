using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Afterglow
{
    /// <summary>What the test pictures show, and whether the colours on the board fit. Without any drawing.</summary>
    public sealed class TestPicture
    {
        public const int Rainbow = 0, Colours = 1, Corners = 2, Bar = 3, Flash = 4, Count = 5;

        public static readonly string[] Names = { "Spinning rainbow", "Colours", "Corners", "Moving bar", "Flash" };
        public static readonly string[] Hints =
        {
            "The colours on the wall should turn together with the picture.",
            "The whole strip should be red, then green, blue and white. Other colours? Change the colour order in the panel.",
            "Red is bottom left, yellow bottom right, green top left, blue top right. Mixed up? Change the start or direction in the panel.",
            "The light should move from left to right with the bar.",
            "The strip should go on and off with the picture.",
        };

        static readonly (string Name, byte[] Rgb)[] Steps =
        {
            ("Red", new byte[] { 255, 0, 0 }), ("Green", new byte[] { 0, 255, 0 }), ("Blue", new byte[] { 0, 0, 255 }), ("White", new byte[] { 255, 255, 255 }),
        };
        public const double StepSeconds = 2, FlashSeconds = 1, SweepSeconds = 4, TurnSeconds = 8;
        const double Settled = .8;  // seconds after a change before colours are compared

        public static string StepName(double t) => Steps[(int)(t / StepSeconds) % Steps.Length].Name;
        public static byte[] StepColour(double t) => Steps[(int)(t / StepSeconds) % Steps.Length].Rgb;
        public static bool FlashOn(double t) => (int)(t / FlashSeconds) % 2 == 0;
        public static byte[] CornerColour(bool right, bool bottom) =>
            bottom ? right ? new byte[] { 255, 200, 0 } : new byte[] { 255, 0, 0 } : right ? new byte[] { 0, 0, 255 } : new byte[] { 0, 255, 0 };

        /// <summary>The samples in a packet of the TV service with their place on the screen, or none.</summary>
        public static List<(double X, double Y, byte[] Rgb)> Samples(byte[] packet)
        {
            var found = new List<(double, double, byte[])>();
            if (packet == null || packet.Length < 7 || packet[0] != 'A' || packet[1] != 'G' || packet[2] != 1) return found;
            if (packet.Length != 7 + 3 * (packet[3] + packet[4] + packet[5] + packet[6])) return found;
            int at = 7;
            for (int side = 0; side < 4; side++)
            {
                for (int i = 0; i < packet[3 + side]; i++, at += 3)
                {
                    double along = (i + .5) / packet[3 + side];
                    var rgb = new[] { packet[at], packet[at + 1], packet[at + 2] };
                    found.Add(side == 0 ? (along, 0.0, rgb) : side == 1 ? (1.0, along, rgb) : side == 2 ? (along, 1.0, rgb) : (0.0, along, rgb));
                }
            }
            return found;
        }

        /// <summary>True or false when the read colours can be compared with the picture, null when not (now).</summary>
        public static bool? Fits(int picture, double t, List<(double X, double Y, byte[] Rgb)> samples)
        {
            if (samples.Count == 0) return null;
            if (picture == Colours) return t % StepSeconds < Settled ? (bool?)null : samples.All(s => Alike(s.Rgb, StepColour(t)));
            // Next to the middle a spot can see both colours.
            if (picture == Corners) return t < Settled ? (bool?)null : samples.All(s => Math.Abs(s.X - .5) < .1 || Math.Abs(s.Y - .5) < .1 || Alike(s.Rgb, CornerColour(s.X > .5, s.Y > .5)));
            return null;
        }

        // The TV's picture mode changes colours, so only compare which parts of it are strong.
        static bool Alike(byte[] read, byte[] shown)
        {
            int most = read.Max();
            if (most < 40) return false;
            for (int i = 0; i < 3; i++) if (shown[i] == 255 && read[i] < most * .55 || shown[i] == 0 && read[i] > most * .55) return false;
            return true;
        }

        /// <summary>What is wrong or right, starting with +, - or ? like the health check. info is the ESP32's report.</summary>
        public static string Verdict(string info, bool? fits)
        {
            if (info == null) return "?Asking the ESP32…";
            if (info == "") return "-The ESP32 does not answer.";
            string mode = Regex.Match(info, "\"mode\"\\s*:\\s*\"([^\"]*)\"").Groups[1].Value;
            if (mode != "" && mode != "tv") return $"-The lights are set to {mode}. Choose TV in the Afterglow panel.";
            if (Regex.IsMatch(info, "\"output\"\\s*:\\s*false")) return "-No LED pin is chosen in the Afterglow panel.";
            if (!Regex.IsMatch(info, "\"source\"\\s*:\\s*\"tv\"")) return "-No colours arrive at the ESP32. Is Send colours on?";
            if (fits == false) return "-The colours that arrive are not those of the picture.";
            return (fits == true ? "+The right colours arrive." : "+Colours arrive.") + " Strip dark? Check its power and data wire.";
        }

        public static string Numbers(string info)
        {
            string Find(string name) => Regex.Match(info ?? "", "\"" + name + "\"\\s*:\\s*([0-9.]+)").Groups[1].Value;
            return Find("tvFps") == "" ? "" : $"{Find("tvFps")} updates a second" + (Find("watts") == "" ? "" : $"   ·   about {Find("watts")} W");
        }

        // --- Flash: how long from the picture to the LEDs ---
        readonly List<double> delays = new List<double>();
        double low = 255, high;
        int measured = -1;

        /// <summary>Takes how bright the LEDs were (0-255) at t seconds.</summary>
        public void Seen(double t, double level)
        {
            low = Math.Min(low, level);
            high = Math.Max(high, level);
            int step = (int)(t / FlashSeconds);
            if (high - low < 10 || step == measured || step == 0) return;
            if (level > (low + high) / 2 != FlashOn(t)) return;
            measured = step;
            if (step < 3) return;  // until both levels are known
            delays.Add((t - step * FlashSeconds) * 1000);
            if (delays.Count > 9) delays.RemoveAt(0);
        }

        /// <summary>Milliseconds from the picture to the LEDs, 0 when not known yet.</summary>
        public int Delay => delays.Count < 3 ? 0 : (int)delays.OrderBy(d => d).ElementAt(delays.Count / 2);
    }
}
