using System;
using System.IO;
using System.Xml.Serialization;

namespace SmartPocket
{
    public sealed class Settings
    {
        public bool Enabled = true;
        public bool ExpressHotkey = true;
        public int ExpressShortcut = (int)(System.Windows.Forms.Keys.Control | System.Windows.Forms.Keys.Alt | System.Windows.Forms.Keys.E);
        public bool ExpressContextMenu = true;
        public bool ImageToFile = true;
        public bool FileToImage = true;
        public bool SmartText = false;
        public int TypingIntervalMs = 15;
        public int MaxImageFileMb = 128;
        public string ImageDestination = "";
        public int HistoryCapacity = PocketHistory.TotalLimit;
        public string HistoryDirectory = "";
        internal string HistoryFolder { get { return String.IsNullOrWhiteSpace(HistoryDirectory) ? Path.Combine(Root, "History") : Path.GetFullPath(HistoryDirectory); } }
        internal static readonly string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Vors", "Pocket");
        internal static readonly string Cache = Path.Combine(Root, "Images");
        internal static readonly string SettingsPath = Path.Combine(Root, "settings.xml");
        internal static Settings Load()
        {
            try { using (FileStream stream = File.OpenRead(SettingsPath)) return (Settings)new XmlSerializer(typeof(Settings)).Deserialize(stream); }
            catch { return new Settings(); }
        }
        internal Settings Copy() { return (Settings)MemberwiseClone(); }
        internal void Save()
        {
            Directory.CreateDirectory(Root);
            string temp = SettingsPath + ".tmp";
            using (FileStream stream = File.Create(temp)) new XmlSerializer(typeof(Settings)).Serialize(stream, this);
            if (File.Exists(SettingsPath)) File.Replace(temp, SettingsPath, null);
            else File.Move(temp, SettingsPath);
        }
    }
}
