using System;
using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Vors
{
    internal partial class MainWindow
    {
        private sealed partial class WidgetWindow
        {
            private static readonly CultureInfo Russian = CultureInfo.GetCultureInfo("ru-RU");

            private FrameworkElement Clock()
            {
                var layout = RowGrid(61, 28);
                var time = Center("", 47, "Text");
                var date = Center("", 15, "Muted");
                Add(layout, time, 0);
                Add(layout, date, 1);
                Action update = () =>
                {
                    var now = DateTime.Now;
                    time.Text = now.ToString("HH:mm:ss", Russian);
                    date.Text = now.ToString("dddd, d MMMM", Russian);
                };
                update();
                timer.Interval = TimeSpan.FromSeconds(1);
                timer.Tick += (s, e) => update();
                timer.Start();
                return layout;
            }

            private FrameworkElement CalendarView()
            {
                var layout = RowGrid(34, 196);
                var heading = Columns(30, double.NaN, 30);
                Action<int> change = null;
                var month = MakeButton("Сегодня", () => change(0), 28);
                month.ToolTip = "Вернуться к текущему месяцу";
                month.Background = Brushes.Transparent;
                month.Padding = new Thickness(0);
                month.FontSize = 15;
                var days = new UniformGrid { Rows = 7, Columns = 7 };
                var today = DateTime.Today;
                var current = new DateTime(today.Year, today.Month, 1);
                Action render = () =>
                {
                    month.Content = Russian.TextInfo.ToTitleCase(current.ToString("MMMM yyyy", Russian));
                    days.Children.Clear();
                    foreach (var day in new[] { "Пн", "Вт", "Ср", "Чт", "Пт", "Сб", "Вс" })
                        days.Children.Add(Center(day, 12, "Muted"));
                    int start = ((int)current.DayOfWeek + 6) % 7;
                    for (int i = 0; i < start; ++i) days.Children.Add(new Border());
                    for (int i = 1; i <= DateTime.DaysInMonth(current.Year, current.Month); ++i)
                    {
                        bool selected = current.AddDays(i - 1) == today;
                        var cell = new Border { CornerRadius = new CornerRadius(10), Margin = new Thickness(2, 0, 2, 0),
                            Child = Center(i.ToString(), 13, selected ? "AccentText" : (start + i - 1) % 7 >= 5 ? "Accent" : "Text") };
                        if (selected) cell.SetResourceReference(Border.BackgroundProperty, "Accent");
                        days.Children.Add(cell);
                    }
                };
                change = delta =>
                {
                    if (delta == 0) current = new DateTime(today.Year, today.Month, 1);
                    else if ((delta > 0 && current.Year < 9999) || (delta < 0 && current.Year > 1))
                        current = current.AddMonths(delta);
                    render();
                };
                Add(heading, IconAction("Предыдущий месяц", "ChevronBack", () => change(-1)), 0);
                Add(heading, month, 0, 1);
                Add(heading, IconAction("Следующий месяц", "Chevron", () => change(1)), 0, 2);
                Add(layout, heading, 0);
                Add(layout, days, 1);
                render();
                timer.Interval = TimeSpan.FromMinutes(1);
                timer.Tick += (s, e) =>
                {
                    if (today == DateTime.Today) return;
                    bool following = current.Year == today.Year && current.Month == today.Month;
                    today = DateTime.Today;
                    if (following) change(0);
                    else render();
                };
                timer.Start();
                return layout;
            }

            private FrameworkElement Note()
            {
                var text = new TextBox
                {
                    Height = 156, Text = panel.widgetSettings.Note ?? "", MaxLength = 50000,
                    AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    BorderThickness = new Thickness(0), Background = Brushes.Transparent,
                    Padding = new Thickness(3), FontSize = 15
                };
                AutomationProperties.SetName(text, "Текст заметки");
                text.SetResourceReference(Control.ForegroundProperty, "Text");
                text.SetResourceReference(TextBox.CaretBrushProperty, "Text");
                text.Resources[typeof(ScrollBar)] = ThemeStyle("PocketScrollBar");
                text.TextChanged += (s, e) =>
                {
                    panel.widgetSettings.Note = text.Text;
                    panel.noteSave.Stop();
                    panel.noteSave.Start();
                };
                return text;
            }

            private FrameworkElement StopwatchView()
            {
                var layout = RowGrid(56, 38, 29, 24, 24, 24);
                var watch = new Stopwatch();
                HasTemporaryData = () => watch.IsRunning || watch.ElapsedTicks > 0;
                var display = Center("00:00,00", 34, "Text");
                Add(layout, new Viewbox { Child = display, StretchDirection = StretchDirection.DownOnly }, 0);
                var controls = Columns(double.NaN, 6, double.NaN, 6, double.NaN);
                Add(layout, controls, 1);
                Add(layout, Center("Последние круги", 12, "Muted"), 2);
                var laps = new TextBlock[3];
                for (int i = 0; i < laps.Length; i++)
                {
                    laps[i] = Center("—", 14, i == 0 ? "Text" : "Muted");
                    Add(layout, laps[i], i + 3);
                }
                int count = 0;
                TimeSpan previous = TimeSpan.Zero;
                Func<TimeSpan, string> format = time => String.Format("{0:00}:{1:00},{2:00}",
                    (long)time.TotalMinutes, time.Seconds, time.Milliseconds / 10);
                var lap = MakeButton("Круг", () => {
                    var now = watch.Elapsed;
                    for (int i = laps.Length - 1; i > 0; i--) laps[i].Text = laps[i - 1].Text;
                    laps[0].Text = "Круг " + (++count) + "     " + format(now - previous);
                    previous = now;
                }, 32);
                lap.IsEnabled = false;
                Button start = null;
                start = MakeButton("Старт", () => {
                    if (watch.IsRunning) { watch.Stop(); timer.Stop(); }
                    else { watch.Start(); timer.Start(); }
                    display.Text = format(watch.Elapsed);
                    lap.IsEnabled = watch.IsRunning;
                    start.Content = watch.IsRunning ? "Пауза" : "Дальше";
                    AutomationProperties.SetName(start, (string)start.Content);
                }, 32);
                var reset = MakeButton("Сброс", () => {
                    timer.Stop();
                    watch.Reset();
                    previous = TimeSpan.Zero;
                    count = 0;
                    foreach (var row in laps) row.Text = "—";
                    display.Text = format(watch.Elapsed);
                    lap.IsEnabled = false;
                    start.Content = "Старт";
                    AutomationProperties.SetName(start, "Старт");
                }, 32);
                start.Padding = lap.Padding = reset.Padding = new Thickness(0);
                Add(controls, start, 0);
                Add(controls, lap, 0, 2);
                Add(controls, reset, 0, 4);
                timer.Interval = TimeSpan.FromMilliseconds(30);
                timer.Tick += (s, e) => display.Text = format(watch.Elapsed);
                return layout;
            }

            private FrameworkElement Countdown()
            {
                var layout = RowGrid(64, 40, 40);
                var display = Center("", 44, "Text");
                var presets = new UniformGrid { Rows = 1, Columns = 4 };
                var controls = Columns(double.NaN, 8, double.NaN);
                var watch = new Stopwatch();
                int minutes = 5;
                bool done = false;
                HasTemporaryData = () => !done && (watch.IsRunning || watch.ElapsedTicks > 0);
                Action toggleTimer = null;
                var toggle = MakeButton("Старт", () => toggleTimer(), 32);
                Action update = () =>
                {
                    int left = minutes * 60 - (int)watch.Elapsed.TotalSeconds;
                    if (left <= 0 && !done)
                    {
                        done = true;
                        watch.Stop();
                        timer.Stop();
                        System.Media.SystemSounds.Exclamation.Play();
                    }
                    display.Text = done ? "Время!" : String.Format("{0:00}:{1:00}", left / 60, left % 60);
                    toggle.Content = watch.IsRunning ? "Пауза" : done || watch.ElapsedTicks == 0 ? "Старт" : "Дальше";
                    presets.IsEnabled = !watch.IsRunning;
                };
                Action reset = () => { timer.Stop(); watch.Reset(); done = false; update(); };
                foreach (int duration in new[] { 1, 5, 15, 25 })
                {
                    var preset = MakeButton(duration + " мин", () => { minutes = duration; reset(); }, 28);
                    preset.Padding = new Thickness(0);
                    preset.Margin = new Thickness(2, 0, 2, 0);
                    presets.Children.Add(preset);
                }
                toggleTimer = () =>
                {
                    if (done) reset();
                    if (watch.IsRunning) { watch.Stop(); timer.Stop(); }
                    else { watch.Start(); timer.Start(); }
                    update();
                };
                timer.Interval = TimeSpan.FromMilliseconds(200);
                timer.Tick += (s, e) => update();
                Add(layout, display, 0);
                Add(layout, presets, 1);
                Add(controls, toggle, 0);
                Add(controls, MakeButton("Сброс", reset, 32), 0, 2);
                Add(layout, controls, 2);
                update();
                return layout;
            }
        }
    }
}
