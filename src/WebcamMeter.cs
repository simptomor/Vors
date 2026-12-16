using System;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Vors
{
    internal sealed partial class WebcamWindow
    {
        private const int MeterSegmentCount = 24;
        private const double MeterFloor = -60;
        private readonly Border[] meterSegments = new Border[MeterSegmentCount];
        private readonly Brush[] meterColors = new Brush[MeterSegmentCount];
        private readonly Stopwatch meterIdle = new Stopwatch();
        private TextBlock meterValue;
        private WebcamMicrophoneMonitor microphoneMonitor;
        private WebcamAudioLevel meterSource;
        private int microphoneRevision, activeSegments;
        private double meterPeak = MeterFloor;

        private FrameworkElement BuildMicrophoneMeter()
        {
            var container = new StackPanel { Margin = new Thickness(0, 0, 0, 13) };
            const string help = "Пиковый уровень выбранного микрофона. 0 дБFS — максимум.";
            container.ToolTip = help;
            AutomationProperties.SetHelpText(container, help);
            var header = new DockPanel { Margin = new Thickness(0, 0, 0, 5) };
            meterValue = MakeLabel("Без микрофона", 12, "Muted");
            meterValue.TextAlignment = TextAlignment.Right;
            DockPanel.SetDock(meterValue, Dock.Right);
            header.Children.Add(meterValue);
            header.Children.Add(MakeLabel("Уровень микрофона", 12, "Text"));
            container.Children.Add(header);
            var strip = new UniformGrid { Rows = 1, Columns = MeterSegmentCount };
            var amber = new SolidColorBrush(Color.FromRgb(238, 189, 96));
            amber.Freeze();
            for (int i = 0; i < meterSegments.Length; i++)
            {
                var segment = new Border
                {
                    Height = 6, Margin = new Thickness(1, 0, 1, 0), Background = ThemeBrush("Stroke"),
                    CornerRadius = new CornerRadius(2)
                };
                meterColors[i] = i == MeterSegmentCount - 1 ? ThemeBrush("Danger")
                    : i >= MeterSegmentCount - 5 ? amber : ThemeBrush("Accent");
                meterSegments[i] = segment;
                strip.Children.Add(segment);
            }
            container.Children.Add(strip);
            return container;
        }

        private void SetMeter(WebcamAudioLevel source, string message, string detail = null)
        {
            meterSource = source;
            meterPeak = MeterFloor;
            meterIdle.Restart();
            meterValue.Text = message;
            meterValue.ToolTip = detail;
            DrawMeter(0);
        }

        private void UpdateMeter()
        {
            if (meterSource == null) return;
            double peak;
            if (meterSource.TakePeak(out peak))
            {
                meterIdle.Restart();
                meterPeak = Math.Max(Math.Max(MeterFloor, peak), meterPeak - 3);
                meterValue.Text = Double.IsNegativeInfinity(peak) ? "−∞ дБFS"
                    : Math.Min(0, peak).ToString("0.#") + " дБFS";
            }
            else if (meterIdle.ElapsedMilliseconds > 300)
            {
                meterPeak = Math.Max(MeterFloor, meterPeak - 3);
                if (meterIdle.ElapsedMilliseconds > 1500) meterValue.Text = "Нет сигнала";
            }
            int segments = (int)Math.Ceiling((Math.Min(0, meterPeak) - MeterFloor) / -MeterFloor * MeterSegmentCount);
            DrawMeter(segments);
        }

        private void DrawMeter(int segments)
        {
            for (int i = Math.Min(segments, activeSegments); i < Math.Max(segments, activeSegments); i++)
                meterSegments[i].Background = i < segments ? meterColors[i] : ThemeBrush("Stroke");
            activeSegments = segments;
        }

        private async void RefreshMicrophone()
        {
            if (!IsLoaded || closed || scanning || IsRecording) return;
            int revision = ++microphoneRevision;
            await previewGate.WaitAsync();
            try
            {
                if (closed || revision != microphoneRevision) return;
                SetMeter(null, "Подключение…");
                await StopMicrophoneMonitor();
                if (closed || revision != microphoneRevision || IsRecording || scanning) return;
                var microphone = microphones.SelectedItem as WebcamDevice;
                if (microphone == null || String.IsNullOrEmpty(microphone.Address))
                {
                    SetMeter(null, "Без микрофона");
                    return;
                }
                microphoneMonitor = WebcamCapture.MonitorMicrophone(microphone);
                SetMeter(microphoneMonitor.Levels, "Ожидание сигнала…");
                ObserveMicrophone(microphoneMonitor);
            }
            catch (Exception error) { SetMeter(null, "Микрофон недоступен", error.Message); }
            finally { previewGate.Release(); }
        }

        private async Task StopMicrophoneMonitor()
        {
            var current = microphoneMonitor;
            if (current == null) return;
            microphoneMonitor = null;
            try { await current.StopAsync(); }
            catch
            {
                microphoneMonitor = current;
                throw;
            }
        }

        private async void ObserveMicrophone(WebcamMicrophoneMonitor current)
        {
            string error;
            try { error = await current.Completion; }
            catch (Exception failure) { error = failure.Message; }
            if (microphoneMonitor != current || closed) return;
            microphoneMonitor = null;
            SetMeter(null, "Микрофон недоступен", error);
        }
    }
}
