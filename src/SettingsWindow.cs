using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace Vors
{
    internal partial class MainWindow
    {
        private sealed class SettingsWindow : Window
        {
            private readonly string path;
            private readonly ComboBox corner;
            private readonly ComboBox tabDisplay;
            private readonly CheckBox topmost;
            private readonly Dictionary<Section, CheckBox> tabChecks = new Dictionary<Section, CheckBox>();
            private readonly TextBlock status;

            public PanelPreferences SavedPreferences { get; private set; }

            public SettingsWindow(PanelPreferences preferences, string path)
            {
                this.path = path;
                Title = "Настройки Vors";
                Width = 440;
                MaxHeight = SystemParameters.WorkArea.Height;
                SizeToContent = SizeToContent.Height;
                ResizeMode = ResizeMode.NoResize;
                WindowStartupLocation = WindowStartupLocation.CenterScreen;
                Background = Brush("Window");
                FontFamily = new FontFamily("Segoe UI");
                UseLayoutRounding = true;

                var layout = new DockPanel { Margin = new Thickness(18) };
                Content = layout;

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
                var reset = MakeButton("По умолчанию", () => LoadControls(new PanelPreferences()), 34);
                reset.HorizontalAlignment = HorizontalAlignment.Left;
                Add(actions, reset, 0, 0);
                var cancel = MakeButton("Отмена", Close, 34);
                cancel.IsCancel = true;
                Add(actions, cancel, 0, 1);
                var save = MakeButton("Сохранить", Save, 34);
                save.IsDefault = true;
                save.Background = Brush("Accent");
                save.Foreground = Brush("Rail");
                Add(actions, save, 0, 3);
                footer.Children.Add(actions);

                var content = new StackPanel();
                layout.Children.Add(new ScrollViewer
                {
                    Content = content,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                    Focusable = false
                });

                var appearance = new StackPanel();
                appearance.Children.Add(GroupTitle("Отображение"));
                corner = AddPicker(appearance, "Положение панели",
                    "Внизу справа", "Внизу слева", "Вверху справа", "Вверху слева");
                tabDisplay = AddPicker(appearance, "Вид вкладок",
                    "Значки и подписи", "Только подписи", "Только значки");
                topmost = MakeCheckBox("Поверх других окон");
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

                LoadControls(preferences);
                Loaded += (sender, e) => corner.Focus();
            }

            private static TextBlock GroupTitle(string title)
            {
                var label = Label(title, 16, "Text", FontWeights.SemiBold);
                label.Margin = new Thickness(0, 0, 0, 5);
                return label;
            }

            private void LoadControls(PanelPreferences preferences)
            {
                corner.SelectedIndex = (int)preferences.Corner;
                tabDisplay.SelectedIndex = (int)preferences.TabDisplay;
                topmost.IsChecked = preferences.Topmost;
                foreach (var tab in tabChecks) tab.Value.IsChecked = preferences.IsVisible(tab.Key);
                status.Visibility = Visibility.Collapsed;
            }

            private void Save()
            {
                var preferences = new PanelPreferences
                {
                    Corner = (PanelCorner)corner.SelectedIndex,
                    TabDisplay = (TabDisplay)tabDisplay.SelectedIndex,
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
                Content = title,
                Height = 28,
                Foreground = Brush("Text"),
                FontSize = 13,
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
