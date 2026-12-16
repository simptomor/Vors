using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Vors
{
    internal sealed partial class WebcamWindow : Window
    {
        private readonly ComboBox cameras;
        private readonly ComboBox microphones;
        private readonly Button record;
        private readonly Button refresh;
        private readonly Button folder;
        private readonly TextBlock status;
        private readonly TextBlock previewMessage;
        private readonly Image viewfinder;
        private readonly CheckBox autoStart;
        private readonly WriteableBitmap previewBitmap;
        private readonly Stopwatch elapsed = new Stopwatch();
        private readonly DispatcherTimer timer;
        private readonly SemaphoreSlim previewGate = new SemaphoreSlim(1, 1);
        private readonly WebcamPreferences preferences = WebcamPreferences.Load(WebcamPreferences.FilePath);
        private static readonly WebcamDevice NoMicrophone = new WebcamDevice("Без микрофона", "", false);
        private WebcamRecording active;
        private WebcamPreview preview;
        private WebcamFrames displayedFrames;
        private int previewRevision;
        private bool scanning, starting, stopping, closeWhenDone, closed;

        public bool IsRecording { get { return starting || active != null; } }

        public WebcamWindow()
        {
            Title = "Vors · Запись с вебки";
            Width = 470;
            MinWidth = 390;
            MaxHeight = SystemParameters.WorkArea.Height;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.CanMinimize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = ThemeBrush("Window");
            FontFamily = new FontFamily("Segoe UI");

            var body = new StackPanel { Margin = new Thickness(18) };
            var scroll = new ScrollViewer
            {
                Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false
            };
            scroll.Resources[typeof(System.Windows.Controls.Primitives.ScrollBar)] = Application.Current.Resources["PocketScrollBar"];
            Content = scroll;

            previewBitmap = new WriteableBitmap(WebcamFrames.Width, WebcamFrames.Height, 96, 96, PixelFormats.Bgr24, null);
            viewfinder = new Image
            {
                Source = previewBitmap, Stretch = Stretch.Uniform, Visibility = Visibility.Collapsed,
                RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new ScaleTransform(-1, 1)
            };
            AutomationProperties.SetName(viewfinder, "Изображение с камеры");
            previewMessage = MakeLabel("Подключение камеры…", 13, "Muted");
            previewMessage.HorizontalAlignment = HorizontalAlignment.Center;
            previewMessage.VerticalAlignment = VerticalAlignment.Center;
            previewMessage.TextWrapping = TextWrapping.Wrap;
            previewMessage.TextAlignment = TextAlignment.Center;
            previewMessage.Margin = new Thickness(14);
            var previewContent = new Grid { ClipToBounds = true };
            previewContent.Children.Add(viewfinder);
            previewContent.Children.Add(previewMessage);
            body.Children.Add(new Border
            {
                Height = 228, Background = Brushes.Black, BorderBrush = ThemeBrush("Stroke"),
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8),
                Margin = new Thickness(0, 0, 0, 12), Child = previewContent
            });

            cameras = DevicePicker(body, "Камера");
            microphones = DevicePicker(body, "Микрофон");
            body.Children.Add(BuildMicrophoneMeter());
            autoStart = new CheckBox
            {
                Content = "Начинать запись при открытии", IsChecked = preferences.AutoStart,
                FontSize = 13, Foreground = ThemeBrush("Text"), Margin = new Thickness(0, 0, 0, 8)
            };
            autoStart.Checked += (sender, e) => RememberSelection();
            autoStart.Unchecked += (sender, e) => RememberSelection();
            body.Children.Add(autoStart);
            var actions = new Grid { Margin = new Thickness(0, 5, 0, 0) };
            actions.ColumnDefinitions.Add(new ColumnDefinition());
            actions.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            record = ActionButton("Начать запись", ToggleRecording);
            record.Background = ThemeBrush("Accent");
            record.Foreground = ThemeBrush("Rail");
            actions.Children.Add(record);
            refresh = ActionButton("Обновить список", async () => await ScanDevices(false));
            refresh.Margin = new Thickness(8, 0, 0, 0);
            Grid.SetColumn(refresh, 1);
            actions.Children.Add(refresh);
            body.Children.Add(actions);

            status = MakeLabel("", 13, "Muted");
            status.Margin = new Thickness(0, 10, 0, 0);
            status.TextWrapping = TextWrapping.Wrap;
            AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
            body.Children.Add(status);

            folder = ActionButton("Открыть папку с записями", OpenFolder);
            folder.HorizontalAlignment = HorizontalAlignment.Left;
            folder.Margin = new Thickness(0, 8, 0, 0);
            folder.Visibility = Visibility.Collapsed;
            body.Children.Add(folder);

            timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(80) };
            timer.Tick += (sender, e) => UpdateTimer();
            cameras.SelectionChanged += (sender, e) =>
            {
                UpdateActions();
                if (scanning) return;
                RememberSelection();
                RefreshPreview();
            };
            microphones.SelectionChanged += (sender, e) =>
            {
                if (scanning) return;
                RememberSelection();
                RefreshMicrophone();
            };
            UpdateActions();
            Loaded += async (sender, e) =>
            {
                timer.Start();
                await ScanDevices(true);
            };
        }

        private static Brush ThemeBrush(string key) { return (Brush)Application.Current.Resources[key]; }

        private static TextBlock MakeLabel(string text, double size, string color)
        {
            return new TextBlock { Text = text, FontSize = size, Foreground = ThemeBrush(color) };
        }

        private static Button ActionButton(string text, Action action)
        {
            var button = new Button { Style = (Style)Application.Current.Resources["Button"], Content = text, Height = 34 };
            button.Click += (sender, e) => action();
            return button;
        }

        private static ComboBox DevicePicker(Panel body, string title)
        {
            var label = MakeLabel(title, 13, "Text");
            body.Children.Add(label);
            var picker = new ComboBox
            {
                Style = (Style)Application.Current.Resources["MonitorPicker"],
                Height = 34, Margin = new Thickness(0, 4, 0, 10),
                HorizontalContentAlignment = HorizontalAlignment.Stretch
            };
            AutomationProperties.SetLabeledBy(picker, label);
            body.Children.Add(picker);
            return picker;
        }

        private async Task ScanDevices(bool tryAutoStart)
        {
            if (scanning || IsRecording) return;
            scanning = true;
            UpdateActions();
            ShowStatus("Поиск камеры и микрофона…");
            var selectedCamera = cameras.SelectedItem as WebcamDevice;
            var selectedMicrophone = microphones.SelectedItem as WebcamDevice;
            string cameraAddress = selectedCamera == null ? preferences.Camera : selectedCamera.Address;
            string microphoneAddress = selectedMicrophone == null ? preferences.Microphone : selectedMicrophone.Address;
            try
            {
                var devices = await Task.Run(() => WebcamCapture.ReadDevices(WebcamCapture.EncoderPath));
                if (closed) return;
                var video = devices.Where(item => item.IsCamera).ToArray();
                var audio = devices.Where(item => !item.IsCamera).ToArray();
                cameras.ItemsSource = video;
                cameras.SelectedItem = video.FirstOrDefault(item => item.Address == cameraAddress)
                    ?? video.FirstOrDefault(item => item.Address.StartsWith("@device_pnp_", StringComparison.OrdinalIgnoreCase) &&
                        item.Address.IndexOf("usb#", StringComparison.OrdinalIgnoreCase) >= 0)
                    ?? video.FirstOrDefault();

                microphones.ItemsSource = new[] { NoMicrophone }.Concat(audio).ToArray();
                string defaultId = Audio.DefaultCaptureId();
                microphones.SelectedItem = microphoneAddress == null
                    ? audio.FirstOrDefault(item => defaultId.Length > 0 && item.Address.EndsWith(defaultId, StringComparison.OrdinalIgnoreCase))
                        ?? NoMicrophone
                    : audio.FirstOrDefault(item => item.Address == microphoneAddress) ?? NoMicrophone;
                ShowStatus(video.Length > 0 ? "MP4 сохраняется в папку «Видео/Vors»." : "Камера не найдена. Подключите её и обновите список.");
            }
            catch (Exception error)
            {
                ShowStatus("Не удалось получить список устройств.", error.Message);
            }
            finally
            {
                scanning = false;
                UpdateActions();
            }
            if (closed) return;
            if (tryAutoStart && preferences.CanAutoStart(cameras.SelectedItem as WebcamDevice, microphones.SelectedItem as WebcamDevice))
                ToggleRecording();
            else
            {
                if (tryAutoStart && preferences.AutoStart && cameras.SelectedItem != null)
                    ShowStatus("Сохранённое устройство недоступно. Выберите камеру и микрофон для записи.");
                RefreshPreview();
                RefreshMicrophone();
            }
        }

        private void RememberSelection()
        {
            var camera = cameras.SelectedItem as WebcamDevice;
            var microphone = microphones.SelectedItem as WebcamDevice;
            preferences.AutoStart = autoStart.IsChecked == true;
            if (camera != null) preferences.Camera = camera.Address;
            if (microphone != null) preferences.Microphone = microphone.Address;
            try { preferences.Save(WebcamPreferences.FilePath); }
            catch (Exception error) { ShowStatus("Не удалось сохранить настройки камеры.", error.Message); }
        }

        private async void RefreshPreview()
        {
            if (!IsLoaded || closed || scanning || IsRecording) return;
            int revision = ++previewRevision;
            await previewGate.WaitAsync();
            try
            {
                if (closed || revision != previewRevision) return;
                await StopPreview();
                if (closed || revision != previewRevision || IsRecording || scanning) return;
                var camera = cameras.SelectedItem as WebcamDevice;
                if (camera == null)
                {
                    SetViewfinder(null, "Камера не выбрана");
                    return;
                }
                preview = WebcamCapture.StartPreview(camera);
                SetViewfinder(preview.Frames, "Подключение камеры…");
                ObservePreview(preview);
            }
            catch (Exception error) { SetViewfinder(null, "Не удалось открыть камеру", error.Message); }
            finally { previewGate.Release(); }
        }

        private async Task StopPreview()
        {
            var current = preview;
            if (current == null) return;
            preview = null;
            try { await current.StopAsync(); }
            catch
            {
                preview = current;
                throw;
            }
        }

        private async void ObservePreview(WebcamPreview current)
        {
            try
            {
                if (await Task.WhenAny(current.Completion, Task.Delay(12000)) != current.Completion &&
                    preview == current && !current.Frames.HasFrame)
                {
                    await previewGate.WaitAsync();
                    try
                    {
                        if (preview != current) return;
                        if (!current.Frames.HasFrame)
                        {
                            await StopPreview();
                            SetViewfinder(null, "Камера не передаёт изображение");
                            return;
                        }
                    }
                    finally { previewGate.Release(); }
                }
                string error = await current.Completion;
                if (preview != current || closed) return;
                preview = null;
                SetViewfinder(null, "Изображение с камеры недоступно", error);
            }
            catch (Exception error)
            {
                if (preview == current && !closed) SetViewfinder(null, "Изображение с камеры недоступно", error.Message);
            }
        }

        private void SetViewfinder(WebcamFrames frames, string message, string detail = null)
        {
            displayedFrames = frames;
            viewfinder.Visibility = Visibility.Collapsed;
            previewMessage.Text = message;
            previewMessage.ToolTip = detail;
            previewMessage.Visibility = Visibility.Visible;
        }

        private async void ToggleRecording()
        {
            if (IsRecording)
            {
                RequestStop();
                return;
            }
            var camera = cameras.SelectedItem as WebcamDevice;
            if (camera == null || scanning) return;
            RememberSelection();
            starting = true;
            UpdateActions();
            ShowStatus("Подключение к камере…");
            WebcamRecording current = null;
            string saved = null;
            try
            {
                ++previewRevision;
                ++microphoneRevision;
                await previewGate.WaitAsync();
                try { await Task.WhenAll(StopPreview(), StopMicrophoneMonitor()); }
                finally { previewGate.Release(); }
                if (closed || closeWhenDone) return;
                current = WebcamCapture.Start(camera, microphones.SelectedItem as WebcamDevice ?? NoMicrophone);
                active = current;
                starting = false;
                elapsed.Restart();
                SetViewfinder(current.Frames, "Подключение камеры…");
                SetMeter(current.Levels, current.Levels == null ? "Без микрофона" : "Ожидание сигнала…");
                UpdateActions();
                ShowStatus("Подключение к камере…");
                var result = await current.Completion;
                saved = result.FilePath;
                if (saved != null)
                {
                    ShowStatus("Сохранено: " + Path.GetFileName(saved));
                    folder.ToolTip = Path.GetDirectoryName(saved);
                    folder.Visibility = Visibility.Visible;
                }
                else ShowStatus("Запись не завершена. Проверьте камеру и микрофон.", result.Error);
            }
            catch (Exception error) { ShowStatus("Ошибка записи.", error.Message); }
            finally
            {
                elapsed.Reset();
                active = null;
                starting = false;
                stopping = false;
                UpdateActions();
                if (closeWhenDone && (saved != null || current == null)) Close();
                closeWhenDone = false;
                if (!closed)
                {
                    RefreshPreview();
                    RefreshMicrophone();
                }
            }
        }

        private async void RequestStop()
        {
            if (active == null || stopping) return;
            stopping = true;
            WebcamRecording current = active;
            UpdateActions();
            ShowStatus("Завершение записи…");
            try { await current.StopAsync(); }
            catch (Exception error)
            {
                if (active != current) return;
                ShowStatus("Не удалось остановить запись.", error.Message);
                stopping = false;
                UpdateActions();
            }
        }

        private void UpdateTimer()
        {
            UpdateMeter();
            if (displayedFrames != null && WindowState != WindowState.Minimized && displayedFrames.Paint(previewBitmap))
            {
                viewfinder.Visibility = Visibility.Visible;
                previewMessage.Visibility = Visibility.Collapsed;
            }
            if (active == null || stopping) return;
            if (active.HasFrames)
            {
                string text = "●  Запись  " + elapsed.Elapsed.ToString(@"hh\:mm\:ss");
                if (status.Text != text)
                {
                    ShowStatus(text);
                    status.Foreground = ThemeBrush("Danger");
                }
            }
            else if (elapsed.Elapsed >= TimeSpan.FromSeconds(15)) RequestStop();
        }

        private void UpdateActions()
        {
            cameras.IsEnabled = !scanning && !IsRecording;
            microphones.IsEnabled = cameras.IsEnabled;
            refresh.IsEnabled = cameras.IsEnabled;
            autoStart.IsEnabled = !scanning && !IsRecording && (cameras.SelectedItem != null || preferences.AutoStart);
            record.IsEnabled = !starting && (IsRecording ? !stopping : !scanning && cameras.SelectedItem != null);
            record.Content = starting ? "Подключение…" : (IsRecording ? "Остановить запись" : "Начать запись");
            record.Background = ThemeBrush(IsRecording ? "Danger" : "Accent");
        }

        private void ShowStatus(string message, string details = null)
        {
            status.Text = message;
            status.ToolTip = details;
            status.Foreground = ThemeBrush(details == null ? "Muted" : "Danger");
        }

        private void OpenFolder()
        {
            try
            {
                using (Process.Start(new ProcessStartInfo(WebcamCapture.OutputFolder) { UseShellExecute = true })) { }
            }
            catch (Exception error) { ShowStatus("Не удалось открыть папку.", error.Message); }
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            base.OnClosing(e);
            if (!IsRecording || e.Cancel) return;
            e.Cancel = true;
            closeWhenDone = true;
            RequestStop();
        }

        protected override async void OnClosed(EventArgs e)
        {
            closed = true;
            timer.Stop();
            base.OnClosed(e);
            try { await Task.WhenAll(StopPreview(), StopMicrophoneMonitor()); }
            catch (InvalidOperationException) { }
            catch (Win32Exception error) { Trace.WriteLine(error.Message); }
        }
    }
}
