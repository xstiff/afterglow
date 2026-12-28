using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Afterglow
{
    /// <summary>Sends the screen colours to the ESP32, checks that they arrive, and answers the settings screen.</summary>
    public sealed class Link
    {
        public const int BoardPort = 21325, SettingsPort = 21326;
        public static readonly string Version = typeof(Link).Assembly.GetName().Version.ToString(3);

        readonly Func<IScreen> findScreen;  // returns null while the picture cannot be read
        readonly Action<string, string> save;
        readonly HttpClient http = new HttpClient { Timeout = TimeSpan.FromSeconds(4) };
        volatile string address, info = "";  // info: what the ESP32 last said about itself, empty for no answer
        volatile bool paused, screenSaver, send, autostart, sendSaver, asked, screenFound;
        volatile bool[] sides = { false, false, true, false };

        /// <param name="load">Reads a saved setting, null when it was never saved.</param>
        public Link(Func<IScreen> findScreen, Func<string, string> load, Action<string, string> save)
        {
            this.findScreen = findScreen;
            this.save = save;
            address = IsLocal(load("address")) ? load("address") : "";
            send = load("send") != "0";
            autostart = load("autostart") != "0";
            sendSaver = load("screensaver") == "1";
        }

        /// <summary>Set while the TV is off. The ESP32 turns the LEDs off by itself after two seconds.</summary>
        public bool Paused { set => paused = value; }

        /// <summary>Set while the TV shows its screen saver. Nothing is sent then, unless that is switched on.</summary>
        public bool ScreenSaver { set => screenSaver = value; }

        bool Resting => screenSaver && !sendSaver;

        public bool Autostart => autostart;
        public event Action AutostartChanged;
        public event Action<string> Problem;

        /// <summary>An address on the home network, so the picture's colours never leave it.</summary>
        public static bool IsLocal(string text)
        {
            if (!IPAddress.TryParse(text ?? "", out IPAddress ip) || ip.AddressFamily != AddressFamily.InterNetwork || ip.ToString() != text) return false;
            byte[] b = ip.GetAddressBytes();
            return b[0] == 10 || b[0] == 192 && b[1] == 168 || b[0] == 172 && b[1] >= 16 && b[1] < 32;
        }

        /// <summary>Which sides have LEDs, from the settings saved on the ESP32. The panel's default is the bottom only.</summary>
        public static bool[] SidesWithLeds(string json)
        {
            string[] names = { "top", "right", "bottom", "left" };
            var sides = new bool[4];
            for (int i = 0; i < 4; i++)
            {
                // Only the counts are plain numbers; the gaps use the same names for lists.
                string count = Find(json, names[i], "(\\d+)");
                sides[i] = count != "" ? count.Trim('0') != "" : i == Edges.Bottom;
            }
            return sides;
        }

        static string Find(string json, string name, string value) => Regex.Match(json, "\"" + name + "\"\\s*:\\s*" + value).Groups[1].Value;

        /// <summary>
        /// The whole way from the picture to the LEDs, in order. Each starts with + for good, - for a
        /// problem, or ? for not known yet. info is the ESP32's own report, empty when it does not answer.
        /// resting: the screen saver is on and its colours are not wanted.
        /// </summary>
        public static string[] Health(string address, bool send, bool asked, bool screenFound, string info, bool resting = false)
        {
            var lines = new List<string> { $"+TV service {Version} is running" };
            if (address == "")
            {
                lines.Add("-No ESP32 address yet");
                lines.Add("?TV picture not checked yet");
                lines.Add("?Colours not checked yet");
                lines.Add("?LED output not checked yet");
                return lines.ToArray();
            }

            bool answers = info != "";
            lines.Add(answers ? $"+ESP32 answers, version {Find(info, "version", "\"([^\"]*)\"")}" : asked ? $"-Nothing answers at {address}" : "?Looking for the ESP32");
            lines.Add(!send ? "?TV picture not in use, sending is off" : resting ? "?TV picture not in use, screen saver is on" : screenFound ? "+TV picture can be read" : !asked ? "?Checking the TV picture" : "-TV picture cannot be read right now");

            string source = Find(info, "source", "\"([^\"]*)\""), rate = Find(info, "tvFps", "(\\d+)");
            lines.Add(!send ? "?Sending colours is off"
                : resting ? "?Paused during the screen saver"
                : !answers ? "?Colours not checked yet"
                : source == "tv" && rate != "0" ? $"+Colours arrive, {rate} a second"
                : source == "panel" ? "?The Afterglow panel is controlling the LEDs"
                : screenFound ? "-Colours do not arrive at the ESP32" : "?Colours need the TV picture first");
            lines.Add(!answers ? "?LED output not checked yet"
                : Find(info, "output", "(true|false)") == "true" ? "+LED output is on" : "-No LED pin chosen in the Afterglow panel");
            return lines.ToArray();
        }

        public Task Run(CancellationToken stop) => Task.WhenAll(SendColours(stop), AskBoard(stop), AnswerSettings(stop));

        async Task SendColours(CancellationToken stop)
        {
            var edges = new Edges();
            var clock = new Stopwatch();
            using (var udp = new UdpClient(AddressFamily.InterNetwork))
            {
                while (!stop.IsCancellationRequested)
                {
                    string to = address;
                    IScreen screen = null;
                    try
                    {
                        screen = paused || Resting || !send || to == "" ? null : findScreen();
                        screenFound = screen != null;
                        if (screen != null)
                        {
                            edges.Use(sides);
                            clock.Restart();
                            await edges.Step(screen).ConfigureAwait(false);
                            byte[] packet = edges.Packet();
                            await udp.SendAsync(packet, packet.Length, to, BoardPort).ConfigureAwait(false);
                            // For a TV that needs no pause between reads: the LEDs show at most 100 a second.
                            int rest = (int)(10 - clock.ElapsedMilliseconds);
                            if (rest > 0) await Task.Delay(rest).ConfigureAwait(false);
                        }
                    }
                    catch (Exception e) when (!(e is OutOfMemoryException))
                    {
                        Problem?.Invoke("sending: " + e.Message);  // for example no network just after switching on
                        screen = null;
                    }
                    if (screen == null || !sides.Any(s => s)) await Task.Delay(500).ConfigureAwait(false);
                }
            }
        }

        async Task AskBoard(CancellationToken stop)
        {
            while (!stop.IsCancellationRequested)
            {
                string from = address;
                if (!paused && from != "")
                {
                    string said = "";
                    try
                    {
                        string settings = await http.GetStringAsync($"http://{from}/api/settings").ConfigureAwait(false);
                        said = await http.GetStringAsync($"http://{from}/api/info").ConfigureAwait(false);
                        if (from == address) sides = SidesWithLeds(settings);
                    }
                    catch (Exception) { }  // keep sending: it may only be busy
                    if (from == address) { info = said; asked = true; }
                }
                for (int i = 0; i < 10 && from == address && !stop.IsCancellationRequested; i++) await Task.Delay(200).ConfigureAwait(false);
            }
        }

        // The settings screen is a separate app on this TV. It sends name=value to change a setting, or
        // nothing to only ask, and always gets the settings and the health check back.
        async Task AnswerSettings(CancellationToken stop)
        {
            using (var udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, SettingsPort)))
            using (stop.Register(udp.Close))
            {
                while (!stop.IsCancellationRequested)
                {
                    try
                    {
                        UdpReceiveResult got = await udp.ReceiveAsync().ConfigureAwait(false);
                        Change(Encoding.ASCII.GetString(got.Buffer));
                        string answer = string.Join("\n", new[] { Version, address, autostart ? "1" : "0", send ? "1" : "0", sendSaver ? "1" : "0" }
                            .Concat(Health(address, send, asked, screenFound, info, Resting)));
                        byte[] bytes = Encoding.UTF8.GetBytes(answer);
                        await udp.SendAsync(bytes, bytes.Length, got.RemoteEndPoint).ConfigureAwait(false);
                    }
                    catch (Exception) when (stop.IsCancellationRequested) { return; }
                    catch (Exception e)
                    {
                        Problem?.Invoke("settings: " + e.Message);
                        await Task.Delay(200).ConfigureAwait(false);
                    }
                }
            }
        }

        void Change(string request)
        {
            int at = request.IndexOf('=');
            if (at < 0) return;
            string name = request.Substring(0, at), value = request.Substring(at + 1);
            bool on = value == "1";
            if (name == "address" && IsLocal(value))
            {
                if (value == address) return;
                asked = false;
                info = "";
                address = value;
            }
            else if (name == "send" && (on || value == "0")) send = on;
            else if (name == "screensaver" && (on || value == "0")) sendSaver = on;
            else if (name == "autostart" && (on || value == "0"))
            {
                autostart = on;
                AutostartChanged?.Invoke();
            }
            else return;
            save(name, value);
        }
    }
}
