using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace Vors
{
    internal enum Section { Volume, Brightness, Capture, Pocket, Shortcuts, Empty, Editor, Widgets }

    internal partial class MainWindow : Window
    {
        private const int PanelWidth = 418;
        private const int PanelHeight = 342;
        private static int SectionHeight(Section value)
        {
            if (value == Section.Widgets) return 736;
            return value == Section.Pocket ? 408 : PanelHeight;
        }

        private readonly DispatcherTimer audioTimer;
        private readonly DispatcherTimer brightnessTimer;
        private readonly SemaphoreSlim brightnessGate = new SemaphoreSlim(1, 1);
        private readonly string preferencesPath;
        private PanelPreferences preferences;
        private Section section;
        private Section previousSection;
        private List<Shortcut> shortcuts;
        private BrightnessDisplay pendingDisplay;
        private int pendingBrightness;
        private int brightnessRevision;
        private int discoveryRevision;
        private bool updatingAudio;
        private bool updatingBrightness;
        private bool busy;
        private bool canClose;
        private BitmapSource screenshot;
        private bool screenshotIsRegion;
        private WebcamWindow webcamWindow;
        private Window settingsWindow;
        internal event Action<Section> RestartRequested;
        private bool restarting;

        public MainWindow(SmartPocket.PocketHost pocket) : this(pocket, PanelPreferences.FilePath) { }

        internal MainWindow(SmartPocket.PocketHost pocket, string preferencesPath)
        {
            this.pocket = pocket;
            this.preferencesPath = preferencesPath;
            preferences = PanelPreferences.Load(preferencesPath);
            section = previousSection = FirstVisibleTab();
            Title = "Vors";
            Width = PanelWidth;
            Height = PanelHeight;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            AllowsTransparency = true;
            ShowInTaskbar = false;
            Topmost = preferences.Topmost;
            WindowStartupLocation = WindowStartupLocation.Manual;
            BuildPanel();

            audioTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
            audioTimer.Tick += (sender, e) => RefreshAudio();
            brightnessTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) };
            brightnessTimer.Tick += (sender, e) => CommitBrightness();
            Deactivated += (sender, e) =>
            {
                if (!busy && settingsWindow == null && !monitorPicker.IsDropDownOpen) HidePanel();
            };
            PreviewKeyDown += (sender, e) =>
            {
                if (e.Key == Key.F5 && Keyboard.Modifiers == ModifierKeys.None)
                {
                    e.Handled = true;
                    if (!e.IsRepeat) RequestRestart();
                    return;
                }
                if (e.Key != Key.Escape || busy || monitorPicker.IsDropDownOpen) return;
                if (section == Section.Shortcuts) ShowSection(previousSection);
                else HidePanel();
                e.Handled = true;
            };
        }

        public bool IsBusy { get { return busy || (webcamWindow != null && webcamWindow.IsRecording); } }
        public void AllowClose() { canClose = true; }

        internal void RequestRestart()
        {
            if (restarting || canClose || RestartRequested == null || ActivateSettings()) return;
            restarting = true;
            try
            {
                if (IsBusy || Forms.Application.OpenForms.Count != 0)
                {
                    MessageBox.Show("Сначала завершите запись или захват экрана и закройте окна редактора и настроек.",
                        "Перезапуск Vors", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }
                var reset = widgets.Where(w => w.Window != null && w.Window.HasTemporaryData())
                    .Select(w => w.Title).ToList();
                if (screenshot != null) reset.Add("Предпросмотр снимка");
                if (reset.Count > 0 && MessageBox.Show("При перезапуске сбросятся данные в следующих окнах\n\n" +
                    String.Join("\n", reset) + "\n\nПерезапустить Vors?", "Перезапуск Vors",
                    MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
                if (!SaveWidgets())
                {
                    MessageBox.Show("Не удалось сохранить виджеты. Vors продолжит работу.", "Перезапуск Vors",
                        MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                RestartRequested(section == Section.Shortcuts ? previousSection : section);
            }
            catch (Win32Exception error)
            {
                MessageBox.Show("Не удалось запустить Vors. " + error.Message, "Перезапуск Vors",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally { restarting = false; }
        }

        public void SetShortcuts(List<Shortcut> value)
        {
            shortcuts = value;
            PopulateShortcuts();
        }

        public void TogglePanel()
        {
            if (busy || ActivateSettings()) return;
            if (IsVisible) HidePanel();
            else OpenPanel();
        }

        public void OpenPanel(Section? target = null)
        {
            if (busy || ActivateSettings()) return;
            bool wasHidden = !IsVisible;
            if (target.HasValue) ShowSection(target.Value);
            else if (section != Section.Shortcuts && !IsVisibleTab(section)) ShowSection(FirstVisibleTab());
            else if (section == Section.Brightness) RefreshBrightness();
            if (wasHidden)
            {
                PlacePanel();
                Show();
                AnimateEntrance(panelRoot, 10, 170);
            }
            Activate();
            if (section == Section.Volume)
            {
                RefreshAudio();
                audioTimer.Start();
            }
        }

        public void OpenSettings()
        {
            if (busy || ActivateSettings()) return;
            var initialTheme = preferences.Theme;
            var dialog = new SettingsWindow(preferences, preferencesPath);
            if (!ShowSettingsDialog(dialog) || canClose)
            {
                ApplyTheme(initialTheme);
                return;
            }

            preferences = dialog.SavedPreferences;
            ApplyTheme(preferences.Theme);
            Topmost = preferences.Topmost;
            if (!IsVisibleTab(previousSection)) previousSection = FirstVisibleTab();
            if (section != Section.Shortcuts && !IsVisibleTab(section))
                ShowSection(FirstVisibleTab());
            else
                UpdateSections();
            if (IsVisible) PlacePanel();
            else OpenPanel();
        }

        private bool ShowSettingsDialog(Window dialog)
        {
            if (IsVisible)
            {
                dialog.Owner = this;
                dialog.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            }
            settingsWindow = dialog;
            try { return dialog.ShowDialog() == true; }
            finally { settingsWindow = null; }
        }

        private bool ActivateSettings()
        {
            if (settingsWindow == null) return false;
            settingsWindow.Activate();
            return true;
        }

        private bool IsVisibleTab(Section target)
        {
            return TabDefinitions.Any(tab => tab.Section == target) && preferences.IsVisible(target);
        }

        private Section FirstVisibleTab()
        {
            var first = TabDefinitions.FirstOrDefault(tab => preferences.IsVisible(tab.Section));
            return first == null ? Section.Empty : first.Section;
        }

        private void PlacePanel()
        {
            var pointer = IsVisible ? Forms.Screen.FromHandle(new WindowInteropHelper(this).Handle).Bounds.Location
                : Forms.Cursor.Position;
            var bounds = Forms.Screen.FromPoint(pointer).WorkingArea;
            var monitor = Native.MonitorFromPoint(pointer, 2);
            uint dpiX, dpiY;
            if (Native.GetDpiForMonitor(monitor, 0, out dpiX, out dpiY) != 0) dpiX = dpiY = 96;
            int targetHeight = SectionHeight(section);
            Height = Math.Min(targetHeight, Math.Max(1, bounds.Height * 96.0 / dpiY - 24));
            int padX = (int)Math.Round(dpiX / 8.0);
            int padY = (int)Math.Round(dpiY / 8.0);
            bool alignLeft = preferences.Corner == PanelCorner.BottomLeft || preferences.Corner == PanelCorner.TopLeft;
            bool alignTop = preferences.Corner == PanelCorner.TopLeft || preferences.Corner == PanelCorner.TopRight;
            int availableX = Math.Max(0, bounds.Width - (int)Math.Round(Width * dpiX / 96.0));
            int availableY = Math.Max(0, bounds.Height - (int)Math.Round(Height * dpiY / 96.0));
            int left = bounds.Left + (alignLeft ? Math.Min(availableX, padX) : Math.Max(0, availableX - padX));
            int top = bounds.Top + (alignTop ? Math.Min(availableY, padY) : Math.Max(0, availableY - padY));
            var handle = new WindowInteropHelper(this).EnsureHandle();
            Native.SetWindowPos(handle, IntPtr.Zero, left, top, 0, 0, 0x0015);
        }

        private void HidePanel()
        {
            audioTimer.Stop();
            LowerWidgets();
            Hide();
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            if (!canClose)
            {
                e.Cancel = true;
                if (!busy) HidePanel();
            }
            base.OnClosing(e);
        }

        private void ShowSection(Section target)
        {
            bool changed = section != target;
            bool resize = SectionHeight(section) != SectionHeight(target);
            if (target == Section.Shortcuts && section != Section.Shortcuts) previousSection = section;
            if (section == Section.Brightness && target != section) CommitBrightness();
            section = target;
            Title = target == Section.Widgets ? "Vors · Виджеты" : target == Section.Pocket ? "Vors · Карман" : "Vors";
            UpdateSections();
            if (changed && IsVisible) AnimateEntrance(pages[section], 8, 160);
            if (IsVisible && resize) PlacePanel();
            audioTimer.Stop();
            if (target == Section.Volume)
            {
                RefreshAudio();
                if (IsVisible) audioTimer.Start();
            }
            else if (target == Section.Brightness) RefreshBrightness();
        }

        private void RefreshAudio()
        {
            if (volumeSlider.IsMouseCaptureWithin) return;
            try
            {
                bool muted;
                int level = Audio.Read(out muted);
                updatingAudio = true;
                volumeSlider.IsEnabled = muteButton.IsEnabled = true;
                volumeSlider.Value = level;
                volumeValue.Text = level + "%";
                audioStatus.Text = muted ? "Звук выключен" : "Устройство вывода по умолчанию";
                audioStatus.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
                string action = muted ? "Включить звук" : "Выключить звук";
                if (System.Windows.Automation.AutomationProperties.GetName(muteButton) != action)
                {
                    muteButton.Content = ActionContent(muted ? "Mute" : "Volume", action);
                    System.Windows.Automation.AutomationProperties.SetName(muteButton, action);
                }
            }
            catch (COMException)
            {
                volumeSlider.IsEnabled = muteButton.IsEnabled = false;
                volumeValue.Text = "—";
                audioStatus.Text = "Устройство вывода недоступно";
                audioStatus.SetResourceReference(TextBlock.ForegroundProperty, "Danger");
            }
            finally { updatingAudio = false; }
        }

        private void ChangeVolume(int level)
        {
            if (updatingAudio) return;
            try
            {
                Audio.Set(level);
                volumeValue.Text = level + "%";
            }
            catch (COMException) { RefreshAudio(); }
        }

        private void ToggleMute()
        {
            try { Audio.ToggleMute(); }
            catch (COMException) { }
            RefreshAudio();
        }

        private async void RefreshBrightness()
        {
            CommitBrightness();
            int revision = ++discoveryRevision;
            int edit = brightnessRevision;
            if (monitorPicker.Items.Count == 0) brightnessStatus.Text = "Поиск экранов…";
            try
            {
                List<BrightnessDisplay> displays = await RunBrightness(Brightness.List);
                if (revision != discoveryRevision || edit != brightnessRevision) return;
                var selected = monitorPicker.SelectedItem as BrightnessDisplay;
                updatingBrightness = true;
                monitorPicker.ItemsSource = displays;
                var matching = selected == null ? null : displays.FirstOrDefault(display => display.Id == selected.Id);
                monitorPicker.SelectedItem = matching ?? displays.FirstOrDefault();
                monitorPicker.Visibility = displays.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
                RenderBrightness(monitorPicker.SelectedItem as BrightnessDisplay);
            }
            catch (Exception)
            {
                if (revision == discoveryRevision) SetBrightnessError("Не удалось прочитать яркость");
            }
            finally { updatingBrightness = false; }
        }

        private void SelectMonitor()
        {
            if (updatingBrightness) return;
            CommitBrightness();
            updatingBrightness = true;
            try { RenderBrightness(monitorPicker.SelectedItem as BrightnessDisplay); }
            finally { updatingBrightness = false; }
        }

        private void RenderBrightness(BrightnessDisplay display)
        {
            brightnessSlider.IsEnabled = display != null;
            brightnessValue.Text = display == null ? "—" : display.Level + "%";
            brightnessSlider.Value = display == null ? 0 : display.Level;
            brightnessStatus.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            brightnessStatus.Text = display == null ? "Регулировка яркости недоступна для подключённых экранов" : "";
        }

        private void ChangeBrightness(int level)
        {
            if (updatingBrightness) return;
            var display = monitorPicker.SelectedItem as BrightnessDisplay;
            if (display == null) return;
            brightnessRevision++;
            brightnessValue.Text = level + "%";
            brightnessStatus.Text = "";
            pendingDisplay = display;
            pendingBrightness = level;
            brightnessTimer.Stop();
            brightnessTimer.Interval = TimeSpan.FromMilliseconds(display.IsSoftware ? 25 : 220);
            brightnessTimer.Start();
        }

        private async void CommitBrightness()
        {
            brightnessTimer.Stop();
            var display = pendingDisplay;
            if (display == null) return;
            pendingDisplay = null;
            int level = pendingBrightness;
            int edit = brightnessRevision;
            try
            {
                int applied = await RunBrightness(() => display.Set(level));
                display.Level = applied;
                if (edit != brightnessRevision || monitorPicker.SelectedItem != display) return;
                if (brightnessSlider.IsMouseCaptureWithin) return;
                RenderAppliedBrightness(applied);
            }
            catch (Exception)
            {
                if (edit != brightnessRevision || monitorPicker.SelectedItem != display) return;
                RenderAppliedBrightness(display.Level);
                SetBrightnessError("Не удалось изменить яркость");
            }
        }

        private void RenderAppliedBrightness(int level)
        {
            updatingBrightness = true;
            try
            {
                brightnessSlider.Value = level;
                brightnessValue.Text = level + "%";
            }
            finally { updatingBrightness = false; }
        }

        private async Task<T> RunBrightness<T>(Func<T> operation)
        {
            await brightnessGate.WaitAsync();
            try { return await Task.Run(operation); }
            finally { brightnessGate.Release(); }
        }

        private void SetBrightnessError(string message)
        {
            brightnessStatus.Text = message;
            brightnessStatus.SetResourceReference(TextBlock.ForegroundProperty, "Danger");
        }

        private void OpenWebcam()
        {
            if (webcamWindow == null)
            {
                webcamWindow = new WebcamWindow();
                webcamWindow.Closed += (sender, e) => webcamWindow = null;
                webcamWindow.Show();
            }
            if (webcamWindow.WindowState == WindowState.Minimized) webcamWindow.WindowState = WindowState.Normal;
            webcamWindow.Activate();
        }

        public async void StartCapture(bool region)
        {
            if (busy || ActivateSettings()) return;
            bool wasVisible = IsVisible;
            bool reopen = wasVisible;
            busy = true;
            HidePanel();
            try
            {
                await Task.Delay(160);
                if (region)
                {
                    var edited = ScreenCapture.EditRegion();
                    if (edited == null) return;
                    screenshot = edited.Image;
                    CaptureMessage(edited.Saved ? "Снимок сохранён" : "Скопировано в буфер обмена");
                }
                else
                {
                    using (var image = ScreenCapture.TakeDesktop())
                        screenshot = ScreenshotOutput.FromBitmap(image);
                    CaptureMessage("");
                }
                screenshotIsRegion = region;
                reopen = true;
                UpdateScreenshot();
            }
            catch (Exception)
            {
                reopen = true;
                CaptureMessage("Не удалось сделать снимок", true);
            }
            finally
            {
                busy = false;
                if (reopen) OpenPanel(Section.Capture);
            }
        }

        private async void CopyScreenshot()
        {
            if (screenshot == null || busy) return;
            busy = true;
            try
            {
                await ScreenshotOutput.CopyAsync(screenshot);
                CaptureMessage("Скопировано в буфер обмена");
            }
            catch (Exception) { CaptureMessage("Не удалось скопировать снимок", true); }
            finally
            {
                busy = false;
                if (!IsActive) HidePanel();
            }
        }

        private void SaveScreenshot()
        {
            if (screenshot == null || busy) return;
            busy = true;
            try
            {
                var dialog = new Microsoft.Win32.SaveFileDialog
                {
                    Title = "Сохранить снимок",
                    Filter = "Изображение PNG (*.png)|*.png",
                    DefaultExt = ".png",
                    FileName = ScreenshotOutput.DefaultFileName()
                };
                if (dialog.ShowDialog(this) != true) return;
                ScreenshotOutput.Save(screenshot, dialog.FileName);
                CaptureMessage("Снимок сохранён");
            }
            catch (Exception) { CaptureMessage("Не удалось сохранить снимок", true); }
            finally { busy = false; }
        }
    }
}
