using System;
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
    /// <summary>The one setting: the address of the ESP32. The service does the work.</summary>
    class Program : NUIApplication
    {
        const string Service = "io.github.xstiff.afterglow.service";

        static readonly Color Ink = new Color("#f7f8f8"), Muted = new Color("#d0d6e0"), Accent = new Color("#5e6ad2"), Panel = new Color("#191b20");

        readonly AddressEntry entry = new AddressEntry();
        readonly View[] boxes = new View[4];
        readonly TextLabel[] numbers = new TextLabel[4];
        TextLabel status;
        UdpClient udp;
        Timer timer;
        string wanted = "";  // sent until the service confirms it
        bool edited, loaded;
        int silent;

        protected override void OnCreate()
        {
            base.OnCreate();
            Window window = Window.Instance;
            window.BackgroundColor = new Color("#010102");
            window.KeyEvent += OnKey;

            float w = window.Size.Width, unit = w / 1920f;
            Label(window, "Afterglow", 72, 200, Ink, w, unit);
            Label(window, "Address of your ESP32", 40, 330, Muted, w, unit);
            const int box = 220, gap = 40;
            float left = (1920 - 4 * box - 3 * gap) / 2f;
            for (int i = 0; i < 4; i++)
            {
                boxes[i] = new View { Size = new Size(box * unit, 160 * unit), Position = new Position((left + i * (box + gap)) * unit, 430 * unit), CornerRadius = 16 * unit };
                numbers[i] = new TextLabel { WidthResizePolicy = ResizePolicyType.FillToParent, HeightResizePolicy = ResizePolicyType.FillToParent, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, PixelSize = 76 * unit, TextColor = Ink };
                boxes[i].Add(numbers[i]);
                window.Add(boxes[i]);
            }
            Label(window, "Left and right choose a number, up and down change it. Press OK to save.", 32, 640, Muted, w, unit);
            status = Label(window, "Starting…", 40, 760, Ink, w, unit);

            entry.Set(Guess());
            Show();
            StartService();
            udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
            udp.Connect(IPAddress.Loopback, Link.SettingsPort);
            timer = new Timer(500);
            timer.Tick += (s, e) => { Talk(); return true; };
            timer.Start();
        }

        static TextLabel Label(Window window, string text, float size, float y, Color colour, float width, float unit)
        {
            var label = new TextLabel(text) { Size = new Size(width, size * 2.6f * unit), Position = new Position(0, y * unit), HorizontalAlignment = HorizontalAlignment.Center, PixelSize = size * unit, TextColor = colour, MultiLine = true };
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
                    string[] answer = Encoding.UTF8.GetString(udp.Receive(ref from)).Split(new[] { '\n' }, 2);
                    silent = 0;
                    if (answer.Length < 2) continue;
                    if (answer[0] == wanted) wanted = "";
                    if (!loaded && !edited && answer[0] != "") { entry.Set(answer[0]); Show(); }
                    loaded = true;
                    if (wanted == "" && !edited) status.Text = answer[1];
                }
                byte[] ask = Encoding.ASCII.GetBytes(wanted);
                udp.Send(ask, ask.Length);
            }
            catch (SocketException) { }  // the service is not listening yet
            if (++silent % 20 == 0)
            {
                status.Text = "The Afterglow service is not answering. Starting it again…";
                StartService();
            }
        }

        void OnKey(object sender, Window.KeyEventArgs e)
        {
            if (e.Key.State != Key.StateType.Down) return;
            string key = e.Key.KeyPressedName;
            if (key == "XF86Back" || key == "Escape") { Exit(); return; }  // the service keeps running
            if (key == "Return")
            {
                if (!Link.IsLocal(entry.ToString())) { status.Text = "That is not an address on a home network."; return; }
                wanted = entry.ToString();
                edited = false;
                status.Text = "Saving…";
            }
            else if (entry.Press(key))
            {
                edited = true;
                status.Text = "Press OK to save.";
                Show();
            }
        }

        void Show()
        {
            for (int i = 0; i < 4; i++)
            {
                numbers[i].Text = entry[i].ToString();
                boxes[i].BackgroundColor = i == entry.Selected ? Accent : Panel;
            }
        }

        protected override void OnTerminate()
        {
            timer?.Stop();
            udp?.Close();
            base.OnTerminate();
        }

        static void Main(string[] args) => new Program().Run(args);
    }
}
