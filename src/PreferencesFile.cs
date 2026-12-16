using System;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace Vors
{
    internal static class PreferencesFile
    {
        public static T Read<T>(string path) where T : class, new()
        {
            try
            {
                return new JavaScriptSerializer().Deserialize<T>(File.ReadAllText(path, Encoding.UTF8)) ?? new T();
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            return new T();
        }

        public static void Write<T>(string path, T preferences)
        {
            string directory = Path.GetDirectoryName(path);
            Directory.CreateDirectory(directory);
            string temporary = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                File.WriteAllText(temporary, new JavaScriptSerializer().Serialize(preferences), new UTF8Encoding(false));
                if (File.Exists(path)) File.Replace(temporary, path, null);
                else File.Move(temporary, path);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
    }
}
