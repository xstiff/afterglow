using System;
using System.Threading;
using System.Threading.Tasks;
using Tizen.Applications;
using Tizen.System;

namespace Afterglow
{
    class Program : ServiceApplication
    {
        const string Id = "io.github.xstiff.afterglow.service", AddressKey = "address";

        readonly CancellationTokenSource stop = new CancellationTokenSource();
        Link link;
        Screen screen;
        DateTime nextLook;

        protected override void OnCreate()
        {
            base.OnCreate();
            string saved = Preference.Contains(AddressKey) ? Preference.Get<string>(AddressKey) : "";
            link = new Link(saved, FindScreen, address => Preference.Set(AddressKey, address));
            link.Problem += text => Tizen.Log.Warn("Afterglow", text);
            Guard("display", () =>
            {
                link.Paused = Display.State == DisplayState.Off;
                Display.StateChanged += (s, e) => { link.Paused = e.State == DisplayState.Off; nextLook = default(DateTime); };
            });
            Guard("alarm", StartAgainRegularly);
            Task.Run(async () =>
            {
                try { await link.Run(stop.Token).ConfigureAwait(false); }
                catch (Exception e)
                {
                    Tizen.Log.Error("Afterglow", "stopped: " + e);
                    Exit();  // the alarm starts it again
                }
            });
        }

        // The size and limits can change with the picture, so look again every few seconds.
        Screen FindScreen()
        {
            if (DateTime.UtcNow >= nextLook)
            {
                screen = Screen.Find();
                nextLook = DateTime.UtcNow.AddSeconds(screen == null ? 2 : 10);
            }
            return screen;
        }

        // Tizen has no autostart for installed TV apps. An alarm survives restarts and brings the service back.
        static void StartAgainRegularly()
        {
            AlarmManager.CancelAll();
            AlarmManager.CreateAlarm(60, 600, new AppControl { ApplicationId = Id, Operation = AppControlOperations.Default });
        }

        static void Guard(string what, Action action)
        {
            try { action(); }
            catch (Exception e) { Tizen.Log.Error("Afterglow", what + ": " + e.Message); }
        }

        protected override void OnTerminate()
        {
            stop.Cancel();
            base.OnTerminate();
        }

        static void Main(string[] args) => new Program().Run(args);
    }
}
