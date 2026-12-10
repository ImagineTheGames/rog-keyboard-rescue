using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using KeyboardRescue.Core;

namespace KeyboardRescue.Tray
{
    internal sealed class TrayApp : ApplicationContext
    {
        private readonly InputMonitor _monitor;
        private readonly NotifyIcon _icon;
        private readonly FixCoordinator _fix;
        private readonly System.Windows.Forms.Timer _settle = new System.Windows.Forms.Timer { Interval = 10000 };
        private readonly System.Windows.Forms.Timer _pin = new System.Windows.Forms.Timer { Interval = 3000 };
        private int _pinTries;
        private readonly EventWaitHandle _fixEvent = new EventWaitHandle(false, EventResetMode.AutoReset, Signals.FixEvent);
        private readonly EventWaitHandle _exitEvent = new EventWaitHandle(false, EventResetMode.AutoReset, Signals.ExitEvent);
        private readonly SynchronizationContext _ui;

        public TrayApp()
        {
            _ui = SynchronizationContext.Current;
            _monitor = new InputMonitor(DeviceIds.Load(Paths.InstallDir));

            var menu = new ContextMenuStrip();
            menu.Items.Add("Fix keyboard now", null, (s, e) => _fix.RequestFix("menu"));
            menu.Items.Add("Open log folder", null, (s, e) => OpenLogs());
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Exit", null, (s, e) => ExitThread());
            _icon = new NotifyIcon
            {
                Icon = TrayIcons.Get(TrayState.Idle),
                Text = "Keyboard Rescue - click to fix a frozen keyboard",
                ContextMenuStrip = menu,
                Visible = true,
            };
            _icon.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) _fix.RequestFix("tray"); };
            _fix = new FixCoordinator(_monitor, Notify);
            _settle.Tick += (s, e) => { _settle.Stop(); _icon.Icon = TrayIcons.Get(TrayState.Idle); };
            // Windows registers the icon's settings entry shortly after it first appears.
            _pin.Tick += (s, e) =>
            {
                if (TrayPin.TryPromote(System.Reflection.Assembly.GetEntryAssembly().Location) || ++_pinTries >= 10) _pin.Stop();
            };
            _pin.Start();

            WritePid();
            StartSignalThread();
            Task.Run(() => { string o; new ProcessCommandRunner().Run(Paths.SchtasksExe, "/run /tn \"" + Paths.TaskPath("Ensure") + "\"", out o); });
        }

        private void Notify(TrayState state, string title, string text, ToolTipIcon kind)
        {
            _icon.Icon = TrayIcons.Get(state);
            _icon.ShowBalloonTip(5000, title, text, kind);
            _settle.Stop();
            if (state != TrayState.Working) _settle.Start();
        }

        private void StartSignalThread()
        {
            var t = new Thread(() =>
            {
                var handles = new WaitHandle[] { _fixEvent, _exitEvent };
                while (true)
                {
                    if (WaitHandle.WaitAny(handles) == 0)
                        _ui.Post(_ => _fix.RequestFix("fix"), null);
                    else
                    {
                        _ui.Post(_ => ExitThread(), null);
                        return;
                    }
                }
            }) { IsBackground = true, Name = "KeyboardRescue signals" };
            t.Start();
        }

        private static void WritePid()
        {
            try
            {
                Directory.CreateDirectory(Paths.UserLogDir);
                File.WriteAllText(Paths.TrayPidFile, Process.GetCurrentProcess().Id.ToString());
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private static void OpenLogs()
        {
            Directory.CreateDirectory(Paths.UserLogDir);
            Process.Start("explorer.exe", "\"" + Paths.UserLogDir + "\"");
        }

        protected override void ExitThreadCore()
        {
            _icon.Visible = false;
            _icon.Dispose();
            _monitor.Dispose();
            _settle.Dispose();
            _pin.Dispose();
            base.ExitThreadCore();
        }
    }
}
