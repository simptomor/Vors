using System;
using System.IO;
using System.Linq;

namespace Vors
{
    internal enum PanelCorner { BottomRight, BottomLeft, TopRight, TopLeft }
    internal enum TabDisplay { IconsAndText, TextOnly, IconsOnly }
    internal enum PanelTheme { Dark, Light }

    internal sealed class PanelPreferences
    {
        public PanelCorner Corner { get; set; }
        public TabDisplay TabDisplay { get; set; }
        public PanelTheme Theme { get; set; }
        public bool Topmost { get; set; }
        public string[] HiddenTabs { get; set; }

        public PanelPreferences()
        {
            Theme = PanelTheme.Dark;
            Topmost = true;
            HiddenTabs = new string[0];
        }

        public static string FilePath
        {
            get
            {
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Vors", "panel.json");
            }
        }

        public bool IsVisible(Section section)
        {
            return !HiddenTabs.Contains(section.ToString());
        }

        public static PanelPreferences Load(string path)
        {
            var preferences = PreferencesFile.Read<PanelPreferences>(path);
            if (!Enum.IsDefined(typeof(PanelCorner), preferences.Corner)) preferences.Corner = PanelCorner.BottomRight;
            if (!Enum.IsDefined(typeof(TabDisplay), preferences.TabDisplay)) preferences.TabDisplay = TabDisplay.IconsAndText;
            if (!Enum.IsDefined(typeof(PanelTheme), preferences.Theme)) preferences.Theme = PanelTheme.Dark;
            if (preferences.HiddenTabs == null) preferences.HiddenTabs = new string[0];
            return preferences;
        }

        public void Save(string path)
        {
            PreferencesFile.Write(path, this);
        }
    }
}