using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;

namespace Vors
{
    internal sealed class WidgetPlacement
    {
        public bool Enabled { get; set; }
        public int? X { get; set; }
        public int? Y { get; set; }
    }

    internal sealed class WidgetSettings
    {
        public Dictionary<string, WidgetPlacement> Positions { get; set; }
        public string Note { get; set; }
        public string[] Currencies { get; set; }
        public string Folder { get; set; }
        public int Seconds { get; set; }
        public bool CrossesMuted { get; set; }
        public CrossesLevel CrossesDifficulty { get; set; }
        public int CrossesDelayMs { get; set; }
        public TournamentHistory Tournaments { get; set; }
    }

    internal partial class MainWindow
    {
        private sealed class WidgetEntry
        {
            public string Key, Title;
            public WidgetPlacement Placement;
            public WidgetWindow Window;
            public ToggleButton Switch;
        }

        private readonly List<WidgetEntry> widgets = new List<WidgetEntry>();
        private WidgetSettings widgetSettings;
        private string widgetPath;
        private TextBlock widgetCount;
        private readonly DispatcherTimer noteSave = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };

        private readonly DispatcherTimer desktopCheck = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        private IntPtr lastForeground;

        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern IntPtr GetShellWindow();
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(IntPtr window, System.Text.StringBuilder name, int capacity);

        // Win+D can raise Explorer's desktop above non-minimizable tool windows.
        private void CheckDesktop(object sender, EventArgs args)
        {
            var foreground = GetForegroundWindow();
            if (foreground == IntPtr.Zero || foreground == lastForeground) return;
            lastForeground = foreground;
            var name = new System.Text.StringBuilder(64);
            GetClassName(foreground, name, name.Capacity);
            if (foreground == GetShellWindow() || name.ToString() == "WorkerW")
            {
                foreach (var item in widgets)
                    if (item.Window != null) item.Window.SetDesktopOrder(true);
            }
            else if (!IsVisible && !widgets.Any(item => item.Window != null && item.Window.IsActive))
                LowerWidgets();
        }

        private void LowerWidgets()
        {
            foreach (var item in widgets)
                if (item.Window != null && !item.Window.IsActive) item.Window.SetDesktopOrder(false);
        }

        private FrameworkElement BuildWidgets()
        {
            widgetPath = Path.Combine(Path.GetDirectoryName(preferencesPath), "widgets.json");
            widgetSettings = PreferencesFile.Read<WidgetSettings>(widgetPath);
            if (widgetSettings.Positions == null) widgetSettings.Positions = new Dictionary<string, WidgetPlacement>();
            noteSave.Tick += (s, e) => SaveWidgets();
            desktopCheck.Tick += CheckDesktop;
            Closed += (s, e) =>
            {
                desktopCheck.Stop();
                if (noteSave.IsEnabled) SaveWidgets();
            };

            var layout = RowGrid(34, double.NaN, 26);
            var heading = Columns(double.NaN, 116);
            widgetCount = Label("", 15, "Text", FontWeights.Bold);
            Add(heading, widgetCount, 0);
            var arrange = MakeButton("Расставить", ArrangeWidgets, 28);
            arrange.ToolTip = "Расставить включённые виджеты на текущем экране";
            arrange.FontSize = 12;
            Add(heading, arrange, 0, 1);
            Add(layout, heading, 0);

            var list = new StackPanel();
            AddWidget(list, "Clock", "Часы", "Время с секундами и дата", "#3276CC");
            AddWidget(list, "Exchange", "Конвертер валют", "До семи валют, криптовалюты и сырьё", "#21785C");
            AddWidget(list, "Photo", "Фоторамка", "Слайд-шоу из папки", "#B44579");
            AddWidget(list, "Puzzle", "Пятнашки", "Поле 4 × 4 и счётчик ходов", "#7458CB");
            AddWidget(list, "Crosses", "Крестики-нолики", "Турнир, с компьютером или вдвоём", "#00877F");
            AddWidget(list, "Calendar", "Календарь", "Месяц и текущий день", "#C44E43");
            AddWidget(list, "Edit", "Заметка", "Текст с автосохранением", "#A56913");
            AddWidget(list, "Timer", "Таймер", "Обратный отсчёт со звуком", "#CA5E25");
            AddWidget(list, "Bmi", "Калькулятор ИМТ", "Индекс массы тела для взрослых", "#078271");
            AddWidget(list, "Stopwatch", "Секундомер", "Время и отсечки по кругам", "#4868C5");
            var scroll = new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
            scroll.Resources[typeof(ScrollBar)] = ThemeStyle("PocketScrollBar");
            Add(layout, scroll, 1);
            Add(layout, Label("Нажмите на название, чтобы открыть виджет.", 12, "Muted"), 2);
            UpdateWidgetCount();
            return layout;
        }

        private void AddWidget(StackPanel list, string key, string title, string detail, string color)
        {
            WidgetPlacement placement;
            if (!widgetSettings.Positions.TryGetValue(key, out placement) || placement == null)
                widgetSettings.Positions[key] = placement = new WidgetPlacement();
            var entry = new WidgetEntry { Key = key, Title = title, Placement = placement };
            widgets.Add(entry);
            var row = Columns(double.NaN, 48);
            var open = MakeButton(title, () =>
            {
                if (entry.Window == null) SetWidget(entry, true);
                HidePanel();
                entry.Window.SetDesktopOrder(true);
                entry.Window.Activate();
            }, 44);
            open.Padding = new Thickness(5, 0, 5, 0);
            open.Background = Brushes.Transparent;
            open.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            var content = Columns(34, double.NaN);
            Add(content, new Border { Width = 32, Height = 32, CornerRadius = new CornerRadius(9),
                Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color)),
                Child = Glyph(key, "AccentText", 20) }, 0);
            var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
            info.Children.Add(Label(title, 14, "Text", FontWeights.SemiBold));
            info.Children.Add(Label(detail, 11, "Muted"));
            Add(content, info, 0, 1);
            open.Content = content;
            Add(row, open, 0);
            entry.Switch = new ToggleButton { Style = ThemeStyle("PocketSwitch"), IsChecked = placement.Enabled,
                ToolTip = "Показать или убрать с рабочего стола" };
            AutomationProperties.SetName(entry.Switch, title + " на рабочем столе");
            entry.Switch.Click += (s, e) => SetWidget(entry, entry.Switch.IsChecked == true);
            Add(row, entry.Switch, 0, 1);
            var card = Card(row);
            card.Padding = new Thickness(3, 0, 6, 0);
            card.Margin = new Thickness(0, 3, 0, 0);
            list.Children.Add(card);
        }

        internal void RestoreWidgets()
        {
            foreach (var entry in widgets.Where(item => item.Placement.Enabled)) ShowWidget(entry, true);
        }

        private void ShowWidget(WidgetEntry entry, bool restore)
        {
            entry.Window = new WidgetWindow(this, entry);
            entry.Window.Show();
            desktopCheck.Start();
            entry.Window.Place(widgets.Where(item => item != entry && item.Window != null)
                .Select(item => item.Window), restore);
        }

        private void SetWidget(WidgetEntry entry, bool enabled)
        {
            entry.Switch.IsChecked = entry.Placement.Enabled = enabled;
            if (enabled && entry.Window == null) ShowWidget(entry, false);
            if (!enabled && entry.Window != null)
            {
                var window = entry.Window;
                entry.Window = null;
                window.Close();
            }
            if (!widgets.Any(item => item.Window != null)) desktopCheck.Stop();
            SaveWidgets();
        }

        private void ArrangeWidgets()
        {
            var placed = new List<WidgetWindow>();
            foreach (var entry in widgets.Where(item => item.Window != null))
            {
                entry.Window.Place(placed, arrange: true);
                placed.Add(entry.Window);
            }
            SaveWidgets();
        }

        private void UpdateWidgetCount()
        {
            widgetCount.Text = "На рабочем столе · " + widgets.Count(item => item.Placement.Enabled);
        }

        private bool SaveWidgets()
        {
            noteSave.Stop();
            try
            {
                PreferencesFile.Write(widgetPath, widgetSettings);
                UpdateWidgetCount();
                return true;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            widgetCount.Text = "Не удалось сохранить";
            return false;
        }
    }
}
