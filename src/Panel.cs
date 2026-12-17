using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace Vors
{
    internal partial class MainWindow
    {
        private const string MainFontStack = "YS Text, Yandex Sans Text, YS Display, Yandex Sans Display, SF Pro Display, Segoe UI Variable Display, Segoe UI";

        private sealed class TabDefinition
        {
            public readonly Section Section;
            public readonly string Title;
            public readonly string Glyph;
            public readonly int Width;

            public TabDefinition(Section section, string title, string glyph, int width)
            {
                Section = section;
                Title = title;
                Glyph = glyph;
                Width = width;
            }
        }

        private static readonly TabDefinition[] TabDefinitions =
        {
            new TabDefinition(Section.Volume, "Громкость", "Volume", 92),
            new TabDefinition(Section.Brightness, "Яркость", "Sun", 78),
            new TabDefinition(Section.Capture, "Скрин", "Region", 65),
            new TabDefinition(Section.Pocket, "Карман", "Pocket", 75),
            new TabDefinition(Section.Editor, "Редактор", "Edit", 80),
            new TabDefinition(Section.Widgets, "Виджеты", "Widgets", 81)
        };

        private readonly Dictionary<Section, FrameworkElement> pages = new Dictionary<Section, FrameworkElement>();
        private readonly Dictionary<Section, Button> tabs = new Dictionary<Section, Button>();
        private Border panelRoot;
        private Border tabRail;
        private Slider volumeSlider, brightnessSlider;
        private TextBlock volumeValue, brightnessValue, audioStatus, brightnessStatus;
        private Button muteButton, shortcutButton;
        private ComboBox monitorPicker;
        private Grid captureChoices, captureResult;
        private Image preview;
        private TextBlock dimensions, captureKind, captureStatus;
        private StackPanel shortcutRows;

        private static Style ThemeStyle(string key) { return (Style)Application.Current.Resources[key]; }

        private static void ApplyTheme(PanelTheme theme)
        {
            if (theme == PanelTheme.Light)
            {
                SetColor("Window", "#F2F2F7");
                SetColor("Surface", "#FFFFFF");
                SetColor("Rail", "#E5E5EA");
                SetColor("Control", "#E5E5EA");
                SetColor("ControlHover", "#D6D6DC");
                SetColor("Stroke", "#D1D1D6");
                SetColor("StrokeHover", "#AEAEB2");
                SetColor("Text", "#1C1C1E");
                SetColor("Muted", "#6E6E73");
                SetColor("Accent", "#007AFF");
                SetColor("AccentDark", "#DCEBFF");
                SetColor("AccentText", "#FFFFFF");
                SetColor("SwitchOn", "#34C759");
                SetColor("SwitchThumb", "#FFFFFF");
                SetColor("Danger", "#FF3B30");
                SetColor("PopupBg", "#FFFFFF");
                SetColor("KeyBevel", "#B8B8C0");
            }
            else
            {
                SetColor("Window", "#1C1C1E");
                SetColor("Surface", "#2C2C2E");
                SetColor("Rail", "#141416");
                SetColor("Control", "#3A3A3C");
                SetColor("ControlHover", "#48484A");
                SetColor("Stroke", "#38383A");
                SetColor("StrokeHover", "#545458");
                SetColor("Text", "#F5F5F7");
                SetColor("Muted", "#98989F");
                SetColor("Accent", "#0A84FF");
                SetColor("AccentDark", "#1C3554");
                SetColor("AccentText", "#FFFFFF");
                SetColor("SwitchOn", "#30D158");
                SetColor("SwitchThumb", "#FFFFFF");
                SetColor("Danger", "#FF453A");
                SetColor("PopupBg", "#2C2C2E");
                SetColor("KeyBevel", "#121214");
            }
            SmartPocket.Theme.SetLight(theme == PanelTheme.Light);
        }

        private static void SetColor(string key, string hex)
        {
            Application.Current.Resources[key] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        }

        private static void AnimateEntrance(FrameworkElement element, double offsetY, int durationMs)
        {
            var shift = new TranslateTransform(0, offsetY);
            element.RenderTransform = shift;
            element.Opacity = 0;
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            element.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(durationMs)) { EasingFunction = ease });
            shift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(offsetY, 0, TimeSpan.FromMilliseconds(durationMs)) { EasingFunction = ease });
        }

        private void BuildPanel()
        {
            ApplyTheme(preferences.Theme);
            FontFamily = new FontFamily(MainFontStack);
            Background = Brushes.Transparent;
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            panelRoot = new Border
            {
                CornerRadius = new CornerRadius(18),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(16, 14, 16, 10)
            };
            panelRoot.SetResourceReference(Border.BackgroundProperty, "Window");
            panelRoot.SetResourceReference(Border.BorderBrushProperty, "Stroke");
            Content = panelRoot;

            var layout = RowGrid(40, 10, double.NaN, 11, double.NaN, 8, 28);
            layout.RowDefinitions[2].Height = GridLength.Auto;
            panelRoot.Child = layout;
            Add(layout, BuildHeader(), 0);
            tabRail = BuildTabs();
            Add(layout, tabRail, 2);
            var pageHost = new Grid();
            pages.Add(Section.Volume, BuildVolume());
            pages.Add(Section.Brightness, BuildBrightness());
            pages.Add(Section.Capture, BuildCapture());
            pages.Add(Section.Pocket, BuildPocket());
            pages.Add(Section.Editor, BuildEditor());
            pages.Add(Section.Widgets, BuildWidgets());
            pages.Add(Section.Shortcuts, BuildShortcuts());
            pages.Add(Section.Empty, BuildEmptyPage());
            foreach (var page in pages.Values) pageHost.Children.Add(page);
            Add(layout, pageHost, 4);
            Add(layout, BuildFooter(), 6);
            UpdateSections();
        }

        private Grid BuildHeader()
        {
            var header = Columns(40, double.NaN, 36, 36, 34);
            var logo = new Border
            {
                Width = 36, Height = 36, VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Left,
                CornerRadius = new CornerRadius(10)
            };
            logo.SetResourceReference(Border.BackgroundProperty, "Accent");
            logo.Child = Glyph("Logo", "AccentText", 21);
            Add(header, logo, 0, 0);

            var title = Label("Vors", 22, "Text", FontWeights.Bold);
            title.Margin = new Thickness(8, 0, 0, 0);
            Add(header, title, 0, 1);

            var restart = MakeButton("Перезапустить Vors", RequestRestart, 32);
            restart.Content = Glyph("Restart", "Muted", 18);
            restart.ToolTip = "Перезапустить Vors (F5)";
            restart.Background = Brushes.Transparent;
            restart.Padding = new Thickness(0);
            Add(header, restart, 0, 2);

            var settings = MakeButton("Настройки Vors", OpenSettings, 32);
            settings.Content = Glyph("Settings", "Muted", 18);
            settings.ToolTip = "Настройки Vors";
            settings.Background = Brushes.Transparent;
            settings.Padding = new Thickness(0);
            Add(header, settings, 0, 3);

            var close = MakeButton("Свернуть в трей", () => HidePanel(), 32);
            close.Content = Glyph("Close", "Muted", 15);
            close.ToolTip = "Свернуть в трей";
            close.Background = Brushes.Transparent;
            close.Padding = new Thickness(0);
            Add(header, close, 0, 4);
            return header;
        }

        private Border BuildTabs()
        {
            var navigation = new Grid();
            foreach (var definition in TabDefinitions)
            {
                var tab = MakeButton(definition.Title, () => ShowSection(definition.Section));
                tab.Margin = new Thickness(1, 0, 1, 0);
                tab.Padding = new Thickness(1, 0, 1, 0);
                tab.FontSize = 12;
                tab.ToolTip = definition.Title;
                tabs.Add(definition.Section, tab);
                navigation.ColumnDefinitions.Add(new ColumnDefinition());
                Add(navigation, tab, 0, navigation.ColumnDefinitions.Count - 1);
            }
            var rail = new Border
            {
                Height = 46, CornerRadius = new CornerRadius(12),
                Padding = new Thickness(4), Child = navigation
            };
            rail.SetResourceReference(Border.BackgroundProperty, "Rail");
            return rail;
        }

        private Border BuildEmptyPage()
        {
            var content = new StackPanel
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            var title = Label("Все вкладки скрыты", 16, "Text", FontWeights.Bold);
            title.HorizontalAlignment = HorizontalAlignment.Center;
            title.Margin = new Thickness(0, 0, 0, 12);
            content.Children.Add(title);
            content.Children.Add(MakeButton("Выбрать вкладки", OpenSettings, 34));
            return Card(content);
        }

        private Border BuildVolume()
        {
            var rows = RowGrid(29, 26, 27, 8, 36, double.NaN);
            var top = Columns(double.NaN, 96);
            Add(top, Label("Системный звук", 16, "Text", FontWeights.Bold), 0, 0);
            volumeValue = Label("—", 24, "Accent", FontWeights.Bold);
            volumeValue.HorizontalAlignment = HorizontalAlignment.Right;
            Add(top, volumeValue, 0, 1);
            Add(rows, top, 0);
            audioStatus = Label("", 12, "Muted");
            Add(rows, audioStatus, 1);
            volumeSlider = MakeSlider("Громкость", ChangeVolume);
            Add(rows, volumeSlider, 2);
            muteButton = MakeButton("Выключить звук", ToggleMute, 35);
            muteButton.HorizontalAlignment = HorizontalAlignment.Left;
            muteButton.Content = ActionContent("Volume", "Выключить звук");
            Add(rows, muteButton, 4);
            return Card(rows);
        }

        private Border BuildBrightness()
        {
            var rows = RowGrid(29, 6, 28, 6, 30, 4, double.NaN);
            var top = Columns(double.NaN, 96);
            Add(top, Label("Яркость дисплея", 16, "Text", FontWeights.Bold), 0, 0);
            brightnessValue = Label("—", 24, "Accent", FontWeights.Bold);
            brightnessValue.HorizontalAlignment = HorizontalAlignment.Right;
            Add(top, brightnessValue, 0, 1);
            Add(rows, top, 0);
            monitorPicker = new ComboBox
            {
                Style = ThemeStyle("MonitorPicker"), Visibility = Visibility.Collapsed,
                MaxWidth = 304, MinWidth = 144, HorizontalAlignment = HorizontalAlignment.Left
            };
            AutomationProperties.SetName(monitorPicker, "Дисплей");
            monitorPicker.SelectionChanged += (sender, e) => SelectMonitor();
            Add(rows, monitorPicker, 2);
            brightnessSlider = MakeSlider("Яркость дисплея", ChangeBrightness);
            brightnessSlider.IsEnabled = false;
            brightnessSlider.PreviewMouseLeftButtonUp += (sender, e) =>
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (pendingDisplay != null) CommitBrightness();
                }));
            };
            Add(rows, brightnessSlider, 4);
            brightnessStatus = Label("", 12, "Muted");
            brightnessStatus.TextWrapping = TextWrapping.Wrap;
            brightnessStatus.VerticalAlignment = VerticalAlignment.Top;
            Add(rows, brightnessStatus, 6);
            return Card(rows);
        }

        private Border BuildCapture()
        {
            var rows = RowGrid(22, 4, double.NaN, 5, 32, 16);
            Add(rows, Label("Снимок экрана", 16, "Text", FontWeights.Bold), 0);
            captureChoices = RowGrid(34, 4, 34);
            Add(captureChoices, CaptureOption("Region", "Выбрать область", "Выделить мышью", () => StartCapture(true)), 0);
            Add(captureChoices, CaptureOption("Screen", "Весь экран", "Все подключённые мониторы", () => StartCapture(false)), 2);
            Add(rows, captureChoices, 2);

            captureResult = RowGrid(45, 4, 27);
            var summary = Columns(87, double.NaN, 35);
            var thumbnail = new Border
            {
                CornerRadius = new CornerRadius(7), BorderThickness = new Thickness(1),
                Padding = new Thickness(3)
            };
            thumbnail.SetResourceReference(Border.BackgroundProperty, "Rail");
            thumbnail.SetResourceReference(Border.BorderBrushProperty, "Stroke");
            preview = new Image { Stretch = Stretch.Uniform };
            RenderOptions.SetBitmapScalingMode(preview, BitmapScalingMode.HighQuality);
            AutomationProperties.SetName(preview, "Предпросмотр снимка");
            thumbnail.Child = preview;
            Add(summary, thumbnail, 0, 0);
            var description = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(11, 0, 4, 0) };
            captureKind = Label("", 13, "Text", FontWeights.SemiBold);
            dimensions = Label("", 12, "Muted");
            description.Children.Add(captureKind);
            description.Children.Add(dimensions);
            Add(summary, description, 0, 1);
            var again = MakeButton("Новый снимок", () =>
            {
                captureChoices.Visibility = Visibility.Visible;
                captureResult.Visibility = Visibility.Collapsed;
                CaptureMessage("");
            }, 34);
            again.Content = Glyph("Plus", "Accent", 16);
            again.Padding = new Thickness(0);
            again.ToolTip = "Новый снимок";
            Add(summary, again, 0, 2);
            Add(captureResult, summary, 0);
            var actions = Columns(double.NaN, 6, double.NaN);
            var copy = MakeButton("В буфер", CopyScreenshot);
            copy.SetResourceReference(Control.BackgroundProperty, "Accent");
            copy.SetResourceReference(Control.ForegroundProperty, "AccentText");
            copy.Content = ActionContent("Copy", "В буфер", "AccentText");
            var save = MakeButton("Сохранить PNG", SaveScreenshot);
            save.Content = ActionContent("Save", "Сохранить PNG");
            Add(actions, copy, 0, 0);
            Add(actions, save, 0, 2);
            Add(captureResult, actions, 2);
            captureResult.Visibility = Visibility.Collapsed;
            Add(rows, captureResult, 2);

            var webcam = MakeButton("Запись с вебки", OpenWebcam);
            webcam.Content = ActionContent("Video", "Запись с вебки");
            Add(rows, webcam, 4);

            captureStatus = Label("", 12, "Muted");
            AutomationProperties.SetLiveSetting(captureStatus, AutomationLiveSetting.Polite);
            Add(rows, captureStatus, 5);
            return Card(rows);
        }

        private Button CaptureOption(string glyph, string title, string subtitle, Action action)
        {
            var button = MakeButton(title, action);
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            var line = Columns(28, double.NaN, 17);
            Add(line, Glyph(glyph, "Accent", 18), 0, 0);
            var description = new StackPanel { Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            description.Children.Add(Label(title, 13, "Text", FontWeights.SemiBold));
            description.Children.Add(Label(subtitle, 11, "Muted"));
            Add(line, description, 0, 1);
            Add(line, Glyph("Chevron", "Muted", 13), 0, 2);
            button.Content = line;
            return button;
        }

        private Border BuildShortcuts()
        {
            shortcutRows = new StackPanel();
            var layout = RowGrid(25, double.NaN);
            Add(layout, Label("Горячие клавиши", 16, "Text", FontWeights.Bold), 0);
            Add(layout, shortcutRows, 1);
            return Card(layout);
        }

        private Grid BuildFooter()
        {
            var footer = Columns(double.NaN, 64);
            var version = Label("v" + typeof(Program).Assembly.GetName().Version.ToString(3), 11, "Muted");
            version.HorizontalAlignment = HorizontalAlignment.Right;
            version.Margin = new Thickness(0, 0, 6, 0);
            Add(footer, version, 0, 1);
            shortcutButton = MakeButton("Горячие клавиши", () =>
                ShowSection(section == Section.Shortcuts ? previousSection : Section.Shortcuts));
            shortcutButton.Content = ActionContent("Keyboard", "Горячие клавиши", "Muted");
            shortcutButton.Background = Brushes.Transparent;
            shortcutButton.HorizontalAlignment = HorizontalAlignment.Left;
            shortcutButton.Padding = new Thickness(5, 0, 7, 0);
            shortcutButton.FontSize = 12;
            Add(footer, shortcutButton, 0, 0);
            return footer;
        }

        private void UpdateSections()
        {
            foreach (var page in pages) page.Value.Visibility = page.Key == section ? Visibility.Visible : Visibility.Collapsed;
            var navigation = (Grid)tabRail.Child;
            bool hasVisibleTab = false;
            bool compact = TabDefinitions.All(item => preferences.IsVisible(item.Section));
            for (int index = 0; index < TabDefinitions.Length; index++)
            {
                var definition = TabDefinitions[index];
                var tab = tabs[definition.Section];
                bool visible = preferences.IsVisible(definition.Section);
                hasVisibleTab |= visible;
                tab.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
                tab.FontSize = compact ? 11 : 12;
                int weight = compact || preferences.TabDisplay == TabDisplay.IconsAndText ? definition.Width : 1;
                navigation.ColumnDefinitions[index].Width = visible ? new GridLength(weight, GridUnitType.Star) : new GridLength(0);
                bool selected = section == definition.Section;
                string color = selected ? "Accent" : "Muted";
                if (selected) tab.SetResourceReference(Control.BackgroundProperty, "AccentDark");
                else tab.Background = Brushes.Transparent;
                tab.SetResourceReference(Control.ForegroundProperty, color);
                switch (preferences.TabDisplay)
                {
                    case TabDisplay.IconsOnly:
                        tab.Content = Glyph(definition.Glyph, color, 18);
                        break;
                    case TabDisplay.TextOnly:
                        tab.Content = definition.Title;
                        break;
                    default:
                        var tabContent = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                        tabContent.Children.Add(Glyph(definition.Glyph, color, 15));
                        var title = Label(definition.Title, tab.FontSize, color, FontWeights.SemiBold);
                        title.Margin = new Thickness(0, 2, 0, 0);
                        title.HorizontalAlignment = HorizontalAlignment.Center;
                        tabContent.Children.Add(title);
                        tab.Content = tabContent;
                        break;
                }
            }
            tabRail.Visibility = hasVisibleTab ? Visibility.Visible : Visibility.Collapsed;
            shortcutButton.Content = section == Section.Shortcuts
                ? ActionContent("ChevronBack", "К панели", "Accent")
                : ActionContent("Keyboard", "Горячие клавиши", "Muted");
            AutomationProperties.SetName(shortcutButton, section == Section.Shortcuts ? "К панели" : "Горячие клавиши");
        }

        private void PopulateShortcuts()
        {
            shortcutRows.Children.Clear();
            foreach (var shortcut in shortcuts)
            {
                var row = Columns(double.NaN, 128);
                row.Height = 22;
                Add(row, Label(shortcut.Label, 12, "Text"), 0, 0);
                var chord = Label(shortcut.Registered ? shortcut.Chord : "Сочетание занято", 11,
                    shortcut.Registered ? "Accent" : "Danger", FontWeights.SemiBold);
                chord.HorizontalAlignment = HorizontalAlignment.Right;
                Add(row, chord, 0, 1);
                shortcutRows.Children.Add(row);
            }
            foreach (var shortcut in shortcuts.Skip(1).Take(3))
            {
                var definition = TabDefinitions.First(item => item.Title == shortcut.Label);
                tabs[definition.Section].ToolTip = shortcut.Label + "\n" +
                    (shortcut.Registered ? shortcut.Chord : "Сочетание занято");
            }
        }

        private void UpdateScreenshot()
        {
            captureChoices.Visibility = Visibility.Collapsed;
            captureResult.Visibility = Visibility.Visible;
            preview.Source = screenshot;
            captureKind.Text = screenshotIsRegion ? "Выбранная область" : "Весь экран";
            dimensions.Text = screenshot.PixelWidth + " × " + screenshot.PixelHeight + " px";
        }

        private void CaptureMessage(string text, bool error = false)
        {
            captureStatus.Text = text;
            captureStatus.SetResourceReference(TextBlock.ForegroundProperty, error ? "Danger" : "Accent");
        }

        private static Border Card(UIElement child)
        {
            var card = new Border
            {
                CornerRadius = new CornerRadius(14),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(13, 10, 13, 8),
                Child = child
            };
            card.SetResourceReference(Border.BackgroundProperty, "Surface");
            card.SetResourceReference(Border.BorderBrushProperty, "Stroke");
            return card;
        }

        private static Slider MakeSlider(string title, Action<int> change)
        {
            var slider = new Slider { Style = ThemeStyle("Slider") };
            AutomationProperties.SetName(slider, title);
            slider.ValueChanged += (sender, e) => change((int)Math.Round(e.NewValue));
            return slider;
        }

        private static Button MakeButton(string title, Action action, double height = double.NaN)
        {
            var button = new Button
            {
                Style = ThemeStyle("Button"), Height = height, Content = title,
                VerticalContentAlignment = VerticalAlignment.Center, HorizontalContentAlignment = HorizontalAlignment.Center
            };
            button.Click += (sender, e) => action();
            AutomationProperties.SetName(button, title);
            return button;
        }

        private static TextBlock Label(string text, double size, string color, FontWeight? weight = null)
        {
            var label = new TextBlock
            {
                Text = text, FontSize = size, FontWeight = weight ?? FontWeights.Normal,
                VerticalAlignment = VerticalAlignment.Center
            };
            label.SetResourceReference(TextBlock.ForegroundProperty, color);
            return label;
        }

        private static StackPanel ActionContent(string glyph, string text, string color = "Text")
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var symbol = Glyph(glyph, color, 16);
            symbol.Margin = new Thickness(0, 0, 7, 0);
            row.Children.Add(symbol);
            var label = new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center };
            label.SetResourceReference(TextBlock.ForegroundProperty, color);
            row.Children.Add(label);
            return row;
        }

        private static Grid RowGrid(params double[] sizes)
        {
            var grid = new Grid();
            foreach (double size in sizes)
                grid.RowDefinitions.Add(new RowDefinition { Height = double.IsNaN(size) ? new GridLength(1, GridUnitType.Star) : new GridLength(size) });
            return grid;
        }

        private static Grid Columns(params double[] sizes)
        {
            var grid = new Grid();
            foreach (double size in sizes)
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = double.IsNaN(size) ? new GridLength(1, GridUnitType.Star) : new GridLength(size) });
            return grid;
        }

        private static void Add(Grid grid, UIElement item, int row, int column = 0)
        {
            Grid.SetRow(item, row);
            Grid.SetColumn(item, column);
            grid.Children.Add(item);
        }

        private static readonly Dictionary<string, Geometry> Icons = new Dictionary<string, Geometry>
        {
            { "Restart", Geometry.Parse("M21,4 V10 H15 M21,10 A9,9 0 1 0 20,16") },
            { "Exchange", Geometry.Parse("M3,7 H21 L16,2 M21,17 H3 L8,22") },
            { "Bmi", Geometry.Parse("M5,3 H19 Q22,3 22,6 V18 Q22,21 19,21 H5 Q2,21 2,18 V6 Q2,3 5,3 Z M6,9 Q12,4 18,9 L15,13 Q12,11 9,13 Z M12,12 L14,9") },
            { "Stopwatch", Geometry.Parse("M21,14 A9,9 0 1 1 3,14 A9,9 0 1 1 21,14 M9,1 H15 M12,1 V5 M19,7 L21,5 M12,14 L16,10") },
            { "Widgets", Geometry.Parse("M3,3 H10 V10 H3 Z M14,3 H21 V10 H14 Z M3,14 H10 V21 H3 Z M14,14 H21 V21 H14 Z") },
            { "Clock", Geometry.Parse("M22,12 A10,10 0 1 1 2,12 A10,10 0 1 1 22,12 M12,6 V12 L16,14") },
            { "Photo", Geometry.Parse("M2,4 H22 V20 H2 Z M2,16 L8,10 13,15 16,12 22,18 M17,8 A1,1 0 1 1 15,8 A1,1 0 1 1 17,8") },
            { "Calendar", Geometry.Parse("M3,5 H21 V21 H3 Z M3,10 H21 M8,3 V7 M16,3 V7 M8,15 H10 M14,15 H16") },
            { "Timer", Geometry.Parse("M20,14 A8,8 0 1 1 4,14 A8,8 0 1 1 20,14 M12,14 L15,10 M9,2 H15 M12,2 V6 M18,8 L20,6") },
            { "Puzzle", Geometry.Parse("M3,3 H10 V10 H3 Z M14,3 H21 V10 H14 Z M3,14 H10 V21 H3 Z M15,17 H21 M18,14 L15,17 18,20") },
            { "Crosses", Geometry.Parse("M2,4 L10,12 M10,4 L2,12 M22,15 A5,5 0 1 1 12,15 A5,5 0 1 1 22,15") },
            { "Logo", Geometry.Parse("M2,8 V2 H8 M16,2 H22 V8 M22,16 V22 H16 M8,22 H2 V16 M7,10 L11,15 17,8") },
            { "Volume", Geometry.Parse("M3,9 L7,9 12,5 12,19 7,15 3,15 Z M16,8 Q21,12 16,16 M19,5 Q26,12 19,19") },
            { "Mute", Geometry.Parse("M3,9 L7,9 12,5 12,19 7,15 3,15 Z M16,9 L22,15 M22,9 L16,15") },
            { "Sun", Geometry.Parse("M17,12 A5,5 0 1 1 7,12 A5,5 0 1 1 17,12 M12,2 V4 M12,20 V22 M2,12 H4 M20,12 H22 M5,5 L6.5,6.5 M17.5,17.5 L19,19 M5,19 L6.5,17.5 M17.5,6.5 L19,5") },
            { "Region", Geometry.Parse("M3,8 V3 H8 M16,3 H21 V8 M21,16 V21 H16 M8,21 H3 V16 M9,12 H15 M12,9 V15") },
            { "Screen", Geometry.Parse("M3,4 H21 V17 H3 Z M12,17 V21 M8,21 H16") },
            { "Video", Geometry.Parse("M3,6 H15 V18 H3 Z M15,10 L21,7 V17 L15,14") },
            { "Copy", Geometry.Parse("M8,8 H21 V21 H8 Z M16,5 V3 H3 V16 H5") },
            { "Pocket", Geometry.Parse("M4,3 H20 V15 L12,21 4,15 Z M4,8 H20") },
            { "Save", Geometry.Parse("M12,3 V15 M7,11 L12,16 17,11 M4,17 V21 H20 V17") },
            { "Close", Geometry.Parse("M6,6 L18,18 M18,6 L6,18") },
            { "Settings", Geometry.Parse("M10,2 H14 L14.5,5 17,6.5 20,5.5 22,9 19.5,11 V13 L22,15 20,18.5 17,17.5 14.5,19 14,22 H10 L9.5,19 7,17.5 4,18.5 2,15 4.5,13 V11 L2,9 4,5.5 7,6.5 9.5,5 Z M15,12 A3,3 0 1 1 9,12 A3,3 0 1 1 15,12") },
            { "Plus", Geometry.Parse("M5,12 H19 M12,5 V19") },
            { "Chevron", Geometry.Parse("M9,5 L16,12 9,19") },
            { "ChevronBack", Geometry.Parse("M15,5 L8,12 15,19") },
            { "Keyboard", Geometry.Parse("M2,6 H22 V18 H2 Z M6,10 H6.2 M10,10 H10.2 M14,10 H14.2 M18,10 H18.2 M6,14 H6.2 M9,14 H15 M18,14 H18.2") },
            { "Edit", Geometry.Parse("M12,4 H4 V20 H20 V12 M9,15 L10,11 18,3 21,6 13,14 Z") }
        };

        private static Viewbox Glyph(string name, string color, double size)
        {
            var canvas = new Canvas { Width = 24, Height = 24 };
            var path = new Path
            {
                Data = Icons[name], StrokeThickness = 1.85,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round
            };
            path.SetResourceReference(Shape.StrokeProperty, color);
            canvas.Children.Add(path);
            return new Viewbox
            {
                Width = size, Height = size, Child = canvas, HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false
            };
        }
    }
}
