using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace SmartPocket
{
    internal sealed class PocketTextBox : RichTextBox
    {
        private readonly byte[] sessionToken;
        private readonly Timer retry = new Timer { Interval = 80 };
        private string pendingText, originalText;
        private int selectionStart, selectionLength, attempts;
        private uint requestedSequence;
        private bool cut;
        internal Action<string> Report;
        internal PocketTextBox(byte[] token)
        {
            sessionToken = token;
            retry.Tick += delegate
            {
                if (Native.GetClipboardSequenceNumber() != requestedSequence) { CancelCopy("Буфер уже изменился. Нажмите копирование ещё раз."); return; }
                if (TryPublish()) return;
                if (++attempts >= 30) CancelCopy("Буфер занят. Повторите копирование; текст не удалён.");
            };
        }
        internal static string CleanLine(string line) { return line.Replace("\t", "").Replace("\r", "").Replace("\n", ""); }
        internal void CopyLine(string line) { BeginCopy(CleanLine(line), false); }
        private void CopySelection(bool remove)
        {
            if (SelectionLength == 0 || remove && ReadOnly) return;
            BeginCopy(SelectedText, remove);
        }
        private void BeginCopy(string value, bool remove)
        {
            retry.Stop(); pendingText = value; cut = remove; originalText = Text;
            selectionStart = SelectionStart; selectionLength = SelectionLength; attempts = 0;
            requestedSequence = Native.GetClipboardSequenceNumber();
            if (!TryPublish()) { retry.Start(); if (Report != null) Report("Буфер занят на мгновение — повторяем копирование…"); }
        }
        private bool TryPublish()
        {
            if (!Native.OpenClipboard(Handle)) return false;
            bool saved = false;
            try
            {
                using (ClipboardSnapshot data = new ClipboardSnapshot())
                {
                    data.Add(PocketHistory.EditorMarker, sessionToken);
                    data.Add(13, System.Text.Encoding.Unicode.GetBytes(pendingText + "\0"));
                    data.Publish(); saved = true;
                }
            }
            catch (Exception ex) { if (Report != null) Report("Не удалось скопировать: " + ex.Message); }
            finally { Native.CloseClipboard(); }
            if (!saved) return false;
            retry.Stop();
            if (cut && Text == originalText && SelectionStart == selectionStart && SelectionLength == selectionLength) SelectedText = "";
            cut = false; pendingText = null;
            if (Report != null) Report("Скопировано в буфер. Новая вкладка не создаётся.");
            return true;
        }
        private void CancelCopy(string message) { retry.Stop(); cut = false; pendingText = null; if (Report != null) Report(message); }
        protected override bool ProcessCmdKey(ref Message msg, Keys keys)
        {
            if (keys == (Keys.Control | Keys.C) || keys == (Keys.Control | Keys.Insert)) { CopySelection(false); return true; }
            if (keys == (Keys.Control | Keys.X) || keys == (Keys.Shift | Keys.Delete)) { CopySelection(true); return true; }
            return base.ProcessCmdKey(ref msg, keys);
        }
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x301 || m.Msg == 0x300) { CopySelection(m.Msg == 0x300); return; }
            base.WndProc(ref m);
        }
        protected override void Dispose(bool disposing) { if (disposing) retry.Dispose(); base.Dispose(disposing); }
    }

    internal sealed class LineCopyGutter : Control
    {
        private readonly PocketTextBox editor;
        private readonly ToolTip tip = new ToolTip();
        private sealed class Hit { internal Rectangle Bounds; internal string Text; }
        private readonly List<Hit> hits = new List<Hit>();
        internal LineCopyGutter(PocketTextBox editor)
        {
            this.editor = editor; Width = 38; Dock = DockStyle.Left; DoubleBuffered = true;
            BackColor = Theme.Background; Cursor = Cursors.Hand; AccessibleName = "Копировать строку без табуляции и переносов";
            tip.SetToolTip(this, "Скопировать строку без табуляции и переносов. Новая вкладка не создаётся.");
            editor.VScroll += RefreshLines; editor.HScroll += RefreshLines; editor.TextChanged += RefreshLines;
            editor.Resize += RefreshLines; editor.FontChanged += RefreshLines;
        }
        private void RefreshLines(object sender, EventArgs e) { Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e); hits.Clear(); if (!editor.IsHandleCreated || editor.IsDisposed) return;
            string content = editor.Text;
            int visible = editor.GetCharIndexFromPosition(new Point(1, 1));
            int index = visible == 0 ? 0 : content.LastIndexOf('\n', Math.Min(visible - 1, content.Length - 1)) + 1;
            while (index <= content.Length)
            {
                int end = content.IndexOf('\n', index); if (end < 0) end = content.Length;
                Point position = editor.GetPositionFromCharIndex(index);
                if (position.Y > Height) break;
                int size = Math.Min(22, Math.Max(16, editor.Font.Height));
                Rectangle square = new Rectangle((Width - size) / 2, position.Y + 1, size, size);
                if (square.Bottom > 0 && square.Top >= 0 && square.Top < Height)
                {
                    hits.Add(new Hit { Bounds = square, Text = content.Substring(index, end - index) });
                    using (Pen pen = new Pen(Theme.Accent))
                    {
                        e.Graphics.DrawRectangle(pen, square);
                        e.Graphics.DrawRectangle(pen, square.X + 5, square.Y + 4, size - 10, size - 9);
                    }
                }
                if (end == content.Length) break; index = end + 1;
            }
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e); if (e.Button != MouseButtons.Left) return;
            foreach (Hit hit in hits) if (hit.Bounds.Contains(e.Location)) { editor.CopyLine(hit.Text); return; }
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                editor.VScroll -= RefreshLines; editor.HScroll -= RefreshLines; editor.TextChanged -= RefreshLines;
                editor.Resize -= RefreshLines; editor.FontChanged -= RefreshLines; tip.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
