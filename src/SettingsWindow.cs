using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Vors
{
    internal partial class MainWindow
    {
        private sealed class SettingsWindow : Window
        {
            private readonly string path;
            private readonly ComboBox themePicker;
            private readonly ComboBox corner;
            private readonly ComboBox tabDisplay;
            private readonly CheckBox topmost;
            private readonly Dictionary<Section, CheckBox> tabChecks = new Dictionary<Section, CheckBox>();
            private readonly TextBlock status;
            private readonly Border root;
            private readonly Grid confirmOverlay;
            private bool loadingControls;

            public PanelPreferences SavedPreferences { get; private set; }

            public SettingsWindow(PanelPreferences preferences, string path)
            {
                this.path = path;
                Title = "Настройки Vors";
                Width = 440;
                MaxHeight = SystemParameters.WorkArea.Height - 24;
                SizeToContent = SizeToContent.Height;
                WindowStyle = WindowStyle.None;
                ResizeMode = ResizeMode.NoResize;
                AllowsTransparency = true;
                ShowInTaskbar = false;
                WindowStartupLocation = WindowStartupLocation.CenterScreen;
                Background = Brushes.Transparent;
                FontFamily = new FontFamily(MainFontStack);
                UseLayoutRounding = true;
                TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

                root = new Border { CornerRadius = new CornerRadius(18), BorderThickness = new Thickness(1) };
                root.SetResourceReference(Border.BackgroundProperty, "Window");
                root.SetResourceReference(Border.BorderBrushProperty, "Stroke");
                Content = root;

                var shell = new Grid();
                root.Child = shell;

                var layout = new DockPanel { Margin = new Thickness(18, 14, 18, 18) };
                shell.Children.Add(layout);

                var header = Columns(double.NaN, 30);
                header.Height = 32;
                header.Margin = new Thickness(0, 0, 0, 10);
                header.Background = Brushes.Transparent;
                header.MouseLeftButtonDown += (sender, e) =>
                {
                    if (e.ChangedButton == MouseButton.Left && e.ButtonState == MouseButtonState.Pressed) DragMove();
                };
                Add(header, Label("Настройки", 18, "Text", FontWeights.Bold), 0, 0);
                var close = MakeButton("Закрыть", Close, 28);
                close.Content = Glyph("Close", "Muted", 14);
                close.Background = Brushes.Transparent;
                close.Padding = new Thickness(0);
                Add(header, close, 0, 1);
                DockPanel.SetDock(header, Dock.Top);
                layout.Children.Add(header);

                var footer = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
                DockPanel.SetDock(footer, Dock.Bottom);
                layout.Children.Add(footer);
                status = Label("", 12, "Danger");
                status.TextWrapping = TextWrapping.Wrap;
                status.Margin = new Thickness(0, 0, 0, 8);
                status.Visibility = Visibility.Collapsed;
                AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
                footer.Children.Add(status);

                var actions = Columns(double.NaN, 82, 8, 102);
                var reset = MakeButton("Сбросить", () => ShowResetConfirm(true), 34);
                reset.HorizontalAlignment = HorizontalAlignment.Left;
                Add(actions, reset, 0, 0);
                var cancel = MakeButton("Отмена", Close, 34);
                cancel.IsCancel = true;
                Add(actions, cancel, 0, 1);
                var save = MakeButton("Сохранить", Save, 34);
                save.IsDefault = true;
                save.SetResourceReference(Control.BackgroundProperty, "Accent");
                save.SetResourceReference(Control.ForegroundProperty, "AccentText");
                Add(actions, save, 0, 3);
                footer.Children.Add(actions);

                var content = new StackPanel();
                var scroll = new ScrollViewer
                {
                    Content = content,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                    Focusable = false
                };
                scroll.Resources[typeof(System.Windows.Controls.Primitives.ScrollBar)] = ThemeStyle("PocketScrollBar");
                layout.Children.Add(scroll);

                var appearance = new StackPanel();
                appearance.Children.Add(GroupTitle("Отображение"));
                themePicker = AddPicker(appearance, "Тема оформления", "Тёмная", "Светлая");
                themePicker.SelectionChanged += (sender, e) =>
                {
                    if (!loadingControls && themePicker.SelectedIndex >= 0)
                        ApplyTheme((PanelTheme)themePicker.SelectedIndex);
                };
                corner = AddPicker(appearance, "Положение панели",
                    "Внизу справа", "Внизу слева", "Вверху справа", "Вверху слева");
                tabDisplay = AddPicker(appearance, "Вид вкладок",
                    "Значки и подписи", "Только подписи", "Только значки");
                topmost = MakeCheckBox("Поверх других окон");
                topmost.Margin = new Thickness(0, 4, 0, 0);
                appearance.Children.Add(topmost);
                content.Children.Add(Card(appearance));

                var tabList = new StackPanel();
                tabList.Children.Add(GroupTitle("Вкладки панели"));
                foreach (var definition in TabDefinitions)
                {
                    var check = MakeCheckBox(definition.Title);
                    tabChecks.Add(definition.Section, check);
                    tabList.Children.Add(check);
                }
                var tabsCard = Card(tabList);
                tabsCard.Margin = new Thickness(0, 12, 0, 0);
                content.Children.Add(tabsCard);

                confirmOverlay = BuildConfirmOverlay();
                shell.Children.Add(confirmOverlay);

                LoadControls(preferences);
                PreviewKeyDown += (sender, e) =>
                {
                    if (e.Key == Key.Escape && confirmOverlay.Visibility == Visibility.Visible)
                    {
                        ShowResetConfirm(false);
                        e.Handled = true;
                    }
                };
                Loaded += (sender, e) => { AnimateEntrance(root, 8, 160); themePicker.Focus(); };
            }

            private Grid BuildConfirmOverlay()
            {
                var backdrop = new Grid { Visibility = Visibility.Collapsed };
                backdrop.Children.Add(new Border
                {
                    CornerRadius = new CornerRadius(18),
                    Background = new SolidColorBrush(Color.FromArgb(145, 0, 0, 0))
                });
                var dialog = new StackPanel { Margin = new Thickness(4) };
                var title = Label("Сброс настроек", 16, "Text", FontWeights.Bold);
                title.Margin = new Thickness(0, 0, 0, 6);
                dialog.Children.Add(title);
                var text = Label("Точно хотите сбросить текущие настройки?", 13, "Muted");
                text.TextWrapping = TextWrapping.Wrap;
                text.Margin = new Thickness(0, 0, 0, 14);
                dialog.Children.Add(text);
                var buttons = Columns(double.NaN, 8, double.NaN);
                var no = MakeButton("Нет", () => ShowResetConfirm(false), 34);
                var yes = MakeButton("Да", () =>
                {
                    ShowResetConfirm(false);
                    LoadControls(new PanelPreferences());
                }, 34);
                yes.SetResourceReference(Control.BackgroundProperty, "Danger");
                yes.SetResourceReference(Control.ForegroundProperty, "AccentText");
                Add(buttons, no, 0, 0);
                Add(buttons, yes, 0, 2);
                dialog.Children.Add(buttons);
                var box = Card(dialog);
                box.Width = 300;
                box.VerticalAlignment = VerticalAlignment.Center;
                box.HorizontalAlignment = HorizontalAlignment.Center;
                box.Padding = new Thickness(16, 14, 16, 14);
                backdrop.Children.Add(box);
                return backdrop;
            }

            private void ShowResetConfirm(bool show)
            {
                confirmOverlay.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
                if (show) AnimateEntrance(confirmOverlay, 6, 140);
            }

            private static TextBlock GroupTitle(string title)
            {
                var label = Label(title, 16, "Text", FontWeights.Bold);
                label.Margin = new Thickness(0, 0, 0, 6);
                return label;
            }

            private void LoadControls(PanelPreferences preferences)
            {
                loadingControls = true;
                try
                {
                    themePicker.SelectedIndex = (int)preferences.Theme;
                    corner.SelectedIndex = (int)preferences.Corner;
                    tabDisplay.SelectedIndex = (int)preferences.TabDisplay;
                    topmost.IsChecked = preferences.Topmost;
                    foreach (var tab in tabChecks) tab.Value.IsChecked = preferences.IsVisible(tab.Key);
                    status.Visibility = Visibility.Collapsed;
                    ApplyTheme(preferences.Theme);
                }
                finally { loadingControls = false; }
            }

            private void Save()
            {
                var preferences = new PanelPreferences
                {
                    Theme = (PanelTheme)Math.Max(0, themePicker.SelectedIndex),
                    Corner = (PanelCorner)Math.Max(0, corner.SelectedIndex),
                    TabDisplay = (TabDisplay)Math.Max(0, tabDisplay.SelectedIndex),
                    Topmost = topmost.IsChecked == true,
                    HiddenTabs = tabChecks.Where(tab => tab.Value.IsChecked != true)
                        .Select(tab => tab.Key.ToString()).ToArray()
                };
                try { preferences.Save(path); }
                catch (IOException) { ShowSaveError(); return; }
                catch (UnauthorizedAccessException) { ShowSaveError(); return; }

                SavedPreferences = preferences;
                DialogResult = true;
            }

            private void ShowSaveError()
            {
                status.Text = "Не удалось сохранить настройки. Проверьте доступ к папке Vors в LocalAppData.";
                status.Visibility = Visibility.Visible;
            }
        }

        private static CheckBox MakeCheckBox(string title)
        {
            return new CheckBox
            {
                Style = ThemeStyle("KeyCheckBox"),
                Content = title,
                Height = 30,
                VerticalContentAlignment = VerticalAlignment.Center
            };
        }

        private static ComboBox AddPicker(Panel panel, string title, params string[] choices)
        {
            var row = Columns(double.NaN, 164);
            row.Height = 36;
            Add(row, Label(title, 13, "Text"), 0, 0);
            var picker = new ComboBox
            {
                Style = ThemeStyle("MonitorPicker"),
                ItemsSource = choices,
                Height = 29
            };
            AutomationProperties.SetName(picker, title);
            Add(row, picker, 0, 1);
            panel.Children.Add(row);
            return picker;
        }
    }
}