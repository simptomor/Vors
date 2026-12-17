using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Forms = System.Windows.Forms;
using Rectangle = System.Drawing.Rectangle;

namespace Vors
{
    internal partial class MainWindow
    {
        private sealed partial class WidgetWindow : Window
        {
            private readonly MainWindow panel;
            private readonly WidgetEntry entry;
            private readonly DispatcherTimer timer = new DispatcherTimer();
            private static readonly IntPtr Bottom = new IntPtr(1);
            private IntPtr handle;
            private bool closed;
            internal Func<bool> HasTemporaryData = () => false;

            public WidgetWindow(MainWindow panel, WidgetEntry entry)
            {
                this.panel = panel;
                this.entry = entry;
                Title = "Vors · " + entry.Title;
                Width = 264;
                SizeToContent = SizeToContent.Height;
                WindowStyle = WindowStyle.None;
                ResizeMode = ResizeMode.NoResize;
                ShowInTaskbar = ShowActivated = false;
                AllowsTransparency = true;
                Background = Brushes.Transparent;
                FontFamily = new FontFamily(MainFontStack);
                UseLayoutRounding = true;
                var layout = new StackPanel();
                var header = Columns(double.NaN, 26);
                header.Margin = new Thickness(0, 0, 0, 7);
                var drag = Columns(21, double.NaN);
                drag.Background = Brushes.Transparent;
                drag.Cursor = Cursors.SizeAll;
                drag.ToolTip = "Перетащите за заголовок";
                drag.MouseLeftButtonDown += (s, e) =>
                {
                    if (e.ButtonState != MouseButtonState.Pressed) return;
                    DragMove();
                    if (closed) return;
                    Place(Enumerable.Empty<WidgetWindow>(), dropped: Bounds.Location);
                    panel.SaveWidgets();
                };
                Add(drag, Glyph(entry.Key, "Accent", 18), 0);
                var title = Label(entry.Title, 14, "Text", FontWeights.SemiBold);
                title.Margin = new Thickness(6, 0, 0, 0);
                Add(drag, title, 0, 1);
                Add(header, drag, 0);
                var close = IconAction("Убрать с рабочего стола", "Close", () => panel.SetWidget(entry, false));
                Add(header, close, 0, 1);
                layout.Children.Add(header);
                switch (entry.Key)
                {
                    case "Clock": layout.Children.Add(Clock()); break;
                    case "Exchange": layout.Children.Add(CurrencyConverter()); break;
                    case "Photo": layout.Children.Add(Photo()); break;
                    case "Puzzle": layout.Children.Add(Puzzle()); break;
                    case "Crosses": layout.Children.Add(Crosses()); break;
                    case "Calendar": layout.Children.Add(CalendarView()); break;
                    case "Edit": layout.Children.Add(Note()); break;
                    case "Timer": layout.Children.Add(Countdown()); break;
                    case "Bmi": layout.Children.Add(BmiCalculator()); break;
                    case "Stopwatch": layout.Children.Add(StopwatchView()); break;
                }
                var surface = Card(layout);
                surface.Padding = new Thickness(12, 8, 12, 12);
                Content = surface;
                SourceInitialized += (s, e) =>
                {
                    handle = new WindowInteropHelper(this).Handle;
                    const int extendedStyle = -20, toolWindow = 0x80;
                    SetWindowLong(handle, extendedStyle, GetWindowLong(handle, extendedStyle) | toolWindow);
                };
                Deactivated += (s, e) => SetDesktopOrder(false);
                Closed += (s, e) =>
                {
                    closed = true;
                    timer.Stop();
                    // Alt+F4 also updates the switch. On application exit keep the layout.
                    if (entry.Window == this && !panel.canClose && !Dispatcher.HasShutdownStarted)
                    {
                        entry.Window = null;
                        panel.SetWidget(entry, false);
                    }
                };
            }

            internal void SetDesktopOrder(bool show)
            {
                if (closed) return;
                if (show && WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
                Native.SetWindowPos(handle, show ? IntPtr.Zero : Bottom, 0, 0, 0, 0, 0x13);
            }

            private static Button IconAction(string title, string glyph, Action action)
            {
                var button = MakeButton(title, action, 26);
                button.Padding = new Thickness(0);
                button.ToolTip = title;
                button.Content = Glyph(glyph, "Muted", 16);
                button.Background = Brushes.Transparent;
                return button;
            }

            private static TextBlock Center(string text, double size, string color)
            {
                var label = Label(text, size, color, FontWeights.SemiBold);
                label.HorizontalAlignment = HorizontalAlignment.Center;
                return label;
            }

            private Rectangle Bounds
            {
                get
                {
                    Native.Rect rect;
                    GetWindowRect(handle, out rect);
                    return Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom);
                }
            }

            // Screen and GetWindowRect both use physical pixels, including on mixed-DPI desktops.
            internal void Place(IEnumerable<WidgetWindow> others, bool restore = false,
                bool arrange = false, System.Drawing.Point? dropped = null)
            {
                var saved = entry.Placement;
                var point = dropped ?? (!arrange && saved.X.HasValue && saved.Y.HasValue
                    ? new System.Drawing.Point(saved.X.Value, saved.Y.Value) : Forms.Cursor.Position);
                var area = Forms.Screen.FromPoint(point).WorkingArea;
                uint x, y;
                if (Native.GetDpiForMonitor(Native.MonitorFromPoint(point, 2), 0, out x, out y) != 0) x = y = 96;
                int width = (int)Math.Ceiling(Width * x / 96.0);
                int height = (int)Math.Ceiling(ActualHeight * y / 96.0);
                int gap = (int)(12 * x / 96);
                if (!dropped.HasValue && (arrange || !saved.X.HasValue || !saved.Y.HasValue))
                {
                    var occupied = others.Select(w => w.Bounds).ToList();
                    if (!restore && panel.IsVisible)
                    {
                        Native.Rect rect;
                        GetWindowRect(new WindowInteropHelper(panel).Handle, out rect);
                        occupied.Add(Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom));
                    }
                    point = FreeSpot(area, width, height, gap, occupied);
                }
                saved.X = Math.Max(area.Left, Math.Min(area.Right - width, point.X));
                saved.Y = Math.Max(area.Top, Math.Min(area.Bottom - height, point.Y));
                Native.SetWindowPos(handle, restore ? Bottom : IntPtr.Zero, saved.X.Value, saved.Y.Value, 0, 0, 0x11);
            }

            private static System.Drawing.Point FreeSpot(Rectangle area, int width, int height, int gap, List<Rectangle> used)
            {
                for (int x = area.Right - width - gap; x >= area.Left; x -= width + gap)
                {
                    int y = area.Top + gap;
                    while (y + height <= area.Bottom)
                    {
                        var box = new Rectangle(x, y, width, height);
                        var overlap = used.FirstOrDefault(b => b.IntersectsWith(box));
                        if (overlap.IsEmpty) return box.Location;
                        y = overlap.Bottom + gap;
                    }
                }
                int offset = gap * (1 + used.Count);
                return new System.Drawing.Point(area.Left + offset, area.Top + offset);
            }

            [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out Native.Rect rect);
            [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr window, int index);
            [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr window, int index, int value);
        }
    }
}
