using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace VRMogger
{
    public static class AtomicFile
    {
        public static void Write(string path, string contents)
        {
            string directory = Path.GetDirectoryName(Path.GetFullPath(path));
            Directory.CreateDirectory(directory);
            string temp = Path.Combine(directory, "." + Path.GetFileName(path) + "." + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                using (FileStream stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                using (StreamWriter writer = new StreamWriter(stream, new UTF8Encoding(false)))
                { writer.Write(contents); writer.Flush(); stream.Flush(true); }
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
        public static Dictionary<string, string> Read(string path)
        {
            Dictionary<string, string> values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string raw in File.ReadAllLines(path))
            {
                string line = raw.Trim(); int split = line.IndexOf('=');
                if (split > 0 && !line.StartsWith("#", StringComparison.Ordinal)) values[line.Substring(0, split).Trim()] = line.Substring(split + 1).Trim();
            }
            return values;
        }
        public static string Encode(string value) { return Convert.ToBase64String(Encoding.UTF8.GetBytes(value)); }
        public static string Decode(string value) { return Encoding.UTF8.GetString(Convert.FromBase64String(value)); }
    }

    public sealed class SettingsStore
    {
        public string DirectoryPath { get; private set; }
        public string ConfigPath { get { return Path.Combine(DirectoryPath, "config.ini"); } }
        public SettingsStore(string path) { DirectoryPath = path; }
        public Settings Load()
        {
            return File.Exists(ConfigPath) ? ReadSettings(ConfigPath,false) : new Settings();
        }
        internal static Settings ReadSettings(string file,bool portable)
        {
            if (new FileInfo(file).Length > 4*1024*1024) throw new InvalidDataException("Settings exceed 4 MiB.");
            Settings settings = new Settings();
            Dictionary<string,string> v = AtomicFile.Read(file);
            if (portable && (!v.ContainsKey("Version") || !v.ContainsKey("Triggers") || !v.ContainsKey("MogWidth")))
                throw new InvalidDataException("Choose a VR Mogger settings backup.");
            if (v.ContainsKey("DisplayId64")) settings.DisplayId = AtomicFile.Decode(v["DisplayId64"]);
            settings.GameMode = ReadMode(v, "Mog", settings.GameMode);
            settings.DesktopMode = ReadMode(v, "Desk", settings.DesktopMode);
            settings.RestoreCapturedMode = ReadBool(v, "RestoreCapturedMode", true);
            settings.DelaySeconds = Math.Max(0, Math.Min(300, ReadInt(v, "Delay", 10)));
            settings.SteamVROnly = ReadBool(v, "SteamVROnly", false);
            settings.Autostart = ReadBool(v, "Autostart", false);
            settings.StartMinimized = ReadBool(v, "StartMinimized", true);
            settings.ShareMedia = ReadBool(v,"ShareMedia",false);
            settings.DebugLogging = ReadBool(v, "DebugLog", false);
            if (v.ContainsKey("Triggers"))
                foreach (string raw in v["Triggers"].Split(new[] { '|' }, StringSplitOptions.None))
                {
                    if (string.IsNullOrWhiteSpace(raw)) continue;
                    string name = Settings.NormalizeProcess(raw);
                    if (!settings.Triggers.Exists(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase))) settings.Triggers.Add(name);
                }
            foreach (var pair in v)
            {
                if (!portable && pair.Key.StartsWith("OffDisplay.",StringComparison.OrdinalIgnoreCase))
                    settings.OffDisplays.Add(AtomicFile.Decode(pair.Value));
                if (!pair.Key.StartsWith("Favorite.",StringComparison.OrdinalIgnoreCase)) continue;
                int cut = pair.Value.IndexOf('|');
                if (cut < 1) throw new FormatException("Invalid favorite display mode.");
                settings.Favorites.Add(new FavoriteMode(AtomicFile.Decode(pair.Value.Substring(0,cut)),DisplayMode.Parse(pair.Value.Substring(cut+1))));
            }
            string hex; int rgb;
            if (v.TryGetValue("Accent", out hex) && hex.Length == 6 && int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out rgb))
                settings.AccentRgb = rgb;
            settings.PreferGameArt = ReadBool(v,"PreferGameArt",false);
            settings.DownloadArt = ReadBool(v, "DownloadArt", true);
            string profile; VisualProfile parsed;
            if (v.TryGetValue("VisualProfile", out profile) && Enum.TryParse(profile, true, out parsed) && Enum.IsDefined(typeof(VisualProfile), parsed))
                settings.Visuals = parsed;
            settings.CustomArtwork = ReadBool(v, "CustomArtwork", settings.CustomArtwork);
            settings.CustomTransitions = ReadBool(v, "CustomTransitions", settings.CustomTransitions);
            settings.CustomFlyby = ReadBool(v, "CustomFlyby", settings.CustomFlyby);
            settings.CustomSmooth = ReadBool(v, "CustomSmooth", settings.CustomSmooth);
            settings.HasCustomProfile = ReadBool(v, "HasCustomProfile", settings.HasCustomProfile);
            settings.LightTheme = ReadBool(v, "LightTheme", false);
            foreach (string trigger in settings.Triggers)
            {
                string suffix = OverrideKey(trigger), title;
                int id = ReadInt(v, "SteamId." + suffix, 0);
                if (id > 0)
                {
                    settings.SteamIds[trigger] = id;
                    if (v.TryGetValue("Title64." + suffix, out title)) settings.GameTitles[trigger] = AtomicFile.Decode(title);
                }
                string display; if (v.TryGetValue("Monitor." + suffix,out display)) settings.GameDisplays[trigger] = AtomicFile.Decode(display);
                string path;
                if (v.TryGetValue("Banner." + suffix,out path)) settings.Banners[trigger] = AtomicFile.Decode(path);
                if (v.TryGetValue("Logo." + suffix,out path)) settings.Logos[trigger] = AtomicFile.Decode(path);
                string savedMode;
                if (v.TryGetValue(OverrideKey(trigger), out savedMode))
                    settings.GameOverrides.Add(trigger, DisplayMode.Parse(savedMode));
            }
            if (portable) { settings.Banners.Clear(); settings.Logos.Clear(); }
            return settings;
        }
        public void Save(Settings settings)
        { WriteSettings(ConfigPath,settings); }
        internal static void WriteSettings(string file,Settings settings)
        {
            if (settings.DelaySeconds < 0 || settings.DelaySeconds > 300) throw new ArgumentException("Restore delay must be 0 to 300 seconds.");
            StringBuilder b = new StringBuilder("Version=4\n");
            b.AppendLine("DisplayId64=" + AtomicFile.Encode(settings.DisplayId));
            WriteMode(b, "Mog", settings.GameMode); WriteMode(b, "Desk", settings.DesktopMode);
            b.AppendLine("RestoreCapturedMode=" + settings.RestoreCapturedMode);
            b.AppendLine("Delay=" + settings.DelaySeconds.ToString(CultureInfo.InvariantCulture));
            b.AppendLine("SteamVROnly=" + settings.SteamVROnly);
            b.AppendLine("Autostart=" + settings.Autostart);
            b.AppendLine("StartMinimized=" + settings.StartMinimized);
            b.AppendLine("ShareMedia=" + settings.ShareMedia);
            b.AppendLine("DebugLog=" + settings.DebugLogging);
            List<string> triggers = new List<string>();
            foreach (string raw in settings.Triggers)
            { string name = Settings.NormalizeProcess(raw); if (!triggers.Exists(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase))) triggers.Add(name); }
            b.AppendLine("Triggers=" + string.Join("|", triggers.ToArray()));
            for (int i = 0; i < settings.Favorites.Count; i++)
            {
                FavoriteMode pin = settings.Favorites[i];
                b.AppendLine("Favorite." + i + "=" + AtomicFile.Encode(pin.DisplayId) + "|" + pin.Mode.Serialize());
            }
            b.AppendLine("Accent=" + settings.AccentRgb.ToString("X6", CultureInfo.InvariantCulture));
            int offIndex = 0;
            foreach (string id in settings.OffDisplays)
                b.AppendLine("OffDisplay."+(offIndex++)+"="+AtomicFile.Encode(id));
            b.AppendLine("PreferGameArt=" + settings.PreferGameArt);
            b.AppendLine("DownloadArt=" + settings.DownloadArt);
            b.AppendLine("VisualProfile=" + settings.Visuals);
            b.AppendLine("CustomArtwork=" + settings.CustomArtwork);
            b.AppendLine("CustomTransitions=" + settings.CustomTransitions);
            b.AppendLine("CustomFlyby=" + settings.CustomFlyby);
            b.AppendLine("CustomSmooth=" + settings.CustomSmooth);
            b.AppendLine("HasCustomProfile=" + settings.HasCustomProfile);
            b.AppendLine("LightTheme=" + settings.LightTheme);
            foreach (string trigger in triggers)
            {
                int id; string title;
                if (settings.SteamIds.TryGetValue(trigger, out id) && id > 0)
                {
                    b.AppendLine("SteamId." + OverrideKey(trigger) + "=" + id.ToString(CultureInfo.InvariantCulture));
                    if (settings.GameTitles.TryGetValue(trigger, out title)) b.AppendLine("Title64." + OverrideKey(trigger) + "=" + AtomicFile.Encode(title));
                }
                string display; if (settings.GameDisplays.TryGetValue(trigger,out display)) b.AppendLine("Monitor." + OverrideKey(trigger) + "=" + AtomicFile.Encode(display));
                string path;
                if (settings.Banners.TryGetValue(trigger,out path)) b.AppendLine("Banner." + OverrideKey(trigger) + "=" + AtomicFile.Encode(path));
                if (settings.Logos.TryGetValue(trigger,out path)) b.AppendLine("Logo." + OverrideKey(trigger) + "=" + AtomicFile.Encode(path));
                DisplayMode mode;
                if (settings.GameOverrides.TryGetValue(trigger, out mode)) b.AppendLine(OverrideKey(trigger) + "=" + mode.Serialize());
            }
            AtomicFile.Write(file, b.ToString());
        }
        private static string OverrideKey(string name)
        { return "GameMode." + BitConverter.ToString(Encoding.UTF8.GetBytes(name.ToUpperInvariant())).Replace("-", ""); }

        private static int ReadInt(Dictionary<string, string> v, string key, int fallback)
        {
            string text; int value;
            if (!v.TryGetValue(key, out text)) return fallback;
            if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value)) throw new FormatException("Invalid setting: " + key);
            return value;
        }
        private static bool ReadBool(Dictionary<string, string> v, string key, bool fallback)
        {
            string text; bool value;
            if (!v.TryGetValue(key, out text)) return fallback;
            if (text == "1") return true; if (text == "0") return false;
            if (bool.TryParse(text, out value)) return value;
            throw new FormatException("Invalid setting: " + key);
        }
        private static DisplayMode ReadMode(Dictionary<string, string> v, string prefix, DisplayMode fallback)
        { return new DisplayMode(ReadInt(v, prefix + "Width", fallback.Width), ReadInt(v, prefix + "Height", fallback.Height), ReadInt(v, prefix + "Hz", fallback.Refresh)); }
        private static void WriteMode(StringBuilder b, string prefix, DisplayMode mode)
        { b.AppendLine(prefix + "Width=" + mode.Width); b.AppendLine(prefix + "Height=" + mode.Height); b.AppendLine(prefix + "Hz=" + mode.Refresh); }
        public void Log(Settings settings, string message)
        {
            if (!settings.DebugLogging) return;
            try
            {
                Directory.CreateDirectory(DirectoryPath);
                string path = Path.Combine(DirectoryPath, "debug.log");
                if (File.Exists(path) && new FileInfo(path).Length > 256 * 1024) File.Delete(path);
                File.AppendAllText(path, DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture) + " " + message + Environment.NewLine);
            }
            catch { /* Diagnostics must never interfere with restoring the display. */ }
        }
    }

    public sealed class FileRecoveryStore : IRecoveryStore
    {
        public string PathName { get; private set; }
        public FileRecoveryStore(string path) { PathName = path; }
        public RecoveryRecord Load()
        {
            if (!File.Exists(PathName)) return null;
            Dictionary<string, string> values = AtomicFile.Read(PathName);
            if (!values.ContainsKey("Version") || values["Version"] != "1") throw new FormatException("Unrecognized recovery record.");
            string id = AtomicFile.Decode(values["DisplayId64"]);
            if (string.IsNullOrWhiteSpace(id)) throw new FormatException("Missing recovery display identity.");
            return new RecoveryRecord(id, DisplayMode.Parse(values["Original"]), DisplayMode.Parse(values["Restore"]));
        }
        public void Save(RecoveryRecord record)
        {
            AtomicFile.Write(PathName, "Version=1\nDisplayId64=" + AtomicFile.Encode(record.DisplayId) +
                "\nOriginal=" + record.OriginalMode.Serialize() + "\nRestore=" + record.RestoreMode.Serialize() + "\n");
        }
        public void Clear() { File.Delete(PathName); }
    }
}
