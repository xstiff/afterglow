using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using Tizen.Applications;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace Afterglow
{
    /// <summary>The settings screen: the ESP32's address, three tick boxes, a health check and test pictures. The service does the work.</summary>
    class Program : NUIApplication
    {
        const string Service = "io.github.xstiff.afterglow.service";

        static readonly Color Ink = new Color("#f7f8f8"), Muted = new Color("#8a8f98"), Accent = new Color("#5e6ad2"),
            Card = new Color("#191b20"), Good = new Color("#4cc26a"), Bad = new Color("#ff7b72");

        readonly Menu menu = new Menu();
        readonly Queue<string> changes = new Queue<string>();  // each is sent until the service answers
        readonly View[] rows = new View[5], parts = new View[4], ticks = new View[3], dots = new View[5];
        readonly TextLabel[] numbers = new TextLabel[4], checks = new TextLabel[5];
        TextLabel summary, hint, version;
        UdpClient udp;
        Timer timer;
        bool loaded;
        int silent;
        float unit;
        Window window;
        TestScreen test;

        protected override void OnCreate()
        {
            base.OnCreate();
            window = Window.Instance;
            window.BackgroundColor = new Color("#010102");
            window.KeyEvent += OnKey;
            unit = window.Size.Width / 1920f;

            Picture("afterglow.png", 140, 85, 110);
            Text("Afterglow", 64, 280, 90, 700, Ink);
            Text("Settings", 34, 140, 220, 800, Muted);
            rows[Menu.AddressRow] = Box(null, 140, 280, 860, 230, Card);
            Text("Address of your ESP32", 34, 180, 300, 700, Ink);
            for (int i = 0; i < 4; i++)
            {
                parts[i] = Box(null, 180 + i * 200, 375, 180, 105, Card);
                numbers[i] = Text("", 56, 180 + i * 200, 375, 180, Ink, 105, HorizontalAlignment.Center);
            }
            string[] names = { "Start with the TV", "Send colours", "Screen saver colours" };
            for (int i = 0; i < 3; i++)
            {
                int y = 524 + i * 106;
                rows[i + 1] = Box(null, 140, y, 860, 94, Card);
                Box(null, 180, y + 25, 44, 44, Muted);
                Box(null, 184, y + 29, 36, 36, Card);
                ticks[i] = Box(null, 190, y + 35, 24, 24, Good);
                Text(names[i], 34, 260, y, 700, Ink, 94);
            }

            rows[Menu.TestRow] = Box(null, 140, 842, 860, 94, Card);
            Text("Test pictures", 34, 260, 842, 700, Ink, 94);
            Text("▶", 30, 194, 842, 60, Good, 94);

            Text("Health check", 34, 1100, 220, 700, Muted);
            Box(null, 1100, 280, 680, 480, Card);
            summary = Text("Starting…", 40, 1140, 300, 600, Ink, 70);
            for (int i = 0; i < 5; i++)
            {
                dots[i] = Box(null, 1140, 397 + i * 72, 20, 20, Muted);
                dots[i].CornerRadius = 10 * unit;
                checks[i] = Text("", 28, 1180, 371 + i * 72, 580, Ink, 72);
            }
            hint = Text("", 28, 140, 942, 860, Ink, 80);

            Box(null, 1100, 790, 680, 230, Card);
            Picture("help.png", 1120, 810, 190);  // opens guide.html#help on the install page
            Text("Guides and troubleshooting", 34, 1340, 815, 430, Ink, 90);
            Text("Scan with your phone, or open xstiff.github.io/afterglow", 28, 1340, 905, 430, Muted, 90);
            version = Text($"App {Link.Version}", 26, 140, 1024, 860, Muted);

            test = new TestScreen(window, unit, Current.DirectoryInfo.SharedResource);
            menu.Address = Guess();
            Draw();
            StartService();
            udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
            udp.Connect(IPAddress.Loopback, Link.SettingsPort);
            timer = new Timer(500);
            timer.Tick += (s, e) => { Talk(); return true; };
            timer.Start();
        }

        View Box(View parent, float x, float y, float w, float h, Color colour)
        {
            var view = new View { Position = new Position(x * unit, y * unit), Size = new Size(w * unit, h * unit), BackgroundColor = colour, CornerRadius = Math.Min(14, h / 5) * unit };
            window.Add(view);
            return view;
        }

        void Picture(string file, float x, float y, float size) => window.Add(new ImageView(Current.DirectoryInfo.SharedResource + file)
        {
            Position = new Position(x * unit, y * unit), Size = new Size(size * unit, size * unit),
        });

        TextLabel Text(string text, float size, float x, float y, float w, Color colour, float h = 0, HorizontalAlignment align = HorizontalAlignment.Begin)
        {
            var label = new TextLabel(text)
            {
                Position = new Position(x * unit, y * unit), Size = new Size(w * unit, (h > 0 ? h : size * 1.6f) * unit), PixelSize = size * unit, TextColor = colour,
                HorizontalAlignment = align, VerticalAlignment = VerticalAlignment.Center, MultiLine = true,
            };
            window.Add(label);
            return label;
        }

        // The board is on the same network as the TV, so usually only the last number is left to set.
        static string Guess()
        {
            try
            {
                string own = NetworkInterface.GetAllNetworkInterfaces()
                    .Where(n => n.OperationalStatus == OperationalStatus.Up)
                    .SelectMany(n => n.GetIPProperties().UnicastAddresses)
                    .Select(a => a.Address.ToString())
                    .FirstOrDefault(Link.IsLocal);
                if (own != null) return own.Substring(0, own.LastIndexOf('.')) + ".1";
            }
            catch (Exception e) { Tizen.Log.Warn("Afterglow", "own address: " + e.Message); }
            return "192.168.1.1";
        }

        static void StartService()
        {
            try { AppControl.SendLaunchRequest(new AppControl { ApplicationId = Service, Operation = AppControlOperations.Default }); }
            catch (Exception e) { Tizen.Log.Error("Afterglow", "service: " + e.Message); }
        }

        void Talk()
        {
            try
            {
                while (udp.Available > 0)
                {
                    IPEndPoint from = null;
                    string[] answer = Encoding.UTF8.GetString(udp.Receive(ref from)).Split('\n');
                    if (answer.Length < 10) continue;
                    silent = 0;
                    Take(answer);
                }
                byte[] ask = Encoding.ASCII.GetBytes(changes.Count > 0 ? changes.Peek() : "");
                udp.Send(ask, ask.Length);
            }
            catch (SocketException) { }  // the service is not listening yet
            if (++silent >= 6)
            {
                for (int i = 0; i < 5; i++) Show(i, i == 0 ? "-TV service is not running. Starting it…" : "?");
                summary.Text = "Not working yet";
                if (silent % 20 == 6) StartService();
            }
        }

        // version, address, autostart, send, screen saver, then the five health checks
        void Take(string[] answer)
        {
            string now = changes.Count > 0 ? changes.Peek() : "";
            if (now == "address=" + answer[1] || now == "autostart=" + answer[2] || now == "send=" + answer[3] || now == "screensaver=" + answer[4]) changes.Dequeue();
            if (changes.Count == 0)
            {
                menu.Autostart = answer[2] == "1";
                menu.Send = answer[3] == "1";
                menu.Saver = answer[4] == "1";
                if (!menu.Editing && answer[1] != "") menu.Address = answer[1];
                if (!loaded && answer[1] == "") menu.Edit();  // the first start
                loaded = true;
            }
            string[] health = answer.Skip(5).Take(5).ToArray();
            for (int i = 0; i < 5; i++) Show(i, health[i]);
            summary.Text = health.All(h => h[0] == '+') ? "Everything works" : health.Any(h => h[0] == '-') ? "Not working yet" : "Checking…";
            if (!menu.Send) summary.Text = "Sending is off";
            version.Text = $"App {Link.Version}   ·   Service {answer[0]}";
            Draw();
        }

        void Show(int i, string check)
        {
            dots[i].BackgroundColor = check[0] == '+' ? Good : check[0] == '-' ? Bad : Muted;
            checks[i].Text = check.Substring(1);
        }

        void OnKey(object sender, Window.KeyEventArgs e)
        {
            if (e.Key.State != Key.StateType.Down) return;
            string key = e.Key.KeyPressedName;
            if (menu.Editing && key == "Return" && !Link.IsLocal(menu.Address))
            {
                hint.Text = "That is not an address on a home network. Afterglow shows its address in its panel, under Wi-Fi.";
                return;
            }
            string change = menu.Press(key);
            if (change == null)
            {
                if (!menu.Testing && (key == "XF86Back" || key == "Escape")) Exit();  // the service keeps running
                return;
            }
            if (change != "") changes.Enqueue(change);
            Draw();
        }

        void Draw()
        {
            if (menu.Testing) test.Show(menu.Picture, menu.Address); else test.Hide();
            for (int i = 0; i < 5; i++) rows[i].BackgroundColor = i == menu.Row && !menu.Editing ? Accent : Card;
            for (int i = 0; i < 4; i++)
            {
                numbers[i].Text = menu[i].ToString();
                parts[i].BackgroundColor = menu.Editing && i == menu.Part ? Accent : new Color("#010102");
            }
            if (menu.Autostart) ticks[0].Show(); else ticks[0].Hide();
            if (menu.Send) ticks[1].Show(); else ticks[1].Hide();
            if (menu.Saver) ticks[2].Show(); else ticks[2].Hide();
            hint.Text = menu.Editing ? "Left and right choose a number, up and down change it. OK saves, Back cancels."
                : menu.Row == Menu.AddressRow ? "Press OK to change the address."
                : menu.Row == Menu.AutostartRow ? "Press OK to change. When on, Afterglow comes back by itself after the TV restarts. This can take a few minutes."
                : menu.Row == Menu.SaverRow ? "Press OK to change. When off, the LEDs go dark while the TV shows its screen saver."
                : menu.Row == Menu.TestRow ? "Press OK to fill the screen with a test picture and see whether the LEDs follow."
                : "Press OK to change. When off, the TV sends nothing and the LEDs go dark.";
        }

        protected override void OnTerminate()
        {
            timer?.Stop();
            test?.Hide();
            udp?.Close();
            base.OnTerminate();
        }

        static void Main(string[] args) => new Program().Run(args);
    }
}
