using System;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace Vors
{
    internal sealed class WebcamPreferences
    {
        public bool AutoStart { get; set; }
        public string Camera { get; set; }
        public string Microphone { get; set; }

        public static string FilePath
        {
            get
            {
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Vors", "webcam.json");
            }
        }

        public bool CanAutoStart(WebcamDevice camera, WebcamDevice microphone)
        {
            return AutoStart && camera != null && camera.Address == Camera &&
                microphone != null && microphone.Address == Microphone;
        }

        public static WebcamPreferences Load(string path)
        {
            try
            {
                return new JavaScriptSerializer().Deserialize<WebcamPreferences>(File.ReadAllText(path, Encoding.UTF8))
                    ?? new WebcamPreferences();
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            return new WebcamPreferences();
        }

        public void Save(string path)
        {
            string directory = Path.GetDirectoryName(path);
            Directory.CreateDirectory(directory);
            string temporary = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                File.WriteAllText(temporary, new JavaScriptSerializer().Serialize(this), new UTF8Encoding(false));
                if (File.Exists(path)) File.Replace(temporary, path, null);
                else File.Move(temporary, path);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
    }
}
