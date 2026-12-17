using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using SmartPocket;
using Forms = System.Windows.Forms;

namespace Vors
{
    internal partial class MainWindow
    {
        private readonly PocketHost pocket;
        private StackPanel pocketControls;
        private TextBlock pocketState, pocketActivity;
        private PocketSwitch[] pocketSwitches;
        private bool updatingPocket;

        private sealed class PocketSwitch : ToggleButton
        {
            internal Func<Settings, bool> Read;
            internal bool CanPause;
        }

        private FrameworkElement BuildPocket()
        {
            var content = new StackPanel();
            var masterRow = Columns(double.NaN, 82, 40);
            masterRow.Height = 34;
            Add(masterRow, Label("Умный буфер", 16, "Text", FontWeights.Bold), 0);
            pocketState = Label("", 11, "Muted", FontWeights.SemiBold);
            pocketState.HorizontalAlignment = HorizontalAlignment.Right;
            pocketState.Margin = new Thickness(0, 0, 7, 0);
            Add(masterRow, pocketState, 0, 1);
            var master = PocketToggle("Умный буфер", s => s.Enabled, (s, value) => s.Enabled = value, false);
            Add(masterRow, master, 0, 2);
            content.Children.Add(Card(masterRow));

            pocketControls = new StackPanel { Margin = new Thickness(0, 7, 0, 0) };
            content.Children.Add(pocketControls);
            var modes = new StackPanel();
            var fromFile = AddPocketMode(modes, "Файл → поток", "Вставка файла как изображения", s => s.FileToImage, (s, v) => s.FileToImage = v,
                () => OpenPocketMode(1, "Файл → поток"));
            var toFile = AddPocketMode(modes, "Поток → файл", "PNG для папок и автосохранение", s => s.ImageToFile, (s, v) => s.ImageToFile = v,
                () => OpenPocketMode(2, "Поток → файл"));
            var typing = AddPocketMode(modes, "Текст → набор", "Печать из буфера по Ctrl+V", s => s.SmartText, (s, v) => s.SmartText = v,
                () => OpenPocketMode(3, "Текст → набор"));
            var modeCard = Card(modes);
            modeCard.Padding = new Thickness(6, 4, 10, 4);
            pocketControls.Children.Add(modeCard);

            var cache = PocketButton("Кэш", () => OpenFolder(Settings.Cache), 30);
            cache.Margin = new Thickness(0, 7, 0, 0);
            cache.HorizontalAlignment = HorizontalAlignment.Left;
            pocketControls.Children.Add(cache);

            pocketActivity = Label("", 11, "Muted");
            pocketActivity.TextWrapping = TextWrapping.Wrap;
            pocketActivity.TextTrimming = TextTrimming.CharacterEllipsis;
            pocketActivity.MaxHeight = 32;
            pocketActivity.Margin = new Thickness(2, 6, 2, 0);
            content.Children.Add(pocketActivity);
            pocketSwitches = new[] { master, fromFile, toFile, typing };
            pocket.Changed += RefreshPocket;
            RefreshPocket();

            var scroll = new ScrollViewer
            {
                Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false
            };
            scroll.Resources[typeof(ScrollBar)] = ThemeStyle("PocketScrollBar");
            return scroll;
        }

        private PocketSwitch AddPocketMode(StackPanel modes, string title, string detail, Func<Settings, bool> read,
            Action<Settings, bool> write, Action open)
        {
            var row = Columns(double.NaN, 40);
            row.Height = 40;
            var button = PocketButton("Настройки: " + title, open, 38);
            button.Background = System.Windows.Media.Brushes.Transparent;
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            button.Padding = new Thickness(7, 0, 8, 0);
            var card = Columns(double.NaN, 18);
            var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            labels.Children.Add(Label(title, 13, "Text", FontWeights.SemiBold));
            labels.Children.Add(Label(detail, 11, "Muted", FontWeights.Normal));
            Add(card, labels, 0);
            Add(card, Glyph("Chevron", "Muted", 13), 0, 1);
            button.Content = card;
            Add(row, button, 0);
            var toggle = PocketToggle(title, read, write, true);
            Add(row, toggle, 0, 1);
            modes.Children.Add(row);
            return toggle;
        }

        private PocketSwitch PocketToggle(string title, Func<Settings, bool> read, Action<Settings, bool> write, bool canPause)
        {
            var toggle = new PocketSwitch { Style = ThemeStyle("PocketSwitch"), ToolTip = title, Read = read, CanPause = canPause };
            AutomationProperties.SetName(toggle, title);
            toggle.Click += (sender, e) =>
            {
                if (updatingPocket || !pocket.Available) return;
                RunPocketAction(() =>
                {
                    bool previous = read(pocket.Settings);
                    write(pocket.Settings, toggle.IsChecked == true);
                    try { pocket.ApplySettings(); }
                    catch
                    {
                        write(pocket.Settings, previous);
                        throw;
                    }
                });
            };
            return toggle;
        }

        private Button PocketButton(string title, Action action, double height)
        {
            var button = MakeButton(title, () => RunPocketAction(action), height);
            button.FontSize = 12;
            return button;
        }

        private void RefreshPocket()
        {
            Settings settings = pocket.Settings;
            updatingPocket = true;
            try
            {
                foreach (var toggle in pocketSwitches)
                {
                    toggle.IsEnabled = settings != null && (!toggle.CanPause || settings.Enabled);
                    toggle.IsChecked = settings != null && toggle.Read(settings);
                }
                pocketControls.IsEnabled = settings != null;
                pocketState.Text = settings == null ? "Ожидание" : settings.Enabled ? "В фоне" : "На паузе";
                pocketState.SetResourceReference(TextBlock.ForegroundProperty, settings != null && settings.Enabled ? "Accent" : "Muted");
                var activity = pocket.Activity;
                string actText = settings == null ? "Закройте отдельный «Умный карман» через меню его значка в трее."
                    : activity == null ? "" : String.IsNullOrEmpty(activity.Detail) ? activity.Title : activity.Title + " · " + activity.Detail;
                if (settings != null && activity != null && !activity.Error &&
                    String.Equals(activity.Title, "Готов к работе", StringComparison.OrdinalIgnoreCase))
                    actText = "";
                pocketActivity.Text = actText;
                pocketActivity.ToolTip = pocketActivity.Text;
                pocketActivity.SetResourceReference(TextBlock.ForegroundProperty, activity != null && activity.Error ? "Danger" : "Muted");
                pocketActivity.Visibility = pocketActivity.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            }
            finally { updatingPocket = false; }
        }

        private void RunPocketAction(Action action)
        {
            if (!pocket.Available) return;
            try { action(); RefreshPocket(); }
            catch (Exception error)
            {
                RefreshPocket();
                pocketActivity.Text = error.GetBaseException().Message;
                pocketActivity.ToolTip = pocketActivity.Text;
                pocketActivity.SetResourceReference(TextBlock.ForegroundProperty, "Danger");
                pocketActivity.Visibility = Visibility.Visible;
                pocketActivity.BringIntoView();
            }
        }

        private Forms.DialogResult ShowToolDialog(Forms.Form dialog)
        {
            try
            {
                busy = true;
                dialog.ShowInTaskbar = false;
                return dialog.ShowDialog(new ToolDialogOwner(new WindowInteropHelper(this).EnsureHandle()));
            }
            finally { busy = false; }
        }

        private sealed class ToolDialogOwner : Forms.IWin32Window
        {
            public IntPtr Handle { get; private set; }
            internal ToolDialogOwner(IntPtr handle) { Handle = handle; }
        }

        private void OpenPocketMode(int mode, string title)
        {
            var settings = pocket.Settings;
            using (var dialog = new ModeSettingsForm(settings, mode, title))
            {
                if (ShowToolDialog(dialog) != Forms.DialogResult.OK) return;
                var draft = dialog.Draft;
                settings.TypingIntervalMs = draft.TypingIntervalMs;
                settings.MaxImageFileMb = draft.MaxImageFileMb;
                settings.ImageDestination = draft.ImageDestination;
                settings.FileToImage = draft.FileToImage;
                settings.ImageToFile = draft.ImageToFile;
                settings.SmartText = draft.SmartText;
                pocket.ApplySettings();
            }
        }

        private static void OpenFolder(string path)
        {
            Directory.CreateDirectory(path);
            Process.Start("explorer.exe", "\"" + path + "\"");
        }
    }
}