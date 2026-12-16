using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace SmartPocket
{
    internal sealed class PocketEntry
    {
        internal string Key, Text, DraftText, FilePath;
        internal byte[] Png, DraftPng;
        internal DateTime Time = DateTime.Now;
        internal bool IsImage { get { return Png != null; } }
        internal string Caption { get { return (IsImage ? "Картинка" : "Текст") + " · " + Time.ToString("HH:mm:ss"); } }
    }

    // This history only reads the clipboard. Switching tabs never publishes data.
    // All access happens on the UI STA; decoding happens after CloseClipboard.
    internal sealed class PocketHistory
    {
        internal const int WorkingLimit = 5, ArchiveLimit = 30, TotalLimit = WorkingLimit + ArchiveLimit;
        internal static readonly uint EditorMarker = Native.RegisterClipboardFormat("SmartPocket.Express.Saved.v1");
        internal readonly byte[] SessionToken = Guid.NewGuid().ToByteArray();
        internal readonly List<PocketEntry> Items = new List<PocketEntry>();
        private readonly List<PocketEntry> working = new List<PocketEntry>();
        private readonly HashSet<string> pendingDeletes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private uint examined = UInt32.MaxValue, retrySequence;
        private int retries;
        internal string LastError;
        internal event EventHandler Changed;
        internal event EventHandler Captured;
        private string directory;
        private int capacity = TotalLimit;
        private DateTime nextCleanup;

        internal IReadOnlyList<PocketEntry> Working { get { return working; } }
        internal IEnumerable<PocketEntry> Archived { get { return Items.Where(entry => !working.Contains(entry)); } }
        internal bool ArchiveCleanupPending { get { return pendingDeletes.Count != 0; } }

        internal void Configure(Settings settings)
        {
            string next = settings.HistoryFolder;
            Directory.CreateDirectory(next);
            if (!String.Equals(directory, next, StringComparison.OrdinalIgnoreCase))
            {
                // Export the current session; leave the previous folder intact.
                foreach (PocketEntry entry in Items) entry.FilePath = null;
                directory = next;
            }
            capacity = Math.Max(1, Math.Min(TotalLimit, settings.HistoryCapacity));
            foreach (PocketEntry entry in Items) Persist(entry);
            {
                var files = new List<string>(Directory.GetFiles(directory, "Pocket_*"));
                files.Sort(StringComparer.Ordinal);
                foreach (string file in files)
                {
                    if (!System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(file), @"^Pocket_[0-9]{17}_[a-f0-9]{32}\.(txt|png)$")) continue;
                    if (pendingDeletes.Contains(file)) continue;
                    if (Items.Exists(e => String.Equals(e.FilePath, file, StringComparison.OrdinalIgnoreCase))) continue;
                    try
                    {
                        byte[] png = Path.GetExtension(file) == ".png" ? File.ReadAllBytes(file) : null;
                        string text = png == null ? File.ReadAllText(file, Encoding.UTF8) : null;
                        Items.Add(new PocketEntry { Key = ContentKey(text, png), Text = text, Png = png, FilePath = file, Time = File.GetLastWriteTime(file) });
                    }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
            Items.Sort((a, b) => a.Time.CompareTo(b.Time));
            if (working.Count == 0)
                working.AddRange(Items.Skip(Math.Max(0, Items.Count - Math.Min(WorkingLimit, capacity))));
            TrimWorking();
            CleanupArchive(DateTime.Now);
            NotifyChanged();
        }
        private static string ContentKey(string text, byte[] png)
        {
            using (SHA256 hash = SHA256.Create()) return (png == null ? "T" : "I") + Convert.ToBase64String(hash.ComputeHash(png ?? Encoding.UTF8.GetBytes(text ?? "")));
        }
        private void Persist(PocketEntry entry)
        {
            if (directory == null || entry.FilePath != null) return;
            string path = Path.Combine(directory, "Pocket_" + entry.Time.ToString("yyyyMMddHHmmssfff") + "_" + Guid.NewGuid().ToString("N") + (entry.IsImage ? ".png" : ".txt"));
            if (entry.IsImage) File.WriteAllBytes(path, entry.Png);
            else File.WriteAllText(path, entry.Text ?? "", new UTF8Encoding(true));
            entry.FilePath = path;
            File.SetLastWriteTime(path, entry.Time);
        }

        private void TrimWorking()
        {
            int limit = Math.Min(WorkingLimit, capacity);
            if (working.Count > limit) working.RemoveRange(0, working.Count - limit);
        }

        private bool CleanupArchive(DateTime now)
        {
            nextCleanup = now.AddMinutes(1);
            int remaining = Math.Min(ArchiveLimit, capacity - working.Count);
            bool removed = false;
            for (int i = Items.Count - 1; i >= 0; i--)
            {
                var entry = Items[i];
                if (working.Contains(entry)) continue;
                if (!ArchiveExpired(entry, now) && remaining > 0)
                {
                    remaining--;
                    continue;
                }
                Items.RemoveAt(i);
                removed = true;
                if (entry.FilePath != null) pendingDeletes.Add(entry.FilePath);
            }
            foreach (string path in pendingDeletes.ToArray())
            {
                try { File.Delete(path); pendingDeletes.Remove(path); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            return removed;
        }

        private static bool ArchiveExpired(PocketEntry entry, DateTime now)
        {
            return entry.Time <= now && entry.Time.AddMonths(1) <= now;
        }

        private void Activate(PocketEntry entry)
        {
            working.Remove(entry);
            working.Add(entry);
            TrimWorking();
            CleanupArchive(DateTime.Now);
            NotifyChanged();
        }

        internal bool Restore(PocketEntry entry)
        {
            if (!Items.Contains(entry)) return false;
            var now = DateTime.Now;
            if (!working.Contains(entry) && ArchiveExpired(entry, now))
            {
                if (CleanupArchive(now)) NotifyChanged();
                return false;
            }
            Activate(entry);
            return true;
        }

        private void NotifyChanged()
        {
            var handler = Changed;
            if (handler != null) handler(this, EventArgs.Empty);
        }

        internal bool Poll(IntPtr owner)
        {
            var now = DateTime.Now;
            if (now >= nextCleanup && CleanupArchive(now)) NotifyChanged();
            uint sequence = Native.GetClipboardSequenceNumber();
            if (sequence == examined) return true;
            if (sequence != retrySequence) { retrySequence = sequence; retries = 0; }
            if (!TryCapture(owner))
            {
                if (++retries >= 40) { examined = sequence; LastError = "Буфер пока занят. Повторите вызов редактора для новой попытки."; }
                return false;
            }
            return true;
        }
        internal void Retry() { examined = UInt32.MaxValue; retries = 0; }
        internal bool TryCapture(IntPtr owner)
        {
            if (!Native.OpenClipboard(owner)) { LastError = "Получаем новое копирование…"; return false; }
            byte[] png = null, dib = null, dib5 = null;
            string text = null, file = null;
            uint sequence;
            try
            {
                if (Native.IsClipboardFormatAvailable(EditorMarker))
                {
                    byte[] marker = Read(EditorMarker);
                    if (marker != null && Convert.ToBase64String(marker) == Convert.ToBase64String(SessionToken)) { examined = Native.GetClipboardSequenceNumber(); LastError = null; return true; }
                }
                // Read only editable formats. Owner-private/OLE bookkeeping is irrelevant.
                if (Native.IsClipboardFormatAvailable(Native.Png)) png = Read(Native.Png);
                if (png == null)
                {
                    if (Native.IsClipboardFormatAvailable(Native.DibV5)) dib5 = Read(Native.DibV5);
                    if (dib5 == null && Native.IsClipboardFormatAvailable(Native.Dib)) dib = Read(Native.Dib);
                }
                if (png == null && dib5 == null && dib == null && Native.IsClipboardFormatAvailable(Native.FileDrop))
                {
                    using (ClipboardSnapshot drop = new ClipboardSnapshot())
                    {
                        byte[] bytes = Read(Native.FileDrop);
                        if (bytes != null) { drop.Add(Native.FileDrop, bytes); string[] paths = drop.Files(); if (paths.Length == 1 && Images.SupportedFile(paths[0])) file = paths[0]; }
                    }
                }
                if (Native.IsClipboardFormatAvailable(13)) { byte[] bytes = Read(13); if (bytes != null) { text = Encoding.Unicode.GetString(bytes); int zero = text.IndexOf('\0'); if (zero >= 0) text = text.Substring(0, zero); } }
                sequence = Native.GetClipboardSequenceNumber();
            }
            catch (Exception ex) { LastError = "Не удалось прочитать буфер: " + ex.Message; return false; }
            finally { Native.CloseClipboard(); }
            try
            {
                if (png != null) png = Images.Png(Images.Decode(png));
                else if (dib5 != null || dib != null)
                    using (ClipboardSnapshot image = new ClipboardSnapshot()) { image.Add(dib5 != null ? Native.DibV5 : Native.Dib, dib5 ?? dib); png = Images.Png(Images.FromClipboard(image)); }
                else if (file != null) png = Images.Png(Images.FromFile(file));
                if (Native.GetClipboardSequenceNumber() != sequence) return false;
                examined = sequence; LastError = null;
                if (png != null) Add(null, png); else if (text != null) Add(text, null);
                return true;
            }
            catch (Exception ex) { examined = sequence; LastError = "Копирование пропущено: " + ex.Message; return true; }
        }
        private static byte[] Read(uint format)
        {
            IntPtr data = Native.GetClipboardData(format);
            return data == IntPtr.Zero ? null : Native.ReadBytes(data);
        }
        internal void Add(string text, byte[] png)
        {
            string key = ContentKey(text, png);
            PocketEntry existing = Items.Find(e => e.Key == key);
            if (existing != null && Items[Items.Count - 1] == existing)
            {
                if (!working.Contains(existing)) Activate(existing);
                return;
            }
            if (existing != null) Items.Remove(existing);
            Items.Add(existing ?? new PocketEntry { Key = key, Text = text, Png = png });
            PocketEntry added = Items[Items.Count - 1];
            added.Time = DateTime.Now;
            try
            {
                if (added.FilePath == null) Persist(added);
                else File.SetLastWriteTime(added.FilePath, added.Time);
            }
            finally { Activate(added); }
            var handler = Captured;
            if (handler != null) handler(this, EventArgs.Empty);
        }
    }
}
