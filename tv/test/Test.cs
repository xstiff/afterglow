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

    static async Task Main(string[] args)
    {
        // Packet: counts by side, colours left to right and top to bottom
        var screen = new FakeScreen { Colour = (x, y) => new[] { (byte)(x * 255), (byte)(y * 255), (byte)7 } };
        var edges = new Edges();
        edges.Use(new[] { true, true, true, true });
        for (int side = 0; side < 4; side++) await edges.Update(screen, side);
        byte[] p = edges.Packet();
        That(p.Take(7).SequenceEqual(new byte[] { 65, 71, 1, 8, 5, 8, 5 }) && p.Length == 7 + 26 * 3, "packet header");
        That(p[7] < p[7 + 7 * 3] && p[8] == 12, "top runs left to right near the top");
        That(p[7 + 8 * 3 + 1] < p[7 + 12 * 3 + 1] && p[7 + 8 * 3] == 242, "right runs top to bottom near the right");

        // Only the sides with LEDs
        edges.Use(new[] { false, false, true, false });
        That(edges.Packet().Length == 7 + 8 * 3 && edges.Packet()[5] == 8, "bottom only");

        // Black bars: read further in, and return to the edge when the bar goes away
        double bar = .12;
        screen.Colour = (x, y) => y > 1 - bar ? new byte[3] : new byte[] { 200, 100, 50 };
        await edges.Update(screen, Edges.Bottom);
        That(edges.Packet()[7] == 200, "looks above a black bar");
        bar = 0;
        screen.Colour = (x, y) => y > .9 ? new byte[] { 9, 90, 9 } : new byte[] { 200, 100, 50 };
        for (int i = 0; i < 20; i++) await edges.Update(screen, Edges.Bottom);
        That(edges.Packet()[8] == 90, "returns to the edge");

        // A dark scene is dark, and unreadable points keep their colour
        screen.Colour = (x, y) => null;
        await edges.Update(screen, Edges.Bottom);
        That(edges.Packet()[8] == 90, "keeps the last colour");
        screen.Colour = (x, y) => new byte[3];
        await edges.Update(screen, Edges.Bottom);
        That(edges.Packet().Skip(7).All(b => b == 0), "dark scene");

        That(Link.SidesWithLeds("{}").SequenceEqual(new[] { false, false, true, false }), "default side");
        That(Link.SidesWithLeds("{\"gaps\":{\"top\":[1,2],\"left\":[0,0]},\"top\":0,\"right\":40, \"bottom\": 0,\"left\":100}").SequenceEqual(new[] { false, true, false, true }), "sides from settings");
        foreach (string good in new[] { "192.168.10.19", "10.0.0.1", "172.16.0.9" }) That(Link.IsLocal(good), good);
        foreach (string bad in new[] { null, "", "8.8.8.8", "172.32.0.1", "192.168.1", "192.168.1.1\n", "192.168.001.1", "::1" }) That(!Link.IsLocal(bad), "rejects " + bad);

        var entry = new AddressEntry();
        entry.Set("192.168.10.1");
        foreach (string key in new[] { "Down", "Down", "Up", "1", "9", "Left", "Up" }) That(entry.Press(key), key);
        That(entry.ToString() == "192.168.11.19" && !entry.Press("Red"), "address entry: " + entry);

        // The service, talking to its settings screen
        string saved = null;
        using var stop = new CancellationTokenSource();
        var link = new Link("", () => screen, a => saved = a);
        link.Problem += Console.WriteLine;
        Task running = link.Run(stop.Token);
        using var udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        udp.Client.ReceiveTimeout = 3000;
        udp.Connect(IPAddress.Loopback, Link.SettingsPort);
        string Ask(string text)
        {
            udp.Send(Encoding.ASCII.GetBytes(text), text.Length);
            IPEndPoint from = null;
            return Encoding.UTF8.GetString(udp.Receive(ref from));
        }
        That(Ask("").StartsWith("\nEnter"), "asks for an address");
        That(Ask("8.8.8.8").StartsWith("\n") && saved == null, "refuses an outside address");
        if (args.Length > 0)
        {
            double t = 0;
            screen.Slots = 8;
            screen.Colour = (x, y) => { t += .002; return new[] { (byte)(127 + 127 * Math.Sin(t + x * 4)), (byte)60, (byte)(x * 255) }; };
            Console.WriteLine(Ask(args[0]).Replace("\n", ": "));
            That(saved == args[0], "saves the address");
            for (int i = 0; i < 5; i++) { await Task.Delay(2000); Console.WriteLine(Ask("").Replace("\n", ": ")); }
        }
        stop.Cancel();
        await Task.WhenAny(running, Task.Delay(8000));
        Console.WriteLine("ok");
    }
}
