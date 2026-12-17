using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Forms.Integration;
using Forms = System.Windows.Forms;

[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]
[assembly: AssemblyTitle("Vors")]
[assembly: AssemblyDescription("Быстрые настройки для Windows")]
[assembly: AssemblyVersion("1.3.0.0")]

namespace Vors
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            bool edit = Array.IndexOf(args, "--edit") >= 0;
            Section? restart = RestartSection(args);
            using (var reopen = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\Vors.Show"))
            using (var instance = new Mutex(false, @"Local\Vors.Instance"))
            {
                try
                {
                    // The replacement starts before the old tray releases its hotkeys and mutex.
                    if (!AcquireInstance(instance, restart))
                    {
                        if (edit) RequestPocketEditor();
                        else reopen.Set();
                        return;
                    }
                }
                catch (AbandonedMutexException) { }

                try
                {
                    var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                    Forms.Application.EnableVisualStyles();
                    Forms.Application.SetCompatibleTextRenderingDefault(false);
                    WindowsFormsHost.EnableWindowsFormsInterop();
                    using (var theme = Assembly.GetExecutingAssembly().GetManifestResourceStream("Vors.Theme.xaml"))
                        app.Resources = (ResourceDictionary)XamlReader.Load(theme);
                    using (var tray = new Tray(app))
                    {
                        var listener = ThreadPool.RegisterWaitForSingleObject(reopen, (state, timedOut) =>
                            app.Dispatcher.BeginInvoke(new Action(() => tray.Open())), null, Timeout.Infinite, false);
                        try
                        {
                            if (edit) RequestPocketEditor();
                            else tray.Open(restart ?? (Array.IndexOf(args, "--widgets") >= 0 ? (Section?)Section.Widgets : null));
                            app.Run();
                        }
                        finally { listener.Unregister(null); }
                    }
                }
                catch (Exception error)
                {
                    MessageBox.Show(error.GetBaseException().Message, "Vors", MessageBoxButton.OK, MessageBoxImage.Error);
                }
                finally { instance.ReleaseMutex(); }
            }
        }

        internal static bool AcquireInstance(Mutex instance, Section? restart)
        {
            return instance.WaitOne(restart.HasValue ? 15000 : 0);
        }

        internal static Section? RestartSection(string[] args)
        {
            Section target;
            if (args.Length != 2 || args[0] != "--restart" || !Enum.TryParse(args[1], out target)
                || !Enum.IsDefined(typeof(Section), target)) return null;
            return target;
        }

        internal static System.Diagnostics.Process StartReplacement(Section target)
        {
            var start = new System.Diagnostics.ProcessStartInfo(Assembly.GetExecutingAssembly().Location,
                "--restart " + target) { UseShellExecute = false, WorkingDirectory = AppDomain.CurrentDomain.BaseDirectory };
            return System.Diagnostics.Process.Start(start);
        }

        private static void RequestPocketEditor()
        {
            using (var request = new EventWaitHandle(false, EventResetMode.AutoReset, SmartPocket.ExpressEditorHost.EventName))
            {
                request.Set();
            }
        }
    }

    internal sealed class Shortcut
    {
        public readonly uint Key;
        public readonly string Label;
        public readonly Action Action;
        private readonly string keyName;
        public string Chord { get; private set; }
        public bool Registered { get { return Chord != null; } }

        public Shortcut(uint key, string chord, string label, Action action)
        {
            Key = key;
            keyName = chord;
            Label = label;
            Action = action;
        }

        public void Register(IntPtr window, int id)
        {
            const uint controlAltNoRepeat = 0x4003;
            const uint shift = 0x0004;
            if (Native.RegisterHotKey(window, id, controlAltNoRepeat, Key))
                Chord = "Ctrl + Alt + " + keyName;
            else if (Native.RegisterHotKey(window, id, controlAltNoRepeat | shift, Key))
                Chord = "Ctrl + Alt + Shift + " + keyName;
        }
    }

    internal sealed class Tray : IDisposable
    {
        private readonly MainWindow window;
        private readonly Forms.NotifyIcon trayIcon;
        private readonly System.Drawing.Icon icon;
        private readonly HwndSource hotkeys;
        private readonly List<Shortcut> shortcuts;
        private readonly SmartPocket.PocketHost pocket;

        public Tray(Application app)
        {
            pocket = new SmartPocket.PocketHost(app.Dispatcher);
            window = new MainWindow(pocket);
            window.RestartRequested += target =>
            {
                using (Program.StartReplacement(target)) { }
                window.AllowClose();
                app.Shutdown();
            };
            app.MainWindow = window;
            app.SessionEnding += (sender, e) => window.AllowClose();
            window.RestoreWidgets();
            shortcuts = new List<Shortcut>
            {
                new Shortcut(0x20, "Space", "Открыть или скрыть панель", () => window.TogglePanel()),
                new Shortcut(0x31, "1", "Громкость", () => Open(Section.Volume)),
                new Shortcut(0x32, "2", "Яркость", () => Open(Section.Brightness)),
                new Shortcut(0x33, "3", "Скрин", () => Open(Section.Capture)),
                new Shortcut(0x34, "4", "Снимок области", () => window.StartCapture(true)),
                new Shortcut(0x35, "5", "Снимок всего экрана", () => window.StartCapture(false))
            };

            hotkeys = new HwndSource(new HwndSourceParameters("Vors.Hotkeys") { ParentWindow = new IntPtr(-3) });
            hotkeys.AddHook(HotkeyMessage);
            for (int index = 0; index < shortcuts.Count; index++)
                shortcuts[index].Register(hotkeys.Handle, index + 1);
            window.SetShortcuts(shortcuts);

            using (var iconFile = Assembly.GetExecutingAssembly().GetManifestResourceStream("Vors.ico"))
                icon = new System.Drawing.Icon(iconFile);
            var menu = new Forms.ContextMenuStrip();
            menu.Items.Add("Открыть Vors", null, (sender, e) => Open());
            menu.Items.Add(new Forms.ToolStripSeparator());
            foreach (var shortcut in shortcuts.Skip(1))
            {
                var item = new Forms.ToolStripMenuItem(shortcut.Label, null, (sender, e) => shortcut.Action());
                if (shortcut.Registered) item.ShortcutKeyDisplayString = shortcut.Chord;
                menu.Items.Add(item);
            }
            menu.Items.Add("Карман", null, (sender, e) => Open(Section.Pocket));
            menu.Items.Add("Виджеты", null, (sender, e) => Open(Section.Widgets));
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add("Настройки Vors…", null, (sender, e) => window.OpenSettings());
            menu.Items.Add("Перезапустить Vors", null, (sender, e) => window.RequestRestart());
            menu.Items.Add("Выход", null, (sender, e) =>
            {
                if (window.IsBusy) return;
                window.AllowClose();
                app.Shutdown();
            });
            trayIcon = new Forms.NotifyIcon { Icon = icon, Text = "Vors", ContextMenuStrip = menu, Visible = true };
            trayIcon.MouseClick += (sender, e) =>
            {
                if (e.Button == Forms.MouseButtons.Left) Open();
            };
            pocket.OpenRequested += () => Open(Section.Pocket);
            pocket.Start();
        }

        public void Open(Section? section = null)
        {
            window.OpenPanel(section);
        }

        private IntPtr HotkeyMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg != 0x0312) return IntPtr.Zero;
            int index = wParam.ToInt32() - 1;
            if (index < 0 || index >= shortcuts.Count) return IntPtr.Zero;
            handled = true;
            shortcuts[index].Action();
            return IntPtr.Zero;
        }

        public void Dispose()
        {
            Brightness.ClearSoftwareOverlays();
            trayIcon.Visible = false;
            trayIcon.ContextMenuStrip.Dispose();
            trayIcon.Dispose();
            icon.Dispose();
            pocket.Dispose();
            for (int index = 0; index < shortcuts.Count; index++)
                if (shortcuts[index].Registered) Native.UnregisterHotKey(hotkeys.Handle, index + 1);
            hotkeys.Dispose();
        }
    }
}
