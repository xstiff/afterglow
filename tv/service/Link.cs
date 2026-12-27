using System;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Afterglow
{
    /// <summary>Sends the screen colours to the ESP32 and answers the settings screen.</summary>
    public sealed class Link
    {
        public const int BoardPort = 21325, SettingsPort = 21326;

        readonly Func<IScreen> findScreen;  // returns null while the picture cannot be read
        readonly Action<string> save;
        readonly HttpClient http = new HttpClient { Timeout = TimeSpan.FromSeconds(4) };
        volatile string address;
        volatile bool paused, boardAnswers, asked, screenFound;
        volatile int perSecond;

        public Link(string address, Func<IScreen> findScreen, Action<string> save)
        {
            this.address = IsLocal(address) ? address : "";
            this.findScreen = findScreen;
            this.save = save;
        }

        /// <summary>Set while the TV is off. The ESP32 turns the LEDs off by itself after two seconds.</summary>
        public bool Paused { set => paused = value; }

        public string Status =>
            address == "" ? "Enter the address of your ESP32."
            : !asked ? $"Looking for Afterglow at {address}…"
            : !boardAnswers ? $"Nothing answers at {address}. Check the address and that the ESP32 is on."
            : !screenFound ? "The ESP32 is connected, but this TV does not let Afterglow read the picture right now."
            : perSecond == 0 ? "Connected. Starting…"
            : $"Working. Sending colours {perSecond} times a second.";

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
                Match m = Regex.Match(json, "\"" + names[i] + "\"\\s*:\\s*(\\d+)");
                sides[i] = m.Success ? m.Groups[1].Value.Trim('0') != "" : i == Edges.Bottom;
            }
            return sides;
        }

        public Task Run(CancellationToken stop) => Task.WhenAll(SendColours(stop), AskBoard(stop), AnswerSettings(stop));

        volatile bool[] sides = { false, false, true, false };

        async Task SendColours(CancellationToken stop)
        {
            var edges = new Edges();
            var clock = Stopwatch.StartNew();
            long second = 0;
            int sent = 0;
            using (var udp = new UdpClient(AddressFamily.InterNetwork))
            {
                while (!stop.IsCancellationRequested)
                {
                    string to = address;
                    IScreen screen = null;
                    try
                    {
                        screen = paused || to == "" ? null : findScreen();
                        screenFound = screen != null;
                        if (screen != null)
                        {
                            edges.Use(sides);
                            for (int side = 0; side < 4 && !paused; side++)
                            {
                                if (!edges.Uses(side)) continue;
                                long began = clock.ElapsedMilliseconds;
                                await edges.Update(screen, side).ConfigureAwait(false);
                                byte[] packet = edges.Packet();
                                await udp.SendAsync(packet, packet.Length, to, BoardPort).ConfigureAwait(false);
                                sent++;
                                // At most 60 a second, which is as often as the picture changes.
                                int rest = (int)(16 - (clock.ElapsedMilliseconds - began));
                                if (rest > 0) await Task.Delay(rest).ConfigureAwait(false);
                            }
                        }
                    }
                    catch (Exception e) when (!(e is OutOfMemoryException))
                    {
                        Problem?.Invoke("sending: " + e.Message);  // for example no network just after switching on
                        screen = null;
                    }
                    if (clock.ElapsedMilliseconds - second >= 1000)
                    {
                        perSecond = (int)(sent * 1000L / (clock.ElapsedMilliseconds - second));
                        sent = 0;
                        second = clock.ElapsedMilliseconds;
                    }
                    if (screen == null || !Array.Exists(sides, s => s)) await Task.Delay(1000).ConfigureAwait(false);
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
                    try
                    {
                        string json = await http.GetStringAsync($"http://{from}/api/settings").ConfigureAwait(false);
                        if (from == address) { sides = SidesWithLeds(json); boardAnswers = true; asked = true; }
                    }
                    catch (Exception) when (from == address)
                    {
                        boardAnswers = false;  // keep sending: it may only be busy
                        asked = true;
                    }
                    catch (Exception) { }
                }
                for (int i = 0; i < 25 && from == address && !stop.IsCancellationRequested; i++) await Task.Delay(200).ConfigureAwait(false);
            }
        }

        // The settings screen is a separate app on this TV. It sends a new address, or nothing to only ask.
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
                        string wanted = Encoding.ASCII.GetString(got.Buffer);
                        if (IsLocal(wanted) && wanted != address)
                        {
                            boardAnswers = asked = false;
                            address = wanted;
                            save(wanted);
                        }
                        byte[] answer = Encoding.UTF8.GetBytes(address + "\n" + Status);
                        await udp.SendAsync(answer, answer.Length, got.RemoteEndPoint).ConfigureAwait(false);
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

        public event Action<string> Problem;
    }
}
