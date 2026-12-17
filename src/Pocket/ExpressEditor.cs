using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace SmartPocket
{
    internal sealed class ExpressEditorHost : NativeWindow, IDisposable
    {
        internal const string EventName = "Local\\SmartPocket.Edit.v1";
        private readonly EventWaitHandle request = new EventWaitHandle(false, EventResetMode.AutoReset, EventName);
        private readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 150 };
        private ExpressEditor editor;
        private readonly PocketHistory history = new PocketHistory();
        internal bool HotkeyRegistered { get; private set; }
        internal bool SuppressHotkey { get; set; }
        private Keys registeredShortcut;
        private int shortcutId = 72;
        [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint key);
        [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hwnd, int id);
        internal ExpressEditorHost()
        {
            CreateHandle(new CreateParams { Caption = "SmartPocket.Express", Parent = new IntPtr(-3) });

            timer.Tick += delegate { history.Poll(Handle); if (editor != null && !editor.IsDisposed) editor.ReportCaptureStatus(); if (request.WaitOne(0)) Open(); }; timer.Start();
        }
        internal void ConfigureHistory(Settings settings) { history.Configure(settings); }
        internal void ConfigureHotkey(Keys shortcut, bool enabled, Action save = null)
        {
            if (!enabled)
            {
                if (save != null) save();
                if (HotkeyRegistered) UnregisterHotKey(Handle, shortcutId);
                HotkeyRegistered = false;
                return;
            }
            if (!ModeSettingsForm.ValidHotkey(shortcut)) throw new InvalidOperationException("Выберите F1–F12 или Ctrl/Alt с буквой или цифрой.");
            if (HotkeyRegistered && registeredShortcut == shortcut)
            {
                if (save != null) save();
                return;
            }
            uint modifiers = 0x4000;
            if ((shortcut & Keys.Alt) != 0) modifiers |= 1;
            if ((shortcut & Keys.Control) != 0) modifiers |= 2;
            if ((shortcut & Keys.Shift) != 0) modifiers |= 4;
            int nextId = shortcutId == 72 ? 73 : 72;
            if (!RegisterHotKey(Handle, nextId, modifiers, (uint)(shortcut & Keys.KeyCode)))
                throw new InvalidOperationException("Сочетание " + ModeSettingsForm.HotkeyText(shortcut) + " занято. Выберите другое. Прежний хоткей сохранён.");
            try { if (save != null) save(); }
            catch
            {
                UnregisterHotKey(Handle, nextId);
                throw;
            }
            if (HotkeyRegistered) UnregisterHotKey(Handle, shortcutId);
            shortcutId = nextId; registeredShortcut = shortcut; HotkeyRegistered = true;
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x312 && HotkeyRegistered && !SuppressHotkey && m.WParam.ToInt32() == shortcutId) Open();
            base.WndProc(ref m);
        }
        internal void Open()
        {
            if (!String.IsNullOrEmpty(history.LastError)) history.Retry();
            if (editor != null && !editor.IsDisposed) { editor.SelectLatest(); editor.Show(); editor.WindowState = FormWindowState.Normal; editor.Activate(); return; }
            try { editor = new ExpressEditor(history); editor.Show(); editor.Activate(); }
            catch (Exception ex) { MessageBox.Show(ex.Message, "Экспресс-редактор", MessageBoxButtons.OK, MessageBoxIcon.Information); }
        }
        internal static void ConfigureContextMenu(bool enabled)
        {
            string exe = Application.ExecutablePath;
            foreach (string location in new string[] { @"Software\Classes\*\shell\SmartPocket.Express", @"Software\Classes\Directory\Background\shell\SmartPocket.Express", @"Software\Classes\DesktopBackground\Shell\SmartPocket.Express" })
            {
                if (!enabled)
                {
                    Registry.CurrentUser.DeleteSubKeyTree(location, false);
                    continue;
                }
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(location))
                {
                    key.SetValue("", "Vors — экспресс-редактор буфера"); key.SetValue("Icon", exe);
                    using (RegistryKey command = key.CreateSubKey("command")) command.SetValue("", "\"" + exe + "\" --edit");
                }
            }
        }
        public void Dispose() { timer.Dispose(); request.Dispose(); UnregisterHotKey(Handle, shortcutId); if (editor != null) editor.Close(); DestroyHandle(); }
    }

    internal sealed class ExpressEditor : PocketForm
    {
        private bool finishing, cancelled, ready, captureStatusShown, updatingTabs;
        private readonly Label status;
        private readonly TabControl tabs;
        private readonly Button archive;
        private readonly PocketHistory history;
        private readonly System.Windows.Forms.Timer saveRetry = new System.Windows.Forms.Timer { Interval = 80 };
        private int saveAttempts;
        private ClipboardSnapshot pendingSave;
        private PocketEntry latestWorking;
        private readonly Dictionary<PocketEntry, PendingDraft> drafts = new Dictionary<PocketEntry, PendingDraft>();
        private Dictionary<PocketEntry, PendingDraft> savingDrafts;
        private sealed class PendingDraft { internal string Text; internal byte[] Png; }
        private sealed class PageState { internal PocketEntry Entry; internal RichTextBox Text; internal ImageCanvas Canvas; }
        internal static string TextResult(string all, string selection) { return String.IsNullOrEmpty(selection) ? all : selection; }
        internal ExpressEditor() : this(new PocketHistory()) { history.TryCapture(Handle); SyncTabs(this, EventArgs.Empty); }
        internal ExpressEditor(PocketHistory history)
        {
            this.history = history;
            Text = "Vors · Экспресс-редактор"; Size = new Size(920, 650); MinimumSize = new Size(700, 440);
            TopMost = true; StartPosition = FormStartPosition.CenterScreen; Font = Theme.CreateFont(10); BackColor = Theme.Background; KeyPreview = true;
            status = new Label { Dock = DockStyle.Bottom, Height = 76, Padding = new Padding(12), ForeColor = Theme.Muted, Font = Theme.CreateFont(9.5f), Text = "Скопируйте текст или изображение — появится новая вкладка." };
            tabs = new TabControl { Dock = DockStyle.Fill, Padding = new Point(14, 8), DrawMode = TabDrawMode.OwnerDrawFixed };
            tabs.DrawItem += Theme.DrawTab;
            archive = new Button { Dock = DockStyle.Right, Width = 126 };
            archive.Click += delegate { OpenArchive(); };
            var header = new Panel { Dock = DockStyle.Top, Height = 42, Padding = new Padding(8, 6, 8, 6) };
            header.Controls.Add(archive);
            Controls.Add(tabs); Controls.Add(header); Controls.Add(status); tabs.BringToFront();
            tabs.SelectedIndexChanged += delegate { if (!updatingTabs) UpdateActive(); };
            history.Changed += SyncTabs; SyncTabs(this, EventArgs.Empty);
            Shown += delegate { SelectLatest(); ready = true; UpdateActive(); };
            Resize += delegate { if (ready && WindowState == FormWindowState.Minimized) Finish(); };
            FormClosing += delegate(object sender, FormClosingEventArgs e)
            {
                if (!cancelled && !finishing && !Save()) e.Cancel = true;
            };
            saveRetry.Tick += delegate
            {
                if (PublishPending()) Close();
                else if (pendingSave != null && ++saveAttempts >= 30)
                {
                    saveRetry.Stop();
                    tabs.Enabled = true;
                    pendingSave.Dispose();
                    pendingSave = null;
                    savingDrafts = null;
                    SyncTabs(this, EventArgs.Empty);
                    status.Text = "Буфер всё ещё занят. Изменения остаются во вкладках. Повторите Enter.";
                }
            };

        }
        protected override void OnThemeApplied() { status.ForeColor = Theme.Muted; tabs.Invalidate(); foreach (TabPage p in tabs.TabPages) { var st = p.Tag as PageState; if (st != null && st.Canvas != null) st.Canvas.BackColor = Theme.Surface; } }
        private PageState Active { get { return tabs.SelectedTab == null ? null : tabs.SelectedTab.Tag as PageState; } }
        internal void SelectLatest() { if (tabs.TabCount > 0 && !saveRetry.Enabled) tabs.SelectedIndex = tabs.TabCount - 1; }
        internal void ReportCaptureStatus()
        {
            if (saveRetry.Enabled) return;
            if (!String.IsNullOrEmpty(history.LastError)) { status.Text = history.LastError; captureStatusShown = true; }
            else if (history.ArchiveCleanupPending) { status.Text = "Не удалось удалить просроченные файлы архива. Vors повторит попытку."; captureStatusShown = true; }
            else if (captureStatusShown) { captureStatusShown = false; UpdateActive(); }
        }
        private void SyncTabs(object sender, EventArgs e)
        {
            if (IsDisposed || finishing || saveRetry.Enabled) return;
            int archivedCount = history.Archived.Count();
            archive.Text = "Архив (" + archivedCount + ")";
            archive.Enabled = archivedCount != 0;
            var newest = history.Working.LastOrDefault();
            var selected = Active == null || latestWorking != newest ? newest : Active.Entry;
            updatingTabs = true;
            tabs.SuspendLayout();
            try
            {
                foreach (var removed in drafts.Keys.Where(entry => !history.Items.Contains(entry)).ToArray())
                    drafts.Remove(removed);
                for (int i = tabs.TabCount - 1; i >= 0; i--)
                {
                    var page = tabs.TabPages[i];
                    var state = (PageState)page.Tag;
                    if (history.Working.Contains(state.Entry)) continue;
                    if (history.Items.Contains(state.Entry)) StageDraft(state, drafts);
                    tabs.TabPages.RemoveAt(i);
                    page.Dispose();
                }
                TabPage selectedPage = null;
                for (int i = 0; i < history.Working.Count; i++)
                {
                    var entry = history.Working[i];
                    var page = tabs.TabPages.Cast<TabPage>().FirstOrDefault(candidate => ((PageState)candidate.Tag).Entry == entry);
                    if (page == null)
                        page = new TabPage { BackColor = Theme.Background, Tag = new PageState { Entry = entry } };
                    else if (tabs.TabPages.IndexOf(page) != i)
                        tabs.TabPages.Remove(page);
                    if (!tabs.TabPages.Contains(page))
                    {
                        if (i == tabs.TabCount) tabs.TabPages.Add(page);
                        else tabs.TabPages.Insert(i, page);
                    }
                    page.Text = (i + 1) + " · " + entry.Caption;
                    if (entry == selected) selectedPage = page;
                }
                if (selectedPage != null) tabs.SelectedTab = selectedPage;
                latestWorking = newest;
            }
            catch (Exception error) { status.Text = "Не удалось свернуть вкладку в архив: " + error.Message; return; }
            finally { tabs.ResumeLayout(); updatingTabs = false; }
            UpdateActive();
        }

        private void OpenArchive()
        {
            if (saveRetry.Enabled) return;
            using (var dialog = new EditorArchiveForm(history.Archived.Reverse()))
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                if (!history.Restore(dialog.SelectedEntry)) status.Text = "Этой записи уже нет в архиве.";
            }
        }

        private void LoadPage(TabPage page, PageState state)
        {
            if (state.Text != null || state.Canvas != null) return;
            if (state.Entry.IsImage)
            {
                using (var stream = new MemoryStream(DraftImage(state.Entry), false))
                using (Image image = Image.FromStream(stream))
                    state.Canvas = new ImageCanvas((Bitmap)image.Clone()) { Dock = DockStyle.Fill };
                var tools = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 86, Padding = new Padding(6) };
                AddButton(tools, "Обрезка", () => state.Canvas.Drawing = false);
                AddButton(tools, "Карандаш", () => state.Canvas.Drawing = true);
                AddButton(tools, "Применить обрезку", state.Canvas.Crop);
                AddButton(tools, "↻ Поворот", state.Canvas.Rotate);
                AddButton(tools, "Отменить правку", state.Canvas.Undo);
                AddButton(tools, "В буфер", Finish);
                page.Controls.Add(state.Canvas);
                page.Controls.Add(tools);
                state.Canvas.BringToFront();
            }
            else
            {
                var field = new PocketTextBox(history.SessionToken)
                {
                    Dock = DockStyle.Fill, Text = DraftText(state.Entry), Font = Theme.CreateFont(12),
                    DetectUrls = false, AcceptsTab = true, HideSelection = false
                };
                state.Text = field;
                field.Report = message => status.Text = message;
                var body = new Panel { Dock = DockStyle.Fill };
                body.Controls.Add(field);
                body.Controls.Add(new LineCopyGutter(field));
                field.BringToFront();
                var tools = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 44, Padding = new Padding(6) };
                AddButton(tools, "Текст → картинка", () => CreateTextNote(state));
                tools.Controls.Add(new TextSymbols(field));
                page.Controls.Add(body);
                page.Controls.Add(tools);
                body.BringToFront();
                field.Select(0, 0);
            }
            Theme.Apply(page);
        }

        private void UpdateActive()
        {
            if (!ready || saveRetry.Enabled) return;
            PageState active = Active;
            if (active != null)
            {
                try { LoadPage(tabs.SelectedTab, active); }
                catch (Exception error) { status.Text = "Не удалось открыть вкладку: " + error.Message; return; }
            }
            status.Text = active == null ? "Скопируйте текст или изображение — появится новая вкладка." :
                (active.Text != null ? "Квадратик слева — копировать строку без табуляции и переносов.\nCtrl+C — как есть · Enter — сохранить выделение/текст · Esc — отменить правки." : "Выделите область → Применить обрезку. Карандаш — красный.\nEnter / закрытие / сворачивание — в буфер · Esc — отменить правки.");
        }


        private void AddButton(Control panel, string label, Action action)
        {
            Button button = new Button { Text = label, AutoSize = true, Height = 32 };
            button.Click += delegate { if (!saveRetry.Enabled) action(); }; panel.Controls.Add(button);
        }
        private void CreateTextNote(PageState state)
        {
            using (TextNoteForm note = new TextNoteForm(TextResult(state.Text.Text, state.Text.SelectedText), history))
            {
                if (note.ShowDialog(this) != DialogResult.OK || note.Result == null) return;
                using (Bitmap result = note.Result)
                using (MemoryStream stream = new MemoryStream())
                {
                    result.Save(stream, ImageFormat.Png);
                    history.Add(null, stream.ToArray());
                }
            }
        }
        private string DraftText(PocketEntry entry)
        {
            PendingDraft draft;
            return drafts.TryGetValue(entry, out draft) ? draft.Text : entry.DraftText ?? entry.Text;
        }

        private byte[] DraftImage(PocketEntry entry)
        {
            PendingDraft draft;
            return drafts.TryGetValue(entry, out draft) ? draft.Png : entry.DraftPng ?? entry.Png;
        }

        private void StageDraft(PageState state, Dictionary<PocketEntry, PendingDraft> destination)
        {
            if (state.Text != null)
            {
                string text = state.Text.Text;
                if (text != DraftText(state.Entry)) destination[state.Entry] = new PendingDraft { Text = text };
            }
            else if (state.Canvas != null && state.Canvas.HasChanges)
            {
                using (var png = new MemoryStream())
                {
                    state.Canvas.Picture.Save(png, ImageFormat.Png);
                    destination[state.Entry] = new PendingDraft { Png = png.ToArray() };
                }
            }
        }

        private Dictionary<PocketEntry, PendingDraft> PrepareDrafts()
        {
            var prepared = new Dictionary<PocketEntry, PendingDraft>(drafts);
            foreach (TabPage page in tabs.TabPages) StageDraft((PageState)page.Tag, prepared);
            return prepared;
        }

        private bool Save()
        {
            if (saveRetry.Enabled) return false;
            try
            {
                savingDrafts = PrepareDrafts();
                var active = Active;
                if (active == null || (active.Text == null && active.Canvas == null))
                {
                    CommitDrafts();
                    return true;
                }
                pendingSave = new ClipboardSnapshot();
                pendingSave.Add(PocketHistory.EditorMarker, history.SessionToken);
                if (active.Text != null)
                    pendingSave.Add(13, System.Text.Encoding.Unicode.GetBytes(TextResult(active.Text.Text, active.Text.SelectedText) + "\0"));
                else
                {
                    PendingDraft edited;
                    var png = savingDrafts.TryGetValue(active.Entry, out edited) ? edited.Png : DraftImage(active.Entry);
                    var source = Images.Decode(png);
                    pendingSave.Add(Native.Png, png);
                    pendingSave.Add(Native.DibV5, Images.DibV5(source));
                    pendingSave.Add(Native.Dib, Images.ClassicDib(source));
                }
            }
            catch (Exception error)
            {
                if (pendingSave != null) pendingSave.Dispose();
                pendingSave = null;
                savingDrafts = null;
                status.Text = "Не сохранено: " + error.Message;
                return false;
            }
            if (PublishPending()) return true;
            if (pendingSave == null) return false;
            saveAttempts = 0;
            tabs.Enabled = archive.Enabled = false;
            saveRetry.Start();
            status.Text = "Буфер занят на мгновение — повторяем сохранение…";
            return false;
        }

        private void CommitDrafts()
        {
            foreach (var draft in savingDrafts)
            {
                draft.Key.DraftText = draft.Value.Text;
                draft.Key.DraftPng = draft.Value.Png;
            }
            drafts.Clear();
            savingDrafts = null;
            finishing = true;
        }


        private bool PublishPending()
        {
            if (pendingSave == null) return false;
            if (!Native.OpenClipboard(Handle)) return false;
            try { pendingSave.Publish(); }
            catch (Exception error)
            {
                pendingSave.Dispose();
                pendingSave = null;
                savingDrafts = null;
                saveRetry.Stop();
                tabs.Enabled = true;
                archive.Enabled = history.Archived.Any();
                status.Text = "Не сохранено: " + error.Message;
                return false;
            }
            finally { Native.CloseClipboard(); }
            pendingSave.Dispose(); pendingSave = null; saveRetry.Stop(); tabs.Enabled = true;
            CommitDrafts();
            return true;
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing) { history.Changed -= SyncTabs; saveRetry.Dispose(); if (pendingSave != null) { pendingSave.Dispose(); pendingSave = null; } }
            base.Dispose(disposing);
        }
        private void Finish() { if (finishing || cancelled || IsDisposed) return; if (Save()) Close(); }
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape) { cancelled = true; saveRetry.Stop(); Close(); return true; }
            if (keyData == Keys.Enter || keyData == (Keys.Control | Keys.Enter)) { Finish(); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }
    }

    internal sealed class ImageCanvas : Control
    {
        internal Bitmap Picture;
        private Bitmap previous;
        private bool previousChanged;
        internal bool HasChanges { get; private set; }
        internal bool Drawing;
        private Point start, last;
        private Rectangle selection;
        private bool dragging;
        internal ImageCanvas(Bitmap image) { Picture = image; DoubleBuffered = true; BackColor = Theme.Surface; Cursor = Cursors.Cross; }
        private RectangleF BoundsOnScreen
        {
            get { float scale = Math.Min((float)ClientSize.Width / Picture.Width, (float)ClientSize.Height / Picture.Height); return new RectangleF((Width - Picture.Width * scale) / 2, (Height - Picture.Height * scale) / 2, Picture.Width * scale, Picture.Height * scale); }
        }
        private Point ImagePoint(Point point)
        {
            RectangleF r = BoundsOnScreen;
            return new Point(Math.Max(0, Math.Min(Picture.Width - 1, (int)((point.X - r.X) * Picture.Width / r.Width))), Math.Max(0, Math.Min(Picture.Height - 1, (int)((point.Y - r.Y) * Picture.Height / r.Height))));
        }
        private void Remember()
        {
            if (previous != null) previous.Dispose();
            previous = new Bitmap(Picture);
            previousChanged = HasChanges;
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e); RectangleF r = BoundsOnScreen; e.Graphics.DrawImage(Picture, r);
            if (!selection.IsEmpty) using (Pen pen = new Pen(Theme.Accent, 2)) { pen.DashStyle = DashStyle.Dash; e.Graphics.DrawRectangle(pen, r.X + selection.X * r.Width / Picture.Width, r.Y + selection.Y * r.Height / Picture.Height, selection.Width * r.Width / Picture.Width, selection.Height * r.Height / Picture.Height); }
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e); if (e.Button != MouseButtons.Left || !BoundsOnScreen.Contains(e.Location)) return;
            Focus(); Capture = true; dragging = true; start = last = ImagePoint(e.Location); selection = Rectangle.Empty;
            if (Drawing) Remember();
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e); if (!dragging) return; Point p = ImagePoint(e.Location);
            if (Drawing)
            {
                using (Graphics g = Graphics.FromImage(Picture))
                using (Pen pen = new Pen(Color.Red, 4))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    pen.StartCap = pen.EndCap = LineCap.Round;
                    g.DrawLine(pen, last, p);
                }
                HasChanges = true;
            }
            else selection = Rectangle.FromLTRB(Math.Min(start.X, p.X), Math.Min(start.Y, p.Y), Math.Max(start.X, p.X) + 1, Math.Max(start.Y, p.Y) + 1);
            last = p; Invalidate();
        }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); dragging = false; Capture = false; }
        internal void Crop() { if (selection.Width < 2 || selection.Height < 2) return; Remember(); Bitmap cropped = Picture.Clone(selection, PixelFormat.Format32bppArgb); Picture.Dispose(); Picture = cropped; HasChanges = true; selection = Rectangle.Empty; Invalidate(); }
        internal void Rotate() { Remember(); Picture.RotateFlip(RotateFlipType.Rotate90FlipNone); HasChanges = true; selection = Rectangle.Empty; Invalidate(); }
        internal void Undo()
        {
            if (previous == null) return;
            Bitmap swap = Picture;
            Picture = previous;
            previous = swap;
            bool wasChanged = HasChanges;
            HasChanges = previousChanged;
            previousChanged = wasChanged;
            selection = Rectangle.Empty;
            Invalidate();
        }
        protected override void Dispose(bool disposing) { if (disposing) { Picture.Dispose(); if (previous != null) previous.Dispose(); } base.Dispose(disposing); }
    }
}
