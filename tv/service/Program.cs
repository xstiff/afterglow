using System;
using System.Threading;
using System.Threading.Tasks;
using Tizen.Applications;
using Tizen.System;

namespace Afterglow
{
    class Program : ServiceApplication
    {
        const string Id = "io.github.xstiff.afterglow.service";

        readonly CancellationTokenSource stop = new CancellationTokenSource();
        Link link;
        Screen screen;
        DateTime nextLook;

        protected override void OnCreate()
        {
            base.OnCreate();
            link = new Link(FindScreen, name => Preference.Contains(name) ? Preference.Get<string>(name) : null, Preference.Set);
            link.Problem += text => Tizen.Log.Warn("Afterglow", text);
            Guard("display", () =>
            {
                link.Paused = Display.State == DisplayState.Off;
                Display.StateChanged += (s, e) => { link.Paused = e.State == DisplayState.Off; nextLook = default(DateTime); };
            });
            link.AutostartChanged += () => Guard("alarm", SetAlarm);
            Guard("alarm", SetAlarm);
            Task.Run(async () =>
            {
                try { await link.Run(stop.Token).ConfigureAwait(false); }
                catch (Exception e)
                {
                    Tizen.Log.Error("Afterglow", "stopped: " + e);
                    Exit();  // the alarm or the settings screen starts it again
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
        void SetAlarm()
        {
            AlarmManager.CancelAll();
            if (link.Autostart) AlarmManager.CreateAlarm(60, 600, new AppControl { ApplicationId = Id, Operation = AppControlOperations.Default });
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
