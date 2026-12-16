using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace SmartPocket
{
    internal static class Native
    {
        internal const uint Bitmap = 2, Dib = 8, FileDrop = 15, DibV5 = 17;
        internal static readonly uint Png = RegisterClipboardFormat("PNG");
        internal static readonly uint DropEffect = RegisterClipboardFormat("Preferred DropEffect");
        internal static readonly uint Marker = RegisterClipboardFormat("SmartPocket.Processed.v1");
        [DllImport("user32.dll", SetLastError = true)] internal static extern bool OpenClipboard(IntPtr owner);
        [DllImport("user32.dll")] internal static extern bool CloseClipboard();
        [DllImport("user32.dll", SetLastError = true)] internal static extern bool EmptyClipboard();
        [DllImport("user32.dll", SetLastError = true)] internal static extern IntPtr GetClipboardData(uint format);
        [DllImport("user32.dll", SetLastError = true)] internal static extern IntPtr SetClipboardData(uint format, IntPtr data);
        [DllImport("user32.dll")] internal static extern uint EnumClipboardFormats(uint format);
        [DllImport("user32.dll")] internal static extern uint GetClipboardSequenceNumber();
        [DllImport("user32.dll")] internal static extern bool IsClipboardFormatAvailable(uint format);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] internal static extern uint RegisterClipboardFormat(string name);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] internal static extern int GetClipboardFormatName(uint format, StringBuilder name, int capacity);
        [DllImport("user32.dll", SetLastError = true)] internal static extern bool AddClipboardFormatListener(IntPtr owner);
        [DllImport("user32.dll")] internal static extern bool RemoveClipboardFormatListener(IntPtr owner);
        [DllImport("kernel32.dll", SetLastError = true)] internal static extern IntPtr GlobalAlloc(uint flags, UIntPtr size);
        [DllImport("kernel32.dll")] internal static extern IntPtr GlobalLock(IntPtr memory);
        [DllImport("kernel32.dll")] internal static extern bool GlobalUnlock(IntPtr memory);
        [DllImport("kernel32.dll")] internal static extern UIntPtr GlobalSize(IntPtr memory);
        [DllImport("kernel32.dll")] internal static extern IntPtr GlobalFree(IntPtr memory);
        [DllImport("ole32.dll")] internal static extern IntPtr OleDuplicateData(IntPtr source, ushort format, uint flags);
        [DllImport("ole32.dll")] internal static extern int OleInitialize(IntPtr reserved);
        [DllImport("ole32.dll")] internal static extern void OleUninitialize();
        [DllImport("ole32.dll")] internal static extern int OleSetClipboard(System.Runtime.InteropServices.ComTypes.IDataObject data);
        [DllImport("ole32.dll")] internal static extern int OleGetClipboard(out System.Runtime.InteropServices.ComTypes.IDataObject data);
        [DllImport("ole32.dll")] internal static extern int OleIsCurrentClipboard(System.Runtime.InteropServices.ComTypes.IDataObject data);
        [DllImport("ole32.dll")] internal static extern int OleFlushClipboard();
        [DllImport("ole32.dll")] internal static extern void ReleaseStgMedium(ref System.Runtime.InteropServices.ComTypes.STGMEDIUM medium);
        [DllImport("user32.dll")] internal static extern IntPtr CopyImage(IntPtr image, uint type, int width, int height, uint flags);
        [DllImport("gdi32.dll")] internal static extern bool DeleteObject(IntPtr handle);
        [DllImport("gdi32.dll")] internal static extern bool DeleteEnhMetaFile(IntPtr handle);
        [DllImport("gdi32.dll")] internal static extern bool DeleteMetaFile(IntPtr handle);
        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] internal static extern IntPtr CopyEnhMetaFile(IntPtr handle, string file);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] internal static extern uint DragQueryFile(IntPtr drop, uint index, StringBuilder file, uint size);
        [DllImport("user32.dll")] internal static extern bool DestroyIcon(IntPtr icon);
        [DllImport("user32.dll")] internal static extern bool SetProcessDPIAware();

        internal static byte[] ReadBytes(IntPtr handle)
        {
            ulong size = GlobalSize(handle).ToUInt64();
            if (size == 0 || size > 256L * 1024 * 1024) throw new InvalidOperationException("Недоступный или слишком большой формат буфера.");
            IntPtr pointer = GlobalLock(handle);
            if (pointer == IntPtr.Zero) throw new Win32Exception();
            try { byte[] bytes = new byte[(int)size]; Marshal.Copy(pointer, bytes, 0, bytes.Length); return bytes; }
            finally { GlobalUnlock(handle); }
        }

        internal static IntPtr Allocate(byte[] bytes)
        {
            IntPtr handle = GlobalAlloc(0x42, (UIntPtr)bytes.Length);
            if (handle == IntPtr.Zero) throw new OutOfMemoryException();
            IntPtr pointer = GlobalLock(handle);
            if (pointer == IntPtr.Zero) { GlobalFree(handle); throw new Win32Exception(); }
            try { Marshal.Copy(bytes, 0, pointer, bytes.Length); }
            finally { GlobalUnlock(handle); }
            return handle;
        }

        internal static string FormatName(uint format)
        {
            StringBuilder value = new StringBuilder(256);
            GetClipboardFormatName(format, value, value.Capacity);
            return value.ToString();
        }
    }

    // All original native formats are copied before taking ownership. Unsupported
    // owner-specific formats abort the operation instead of damaging the clipboard.
    internal sealed class ClipboardSnapshot : IDisposable
    {
        internal sealed class Entry : IDisposable
        {
            internal uint Format;
            internal IntPtr Handle;
            public void Dispose()
            {
                if (Handle == IntPtr.Zero) return;
                if (Format == 2 || Format == 9 || Format == 0x82) Native.DeleteObject(Handle);
                else if (Format == 14 || Format == 0x8e) Native.DeleteEnhMetaFile(Handle);
                else
                {
                    if (Format == 3 || Format == 0x83)
                    {
                        IntPtr p = Native.GlobalLock(Handle);
                        if (p != IntPtr.Zero) { Native.DeleteMetaFile(Marshal.ReadIntPtr(p, IntPtr.Size == 8 ? 16 : 12)); Native.GlobalUnlock(Handle); }
                    }
                    Native.GlobalFree(Handle);
                }
                Handle = IntPtr.Zero;
            }
        }

        internal readonly List<Entry> Entries = new List<Entry>();
        internal uint Sequence;
        internal bool Has(uint format) { return Entries.Exists(e => e.Format == format); }
        internal byte[] Bytes(uint format)
        {
            Entry e = Entries.Find(x => x.Format == format);
            return e == null ? null : Native.ReadBytes(e.Handle);
        }

        // Caller holds OpenClipboard. Rendering delayed formats can change sequence.
        internal static ClipboardSnapshot Capture(bool plainFileSource = false)
        {
            ClipboardSnapshot result = new ClipboardSnapshot();
            try
            {
                uint format = 0;
                long total = 0;
                bool copiedDib = false;
                while ((format = Native.EnumClipboardFormats(format)) != 0)
                {
                    // OLE bookkeeping belongs to the previous clipboard owner, not
                    // to its contents. Replaying its marshalled pointers corrupts OLE.
                    string name = Native.FormatName(format);
                    if (name == "Ole Private Data" || name == "DataObject") continue;
                    // Explorer's FileContents is an indexed IStream, not a native
                    // clipboard HGLOBAL. Real files are represented by CF_HDROP.
                    if (name == "FileContents" && Native.IsClipboardFormatAvailable(Native.FileDrop)) continue;
                    if (plainFileSource && format != Native.FileDrop && format != Native.DropEffect
                        && format != Native.Png && format != Native.Marker && format > 17) continue;
                    // Windows enumerates synthesized DIB/bitmap formats as well.
                    // Keep one native DIB; Windows can synthesize the others on paste.
                    if (format == Native.Bitmap && (Native.IsClipboardFormatAvailable(Native.Dib) || Native.IsClipboardFormatAvailable(Native.DibV5))) continue;
                    if (format == Native.Dib || format == Native.DibV5) { if (copiedDib) continue; copiedDib = true; }
                    if (result.Entries.Count >= 128 || format == 0x80 || (format >= 0x200 && format <= 0x3ff))
                        throw new InvalidOperationException("Буфер содержит формат, привязанный к исходной программе.");
                    IntPtr source = Native.GetClipboardData(format);
                    if (source == IntPtr.Zero) throw new InvalidOperationException("Исходная программа не предоставила формат буфера: " + (name.Length == 0 ? format.ToString() : name));
                    // CF_ENHMETAFILE needs a real GDI copy, not a byte copy.
                    IntPtr copy = (format == 14 || format == 0x8e) ? Native.CopyEnhMetaFile(source, null)
                        : Native.OleDuplicateData(source, (ushort)(format == 0x82 ? 2 : format == 0x83 ? 3 : format), 2);
                    if (copy == IntPtr.Zero) throw new InvalidOperationException("Невозможно сохранить исходный формат: " + Native.FormatName(format));
                    result.Entries.Add(new Entry { Format = format, Handle = copy });
                    total += (long)Native.GlobalSize(copy).ToUInt64();
                    if (total > 256L * 1024 * 1024) throw new InvalidOperationException("Изображение в буфере слишком большое (более 256 МБ).");
                }
                result.Sequence = Native.GetClipboardSequenceNumber();
                return result;
            }
            catch { result.Dispose(); throw; }
        }

        internal void Add(uint format, byte[] bytes)
        {
            if (Has(format)) return;
            Entries.Add(new Entry { Format = format, Handle = Native.Allocate(bytes) });
        }

        internal void Remove(uint format)
        {
            Entry entry = Entries.Find(e => e.Format == format);
            if (entry != null) { Entries.Remove(entry); entry.Dispose(); }
        }

        internal string[] Files()
        {
            Entry e = Entries.Find(x => x.Format == Native.FileDrop);
            if (e == null) return new string[0];
            uint count = Native.DragQueryFile(e.Handle, UInt32.MaxValue, null, 0);
            if (count > 10000) throw new InvalidOperationException("Слишком много файлов в буфере.");
            string[] files = new string[count];
            for (uint i = 0; i < count; i++)
            {
                uint length = Native.DragQueryFile(e.Handle, i, null, 0);
                StringBuilder path = new StringBuilder((int)length + 1);
                Native.DragQueryFile(e.Handle, i, path, length + 1);
                files[i] = path.ToString();
            }
            return files;
        }

        internal static byte[] FileDropBytes(string path)
        {
            byte[] name = Encoding.Unicode.GetBytes(path + "\0\0");
            byte[] bytes = new byte[20 + name.Length];
            Buffer.BlockCopy(BitConverter.GetBytes(20), 0, bytes, 0, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(1), 0, bytes, 16, 4);
            Buffer.BlockCopy(name, 0, bytes, 20, name.Length);
            return bytes;
        }

        // Caller holds OpenClipboard and has checked Sequence. Windows takes ownership
        // only after a successful SetClipboardData; other handles remain ours.
        internal void Publish()
        {
            if (!Native.EmptyClipboard()) throw new Win32Exception();
            foreach (Entry entry in Entries)
            {
                if (Native.SetClipboardData(entry.Format, entry.Handle) == IntPtr.Zero) throw new Win32Exception();
                entry.Handle = IntPtr.Zero;
            }
        }

        public void Dispose() { foreach (Entry e in Entries) e.Dispose(); }
    }
}
