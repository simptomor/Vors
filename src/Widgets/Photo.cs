using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Forms = System.Windows.Forms;

namespace Vors
{
    internal partial class MainWindow
    {
        private sealed partial class WidgetWindow
        {
            private static readonly string[] PhotoTypes = { ".jpg", ".jpeg", ".png", ".bmp", ".gif" };
            private string[] slides = new string[0];
            private int nextSlide;
            private Image frame;
            private TextBlock photoHint;
            private Button play, folder, next, interval;
            private bool paused, loading;

            private FrameworkElement Photo()
            {
                Width = 312;
                var layout = RowGrid(184, 8, 30);
                frame = new Image { Stretch = Stretch.Uniform };
                photoHint = Center("Выберите папку с фотографиями", 13, "Muted");
                photoHint.TextAlignment = TextAlignment.Center;
                photoHint.TextWrapping = TextWrapping.Wrap;
                var area = new Grid();
                area.Children.Add(frame);
                area.Children.Add(photoHint);
                var backdrop = new Border { Child = area, CornerRadius = new CornerRadius(10), Padding = new Thickness(3) };
                backdrop.SetResourceReference(Border.BackgroundProperty, "Rail");
                Add(layout, backdrop, 0);
                var actions = Columns(78, 6, 62, 6, double.NaN, 6, 34);
                folder = MakeButton("Папка", ChooseFolder);
                interval = MakeButton("Интервал", () =>
                {
                    int old = panel.widgetSettings.Seconds;
                    SetInterval(old == 5 ? 15 : old == 15 ? 60 : 5);
                    panel.SaveWidgets();
                });
                interval.Padding = new Thickness(0);
                interval.ToolTip = "Менять фото каждые 5, 15 или 60 секунд";
                play = MakeButton("Пауза", () => { paused = !paused; UpdatePlayback(); });
                play.Padding = new Thickness(0);
                next = IconAction("Следующее фото", "Chevron", () => LoadPhoto(false));
                Add(actions, folder, 0);
                Add(actions, interval, 0, 2);
                Add(actions, play, 0, 4);
                Add(actions, next, 0, 6);
                Add(layout, actions, 2);
                timer.Tick += (s, e) => LoadPhoto(false);
                SetInterval(panel.widgetSettings.Seconds);
                if (!String.IsNullOrEmpty(panel.widgetSettings.Folder)) Loaded += (s, e) => LoadPhoto(true);
                return layout;
            }

            private void SetInterval(int seconds)
            {
                if (seconds != 5 && seconds != 60) seconds = 15;
                panel.widgetSettings.Seconds = seconds;
                interval.Content = seconds + " с";
                timer.Interval = TimeSpan.FromSeconds(seconds);
                UpdatePlayback();
            }

            private void UpdatePlayback()
            {
                timer.Stop();
                play.Content = paused ? "Пуск" : "Пауза";
                folder.IsEnabled = !loading;
                play.IsEnabled = next.IsEnabled = !loading && slides.Length > 1;
                if (play.IsEnabled && !paused && !closed) timer.Start();
            }

            private void ChooseFolder()
            {
                using (var dialog = new Forms.FolderBrowserDialog { Description = "Папка с фотографиями",
                    ShowNewFolderButton = false, SelectedPath = panel.widgetSettings.Folder ?? "" })
                {
                    timer.Stop();
                    if (dialog.ShowDialog(new PhotoOwner(handle)) == Forms.DialogResult.OK)
                    {
                        panel.widgetSettings.Folder = dialog.SelectedPath;
                        panel.SaveWidgets();
                        paused = false;
                        LoadPhoto(true);
                    }
                    else UpdatePlayback();
                }
            }

            private sealed class PhotoOwner : Forms.IWin32Window
            {
                public IntPtr Handle { get; private set; }
                internal PhotoOwner(IntPtr hwnd) { Handle = hwnd; }
            }

            private async void LoadPhoto(bool scan)
            {
                if (loading || closed) return;
                loading = true;
                UpdatePlayback();
                string path = panel.widgetSettings.Folder;
                folder.ToolTip = path;
                try
                {
                    if (scan)
                    {
                        frame.Source = null;
                        photoHint.Text = "Загрузка…";
                        nextSlide = 0;
                        slides = new string[0];
                        slides = await Task.Run(() => Directory.EnumerateFiles(path)
                            .Where(file => PhotoTypes.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase))
                            .OrderBy(file => file, StringComparer.CurrentCultureIgnoreCase).ToArray());
                    }
                    for (int attempt = 0; attempt < slides.Length && !closed; attempt++)
                    {
                        string file = slides[nextSlide];
                        nextSlide = (nextSlide + 1) % slides.Length;
                        var image = await Task.Run(() => DecodePhoto(file));
                        if (image == null || closed) continue;
                        frame.Source = image;
                        frame.ToolTip = Path.GetFileName(file);
                        photoHint.Text = "";
                        return;
                    }
                    slides = new string[0];
                    frame.Source = null;
                    photoHint.Text = "Нет доступных фотографий. Выберите другую папку.";
                }
                catch (Exception ex)
                {
                    if (!(ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException ||
                        ex is NotSupportedException || ex is System.Security.SecurityException)) throw;
                    photoHint.Text = "Папка недоступна. Выберите другую.";
                }
                finally
                {
                    loading = false;
                    UpdatePlayback();
                }
            }

            private static BitmapImage DecodePhoto(string file)
            {
                try
                {
                    using (var stream = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    {
                        var bitmap = new BitmapImage();
                        bitmap.BeginInit();
                        bitmap.CacheOption = BitmapCacheOption.OnLoad;
                        bitmap.DecodePixelWidth = 720;
                        bitmap.StreamSource = stream;
                        bitmap.EndInit();
                        bitmap.Freeze();
                        return bitmap;
                    }
                }
                catch (Exception ex)
                {
                    if (ex is IOException || ex is UnauthorizedAccessException || ex is NotSupportedException ||
                        ex is FileFormatException || ex is ArgumentException || ex is InvalidOperationException ||
                        ex is System.Runtime.InteropServices.COMException) return null;
                    throw;
                }
            }
        }
    }
}
