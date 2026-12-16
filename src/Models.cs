// Copyright (c) 2026 Kelly Label Studio x MK2XX2. MIT licensed.
using System;
using System.Collections.Generic;
using System.Globalization;

namespace VRMogger
{
    public sealed class DisplayMode : IEquatable<DisplayMode>
    {
        public int Width { get; private set; }
        public int Height { get; private set; }
        public int Refresh { get; private set; }
        public DisplayMode(int width, int height, int refresh)
        {
            if (width < 1 || width > 32768 || height < 1 || height > 32768 || refresh < 0 || refresh > 2000)
                throw new ArgumentOutOfRangeException("width", "Invalid display mode.");
            Width = width; Height = height; Refresh = refresh;
        }
        public bool Equals(DisplayMode other)
        { return other != null && Width == other.Width && Height == other.Height && Refresh == other.Refresh; }
        public override bool Equals(object value) { return Equals(value as DisplayMode); }
        public override int GetHashCode() { return (Width * 397 ^ Height) * 397 ^ Refresh; }
        public override string ToString()
        { return Width + " x " + Height + " @ " + (Refresh > 1 ? Refresh + " Hz" : "default refresh"); }
        public string Serialize()
        { return string.Join(",", new[] { Width.ToString(CultureInfo.InvariantCulture), Height.ToString(CultureInfo.InvariantCulture), Refresh.ToString(CultureInfo.InvariantCulture) }); }
        public static DisplayMode Parse(string text)
        {
            string[] p = text.Split(new[] { ',' }, StringSplitOptions.None);
            if (p.Length != 3) throw new FormatException("Invalid saved display mode.");
            return new DisplayMode(int.Parse(p[0], CultureInfo.InvariantCulture), int.Parse(p[1], CultureInfo.InvariantCulture), int.Parse(p[2], CultureInfo.InvariantCulture));
        }
    }

    public sealed class DisplayTarget
    {
        public string Id { get; private set; }
        public string DeviceName { get; private set; }
        public string Name { get; private set; }
        public bool IsPrimary { get; private set; }
        public DisplayTarget(string id, string deviceName, string name, bool primary)
        { Id = id; DeviceName = deviceName; Name = name; IsPrimary = primary; }
        public override string ToString() { return DeviceName.Replace(@"\\.\", "") + "   ·   " + Name + (IsPrimary ? " (primary)" : ""); }
    }

    public enum VisualProfile { Low, Balanced, High, Custom }

    public sealed class FavoriteMode
    {
        public readonly string DisplayId;
        public readonly DisplayMode Mode;
        public FavoriteMode(string displayId,DisplayMode mode) { DisplayId = displayId; Mode = mode; }
        public bool Matches(string id,DisplayMode mode)
        { return string.Equals(id,DisplayId,StringComparison.OrdinalIgnoreCase) && Mode.Equals(mode); }
    }

    public sealed class Settings
    {
        public string DisplayId = "";
        public List<string> Triggers = new List<string>();
        public Dictionary<string, DisplayMode> GameOverrides = new Dictionary<string, DisplayMode>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string,string> GameDisplays = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        public string DisplayFor(string game)
        { string id; return game != null && GameDisplays.TryGetValue(game,out id) && id.Length != 0 ? id : DisplayId; }
        public Dictionary<string,string> Banners = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string,string> Logos = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        public List<FavoriteMode> Favorites = new List<FavoriteMode>();
        public bool LightTheme;
        public VisualProfile Visuals = VisualProfile.Balanced;
        public bool CustomArtwork = true;
        public bool CustomTransitions = true;
        public bool CustomFlyby = true;
        public bool CustomSmooth;
        public bool HasCustomProfile;

        public bool ShowGameArtwork { get { return Visuals == VisualProfile.Custom ? CustomArtwork : Visuals != VisualProfile.Low; } }
        private VisualProfile CustomPace { get { return CustomSmooth ? VisualProfile.High : VisualProfile.Balanced; } }
        public VisualProfile TransitionPace { get { return Visuals == VisualProfile.Custom ? (CustomTransitions ? CustomPace : VisualProfile.Low) : Visuals; } }
        public VisualProfile FlybyPace { get { return Visuals == VisualProfile.Custom ? (CustomFlyby ? CustomPace : VisualProfile.Low) : Visuals; } }
        public void ChooseVisualProfile(VisualProfile selected)
        {
            if (selected == VisualProfile.Custom && !HasCustomProfile)
            {
                CustomArtwork = ShowGameArtwork;
                CustomTransitions = TransitionPace != VisualProfile.Low;
                CustomFlyby = FlybyPace != VisualProfile.Low;
                CustomSmooth = Visuals == VisualProfile.High;
                HasCustomProfile = true;
            }
            Visuals = selected;
        }
        public int AccentRgb = 0x91efca;
        public bool DownloadArt = true;
        public bool PreferGameArt;
        public HashSet<string> OffDisplays = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, int> SteamIds = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> GameTitles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public DisplayMode GameMode = new DisplayMode(1280, 720, 60);
        public DisplayMode DesktopMode = new DisplayMode(1920, 1080, 60);
        public bool RestoreCapturedMode = true;
        public int DelaySeconds = 10;
        public bool SteamVROnly;
        public bool Autostart;
        public bool StartMinimized = true;
        public bool DebugLogging, ShareMedia;
        public Settings Copy()
        {
            Settings copy = (Settings)MemberwiseClone();
            copy.Triggers = new List<string>(Triggers);
            copy.OffDisplays = new HashSet<string>(OffDisplays,StringComparer.OrdinalIgnoreCase);
            copy.GameOverrides = new Dictionary<string, DisplayMode>(GameOverrides, StringComparer.OrdinalIgnoreCase);
            copy.Banners = new Dictionary<string,string>(Banners,StringComparer.OrdinalIgnoreCase);
            copy.Logos = new Dictionary<string,string>(Logos,StringComparer.OrdinalIgnoreCase);
            copy.Favorites = new List<FavoriteMode>(Favorites);
            copy.GameDisplays = new Dictionary<string,string>(GameDisplays,StringComparer.OrdinalIgnoreCase);
            copy.SteamIds = new Dictionary<string, int>(SteamIds, StringComparer.OrdinalIgnoreCase);
            copy.GameTitles = new Dictionary<string, string>(GameTitles, StringComparer.OrdinalIgnoreCase);
            return copy;
        }
        public string FindRunningTrigger(ISet<string> processes)
        {
            if (SteamVROnly && !processes.Contains("vrserver") && !processes.Contains("vrcompositor")) return null;
            foreach (string name in Triggers)
                if (processes.Contains(System.IO.Path.GetFileNameWithoutExtension(name))) return name;
            return null;
        }

        public DisplayMode ModeFor(string trigger)
        {
            DisplayMode mode;
            return trigger != null && GameOverrides.TryGetValue(trigger, out mode) ? mode : GameMode;
        }

        public static string NormalizeProcess(string input)
        {
            string name = System.IO.Path.GetFileName(input.Trim().Trim('"'));
            if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name.Substring(0, name.Length - 4);
            if (string.IsNullOrWhiteSpace(name) || name.IndexOfAny(new[] { '|', '\r', '\n', '\\', '/' }) >= 0)
                throw new FormatException("Enter an executable name, such as VRChat.exe.");
            return name + ".exe";
        }
    }

    public sealed class RecoveryRecord
    {
        public string DisplayId;
        public DisplayMode OriginalMode;
        public DisplayMode RestoreMode;
        public RecoveryRecord(string displayId, DisplayMode original, DisplayMode restore)
        { DisplayId = displayId; OriginalMode = original; RestoreMode = restore; }
    }

    public interface IDisplayService
    {
        IList<DisplayTarget> GetDisplays();
        IList<DisplayMode> GetModes(string displayId);
        bool TryGetCurrent(string displayId, out DisplayMode mode, out string error);
        bool TryApply(string displayId, DisplayMode mode, out string error);
    }

    public interface IRecoveryStore
    {
        RecoveryRecord Load();
        void Save(RecoveryRecord record);
        void Clear();
    }
}
