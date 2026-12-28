using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace Afterglow
{
    /// <summary>
    /// Fills the screen with a test picture. A card in the middle shows what arrives at the ESP32 and what it
    /// sends to the LEDs; it stays clear of the edges, where the colours are read.
    /// </summary>
    class TestScreen
    {
        const int Patches = 16;

        readonly View all, bar;
        readonly ImageView rainbow;
        readonly View[] corners = new View[4], read = new View[Patches], leds = new View[Patches];
        readonly View dot;
        readonly TextLabel name, hint, verdict, numbers;
        readonly Tizen.NUI.Timer timer = new Tizen.NUI.Timer(16);
        readonly HttpClient http = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
        readonly Stopwatch clock = new Stopwatch();
        readonly float width, height;
        CancellationTokenSource stop;
        TestPicture measure;
        int picture = -1, ticks;
        // Written by the task that asks the ESP32
        volatile string info;
        volatile byte[] frame, output;

        public TestScreen(Window window, float unit, string pictures)
        {
            width = window.Size.Width;
            height = window.Size.Height;
            View Add(View parent, float x, float y, float w, float h, Color colour, float round = 0)
            {
                var view = new View { Position = new Position(x, y), Size = new Size(w, h), BackgroundColor = colour, CornerRadius = round };
                parent.Add(view);
                return view;
            }
            all = new View { Size = new Size(width, height), BackgroundColor = Color.Black, ClippingMode = ClippingModeType.ClipToBoundingBox };
            window.Add(all);
            float across = (float)Math.Sqrt(width * width + height * height) + 4;
            rainbow = new ImageView(pictures + "rainbow.png")
            {
                Size = new Size(across, across), PositionUsesPivotPoint = true, PivotPoint = PivotPoint.Center, ParentOrigin = ParentOrigin.Center,
            };
            all.Add(rainbow);
            for (int i = 0; i < 4; i++) corners[i] = Add(all, i % 2 * width / 2, i / 2 * height / 2, width / 2, height / 2, Rgb(TestPicture.CornerColour(i % 2 == 1, i / 2 == 1)));
            bar = Add(all, 0, 0, width / 8, height, Color.White);

            View card = Add(all, 510 * unit, 300 * unit, 900 * unit, 480 * unit, new Color("#0f1011"), 18 * unit);
            TextLabel Text(float size, float x, float y, float w, float h, string colour)
            {
                var label = new TextLabel("")
                {
                    Position = new Position(x * unit, y * unit), Size = new Size(w * unit, h * unit), PixelSize = size * unit, TextColor = new Color(colour),
                    VerticalAlignment = VerticalAlignment.Center, MultiLine = true,
                };
                card.Add(label);
                return label;
            }
            name = Text(42, 40, 20, 820, 60, "#f7f8f8");
            hint = Text(28, 40, 80, 820, 110, "#d0d6e0");
            Text(26, 40, 205, 200, 40, "#8a8f98").Text = "TV reads";
            Text(26, 40, 255, 200, 40, "#8a8f98").Text = "LEDs show";
            for (int i = 0; i < Patches; i++)
            {
                read[i] = Add(card, (240 + i * 39) * unit, 205 * unit, 35 * unit, 40 * unit, Color.Black, 6 * unit);
                leds[i] = Add(card, (240 + i * 39) * unit, 255 * unit, 35 * unit, 40 * unit, Color.Black, 6 * unit);
            }
            dot = Add(card, 40 * unit, 338 * unit, 20 * unit, 20 * unit, Color.Black, 10 * unit);
            verdict = Text(28, 80, 308, 780, 80, "#f7f8f8");
            numbers = Text(26, 40, 388, 820, 40, "#d0d6e0");
            Text(24, 40, 428, 820, 40, "#8a8f98").Text = "Left and right change the picture. Back closes it.";
            all.Hide();
            timer.Tick += (s, e) => { Draw(); return true; };
        }

        static Color Rgb(byte[] c) => new Color(c[0] / 255f, c[1] / 255f, c[2] / 255f, 1);

        public void Show(int chosen, string address)
        {
            if (chosen == picture) return;
            bool open = picture >= 0;
            picture = chosen;
            measure = new TestPicture();
            clock.Restart();
            Visible(rainbow, chosen == TestPicture.Rainbow);
            Visible(bar, chosen == TestPicture.Bar);
            foreach (View c in corners) Visible(c, chosen == TestPicture.Corners);
            hint.Text = TestPicture.Hints[chosen];
            Draw();
            if (open) return;
            info = null;
            frame = output = null;
            all.Show();
            all.RaiseToTop();
            timer.Start();
            stop = new CancellationTokenSource();
            CancellationToken token = stop.Token;
            Task.Run(() => Ask(address, token));
        }

        public void Hide()
        {
            if (picture < 0) return;
            picture = -1;
            stop.Cancel();
            timer.Stop();
            all.Hide();
        }

        static void Visible(View view, bool on) { if (on) view.Show(); else view.Hide(); }

        async Task Ask(string address, CancellationToken token)
        {
            for (int i = 0; !token.IsCancellationRequested; i++)
            {
                try
                {
                    TestPicture now = measure;
                    double before = clock.Elapsed.TotalSeconds;
                    byte[] got = await http.GetByteArrayAsync($"http://{address}/api/leds").ConfigureAwait(false);
                    // The ESP32 answered about halfway between asking and getting the answer.
                    double at = (before + clock.Elapsed.TotalSeconds) / 2;
                    if (picture == TestPicture.Flash && now == measure && got.Length > 0) now.Seen(at, got.Average(b => (double)b) * 4 / 3);
                    output = got;
                    if (i % 4 == 0) frame = await http.GetByteArrayAsync($"http://{address}/api/frame").ConfigureAwait(false);
                    if (i % 20 == 0) info = await http.GetStringAsync($"http://{address}/api/info").ConfigureAwait(false);
                    await Task.Delay(picture == TestPicture.Flash ? 5 : 40, token).ConfigureAwait(false);
                }
                catch (Exception) when (token.IsCancellationRequested) { return; }
                catch (Exception)
                {
                    info = "";
                    frame = output = null;
                    i = -1;
                    await Task.Delay(500).ConfigureAwait(false);
                }
            }
        }

        void Draw()
        {
            double t = clock.Elapsed.TotalSeconds;
            if (picture == TestPicture.Rainbow) rainbow.Orientation = new Rotation(new Radian((float)(t / TestPicture.TurnSeconds % 1 * 2 * Math.PI)), Vector3.ZAxis);
            if (picture == TestPicture.Bar) bar.PositionX = (float)(t / TestPicture.SweepSeconds % 1 * (width + bar.SizeWidth) - bar.SizeWidth);
            all.BackgroundColor = picture == TestPicture.Colours ? Rgb(TestPicture.StepColour(t)) : picture == TestPicture.Flash && TestPicture.FlashOn(t) ? Color.White : Color.Black;
            if (ticks++ % 6 != 0) return;

            name.Text = TestPicture.Names[picture] + (picture == TestPicture.Colours ? ": " + TestPicture.StepName(t).ToLowerInvariant() : "");
            List<(double X, double Y, byte[] Rgb)> samples = TestPicture.Samples(frame);
            byte[] shown = output;
            int count = shown == null ? 0 : shown.Length / 4;
            for (int i = 0; i < Patches; i++)
            {
                read[i].BackgroundColor = samples.Count == 0 ? Color.Black : Rgb(samples[i * samples.Count / Patches].Rgb);
                int at = i * count / Patches * 4;
                leds[i].BackgroundColor = count == 0 ? Color.Black : Rgb(Enumerable.Range(0, 3).Select(k => ForScreen(shown[at + k] + shown[at + 3])).ToArray());
            }
            string said = TestPicture.Verdict(info, TestPicture.Fits(picture, t, samples));
            dot.BackgroundColor = new Color(said[0] == '+' ? "#4cc26a" : said[0] == '-' ? "#ff7b72" : "#8a8f98");
            verdict.Text = said.Substring(1);
            numbers.Text = TestPicture.Numbers(info) + (picture != TestPicture.Flash ? "" : measure.Delay > 0 ? $"   ·   about {measure.Delay} ms from the picture to the LEDs" : "   ·   measuring the delay…");
        }

        // LEDs need much smaller numbers than a screen for the same brightness.
        static byte ForScreen(int led) => (byte)(255 * Math.Pow(Math.Min(255, led) / 255.0, 1 / 2.2));
    }
}
