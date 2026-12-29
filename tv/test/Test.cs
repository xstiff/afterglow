// dotnet run --project tv/test               checks everything that does not need a TV
// dotnet run --project tv/test 192.168.1.50  then sends a moving pattern to a real board for 10 seconds
using System;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Afterglow;

class FakeScreen : IScreen
{
    public Func<double, double, byte[]> Colour;
    public int Reads;
    public int Slots { get; set; } = 3;
    public async Task<byte[][]> Read((double X, double Y)[] points)
    {
        Check.That(points.Length > 0 && points.Length <= Slots, "too many points at once");
        Reads++;
        await Task.Delay(1);
        return points.Select(p => Colour(p.X, p.Y)).ToArray();
    }
}

static class Check
{
    public static void That(bool ok, string what)
    {
        if (ok) return;
        Console.Error.WriteLine("FAILED: " + what);
        Environment.Exit(1);
    }

    static string Here([System.Runtime.CompilerServices.CallerFilePath] string path = "") => System.IO.Path.GetDirectoryName(path);

    static async Task Main(string[] args)
    {
        // Packet: counts by side, colours left to right and top to bottom
        var screen = new FakeScreen { Colour = (x, y) => new[] { (byte)(x * 255), (byte)(y * 255), (byte)7 } };
        var edges = new Edges();
        edges.Use(new[] { true, true, true, true });
        async Task Rounds(int n) { for (int i = 0; i < n; i++) await edges.Step(screen); }
        await Rounds(12);  // 3 groups a side with 3 slots, taking turns
        byte[] p = edges.Packet();
        That(p.Take(7).SequenceEqual(new byte[] { 65, 71, 1, 6, 4, 6, 4 }) && p.Length == 7 + 20 * 3, "packet header");
        That(p[7] < p[7 + 5 * 3] && p[8] == 12, "top runs left to right near the top");
        That(p[7 + 6 * 3 + 1] < p[7 + 9 * 3 + 1] && p[7 + 6 * 3] == 242, "right runs top to bottom near the right");

        // Only the sides with LEDs
        edges.Use(new[] { false, false, true, false });
        That(edges.Packet().Length == 7 + 6 * 3 && edges.Packet()[5] == 6, "bottom only");

        // Black bars: read further in, and return to the edge when the bar goes away
        double bar = .12;
        screen.Colour = (x, y) => y > 1 - bar ? new byte[3] : new byte[] { 200, 100, 50 };
        await Rounds(6);
        That(edges.Packet()[7] == 200, "looks above a black bar");
        bar = 0;
        screen.Colour = (x, y) => y > .9 ? new byte[] { 9, 90, 9 } : new byte[] { 200, 100, 50 };
        await Rounds(3 * 4 + 3);
        That(edges.Packet()[8] == 90, "returns to the edge");

        // A dark scene is dark, and unreadable points keep their colour
        screen.Colour = (x, y) => null;
        await Rounds(3);
        That(edges.Packet()[8] == 90, "keeps the last colour");
        screen.Colour = (x, y) => new byte[3];
        await Rounds(3);
        That(edges.Packet().Skip(7).All(b => b == 0), "dark scene");

        // Every step already shows something new, whatever number of points the TV reads at once
        foreach (int slots in new[] { 1, 2, 3, 5, 8, 20 })
        {
            var one = new Edges();
            var all = new FakeScreen { Slots = slots, Colour = (x, y) => new byte[] { 50, 60, 70 } };
            one.Use(new[] { true, true, true, true });
            await one.Step(all);
            That(one.Packet().Skip(7).Count(b => b == 50) == (6 + (6 + slots - 1) / slots - 1) / ((6 + slots - 1) / slots), "one step, slots " + slots);
            for (int i = 0; i < 4 * 8; i++) await one.Step(all);
            That(one.Packet().Skip(7).All(b => b >= 50), "all points read, slots " + slots);
        }

        // The TV hands over the colours of a new place late, and not always both at once: until then a
        // spot gives the previous place or black. None of that may reach the LEDs.
        var places = new[] { (.1, .1), (.9, .1), (.1, .9), (.9, .9), (.5, .1), (.5, .9) };
        int Tone(int x, int y) => 200 + x * 5 + y * 3;  // what the still picture shows there, 0 to 1023
        var now = new (int X, int Y)[2]; var old = new (int X, int Y)[2]; var ready = new double[2];
        var clock = System.Diagnostics.Stopwatch.StartNew();
        int moves = 0;
        var tv2 = new Screen(new Screen.Limits { Slots = 2, SettleMs = 20, Width = 100, Height = 100 },
            (slot, x, y) => { old[slot] = now[slot]; now[slot] = (x, y); ready[slot] = clock.Elapsed.TotalMilliseconds + (++moves % 5 < 2 ? 17 : 8); return 0; },
            (int slot, out Screen.Pixel pixel) =>
            {
                var at = clock.Elapsed.TotalMilliseconds >= ready[slot] ? now[slot] : old[slot];
                int v = at == now[slot] || moves % 3 > 0 ? Tone(at.X, at.Y) : 0;
                pixel = new Screen.Pixel { R = v, G = v, B = v };
                return 0;
            });
        int wrong = 0;
        for (int i = 0; i < 90; i++)
        {
            var two = new[] { places[i * 2 % 6], places[i * 2 % 6 + 1] };
            byte[][] got = await tv2.Read(two);
            for (int k = 0; k < 2; k++) if (got[k][0] != Tone((int)(two[k].Item1 * 100), (int)(two[k].Item2 * 100)) >> 2) wrong++;
        }
        That(wrong == 0, wrong + " colours from another place or black");

        That(Link.SidesWithLeds("{}").SequenceEqual(new[] { false, false, true, false }), "default side");
        That(Link.SidesWithLeds("{\"gaps\":{\"top\":[1,2],\"left\":[0,0]},\"top\":0,\"right\":40, \"bottom\": 0,\"left\":100}").SequenceEqual(new[] { false, true, false, true }), "sides from settings");
        foreach (string good in new[] { "192.168.1.50", "10.0.0.1", "172.16.0.9" }) That(Link.IsLocal(good), good);
        foreach (string bad in new[] { null, "", "8.8.8.8", "172.32.0.1", "192.168.1", "192.168.1.1\n", "192.168.001.1", "::1" }) That(!Link.IsLocal(bad), "rejects " + bad);

        var menu = new Menu { Address = "192.168.10.1" };
        menu.Edit();
        foreach (string key in new[] { "Down", "Down", "Up", "1", "9", "Left", "Up" }) That(menu.Press(key) == "", key);
        That(menu.Press("Red") == null && menu.Press("Return") == "address=192.168.11.19", "address entry: " + menu.Address);
        menu.Edit(); menu.Press("Up"); menu.Press("XF86Back");
        That(menu.Address == "192.168.11.19" && !menu.Editing && menu.Press("XF86Back") == null, "back cancels, then leaves");
        menu.Press("Down");
        That(menu.Press("Return") == "autostart=0" && menu.Press("Return") == "autostart=1", "autostart tick box");
        menu.Press("Down");
        That(menu.Press("Return") == "send=0" && !menu.Send, "send tick box");

        menu.Press("Down");
        That(!menu.Saver && menu.Press("Return") == "screensaver=1" && menu.Press("Return") == "screensaver=0", "screen saver tick box starts off");
        menu.Press("Down");
        That(menu.Press("Return") == "" && menu.Testing && menu.Picture == 0, "opens the test pictures");
        That(menu.Press("Left") == "" && menu.Picture == TestPicture.Count - 1 && menu.Press("Return") == "" && menu.Picture == 0, "left and OK go round");
        That(menu.Press("XF86Back") == "" && !menu.Testing && menu.Press("XF86Back") == null, "back closes the picture, then leaves");

        // Test pictures: reads what the TV service sends, and compares it with the picture
        That(TestPicture.Names.Length == TestPicture.Count && TestPicture.Hints.Length == TestPicture.Count, "every picture has a name and a hint");
        byte[] Send(Func<double, double, byte[]> colour)
        {
            var e = new Edges();
            e.Use(new[] { true, true, true, true });
            var s = new FakeScreen { Slots = 8, Colour = colour };
            for (int i = 0; i < 4; i++) e.Step(s).Wait();
            return e.Packet();
        }
        That(TestPicture.Samples(Send((x, y) => new byte[3])).Count == 20 && TestPicture.Samples(new byte[] { 65, 71, 1, 8, 0, 0, 0 }).Count == 0 && TestPicture.Samples(null).Count == 0, "samples of a packet");
        var corners = TestPicture.Samples(Send((x, y) => TestPicture.CornerColour(x > .5, y > .5)));
        var swapped = TestPicture.Samples(Send((x, y) => TestPicture.CornerColour(x < .5, y > .5)));
        That(TestPicture.Fits(TestPicture.Corners, 5, corners) == true && TestPicture.Fits(TestPicture.Corners, 5, swapped) == false, "corners");
        for (int i = 0; i < 4; i++)
        {
            double at = i * TestPicture.StepSeconds + 1;
            var dim = TestPicture.Samples(Send((x, y) => TestPicture.StepColour(at).Select(v => (byte)(v * .6 + 20)).ToArray()));
            That(TestPicture.Fits(TestPicture.Colours, at, dim) == true && TestPicture.Fits(TestPicture.Colours, at + 2, dim) == false, "colour " + TestPicture.StepName(at));
        }
        That(TestPicture.Fits(TestPicture.Colours, 2.1, corners) == null && TestPicture.Fits(TestPicture.Rainbow, 5, corners) == null, "not compared while changing");
        const string tv = "{\"output\":true,\"tvFps\":59,\"source\":\"tv\",\"watts\":6.1,\"mode\":\"tv\"}";
        That(TestPicture.Verdict(tv, true)[0] == '+' && TestPicture.Verdict(tv, false)[0] == '-' && TestPicture.Verdict("", null)[0] == '-' && TestPicture.Verdict(null, null)[0] == '?', "verdicts");
        That(TestPicture.Verdict(tv.Replace("\"mode\":\"tv\"", "\"mode\":\"ledfx\""), true).Contains("ledfx") && TestPicture.Verdict(tv.Replace("true", "false"), true)[0] == '-', "says what is wrong");
        That(TestPicture.Numbers(tv).StartsWith("59 ") && TestPicture.Numbers(tv).EndsWith("about 6.1 W") && TestPicture.Numbers("") == "", "numbers");
        var flash = new TestPicture();
        for (double at = 0; at < 9; at += .02) flash.Seen(at, TestPicture.FlashOn(Math.Max(0, at - .13)) ? 200 : 5);
        That(flash.Delay >= 130 && flash.Delay <= 150, "delay " + flash.Delay);

        string manifest = System.IO.File.ReadAllText(System.IO.Path.Combine(Here(), "../app/tizen-manifest.xml"));
        That(manifest.Contains($" version=\"{Link.Version}\""), "same version in the manifest: " + Link.Version);

        // Health check: + good, - problem, ? not known
        string Signs(params string[] lines) => string.Concat(lines.Select(l => l[0]));
        const string live = "{\"version\":\"0.2.0\",\"output\":true,\"tvFps\":55,\"source\":\"tv\"}";
        That(Signs(Link.Health("", true, false, false, "")) == "+-???", "health without an address");
        That(Signs(Link.Health("10.0.0.2", true, false, true, "")) == "+?+??", "health while looking");
        That(Signs(Link.Health("10.0.0.2", true, false, false, "")) == "+????", "no problem shown before checking");
        That(Signs(Link.Health("10.0.0.2", true, true, true, "")) == "+-+??", "health without an answer");
        That(Signs(Link.Health("10.0.0.2", true, true, true, live)) == "+++++", "health when all works");
        That(Link.Health("10.0.0.2", true, true, true, live)[1].EndsWith("0.2.0"), "shows the ESP32's version");
        That(Signs(Link.Health("10.0.0.2", true, true, true, live.Replace("\"tv\"", "\"none\""))) == "+++-+", "health when colours are lost");
        That(Signs(Link.Health("10.0.0.2", true, true, false, live.Replace("\"tv\"", "\"none\"").Replace("true", "false"))) == "++-?-", "health without picture and pin");
        That(Signs(Link.Health("10.0.0.2", false, true, false, live)) == "++??+", "health with sending off");
        That(Signs(Link.Health("10.0.0.2", true, true, false, live.Replace("\"tv\"", "\"none\""), true)) == "++??+", "health during the screen saver");

        // The service, talking to its settings screen
        var saved = new System.Collections.Generic.Dictionary<string, string>();
        int alarms = 0;
        using var stop = new CancellationTokenSource();
        var link = new Link(() => screen, name => saved.TryGetValue(name, out string v) ? v : null, (name, value) => saved[name] = value);
        link.Problem += Console.WriteLine;
        link.AutostartChanged += () => alarms++;
        Task running = link.Run(stop.Token);
        using var udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        udp.Client.ReceiveTimeout = 3000;
        udp.Connect(IPAddress.Loopback, Link.SettingsPort);
        string[] Ask(string text)
        {
            udp.Send(Encoding.ASCII.GetBytes(text), text.Length);
            IPEndPoint from = null;
            return Encoding.UTF8.GetString(udp.Receive(ref from)).Split('\n');
        }
        That(string.Join("|", Ask("").Take(5)) == Link.Version + "||1|1|0" && Ask("").Length == 10, "first answer");
        foreach (string bad in new[] { "address=8.8.8.8", "send=2", "screensaver=2", "other=1", "=", "address=" }) Ask(bad);
        That(saved.Count == 0, "refuses bad settings");
        That(Ask("autostart=0")[2] == "0" && !link.Autostart && alarms == 1 && saved["autostart"] == "0", "turns autostart off");
        // Nothing is sent during the screen saver, unless that is switched on
        Ask("address=10.255.255.1");
        async Task<bool> Reads() { await Task.Delay(700); int before = screen.Reads; await Task.Delay(300); return screen.Reads > before; }
        That(await Reads(), "sends normally");
        link.ScreenSaver = true;
        That(!await Reads(), "nothing during the screen saver");
        That(Ask("screensaver=1")[4] == "1" && saved["screensaver"] == "1" && await Reads(), "sends the screen saver when switched on");
        Ask("screensaver=0");
        link.ScreenSaver = false;
        That(await Reads(), "comes back afterwards");
        if (args.Length > 0)
        {
            double t = 0;
            screen.Slots = 8;
            screen.Colour = (x, y) => { t += .002; return new[] { (byte)(127 + 127 * Math.Sin(t + x * 4)), (byte)60, (byte)(x * 255) }; };
            void Print(string title) => Console.WriteLine(title + "\n  " + string.Join("\n  ", Ask("").Skip(5)));
            Ask("address=" + args[0]);
            Print("Just set");
            await Task.Delay(6000);
            Print("After 6 seconds");
            Ask("send=0");
            await Task.Delay(5000);
            Print("Sending off");
        }
        stop.Cancel();
        await Task.WhenAny(running, Task.Delay(8000));
        Console.WriteLine("ok");
    }
}
