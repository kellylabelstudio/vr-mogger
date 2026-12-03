using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace VRMogger
{
    internal sealed class SteamGame
    {
        internal readonly int Id;
        internal readonly string Title;
        internal SteamGame(int id, string title) { Id = id; Title = title; }
        private static readonly Dictionary<string, SteamGame> Known = new Dictionary<string, SteamGame>(StringComparer.OrdinalIgnoreCase) {
            { "VRChat.exe", new SteamGame(438100, "VRChat") },
            { "Beat Saber.exe", new SteamGame(620980, "Beat Saber") },
            { "hlvr.exe", new SteamGame(546560, "Half-Life: Alyx") }
        };

        internal static string SteamRoot()
        {
            try
            {
                string path = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string;
                if (!string.IsNullOrEmpty(path)) return path;
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam");
            }
            catch (System.Security.SecurityException) { return ""; }
        }

        internal static SteamGame ForTrigger(string trigger, Settings settings)
        {
            if (string.IsNullOrEmpty(trigger)) return new SteamGame(0, "");
            SteamGame known; int id;
            if (settings.SteamIds.TryGetValue(trigger, out id))
            {
                string label;
                if (!settings.GameTitles.TryGetValue(trigger, out label)) label = Path.GetFileNameWithoutExtension(trigger);
                return new SteamGame(id, label);
            }
            if (Known.TryGetValue(trigger, out known)) return known;
            return new SteamGame(0, Path.GetFileNameWithoutExtension(trigger));
        }

        // A browsed executable is unambiguous even when its filename differs from the store title.
        internal static SteamGame FromExecutable(string executable)
        {
            DirectoryInfo dir = new FileInfo(executable).Directory;
            while (dir != null && dir.Parent != null && dir.Parent.Parent != null)
            {
                if (string.Equals(dir.Parent.Name, "common", StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(dir.Parent.Parent.Name, "steamapps", StringComparison.OrdinalIgnoreCase))
                    return FindManifest(dir.Parent.Parent.FullName, dir.Name, true, System.Threading.CancellationToken.None);
                dir = dir.Parent;
            }
            return null;
        }

        internal static bool SameTitle(string a, string b)
        {
            if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b)) return false;
            string left = Regex.Replace(a, @"[^\p{L}\p{N}]", "");
            return left.Length > 0 && string.Equals(left, Regex.Replace(b, @"[^\p{L}\p{N}]", ""), StringComparison.OrdinalIgnoreCase);
        }

        internal static SteamGame FromInstalledTitle(string root, string title, System.Threading.CancellationToken token)
        {
            if (string.IsNullOrEmpty(root) || string.IsNullOrEmpty(title)) return null;
            List<string> libraries = new List<string> { root };
            string folders = SmallText(Path.Combine(root, "steamapps", "libraryfolders.vdf"));
            foreach (Match m in Regex.Matches(folders, @"""path""\s*""([^""]+)""", RegexOptions.IgnoreCase))
            {
                string library = m.Groups[1].Value.Replace(@"\\", "/");
                if (!libraries.Contains(library) && libraries.Count < 32) libraries.Add(library);
            }
            foreach (string path in libraries)
            {
                SteamGame game = FindManifest(Path.Combine(path, "steamapps"), title, false, token);
                if (game != null) return game;
            }
            return null;
        }

        private static SteamGame FindManifest(string steamapps, string wanted, bool byDirectory, System.Threading.CancellationToken token)
        {
            if (!Directory.Exists(steamapps)) return null;
            foreach (string file in Directory.EnumerateFiles(steamapps, "appmanifest_*.acf"))
            {
                token.ThrowIfCancellationRequested();
                string manifest = SmallText(file);
                string title = Field(manifest, "name"), folder = Field(manifest, "installdir"); int id;
                if ((string.Equals(folder, wanted, StringComparison.OrdinalIgnoreCase) ||
                     (!byDirectory && (SameTitle(title, wanted) || SameTitle(folder, wanted)))) &&
                    int.TryParse(Field(manifest, "appid"), out id) && id > 0)
                    return new SteamGame(id, string.IsNullOrWhiteSpace(title) ? wanted : title);
            }
            return null;
        }
        private static string Field(string text, string key)
        { return Regex.Match(text, "\"" + key + "\"\\s*\"([^\"\\r\\n]+)\"", RegexOptions.IgnoreCase).Groups[1].Value; }
        private static string SmallText(string path)
        {
            FileInfo file = new FileInfo(path);
            return file.Exists && file.Length <= 262144 ? File.ReadAllText(path) : "";
        }
    }
}
