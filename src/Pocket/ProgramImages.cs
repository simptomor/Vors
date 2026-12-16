using System;
using System.IO;
using System.Linq;

namespace SmartPocket
{
    internal static class ProgramImages
    {
        internal static string Root
        {
            get
            {
                DirectoryInfo directory = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
                while (directory != null)
                {
                    if (directory.Name == "Мои программы") return directory.FullName;
                    directory = directory.Parent;
                }
                throw new DirectoryNotFoundException("Папка «Мои программы» не найдена рядом с приложением.");
            }
        }

        internal static string[] List(string root)
        {
            return Directory.GetDirectories(root).Where(p => !Path.GetFileName(p).StartsWith(".") &&
                (File.GetAttributes(p) & FileAttributes.ReparsePoint) == 0).OrderBy(p => p, StringComparer.CurrentCultureIgnoreCase).ToArray();
        }

        internal static string Store(string root, string destination, byte[] png)
        {
            string target = Path.GetFullPath(destination);
            if (!List(root).Any(p => String.Equals(Path.GetFullPath(p), target, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException("Выберите существующую папку программы в «Мои программы».");
            string path = Path.Combine(target, "Карман_" + DateTime.UtcNow.ToString("yyyyMMdd_HHmmss_fffffff") + "_" + Guid.NewGuid().ToString("N") + ".png");
            using (FileStream stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write)) stream.Write(png, 0, png.Length);
            // Only files with our exact naming convention belong to the rotation.
            var files = new DirectoryInfo(target).GetFiles("Карман_*.png")
                .Where(f => System.Text.RegularExpressions.Regex.IsMatch(f.Name, @"^Карман_\d{8}_\d{6}_\d{7}_[a-f0-9]{32}\.png$") &&
                    (f.Attributes & FileAttributes.ReparsePoint) == 0)
                .OrderByDescending(f => f.Name, StringComparer.Ordinal).ToArray();
            foreach (FileInfo old in files.Skip(5)) old.Delete();
            return path;
        }
    }
}
