using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

namespace SmartPocket
{
    internal static class ImageCache
    {
        internal const int Capacity = 15;

        internal static string Store(byte[] bytes, string displayName)
        {
            return Store(Settings.Cache, bytes, displayName);
        }

        internal static string Store(string directory, byte[] bytes, string displayName)
        {
            Directory.CreateDirectory(directory);
            string hash;
            using (SHA256 algorithm = SHA256.Create())
                hash = BitConverter.ToString(algorithm.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
            string extension = Path.GetExtension(displayName).ToLowerInvariant();
            if (!Images.SupportedFile("image" + extension)) extension = ".png";
            string path = Path.Combine(directory, "SmartPocket_" + hash + extension);
            // Reuse a legacy path too: the current clipboard may still reference
            // it, so migration cannot safely rename that file on startup.
            if (!File.Exists(path))
            {
                foreach (FileInfo legacy in ManagedFiles(directory).Where(f => f.Name.Contains("_sp_") &&
                    f.Length == bytes.LongLength && String.Equals(f.Extension, extension, StringComparison.OrdinalIgnoreCase)))
                {
                    try
                    {
                        string legacyHash;
                        using (SHA256 algorithm = SHA256.Create())
                        using (FileStream stream = legacy.OpenRead())
                            legacyHash = BitConverter.ToString(algorithm.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
                        if (legacyHash == hash) { path = legacy.FullName; break; }
                    }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
            if (!File.Exists(path))
            {
                // Failed writes must not leave a truncated content-addressed file.
                try { File.WriteAllBytes(path, bytes); }
                catch { try { File.Delete(path); } catch { } throw; }
            }
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow);
            return path;
        }

        private static FileInfo[] ManagedFiles(string directory)
        {
            return new DirectoryInfo(directory).GetFiles()
                .Where(f => Images.SupportedFile(f.Name) &&
                    (f.Name.StartsWith("SmartPocket_", StringComparison.Ordinal) || f.Name.Contains("_sp_")))
                .OrderByDescending(f => f.LastWriteTimeUtc).ThenByDescending(f => f.Name, StringComparer.Ordinal).ToArray();
        }

        // One-time migration for copies created by older versions. Keep any path
        // still referenced by the current clipboard, even if it is a duplicate.
        internal static void RemoveDuplicates(string directory, params string[] protectedFiles)
        {
            try
            {
                if (!Directory.Exists(directory)) return;
                HashSet<string> keep = new HashSet<string>(protectedFiles, StringComparer.OrdinalIgnoreCase);
                foreach (var group in ManagedFiles(directory).GroupBy(f => f.Length).Where(g => g.Count() > 1))
                {
                    HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
                    foreach (FileInfo file in group.OrderByDescending(f => keep.Contains(f.FullName)))
                    {
                        try
                        {
                            string hash;
                            using (SHA256 algorithm = SHA256.Create())
                            using (FileStream stream = file.OpenRead())
                                hash = BitConverter.ToString(algorithm.ComputeHash(stream));
                            if (!seen.Add(hash) && !keep.Contains(file.FullName)) file.Delete();
                        }
                        catch (IOException) { }
                        catch (UnauthorizedAccessException) { }
                    }
                }
            }
            catch { /* Migration is best effort. */ }
        }

        internal static void Trim(string directory, params string[] protectedFiles)
        {
            try
            {
                if (!Directory.Exists(directory)) return;
                FileInfo[] files = ManagedFiles(directory);
                HashSet<string> keep = new HashSet<string>(protectedFiles.Where(p => p != null), StringComparer.OrdinalIgnoreCase);
                int retained = files.Count(f => keep.Contains(f.FullName));
                foreach (FileInfo file in files)
                {
                    if (keep.Contains(file.FullName)) continue;
                    if (retained < Capacity) { retained++; continue; }
                    try { file.Delete(); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
            catch { /* Cleanup must never prevent copying or pasting. */ }
        }
    }
}
