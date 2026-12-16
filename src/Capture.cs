using System;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Media.Imaging;
using Forms = System.Windows.Forms;

namespace Vors
{
    internal static class Native
    {
        [StructLayout(LayoutKind.Sequential)]
        internal struct Rect
        {
            public int Left, Top, Right, Bottom;
        }

        [DllImport("user32.dll", SetLastError = true)]
        internal static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);
        [DllImport("user32.dll")]
        internal static extern bool UnregisterHotKey(IntPtr window, int id);
        [DllImport("user32.dll")]
        internal static extern IntPtr MonitorFromPoint(Point point, uint flags);
        [DllImport("shcore.dll")]
        internal static extern int GetDpiForMonitor(IntPtr monitor, int mode, out uint x, out uint y);
        [DllImport("user32.dll")]
        internal static extern bool SetWindowPos(IntPtr window, IntPtr insertAfter, int x, int y,
            int width, int height, uint flags);
        [DllImport("gdi32.dll")]
        internal static extern bool DeleteObject(IntPtr obj);
    }

    internal static class ScreenCapture
    {
        private static Rectangle DesktopBounds()
        {
            return Forms.Screen.AllScreens.Select(screen => screen.Bounds).Aggregate(Rectangle.Union);
        }

        public static Bitmap TakeDesktop()
        {
            return CaptureDesktop(DesktopBounds());
        }

        public static RegionCaptureResult EditRegion()
        {
            Rectangle bounds = DesktopBounds();
            using (var desktop = CaptureDesktop(bounds))
            using (var picker = new RegionPicker(desktop, bounds))
            {
                return picker.ShowDialog() == Forms.DialogResult.OK ? picker.Result : null;
            }
        }

        private static Bitmap CaptureDesktop(Rectangle bounds)
        {
            var image = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format24bppRgb);
            try
            {
                using (var graphics = Graphics.FromImage(image))
                {
                    IntPtr screen = GetDC(IntPtr.Zero);
                    if (screen == IntPtr.Zero) throw new Win32Exception();
                    try
                    {
                        IntPtr destination = graphics.GetHdc();
                        try
                        {
                            const uint sourceCopyAndLayeredWindows = 0x40CC0020;
                            if (!BitBlt(destination, 0, 0, bounds.Width, bounds.Height, screen,
                                bounds.X, bounds.Y, sourceCopyAndLayeredWindows)) throw new Win32Exception();
                        }
                        finally { graphics.ReleaseHdc(destination); }
                    }
                    finally { ReleaseDC(IntPtr.Zero, screen); }
                }
                return image;
            }
            catch
            {
                image.Dispose();
                throw;
            }
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr GetDC(IntPtr window);
        [DllImport("user32.dll")]
        private static extern int ReleaseDC(IntPtr window, IntPtr dc);
        [DllImport("gdi32.dll", SetLastError = true)]
        private static extern bool BitBlt(IntPtr destination, int x, int y, int width, int height,
            IntPtr source, int sourceX, int sourceY, uint operation);
    }

    internal sealed class RegionCaptureResult
    {
        public readonly BitmapSource Image;
        public readonly bool Saved;

        public RegionCaptureResult(BitmapSource image, bool saved)
        {
            Image = image;
            Saved = saved;
        }
    }

    internal sealed partial class RegionPicker : Forms.Form
    {
        private readonly Bitmap image;
        private readonly Rectangle desktop;
        private readonly Rectangle hintScreen;
        private Point origin;
        private Point current;
        private bool dragging;

        private Rectangle selection;
        public RegionCaptureResult Result { get; private set; }

        public RegionPicker(Bitmap image, Rectangle desktop)
        {
            this.image = image;
            this.desktop = desktop;
            hintScreen = Forms.Screen.FromPoint(Forms.Cursor.Position).Bounds;
            FormBorderStyle = Forms.FormBorderStyle.None;
            StartPosition = Forms.FormStartPosition.Manual;
            AutoScaleMode = Forms.AutoScaleMode.None;
            ShowInTaskbar = false;
            TopMost = true;
            KeyPreview = true;
            DoubleBuffered = true;
            Cursor = Forms.Cursors.Cross;
            Bounds = desktop;
            Text = "Vors — Выбор области";
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Native.SetWindowPos(Handle, IntPtr.Zero, desktop.X, desktop.Y, desktop.Width, desktop.Height, 0x0014);
            Activate();
        }

        protected override bool ProcessCmdKey(ref Forms.Message msg, Forms.Keys keyData)
        {
            if (ProcessEditorKey(keyData)) return true;
            if (keyData == Forms.Keys.Escape)
            {
                DialogResult = Forms.DialogResult.Cancel;
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void OnMouseDown(Forms.MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (exporting) return;
            if (e.Button == Forms.MouseButtons.Right) DialogResult = Forms.DialogResult.Cancel;
            if (e.Button != Forms.MouseButtons.Left) return;
            if (!selection.IsEmpty)
            {
                StartAnnotation(e.Location);
                return;
            }
            dragging = true;
            Capture = true;
            origin = current = Limit(e.Location);
            Invalidate();
        }

        protected override void OnMouseMove(Forms.MouseEventArgs e)
        {
            base.OnMouseMove(e);
            UpdateAnnotation(e.Location);
            if (!dragging) return;
            current = Limit(e.Location);
            Invalidate();
        }

        protected override void OnMouseUp(Forms.MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != Forms.MouseButtons.Left) return;
            if (FinishAnnotation(e.Location) || !dragging) return;
            current = Limit(e.Location);
            dragging = false;
            Capture = false;
            var selected = SelectedRectangle();
            if (selected.Width > 0 && selected.Height > 0) BeginEditing(selected, e.Location);
            Invalidate();
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (!Capture) CancelStroke();
            if (!dragging || Capture) return;
            dragging = false;
            Invalidate();
        }

        private Point Limit(Point p)
        {
            return new Point(Math.Max(0, Math.Min(desktop.Width, p.X)), Math.Max(0, Math.Min(desktop.Height, p.Y)));
        }

        private Rectangle SelectedRectangle()
        {
            return Rectangle.FromLTRB(Math.Min(origin.X, current.X), Math.Min(origin.Y, current.Y),
                Math.Max(origin.X, current.X), Math.Max(origin.Y, current.Y));
        }

        protected override void OnPaint(Forms.PaintEventArgs e)
        {
            var graphics = e.Graphics;
            graphics.DrawImageUnscaled(image, 0, 0);
            Rectangle selected = dragging ? SelectedRectangle() : selection;
            using (var scrim = new SolidBrush(Color.FromArgb(153, 11, 19, 24)))
            using (var shaded = new Region(ClientRectangle))
            {
                shaded.Exclude(selected);
                graphics.FillRegion(scrim, shaded);
            }
            if (selected.Width > 0 && selected.Height > 0)
            {
                using (var border = new Pen(Color.FromArgb(161, 240, 202), 2))
                    graphics.DrawRectangle(border, selected);
                if (dragging)
                {
                    string size = String.Format("{0} × {1}", selected.Width, selected.Height);
                    var nearSelection = new Rectangle(hintScreen.Left - desktop.Left, hintScreen.Top - desktop.Top,
                        hintScreen.Width, hintScreen.Height);
                    DrawLabel(graphics, size, nearSelection, selected.Top - 38, selected.Left);
                }
                else DrawAnnotations(graphics, true);
            }
            else
            {
                var visible = new Rectangle(hintScreen.Left - desktop.Left, hintScreen.Top - desktop.Top,
                    hintScreen.Width, hintScreen.Height);
                DrawLabel(graphics, "Потяните, чтобы выбрать область   ·   Esc — отмена", visible, visible.Top + 24, null);
            }
        }

        private static void DrawLabel(Graphics graphics, string text, Rectangle area, int y, int? x)
        {
            using (var font = new Font("Segoe UI", 12, FontStyle.Regular, GraphicsUnit.Point))
            using (var fill = new SolidBrush(Color.FromArgb(20, 28, 33)))
            using (var stroke = new Pen(Color.FromArgb(78, 111, 105)))
            {
                var size = Forms.TextRenderer.MeasureText(text, font);
                int width = size.Width + 26;
                int left = x.HasValue ? Math.Max(area.Left, Math.Min(x.Value, area.Right - width)) : area.Left + (area.Width - width) / 2;
                var label = new Rectangle(left, Math.Max(area.Top + 4, y), width, size.Height + 12);
                graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using (var path = new GraphicsPath())
                {
                    const int diameter = 12;
                    path.AddArc(label.Left, label.Top, diameter, diameter, 180, 90);
                    path.AddArc(label.Right - diameter, label.Top, diameter, diameter, 270, 90);
                    path.AddArc(label.Right - diameter, label.Bottom - diameter, diameter, diameter, 0, 90);
                    path.AddArc(label.Left, label.Bottom - diameter, diameter, diameter, 90, 90);
                    path.CloseFigure();
                    graphics.FillPath(fill, path);
                    graphics.DrawPath(stroke, path);
                }
                Forms.TextRenderer.DrawText(graphics, text, font, label, Color.White,
                    Forms.TextFormatFlags.HorizontalCenter | Forms.TextFormatFlags.VerticalCenter |
                    Forms.TextFormatFlags.SingleLine | Forms.TextFormatFlags.NoPadding);
            }
        }
    }
}
