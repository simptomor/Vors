using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace SmartPocket
{
    internal static class Images
    {
        internal static bool SupportedFile(string path)
        {
            string ext = Path.GetExtension(path).ToLowerInvariant();
            return ext == ".png" || ext == ".jpg" || ext == ".jpeg" || ext == ".bmp"
                || ext == ".gif" || ext == ".tif" || ext == ".tiff" || ext == ".ico"
                || ext == ".webp" || ext == ".heic" || ext == ".heif";
        }

        internal static BitmapSource Decode(byte[] data)
        {
            using (MemoryStream stream = new MemoryStream(data, false))
            {
                BitmapDecoder decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                BitmapSource frame = decoder.Frames[0];
                Validate(frame);
                frame.Freeze();
                return frame;
            }
        }

        internal static BitmapSource FromFile(string path)
        {
            FileInfo info = new FileInfo(path);
            if (info.Length > 128L * 1024 * 1024) throw new InvalidOperationException("Файл больше 128 МБ — преобразование пропущено.");
            return Decode(File.ReadAllBytes(path));
        }

        internal static void Validate(BitmapSource source)
        {
            if (source.PixelWidth <= 0 || source.PixelHeight <= 0 || (long)source.PixelWidth * source.PixelHeight > 32000000)
                throw new InvalidOperationException("Изображение больше 32 мегапикселей — преобразование пропущено.");
        }

        internal static BitmapSource FromClipboard(ClipboardSnapshot snapshot)
        {
            byte[] originalPng;
            return FromClipboard(snapshot, out originalPng);
        }

        internal static BitmapSource FromClipboard(ClipboardSnapshot snapshot, out byte[] originalPng)
        {
            originalPng = null;
            // PNG first: browser PNG preserves transparent pixels exactly.
            if (snapshot.Has(Native.Png))
            {
                try
                {
                    byte[] candidate = snapshot.Bytes(Native.Png);
                    BitmapSource source = Decode(candidate);
                    originalPng = candidate;
                    return source;
                }
                catch (NotSupportedException) { }
                catch (FileFormatException) { }
            }
            uint format = snapshot.Has(Native.DibV5) ? Native.DibV5 : Native.Dib;
            byte[] dib = snapshot.Bytes(format);
            if (dib == null) throw new NotSupportedException("В буфере нет поддерживаемого изображения.");
            if (dib.Length < 40) throw new InvalidDataException("Повреждённый заголовок изображения.");
            int header = BitConverter.ToInt32(dib, 0);
            if (header < 40 || header > dib.Length) throw new InvalidDataException("Неизвестный заголовок DIB.");
            int width = BitConverter.ToInt32(dib, 4), rawHeight = BitConverter.ToInt32(dib, 8);
            int height = checked(Math.Abs(rawHeight));
            int bits = BitConverter.ToUInt16(dib, 14);
            uint compression = BitConverter.ToUInt32(dib, 16);
            uint colors = BitConverter.ToUInt32(dib, 32);
            if (width <= 0 || height <= 0 || (long)width * height > 32000000) throw new InvalidDataException("Недопустимый размер DIB.");
            int offset = header;
            if (header == 40 && compression == 3) offset += 12;
            if (header == 40 && compression == 6) offset += 16;
            if (bits <= 8) offset = checked(offset + (int)(colors == 0 ? 1u << bits : colors) * 4);
            else offset = checked(offset + (int)colors * 4);
            // Decode explicit BGRA masks ourselves: many BMP decoders discard alpha.
            if (bits == 32 && header >= 108 && (compression == 3 || compression == 6)
                && BitConverter.ToUInt32(dib, 40) == 0x00ff0000 && BitConverter.ToUInt32(dib, 44) == 0x0000ff00
                && BitConverter.ToUInt32(dib, 48) == 0x000000ff && BitConverter.ToUInt32(dib, 52) == 0xff000000)
            {
                int stride = checked(width * 4), size = checked(stride * height);
                if ((long)offset + size > dib.Length) throw new InvalidDataException("Неполное изображение DIB.");
                byte[] pixels = new byte[size];
                for (int y = 0; y < height; y++)
                    Buffer.BlockCopy(dib, offset + (rawHeight < 0 ? y : height - y - 1) * stride, pixels, y * stride, stride);
                BitmapSource source = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, stride);
                source.Freeze();
                return source;
            }
            byte[] bmp = new byte[checked(dib.Length + 14)];
            bmp[0] = 66; bmp[1] = 77;
            Buffer.BlockCopy(BitConverter.GetBytes(bmp.Length), 0, bmp, 2, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(checked(offset + 14)), 0, bmp, 10, 4);
            Buffer.BlockCopy(dib, 0, bmp, 14, dib.Length);
            return Decode(bmp);
        }

        internal static byte[] Png(BitmapSource source)
        {
            PngBitmapEncoder encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(source));
            using (MemoryStream stream = new MemoryStream()) { encoder.Save(stream); return stream.ToArray(); }
        }

        internal static byte[] DibV5(BitmapSource original)
        {
            BitmapSource source = original.Format == PixelFormats.Bgra32 ? original : new FormatConvertedBitmap(original, PixelFormats.Bgra32, null, 0);
            Validate(source);
            int stride = checked(source.PixelWidth * 4), size = checked(stride * source.PixelHeight);
            byte[] dib = new byte[checked(124 + size)];
            using (MemoryStream memory = new MemoryStream(dib))
            using (BinaryWriter writer = new BinaryWriter(memory))
            {
                writer.Write(124); writer.Write(source.PixelWidth); writer.Write(-source.PixelHeight);
                writer.Write((ushort)1); writer.Write((ushort)32); writer.Write(3); writer.Write(size);
                writer.Write(3780); writer.Write(3780); writer.Write(0); writer.Write(0);
                writer.Write(0x00ff0000u); writer.Write(0x0000ff00u); writer.Write(0x000000ffu); writer.Write(0xff000000u);
                writer.Write(0x73524742u); // LCS_sRGB
                memory.Position = 108; writer.Write(4); // LCS_GM_IMAGES
            }
            source.CopyPixels(dib, stride, 124);
            return dib;
        }

        internal static byte[] ClassicDib(BitmapSource source)
        {
            // An explicit 24-bit CF_DIB serves editors that reject DIBV5 or its
            // alpha bitfields. PNG and DIBV5 remain the transparent representations.
            BitmapSource converted = new FormatConvertedBitmap(source, PixelFormats.Bgr24, null, 0);
            int stride = checked(((source.PixelWidth * 3 + 3) / 4) * 4);
            byte[] pixels = new byte[checked(stride * source.PixelHeight)];
            converted.CopyPixels(pixels, stride, 0);
            byte[] dib = new byte[checked(40 + pixels.Length)];
            using (MemoryStream stream = new MemoryStream(dib))
            using (BinaryWriter writer = new BinaryWriter(stream))
            {
                writer.Write(40); writer.Write(source.PixelWidth); writer.Write(source.PixelHeight);
                writer.Write((ushort)1); writer.Write((ushort)24); writer.Write(0); writer.Write(pixels.Length);
                writer.Write(3780); writer.Write(3780); writer.Write(0); writer.Write(0);
            }
            for (int y = 0; y < source.PixelHeight; y++)
                Buffer.BlockCopy(pixels, y * stride, dib, 40 + (source.PixelHeight - y - 1) * stride, stride);
            return dib;
        }

        internal static IntPtr BitmapHandle(byte[] png)
        {
            using (MemoryStream stream = new MemoryStream(png))
            using (System.Drawing.Bitmap bitmap = new System.Drawing.Bitmap(stream))
                return bitmap.GetHbitmap(System.Drawing.Color.White);
        }
    }
}
