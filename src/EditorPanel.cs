using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using SmartPocket;
using Forms = System.Windows.Forms;

namespace Vors
{
    internal partial class MainWindow
    {
        private StackPanel editorControls;
        private ToggleButton editorHotkeySwitch, editorContextSwitch;
        private TextBlock editorShortcut, editorNotice;
        private string editorError;

        private FrameworkElement BuildEditor()
        {
            var content = new StackPanel();
            editorControls = new StackPanel();
            content.Children.Add(editorControls);

            var header = Columns(double.NaN, 140);
            Add(header, Label("Экспресс-редактор", 16, "Text", FontWeights.Bold), 0);
            var open = EditorButton("Открыть редактор", () => pocket.Editor.Open(), 32);
            open.SetResourceReference(Control.BackgroundProperty, "Accent");
            open.SetResourceReference(Control.ForegroundProperty, "AccentText");
            Add(header, open, 0, 1);
            editorControls.Children.Add(header);

            var hotkey = Columns(double.NaN, 90, 8, 40);
            hotkey.Margin = new Thickness(0, 7, 0, 0);
            var description = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            description.Children.Add(Label("Горячая клавиша", 12, "Muted"));
            editorShortcut = Label("", 12, "Text", FontWeights.SemiBold);
            editorShortcut.TextTrimming = TextTrimming.CharacterEllipsis;
            AutomationProperties.SetLiveSetting(editorShortcut, AutomationLiveSetting.Polite);
            description.Children.Add(editorShortcut);
            Add(hotkey, description, 0);
            var change = EditorButton("Изменить горячую клавишу", ChangeEditorShortcut, 30);
            change.Content = "Изменить";
            Add(hotkey, change, 0, 1);
            editorHotkeySwitch = EditorSwitch("Вызов по горячей клавише", enabled =>
                SaveEditorHotkey((Forms.Keys)pocket.Settings.ExpressShortcut, enabled));
            Add(hotkey, editorHotkeySwitch, 0, 3);
            editorControls.Children.Add(hotkey);

            var context = Columns(double.NaN, 40);
            context.Margin = new Thickness(0, 4, 0, 0);
            Add(context, Label("В меню Проводника", 12, "Muted"), 0);
            editorContextSwitch = EditorSwitch("Редактор в меню Проводника", SaveEditorContextMenu);
            Add(context, editorContextSwitch, 0, 1);
            editorControls.Children.Add(context);

            var history = Columns(double.NaN, 6, double.NaN);
            history.Margin = new Thickness(0, 5, 0, 0);
            Add(history, EditorButton("Настройки истории", OpenEditorHistory, 30), 0);
            Add(history, EditorButton("Папка истории", () => OpenFolder(pocket.Settings.HistoryFolder), 30), 0, 2);
            editorControls.Children.Add(history);

            editorNotice = Label("", 12, "Muted");
            editorNotice.Margin = new Thickness(0, 6, 0, 0);
            editorNotice.TextWrapping = TextWrapping.Wrap;
            AutomationProperties.SetLiveSetting(editorNotice, AutomationLiveSetting.Polite);
            content.Children.Add(editorNotice);
            pocket.Changed += RefreshEditor;
            RefreshEditor();

            var scroll = new ScrollViewer
            {
                Content = content,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Focusable = false
            };
            scroll.Resources[typeof(ScrollBar)] = ThemeStyle("PocketScrollBar");
            return Card(scroll);
        }

        private Button EditorButton(string title, Action action, double height)
        {
            var button = MakeButton(title, () => RunEditorAction(action), height);
            button.FontSize = 12;
            return button;
        }

        private ToggleButton EditorSwitch(string title, Action<bool> save)
        {
            var toggle = new ToggleButton { Style = ThemeStyle("PocketSwitch"), ToolTip = title };
            AutomationProperties.SetName(toggle, title);
            toggle.Click += (sender, e) => RunEditorAction(() => save(toggle.IsChecked == true));
            return toggle;
        }

        private void RefreshEditor()
        {
            var settings = pocket.Settings;
            var editor = pocket.Editor;
            bool available = settings != null && editor != null;
            editorControls.IsEnabled = available;
            editorHotkeySwitch.IsChecked = available && settings.ExpressHotkey;
            editorContextSwitch.IsChecked = available && settings.ExpressContextMenu;
            editorShortcut.Text = settings == null ? "—" : ModeSettingsForm.HotkeyText((Forms.Keys)settings.ExpressShortcut);
            if (settings != null && !settings.ExpressHotkey) editorShortcut.Text += " · выключена";
            editorShortcut.ToolTip = editorShortcut.Text;
            editorNotice.Text = editorError ?? "";
            if (!available)
                editorNotice.Text = settings == null
                    ? "Если запущен отдельный «Умный карман», завершите его через меню в трее."
                    : "Экспресс-редактор недоступен.";
            else if (editorError == null && settings.ExpressHotkey && !editor.HotkeyRegistered)
                editorNotice.Text = "Не удалось зарегистрировать горячую клавишу. Выберите другое сочетание.";
            editorNotice.SetResourceReference(TextBlock.ForegroundProperty, editorError == null ? "Muted" : "Danger");
            editorNotice.Visibility = editorNotice.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        }

        private void RunEditorAction(Action action)
        {
            if (pocket.Editor == null || busy) return;
            editorError = null;
            try { action(); }
            catch (Exception error) { editorError = error.GetBaseException().Message; }
            finally { RefreshEditor(); }
            if (editorError != null) editorNotice.BringIntoView();
        }

        private void ChangeEditorShortcut()
        {
            var editor = pocket.Editor;
            var settings = pocket.Settings;
            using (var dialog = new ShortcutForm((Forms.Keys)settings.ExpressShortcut))
            {
                Forms.DialogResult result;
                editor.SuppressHotkey = true;
                try { result = ShowToolDialog(dialog); }
                finally { editor.SuppressHotkey = false; }
                if (result != Forms.DialogResult.OK) return;
                SaveEditorHotkey(dialog.Shortcut, settings.ExpressHotkey);
            }
        }

        private void SaveEditorHotkey(Forms.Keys shortcut, bool enabled)
        {
            var settings = pocket.Settings;
            var previousShortcut = settings.ExpressShortcut;
            var previouslyEnabled = settings.ExpressHotkey;

            pocket.Editor.ConfigureHotkey(shortcut, enabled, () =>
            {
                settings.ExpressShortcut = (int)shortcut;
                settings.ExpressHotkey = enabled;
                try { settings.Save(); }
                catch
                {
                    settings.ExpressShortcut = previousShortcut;
                    settings.ExpressHotkey = previouslyEnabled;
                    throw;
                }
            });
        }

        private void SaveEditorContextMenu(bool enabled)
        {
            var settings = pocket.Settings;
            bool previous = settings.ExpressContextMenu;
            ExpressEditorHost.ConfigureContextMenu(enabled);
            settings.ExpressContextMenu = enabled;
            try { settings.Save(); }
            catch
            {
                settings.ExpressContextMenu = previous;
                ExpressEditorHost.ConfigureContextMenu(previous);
                throw;
            }
        }

        private void OpenEditorHistory()
        {
            var settings = pocket.Settings;
            using (var dialog = new HistorySettingsForm(settings))
            {
                if (ShowToolDialog(dialog) != Forms.DialogResult.OK) return;
                pocket.Editor.ConfigureHistory(dialog.Draft);
                settings.HistoryDirectory = dialog.Draft.HistoryDirectory;
                settings.HistoryCapacity = dialog.Draft.HistoryCapacity;
                settings.Save();
            }
        }
    }
}