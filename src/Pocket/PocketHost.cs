using System;
using System.Threading;
using System.Windows.Threading;

namespace SmartPocket
{
    internal sealed class PocketHost : IDisposable
    {
        private readonly Dispatcher dispatcher;
        private readonly DispatcherTimer activation;
        private readonly Mutex instance = new Mutex(false, @"Local\SmartPocket.Main.v1");
        private readonly EventWaitHandle show = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\SmartPocket.Show.v1");
        private bool ownsInstance;
        private bool disposed;
        private SmartText text;

        internal Settings Settings { get; private set; }
        internal ClipboardService Clipboard { get; private set; }
        internal ExpressEditorHost Editor { get; private set; }
        internal bool Available { get { return Settings != null; } }
        internal PocketEvent Activity { get; private set; }
        internal event Action Changed;
        internal event Action OpenRequested;

        internal PocketHost(Dispatcher dispatcher)
        {
            this.dispatcher = dispatcher;
            activation = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            activation.Tick += (sender, e) => CheckInstance();
        }

        internal void Start()
        {
            CheckInstance();
            activation.Start();
        }

        private void CheckInstance()
        {
            if (!ownsInstance)
            {
                try { ownsInstance = instance.WaitOne(0); }
                catch (AbandonedMutexException) { ownsInstance = true; }
                if (!ownsInstance) return;
                StartServices();
            }
            if (show.WaitOne(0) && OpenRequested != null) OpenRequested();
        }

        private void StartServices()
        {
            Settings = SmartPocket.Settings.Load();
            UpdateActivity("Готов к работе", "", false);
            StartService("Умный буфер", () =>
            {
                Clipboard = new ClipboardService(Settings);
                Clipboard.Changed += (sender, e) => PostActivity(e.Title, e.Detail, e.Error);
                Clipboard.Start();
            });
            StartService("Экспресс-редактор", () => Editor = new ExpressEditorHost());
            if (Editor != null)
            {
                StartService("История буфера", () => Editor.ConfigureHistory(Settings));
                StartService("Меню Проводника", () => ExpressEditorHost.ConfigureContextMenu(Settings.ExpressContextMenu));
                StartService("Хоткей редактора", () => Editor.ConfigureHotkey((System.Windows.Forms.Keys)Settings.ExpressShortcut, Settings.ExpressHotkey));
            }
            StartService("Текст → набор", () =>
            {
                text = new SmartText(Settings);
                text.Status += status => UpdateActivity(status, "", false);
            });
            if (Changed != null) Changed();
        }

        private void StartService(string name, Action start)
        {
            try { start(); }
            catch (Exception error) { UpdateActivity(name, error.GetBaseException().Message, true); }
        }

        internal void ApplySettings()
        {
            Settings.Save();
            if (Clipboard != null) Clipboard.Configure(Settings);
        }

        private void PostActivity(string title, string detail, bool error)
        {
            dispatcher.BeginInvoke(new Action(() => UpdateActivity(title, detail, error)));
        }

        private void UpdateActivity(string title, string detail, bool error)
        {
            if (disposed) return;
            Activity = new PocketEvent { Title = title, Detail = detail, Error = error };
            if (Changed != null) Changed();
        }

        public void Dispose()
        {
            disposed = true;
            activation.Stop();
            try
            {
                if (Editor != null) Editor.Dispose();
                if (Clipboard != null) Clipboard.Dispose();
                if (text != null) text.Dispose();
            }
            finally
            {
                if (ownsInstance) instance.ReleaseMutex();
                instance.Dispose();
                show.Dispose();
            }
        }
    }
}
