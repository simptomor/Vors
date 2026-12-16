using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using System.Windows.Media.Imaging;

namespace SmartPocket
{
    internal sealed class PocketEvent : EventArgs
    {
        internal string Title, Detail, File;
        internal bool Converted, Error;
    }

    internal sealed class ClipboardService : IDisposable
    {
        private readonly object gate = new object();
        private Settings settings;
        private int generation;
        private Thread thread;
        private Listener listener;
        private readonly ManualResetEvent ready = new ManualResetEvent(false);
        private Exception startupError;
        private PocketDataObject currentData;
        private readonly string cacheDirectory;
        internal event EventHandler<PocketEvent> Changed;

        internal ClipboardService(Settings initial, string cacheDirectory = null)
        {
            settings = initial.Copy();
            this.cacheDirectory = cacheDirectory ?? Settings.Cache;
        }
        internal void Configure(Settings value) { lock (gate) { settings = value.Copy(); generation++; } }
        internal void Start()
        {
            thread = new Thread(Run) { IsBackground = true, Name = "SmartPocket Clipboard" };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            if (!ready.WaitOne(5000)) throw new InvalidOperationException("Не удалось запустить службу буфера обмена.");
            if (startupError != null) throw new InvalidOperationException("Не удалось подключиться к буферу обмена.", startupError);
        }
        private void Run()
        {
            bool oleReady = false;
            try
            {
                Marshal.ThrowExceptionForHR(Native.OleInitialize(IntPtr.Zero));
                oleReady = true;
                listener = new Listener(this);
                ready.Set();
                CleanupCache(listener.Handle, true);
                Application.Run();
            }
            catch (Exception ex) { startupError = ex; ready.Set(); Report("Служба остановлена", ex.Message, false, true, null); }
            finally
            {
                if (currentData != null && Native.OleIsCurrentClipboard(currentData) == 0) Native.OleFlushClipboard();
                if (listener != null) listener.Dispose();
                currentData = null;
                if (oleReady) Native.OleUninitialize();
            }
        }
        internal void Report(string title, string detail, bool converted, bool error, string file)
        {
            EventHandler<PocketEvent> handler = Changed;
            if (handler != null) handler(this, new PocketEvent { Title = title, Detail = detail, Converted = converted, Error = error, File = file });
        }

        // Returns false only for contention or a newer copy, so the listener retries.
        private bool Process(IntPtr owner)
        {
            Settings config; int version;
            lock (gate) { config = settings.Copy(); version = generation; }
            if (!config.Enabled) return true;
            if (!config.ImageToFile && !config.FileToImage) return true;
            ClipboardSnapshot snapshot = null;
            string cacheFile = null;
            byte[] destinationPng = null;
            try
            {
                if (!Native.OpenClipboard(owner)) return false;
                try
                {
                    if (Native.IsClipboardFormatAvailable(Native.Marker)) return true;
                    bool files = Native.IsClipboardFormatAvailable(Native.FileDrop);
                    bool image = Native.IsClipboardFormatAvailable(Native.Png) || Native.IsClipboardFormatAvailable(Native.Dib)
                        || Native.IsClipboardFormatAvailable(Native.DibV5) || Native.IsClipboardFormatAvailable(Native.Bitmap);
                    if ((files && !config.FileToImage) || (!files && (!config.ImageToFile || !image))) return true;
                    snapshot = ClipboardSnapshot.Capture(files);
                }
                finally { Native.CloseClipboard(); }

                string title, detail, displayName;
                if (snapshot.Has(Native.FileDrop))
                {
                    string[] paths = snapshot.Files();
                    // Multiple files keep their normal Explorer semantics. Cut is untouched.
                    if (paths.Length != 1 || !Images.SupportedFile(paths[0]) || !File.Exists(paths[0])) return true;
                    byte[] effect = snapshot.Bytes(Native.DropEffect);
                    if (effect != null && effect.Length >= 4 && (BitConverter.ToUInt32(effect, 0) & 2) != 0) return true;
                    if (new FileInfo(paths[0]).Length > Math.Max(1, Math.Min(128, config.MaxImageFileMb)) * 1024L * 1024)
                        throw new InvalidOperationException("Файл превышает заданный лимит размера — преобразование пропущено.");
                    BitmapSource source = Images.FromFile(paths[0]);
                    byte[] png = Images.Png(source);
                    snapshot.Remove(Native.Png); snapshot.Remove(Native.DibV5); snapshot.Remove(Native.Dib); snapshot.Remove(Native.Bitmap);
                    snapshot.Add(Native.Png, png);
                    snapshot.Add(Native.DibV5, Images.DibV5(source));
                    snapshot.Add(Native.Dib, Images.ClassicDib(source));
                    snapshot.Entries.Add(new ClipboardSnapshot.Entry { Format = Native.Bitmap, Handle = Images.BitmapHandle(png) });
                    displayName = Path.GetFileName(paths[0]);
                    cacheFile = ImageCache.Store(cacheDirectory, File.ReadAllBytes(paths[0]), displayName);
                    title = "Файл готов для редактора";
                    detail = Path.GetFileName(paths[0]) + " · " + source.PixelWidth + " × " + source.PixelHeight;
                }
                else
                {
                    byte[] png;
                    BitmapSource source = Images.FromClipboard(snapshot, out png);
                    if (png == null)
                    {
                        // A broken PNG may coexist with a valid DIB. Publish the
                        // decoded fallback as PNG instead of copying corrupt bytes.
                        png = Images.Png(source);
                        snapshot.Remove(Native.Png);
                        snapshot.Add(Native.Png, png);
                    }
                    displayName = "Изображение.png";
                    cacheFile = ImageCache.Store(cacheDirectory, png, displayName);
                    destinationPng = png;
                    title = "Изображение готово как файл";
                    detail = "PNG · " + source.PixelWidth + " × " + source.PixelHeight + " · вставьте в папку";
                }
                snapshot.Remove(Native.FileDrop);
                snapshot.Remove(Native.DropEffect);
                snapshot.Add(Native.DropEffect, BitConverter.GetBytes(1));
                snapshot.Add(Native.Marker, new byte[] { 1 });
                PocketDataObject prepared = new PocketDataObject(snapshot, new ClipboardFile(cacheFile));
                lock (gate) { if (generation != version) return true; }
                lock (gate)
                {
                    if (Native.GetClipboardSequenceNumber() != snapshot.Sequence) return false;
                    if (generation != version) return true;
                    // OleSetClipboard owns its clipboard lock. Keeping an external
                    // OpenClipboard lock here would prevent OLE publication.
                    Marshal.ThrowExceptionForHR(Native.OleSetClipboard(prepared));
                    currentData = prepared;
                    snapshot = null; // The OLE object now owns the snapshot handles.
                }
                string completed = cacheFile;
                cacheFile = null;
                // No need to read our own delayed clipboard data just to trim.
                ImageCache.Trim(cacheDirectory, completed);
                if (destinationPng != null && !String.IsNullOrEmpty(config.ImageDestination))
                {
                    try
                    {
                        string sent = ProgramImages.Store(ProgramImages.Root, config.ImageDestination, destinationPng);
                        title = "Изображение отправлено в программу";
                        detail = sent;
                    }
                    catch (Exception ex)
                    {
                        Report("Буфер готов, отправка в папку не завершена", ex.Message, true, true, completed);
                        return true;
                    }
                }
                Report(title, detail, true, false, completed);
                return true;
            }
            catch (Exception ex)
            {
                Report("Преобразование пропущено", FriendlyError(ex), false, true, null);
                return true;
            }
            finally
            {
                if (snapshot != null) snapshot.Dispose();
                // Cached content may already be used by an earlier clipboard
                // entry. A cancelled conversion must not delete that shared file.
            }
        }


        private static string FriendlyError(Exception ex)
        {
            if (ex is FileNotFoundException || ex is DirectoryNotFoundException) return "Файл больше не доступен. Скопируйте его ещё раз.";
            if (ex is UnauthorizedAccessException) return "Нет доступа к файлу или локальному кэшу.";
            if (ex is NotSupportedException || ex is System.IO.FileFormatException) return "Этот формат не поддерживается установленными кодеками Windows.";
            if (ex is OutOfMemoryException) return "Изображение слишком большое для обработки.";
            if (ex is InvalidOperationException || ex is InvalidDataException) return ex.Message;
            return "Не удалось обработать изображение. Попробуйте скопировать его ещё раз.";
        }

        private void CleanupCache(IntPtr owner, bool removeDuplicates)
        {
            try
            {
                if (!Directory.Exists(cacheDirectory) || !Native.OpenClipboard(owner)) return;
                string[] active = new string[0];
                try
                {
                    if (Native.IsClipboardFormatAvailable(Native.FileDrop))
                    {
                        IntPtr drop = Native.GetClipboardData(Native.FileDrop);
                        if (drop == IntPtr.Zero) return;
                        uint count = Native.DragQueryFile(drop, UInt32.MaxValue, null, 0);
                        if (count > 10000) return;
                        active = new string[count];
                        for (uint i = 0; i < count; i++)
                        {
                            System.Text.StringBuilder path = new System.Text.StringBuilder(32768);
                            Native.DragQueryFile(drop, i, path, (uint)path.Capacity);
                            active[i] = path.ToString();
                        }
                    }
                }
                finally { Native.CloseClipboard(); }
                string source = currentData == null ? null : currentData.SourceFile;
                string[] protectedFiles = System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Concat(active, new string[] { source }));
                if (removeDuplicates) ImageCache.RemoveDuplicates(cacheDirectory, protectedFiles);
                ImageCache.Trim(cacheDirectory, protectedFiles);
            }
            catch { /* Cache cleanup must never prevent clipboard monitoring. */ }
        }

        public void Dispose()
        {
            if (listener != null && listener.Handle != IntPtr.Zero) PostMessage(listener.Handle, 0x10, IntPtr.Zero, IntPtr.Zero);
            if (thread != null && thread != Thread.CurrentThread) thread.Join(2500);
        }
        [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);

        private sealed class Listener : NativeWindow, IDisposable
        {
            private readonly ClipboardService service;
            private readonly System.Windows.Forms.Timer timer;
            private int retries;
            private uint lastSequence;
            internal Listener(ClipboardService service)
            {
                this.service = service;
                CreateHandle(new CreateParams { Caption = "SmartPocket.Clipboard", Parent = new IntPtr(-3) });
                if (!Native.AddClipboardFormatListener(Handle)) { DestroyHandle(); throw new System.ComponentModel.Win32Exception(); }
                timer = new System.Windows.Forms.Timer { Interval = 120 };
                timer.Tick += Tick;
                lastSequence = Native.GetClipboardSequenceNumber();
            }
            protected override void WndProc(ref Message message)
            {
                if (message.Msg == 0x31d && timer != null)
                {
                    uint current = Native.GetClipboardSequenceNumber();
                    if (current != lastSequence) { retries = 0; timer.Stop(); timer.Start(); }
                }
                if (message.Msg == 0x10) { Application.ExitThread(); return; }
                base.WndProc(ref message);
            }
            private void Tick(object sender, EventArgs args)
            {
                timer.Stop();
                // A newer copy may arrive as Process finishes. Never mark an
                // unexamined sequence as handled just because it is current now.
                uint examined = Native.GetClipboardSequenceNumber();
                if (service.Process(Handle)) lastSequence = examined;
                else if (++retries < 16) timer.Start();
                else service.Report("Буфер обмена занят", "Другая программа удерживает буфер. Повторите копирование.", false, true, null);
            }
            public void Dispose() { timer.Stop(); timer.Dispose(); Native.RemoveClipboardFormatListener(Handle); DestroyHandle(); }
        }
    }
}
