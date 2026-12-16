using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace Vors
{
    internal static class ScreenshotOutput
    {
        public static string DefaultFileName()
        {
            return "Vors-" + DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss");
        }

        public static BitmapSource FromBitmap(System.Drawing.Bitmap image)
        {
            IntPtr bitmap = image.GetHbitmap();
            try
            {
                var source = Imaging.CreateBitmapSourceFromHBitmap(bitmap, IntPtr.Zero,
                    Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                source.Freeze();
                return source;
            }
            finally { Native.DeleteObject(bitmap); }
        }

        public static async Task CopyAsync(BitmapSource image)
        {
            using (var png = new MemoryStream())
            {
                var data = ClipboardData(image, png);
                for (int attempt = 0; ; attempt++)
                {
                    try
                    {
                        Clipboard.SetDataObject(data, true);
                        return;
                    }
                    catch (ExternalException)
                    {
                        if (attempt == 2) throw;
                    }
                    await Task.Delay(100);
                }
            }
        }

        internal static DataObject ClipboardData(BitmapSource image, Stream png)
        {
            Encode(image, png);
            png.Position = 0;
            var data = new DataObject();
            data.SetImage(image);
            data.SetData("PNG", png, false);
            return data;
        }

        public static void Save(BitmapSource image, string path)
        {
            string temporary = Path.Combine(Path.GetDirectoryName(path), Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write))
                    Encode(image, file);
                if (File.Exists(path)) File.Replace(temporary, path, null);
                else File.Move(temporary, path);
            }
            finally
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }
        }

        private static void Encode(BitmapSource image, Stream stream)
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            encoder.Save(stream);
        }
    }
}
