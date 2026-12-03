using System;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text.RegularExpressions;
using System.Threading;

namespace VRMogger
{
    [DataContract]
    internal sealed class ReleaseCheck
    {
        internal const string Page = "https://github.com/kellylabelstudio/vr-mogger/releases";
        [DataMember(Name="tag_name")] public string Tag { get; set; }
        [DataMember(Name="draft")] public bool Draft { get; set; }
        private static Version Order(string tag)
        {
            Match m = Regex.Match(tag ?? "",@"^v?(\d+)\.(\d+)\.(\d+)(?:-beta\.(\d+))?$",RegexOptions.IgnoreCase);
            if (!m.Success) return null;
            int a,b,c,d = int.MaxValue;
            if (!int.TryParse(m.Groups[1].Value,out a) || !int.TryParse(m.Groups[2].Value,out b) || !int.TryParse(m.Groups[3].Value,out c) ||
                (m.Groups[4].Success && !int.TryParse(m.Groups[4].Value,out d))) return null;
            return new Version(a,b,c,d);
        }
        internal static string Newest(byte[] data,string installed)
        {
            if (data == null) throw new IOException("Could not reach published releases. Check your connection and try again.");
            Version best = Order(installed); string tag = null;
            using (MemoryStream stream = new MemoryStream(data))
                foreach (ReleaseCheck r in (ReleaseCheck[])new DataContractJsonSerializer(typeof(ReleaseCheck[])).ReadObject(stream))
                {
                    if (r == null || r.Draft) continue;
                    Version candidate = Order(r.Tag);
                    if (candidate != null && candidate.CompareTo(best) > 0) { best = candidate; tag = r.Tag; }
                }
            return tag;
        }
        internal static string Check()
        {
            string version = ((AssemblyInformationalVersionAttribute)Attribute.GetCustomAttribute(typeof(ReleaseCheck).Assembly,typeof(AssemblyInformationalVersionAttribute))).InformationalVersion;
            byte[] data = ArtworkStore.Get("https://api.github.com/repos/kellylabelstudio/vr-mogger/releases?per_page=30",2*1024*1024,CancellationToken.None);
            return Newest(data,version);
        }
    }
}
