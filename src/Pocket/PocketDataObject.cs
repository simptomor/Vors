using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace SmartPocket
{
    internal sealed class ClipboardFile
    {
        internal readonly string Source;
        internal ClipboardFile(string source) { Source = source; }
    }

    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    public sealed class PocketDataObject : System.Runtime.InteropServices.ComTypes.IDataObject
    {
        private readonly ClipboardSnapshot snapshot;
        private readonly ClipboardFile file;
        private readonly List<uint> formats = new List<uint>();
        private readonly object gate = new object();
        internal string SourceFile { get { return file == null ? null : file.Source; } }

        internal PocketDataObject(ClipboardSnapshot snapshot, ClipboardFile file)
        {
            this.snapshot = snapshot; this.file = file;
            // Editors that enumerate until their first supported format must see
            // raster data before Shell file-list representations.
            foreach (uint format in new uint[] { Native.Png, Native.DibV5, Native.Dib, Native.Bitmap })
                if (snapshot.Has(format)) formats.Add(format);
            foreach (ClipboardSnapshot.Entry entry in snapshot.Entries)
                if (entry.Format != Native.FileDrop && !formats.Contains(entry.Format)) formats.Add(entry.Format);
            if (file != null) formats.Add(Native.FileDrop);
        }

        ~PocketDataObject() { snapshot.Dispose(); }

        private FORMATETC Format(uint format)
        {
            return new FORMATETC { cfFormat = unchecked((short)format), dwAspect = DVASPECT.DVASPECT_CONTENT, lindex = -1,
                tymed = format == Native.Bitmap || format == 9 ? TYMED.TYMED_GDI : format == 14 ? TYMED.TYMED_ENHMF : TYMED.TYMED_HGLOBAL };
        }

        public int QueryGetData(ref FORMATETC format)
        {
            uint id = unchecked((ushort)format.cfFormat);
            if (!formats.Contains(id)) return unchecked((int)0x80040064); // DV_E_FORMATETC
            if (format.dwAspect != DVASPECT.DVASPECT_CONTENT) return unchecked((int)0x8004006b);
            if ((format.tymed & Format(id).tymed) == 0) return unchecked((int)0x80040069);
            return 0;
        }

        public void GetData(ref FORMATETC format, out STGMEDIUM medium)
        {
            medium = new STGMEDIUM();
            int status = QueryGetData(ref format);
            if (status != 0) Marshal.ThrowExceptionForHR(status);
            uint id = unchecked((ushort)format.cfFormat);
            IntPtr handle;
            lock (gate)
            {
                if (id == Native.FileDrop && file != null)
                    // Shell and clipboard observers can read this many times.
                    // Reading clipboard data must have no filesystem side effects.
                    handle = Native.Allocate(ClipboardSnapshot.FileDropBytes(file.Source));
                else
                {
                    ClipboardSnapshot.Entry entry = snapshot.Entries.Find(e => e.Format == id);
                    if (id == Native.Bitmap) handle = Native.CopyImage(entry.Handle, 0, 0, 0, 0x2000);
                    else if (id == 14) handle = Native.CopyEnhMetaFile(entry.Handle, null);
                    else handle = Native.OleDuplicateData(entry.Handle, (ushort)id, 2);
                }
            }
            if (handle == IntPtr.Zero) throw new OutOfMemoryException("Не удалось подготовить данные для вставки.");
            medium = new STGMEDIUM { tymed = Format(id).tymed, unionmember = handle, pUnkForRelease = null };
        }

        public void GetDataHere(ref FORMATETC format, ref STGMEDIUM medium) { Marshal.ThrowExceptionForHR(unchecked((int)0x80040069)); }
        public int GetCanonicalFormatEtc(ref FORMATETC input, out FORMATETC output) { output = input; output.ptd = IntPtr.Zero; return 0x40130; }
        public IEnumFORMATETC EnumFormatEtc(DATADIR direction)
        {
            if (direction != DATADIR.DATADIR_GET) { Marshal.ThrowExceptionForHR(unchecked((int)0x80004001)); return null; }
            List<FORMATETC> values = new List<FORMATETC>();
            foreach (uint id in formats) values.Add(Format(id));
            return new FormatEnumerator(values.ToArray(), 0);
        }
        public void SetData(ref FORMATETC format, ref STGMEDIUM medium, bool release)
        {
            // Shell reports performed copy effects here. There is no move support
            // and no reason to replace the image or file payload with this feedback.
            if (release) Native.ReleaseStgMedium(ref medium);
        }
        public int DAdvise(ref FORMATETC format, ADVF flags, IAdviseSink sink, out int connection) { connection = 0; return unchecked((int)0x80040003); }
        public void DUnadvise(int connection) { Marshal.ThrowExceptionForHR(unchecked((int)0x80040004)); }
        public int EnumDAdvise(out IEnumSTATDATA enumerator) { enumerator = null; return unchecked((int)0x80040003); }
    }

    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    internal sealed class FormatEnumerator : IEnumFORMATETC
    {
        private readonly FORMATETC[] formats;
        private int index;
        internal FormatEnumerator(FORMATETC[] formats, int index) { this.formats = formats; this.index = index; }
        public int Next(int count, FORMATETC[] values, int[] fetched)
        {
            int copied = 0;
            while (copied < count && index < formats.Length) values[copied++] = formats[index++];
            if (fetched != null && fetched.Length > 0) fetched[0] = copied;
            return copied == count ? 0 : 1;
        }
        public int Skip(int count) { int old = index; index = Math.Min(formats.Length, index + count); return index - old == count ? 0 : 1; }
        public int Reset() { index = 0; return 0; }
        public void Clone(out IEnumFORMATETC enumerator) { enumerator = new FormatEnumerator(formats, index); }
    }
}
