using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Net;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace VRMogger
{
    internal sealed class GameArtwork : IDisposable
    {
        internal Bitmap Hero, Logo;
        internal string Title;
        public void Dispose() { if (Hero != null) Hero.Dispose(); if (Logo != null) Logo.Dispose(); }
    }

    internal sealed class ArtworkStore
    {
        internal const int CacheBudget = 8 * 1024 * 1024;
        private const int MaxTransfer = 3 * 1024 * 1024;
        private readonly string root, cache;
        private readonly Func<string, int, CancellationToken, byte[]> fetch;
        internal ArtworkStore(string steamRoot, string cachePath, Func<string, int, CancellationToken, byte[]> get = null)
        { root = steamRoot; cache = cachePath; fetch = get ?? Get; }

        internal GameArtwork Load(SteamGame game, bool online, CancellationToken token,string banner = null,string logo = null)
        {
            GameArtwork art = new GameArtwork { Title = game.Title };
            try
            {
                token.ThrowIfCancellationRequested();
                art.Hero = PickedImage(banner,false); art.Logo = PickedImage(logo,true);
                if (game.Id <= 0 || (art.Hero != null && art.Logo != null)) return art;
                string id = game.Id.ToString(CultureInfo.InvariantCulture);
                string file = Path.Combine(cache, id + ".vra");
                ReadLocal(id, art, token);
                if (art.Hero != null && art.Logo != null) return art;
                bool cached = ReadCache(file, art);
                if (!online || (cached && (art.Hero != null && art.Logo != null || File.GetLastWriteTimeUtc(file) > DateTime.UtcNow.AddMinutes(-30)))) return art;
                token.ThrowIfCancellationRequested();
                StoreItem item = Lookup(id, token);
                if (item != null && !string.IsNullOrWhiteSpace(item.Name)) art.Title = item.Name;
                Assets assets = item == null ? null : item.Assets;
                if (art.Hero == null)
                {
                    art.Hero = RemoteImage(id, assets == null ? null : assets.Hero, "library_hero.jpg", false, token);
                    if (art.Hero == null) art.Hero = RemoteImage(id, assets == null ? null : assets.Header, "header.jpg", false, token);
                }
                if (art.Logo == null) art.Logo = RemoteImage(id, null, "logo.png", true, token);
                if (art.Logo == null && assets != null && assets.Icon != null && Regex.IsMatch(assets.Icon, "^[a-fA-F0-9]{40}$"))
                {
                    byte[] icon = fetch("https://shared.fastly.steamstatic.com/community_assets/images/apps/" + id + "/" + assets.Icon + ".jpg", 262144, token);
                    if (icon != null) using (MemoryStream stream = new MemoryStream(icon, false)) art.Logo = Thumbnail(stream, true);
                }
                token.ThrowIfCancellationRequested();
                if (banner == null && logo == null && (art.Hero != null || art.Logo != null)) SaveCache(file, art);
                return art;
            }
            catch { art.Dispose(); throw; }
        }

        private void ReadLocal(string id, GameArtwork art, CancellationToken token)
        {
            if (string.IsNullOrEmpty(root)) return;
            string library = Path.Combine(root, "appcache", "librarycache"), app = Path.Combine(library, id);
            try
            {
                if (!Directory.Exists(library)) return;
                string header = null;
                ReadPair(library, id + "_", art, ref header);
                if (Directory.Exists(app))
                {
                    ReadPair(app, "", art, ref header);
                    int visited = 0;
                    foreach (string dir in Directory.EnumerateDirectories(app))
                    {
                        token.ThrowIfCancellationRequested();
                        if ((art.Hero != null && art.Logo != null) || ++visited > 96) break;
                        ReadPair(dir, "", art, ref header);
                    }
                }
                if (art.Hero == null && header != null) art.Hero = LocalImage(header, false);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        private static void ReadPair(string dir, string prefix, GameArtwork art, ref string header)
        {
            if (art.Hero == null) art.Hero = LocalImage(Path.Combine(dir, prefix + "library_hero.jpg"), false);
            if (art.Hero == null && header == null)
                foreach (string name in new[] { "library_header.jpg", "header.jpg" })
                {
                    string path = Path.Combine(dir, prefix + name);
                    if (File.Exists(path)) { header = path; break; }
                }
            if (art.Logo == null) art.Logo = LocalImage(Path.Combine(dir, prefix + "logo.png"), true);
        }
        internal static Bitmap PickedImage(string path,bool logo)
        {
            if (string.IsNullOrEmpty(path)) return null;
            try { return LocalImage(path,logo); }
            catch (IOException) { return null; } catch (UnauthorizedAccessException) { return null; }
            catch (ArgumentException) { return null; }
        }
        private static Bitmap LocalImage(string path, bool logo)
        {
            FileInfo info = new FileInfo(path);
            if (!info.Exists || info.Length > MaxTransfer) return null;
            using (FileStream s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                return Thumbnail(s, logo);
        }
        internal static Bitmap Thumbnail(Stream stream, bool logo)
        {
            try
            {
                if (!FitsDecodeBudget(stream)) return null;
                using (Image image = Image.FromStream(stream, false, false))
                {
                    if ((long)image.Width * image.Height > 6 * 1024 * 1024) return null;
                    double scale = Math.Min(1, Math.Min((logo ? 240.0 : 960.0) / image.Width, (logo ? 88.0 : 310.0) / image.Height));
                    Bitmap thumb = new Bitmap(Math.Max(1, (int)(image.Width * scale)), Math.Max(1, (int)(image.Height * scale)), PixelFormat.Format32bppPArgb);
                    try
                    {
                        using (Graphics g = Graphics.FromImage(thumb))
                        { g.InterpolationMode = InterpolationMode.HighQualityBilinear; g.DrawImage(image, new Rectangle(Point.Empty, thumb.Size)); }
                        return thumb;
                    }
                    catch { thumb.Dispose(); throw; }
                }
            }
            catch (ArgumentException) { return null; }
            catch (OutOfMemoryException) { return null; } // GDI+ also uses this for unsupported image data.
        }

        // Read PNG/JPEG dimensions before GDI+ sees the compressed bytes.
        private static bool FitsDecodeBudget(Stream s)
        {
            long start = s.Position;
            try
            {
                if (s.Length - start < 24 || s.Length - start > MaxTransfer) return false;
                int a = s.ReadByte(), b = s.ReadByte();
                long width = 0, height = 0;
                if (a == 137 && b == 80)
                {
                    s.Position = start + 16; width = BigEndian(s, 4); height = BigEndian(s, 4);
                }
                else if (a == 255 && b == 216)
                {
                    while (s.Position < s.Length - 4)
                    {
                        if (s.ReadByte() != 255) return false;
                        int marker; do { marker = s.ReadByte(); } while (marker == 255);
                        if (marker < 0 || marker == 217 || marker == 218) return false;
                        int length = (int)BigEndian(s, 2);
                        if (length < 2 || length - 2 > s.Length - s.Position) return false;
                        if (marker >= 192 && marker <= 207 && marker != 196 && marker != 200 && marker != 204)
                        {
                            if (length < 8) return false;
                            s.ReadByte(); height = BigEndian(s, 2); width = BigEndian(s, 2); break;
                        }
                        s.Position += length - 2;
                    }
                }
                return width > 0 && height > 0 && width <= 8192 && height <= 8192 && width * height <= 6L * 1024 * 1024;
            }
            finally { s.Position = start; }
        }
        private static long BigEndian(Stream s, int bytes)
        {
            long value = 0;
            for (int i = 0; i < bytes; i++) { int next = s.ReadByte(); if (next < 0) return -1; value = (value << 8) | (byte)next; }
            return value;
        }

        private Bitmap RemoteImage(string id, string indexed, string fallback, bool logo, CancellationToken token)
        {
            string path = !string.IsNullOrEmpty(indexed) && Regex.IsMatch(indexed, @"^(?:[a-fA-F0-9]{40}/)?[a-zA-Z0-9_-]+\.(?:jpg|png)$") ? indexed : fallback;
            byte[] bytes = fetch("https://shared.fastly.steamstatic.com/store_item_assets/steam/apps/" + id + "/" + path, MaxTransfer, token);
            if (bytes == null) return null;
            using (MemoryStream stream = new MemoryStream(bytes, false)) return Thumbnail(stream, logo);
        }

        [DataContract] private sealed class Envelope { [DataMember(Name = "response")] public StoreResponse Response { get; set; } }
        [DataContract] private sealed class StoreResponse { [DataMember(Name = "store_items")] public StoreItem[] Items { get; set; } }
        [DataContract] private sealed class StoreItem {
            [DataMember(Name = "appid")] public int AppId { get; set; }
            [DataMember(Name = "name")] public string Name { get; set; }
            [DataMember(Name = "assets")] public Assets Assets { get; set; }
        }
        [DataContract] private sealed class Assets {
            [DataMember(Name = "library_hero")] public string Hero { get; set; }
            [DataMember(Name = "header")] public string Header { get; set; }
            [DataMember(Name = "community_icon")] public string Icon { get; set; }
        }
        [DataContract] private sealed class SearchResult { [DataMember(Name = "items")] public SearchItem[] Items { get; set; } }
        [DataContract] private sealed class SearchItem {
            [DataMember(Name = "id")] public int Id { get; set; }
            [DataMember(Name = "name")] public string Name { get; set; }
            [DataMember(Name = "type")] public string Type { get; set; }
        }
        internal SteamGame SearchTitle(string title, CancellationToken token)
        {
            if (string.IsNullOrWhiteSpace(title) || title.Length > 80) return null;
            string url = "https://store.steampowered.com/api/storesearch/?l=english&cc=US&term=" + Uri.EscapeDataString(title);
            byte[] raw = fetch(url, 98304, token);
            return raw == null ? null : ExactResult(title, raw);
        }
        internal static SteamGame ExactResult(string title, byte[] json)
        {
            try
            {
                using (MemoryStream s = new MemoryStream(json))
                {
                    SearchResult data = (SearchResult)new DataContractJsonSerializer(typeof(SearchResult)).ReadObject(s);
                    SteamGame match = null;
                    if (data != null && data.Items != null)
                        foreach (SearchItem item in data.Items)
                            if (item.Id > 0 && (item.Type == null || item.Type == "app") && SteamGame.SameTitle(title, item.Name))
                            {
                                if (match != null && match.Id != item.Id) return null;
                                match = new SteamGame(item.Id, item.Name);
                            }
                    return match;
                }
            }
            catch (SerializationException) { return null; }
        }
        private StoreItem Lookup(string id, CancellationToken token)
        {
            string query = "{\"ids\":[{\"appid\":" + id + "}],\"context\":{\"language\":\"english\",\"country_code\":\"US\"},\"data_request\":{\"include_assets\":true}}";
            byte[] raw = fetch("https://api.steampowered.com/IStoreBrowseService/GetItems/v1/?input_json=" + Uri.EscapeDataString(query), 65536, token);
            if (raw == null) return null;
            try
            {
                using (MemoryStream stream = new MemoryStream(raw))
                {
                    Envelope data = (Envelope)new DataContractJsonSerializer(typeof(Envelope)).ReadObject(stream);
                    if (data != null && data.Response != null && data.Response.Items != null)
                        foreach (StoreItem item in data.Response.Items) if (item.AppId.ToString(CultureInfo.InvariantCulture) == id) return item;
                }
            }
            catch (SerializationException) { }
            return null;
        }
        internal static byte[] Get(string url, int limit, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            ServicePointManager.SecurityProtocol = SecurityProtocolType.SystemDefault;
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);

            req.AllowAutoRedirect = false; req.Timeout = 8000; req.ReadWriteTimeout = 8000;
            req.UserAgent = "VRMogger/1.6"; req.KeepAlive = false;
            using (token.Register(req.Abort))
            try
            {
                using (HttpWebResponse r = (HttpWebResponse)req.GetResponse())
                {
                    if (r.StatusCode != HttpStatusCode.OK || r.ContentLength > limit) return null;
                    using (Stream body = r.GetResponseStream())
                    using (MemoryStream buffer = new MemoryStream())
                    {
                        byte[] block = new byte[8192]; int count;
                        while ((count = body.Read(block, 0, block.Length)) > 0)
                        {
                            token.ThrowIfCancellationRequested();
                            if (buffer.Length + count > limit) return null;
                            buffer.Write(block, 0, count);
                        }
                        return buffer.ToArray();
                    }
                }
            }
            catch (WebException) { token.ThrowIfCancellationRequested(); return null; }
            catch (IOException) { token.ThrowIfCancellationRequested(); return null; }
        }

        private static bool ReadCache(string file, GameArtwork art)
        {
            try
            {
                FileInfo info = new FileInfo(file);
                if (!info.Exists || info.Length < 12 || info.Length > 1024 * 1024) return false;
                using (BinaryReader reader = new BinaryReader(File.OpenRead(file)))
                {
                    if (reader.ReadInt32() != 1) return false;
                    string title = reader.ReadString();
                    Bitmap hero = ReadPart(reader, false);
                    Bitmap logo;
                    try { logo = ReadPart(reader, true); } catch { if (hero != null) hero.Dispose(); throw; }
                    bool usable = hero != null || logo != null;
                    if (art.Hero == null) art.Hero = hero; else if (hero != null) hero.Dispose();
                    if (art.Logo == null) art.Logo = logo; else if (logo != null) logo.Dispose();
                    if (usable && title.Length > 0) art.Title = title;
                    return usable;
                }
            }
            catch (IOException) { return false; }
            catch (FormatException) { return false; }
            catch (InvalidDataException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }
        private static Bitmap ReadPart(BinaryReader reader, bool logo)
        {
            int size = reader.ReadInt32();
            if (size < 0 || size > reader.BaseStream.Length - reader.BaseStream.Position) throw new InvalidDataException();
            if (size == 0) return null;
            using (MemoryStream s = new MemoryStream(reader.ReadBytes(size), false)) return Thumbnail(s, logo);
        }
        private static void WritePart(BinaryWriter writer, Bitmap image, ImageFormat format)
        {
            using (MemoryStream stream = new MemoryStream())
            {
                if (image != null) image.Save(stream, format);
                writer.Write((int)stream.Length); stream.WriteTo(writer.BaseStream);
            }
        }
        private void SaveCache(string target, GameArtwork art)
        {
            string tmp = target + ".tmp";
            try
            {
                Directory.CreateDirectory(cache);
                using (BinaryWriter w = new BinaryWriter(File.Create(tmp)))
                { w.Write(1); w.Write(art.Title ?? ""); WritePart(w, art.Hero, ImageFormat.Jpeg); WritePart(w, art.Logo, ImageFormat.Png); }
                List<FileInfo> entries = new List<FileInfo>(new DirectoryInfo(cache).EnumerateFiles("*.vra"));
                entries.Sort((a,b) => a.LastWriteTimeUtc.CompareTo(b.LastWriteTimeUtc));
                long total = new FileInfo(tmp).Length;
                foreach (FileInfo f in entries) if (f.FullName != target) total += f.Length;
                foreach (FileInfo f in entries)
                {
                    if (total <= CacheBudget) break;
                    if (f.FullName != target) { long size = f.Length; f.Delete(); total -= size; }
                }
                if (File.Exists(target)) File.Replace(tmp, target, null); else File.Move(tmp, target);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            finally { try { File.Delete(tmp); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
        }
    }
}
