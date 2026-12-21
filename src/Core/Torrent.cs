using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace ArtCore.Notepad.Core
{
    /// <summary>A bencode value. Raw = its bytes as they were read: what was not changed is written back the same.</summary>
    public sealed class BNode
    {
        public char Kind;                    // 'i', 's', 'l', 'd'
        public long Int;
        public byte[] Str = new byte[0];
        public List<BNode> List = new List<BNode>();
        public List<KeyValuePair<string, BNode>> Dict = new List<KeyValuePair<string, BNode>>();
        public byte[]? Raw;

        public string Text => Encoding.UTF8.GetString(Str);
        public BNode? this[string key] => Kind == 'd' ? Dict.FirstOrDefault(p => p.Key == key).Value : null;

        public static BNode Of(string s) => new BNode { Kind = 's', Str = Encoding.UTF8.GetBytes(s) };
        public static BNode Of(long n) => new BNode { Kind = 'i', Int = n };
        public static BNode Of(IEnumerable<BNode> l) => new BNode { Kind = 'l', List = l.ToList() };

        /// <summary>Puts a value in a dictionary, in the order of the keys as bencode wants; null takes the key away.</summary>
        public void Set(string key, BNode? value)
        {
            Raw = null;
            int i = Dict.FindIndex(p => p.Key == key);
            if (value == null) { if (i >= 0) Dict.RemoveAt(i); return; }
            if (i >= 0) { Dict[i] = new KeyValuePair<string, BNode>(key, value); return; }
            int at = Dict.FindIndex(p => string.CompareOrdinal(p.Key, key) > 0);
            Dict.Insert(at < 0 ? Dict.Count : at, new KeyValuePair<string, BNode>(key, value));
        }

        public static BNode Parse(byte[] b)
        {
            int i = 0;
            var n = Read(b, ref i, 0);
            if (i != b.Length) throw new FormatException("bytes after the end: " + i);
            return n;
        }

        static BNode Read(byte[] b, ref int i, int depth)
        {
            if (depth > 200) throw new FormatException("too deep");
            if (i >= b.Length) throw new FormatException("the end too early");
            int start = i;
            var n = new BNode();
            char c = (char)b[i];
            if (c == 'i')
            {
                int e = Array.IndexOf(b, (byte)'e', i);
                if (e < 0 || !long.TryParse(Encoding.ASCII.GetString(b, i + 1, e - i - 1), System.Globalization.NumberStyles.AllowLeadingSign, System.Globalization.CultureInfo.InvariantCulture, out n.Int)) throw new FormatException("a bad number at " + i);
                n.Kind = 'i';
                i = e + 1;
            }
            else if (c >= '0' && c <= '9')
            {
                int colon = Array.IndexOf(b, (byte)':', i);
                if (colon < 0 || !int.TryParse(Encoding.ASCII.GetString(b, i, colon - i), out var len) || len < 0 || colon + 1 + len > b.Length) throw new FormatException("a bad string at " + i);
                n.Kind = 's';
                n.Str = new byte[len];
                Buffer.BlockCopy(b, colon + 1, n.Str, 0, len);
                i = colon + 1 + len;
            }
            else if (c == 'l' || c == 'd')
            {
                n.Kind = c;
                i++;
                while (true)
                {
                    if (i >= b.Length) throw new FormatException("the end too early");
                    if (b[i] == 'e') { i++; break; }
                    if (c == 'l') n.List.Add(Read(b, ref i, depth + 1));
                    else
                    {
                        var k = Read(b, ref i, depth + 1);
                        if (k.Kind != 's') throw new FormatException("a key that is not a string at " + i);
                        n.Dict.Add(new KeyValuePair<string, BNode>(k.Text, Read(b, ref i, depth + 1)));
                    }
                }
            }
            else throw new FormatException("not bencode at " + i);
            n.Raw = new byte[i - start];
            Buffer.BlockCopy(b, start, n.Raw, 0, n.Raw.Length);
            return n;
        }

        public byte[] Encode() { var m = new MemoryStream(); Write(m); return m.ToArray(); }

        void Write(Stream o)
        {
            if (Raw != null) { o.Write(Raw, 0, Raw.Length); return; }
            void ascii(string s) { var x = Encoding.ASCII.GetBytes(s); o.Write(x, 0, x.Length); }
            void str(byte[] s) { ascii(s.Length + ":"); o.Write(s, 0, s.Length); }
            switch (Kind)
            {
                case 'i': ascii("i" + Int.ToString(System.Globalization.CultureInfo.InvariantCulture) + "e"); break;
                case 's': str(Str); break;
                case 'l': o.WriteByte((byte)'l'); foreach (var x in List) x.Write(o); o.WriteByte((byte)'e'); break;
                default: o.WriteByte((byte)'d'); foreach (var p in Dict) { str(Encoding.UTF8.GetBytes(p.Key)); p.Value.Write(o); } o.WriteByte((byte)'e'); break;
            }
        }
    }

    public sealed class TorrentEntry
    {
        /// <summary>Folders and the name, without the name of the torrent.</summary>
        public string[] Path = new string[0];
        public long Length;
        public bool Padding;
    }

    /// <summary>A .torrent file: what it holds, and the parts that can be changed without changing its info hash.</summary>
    public sealed class TorrentFile
    {
        public BNode Root = new BNode();
        BNode Info => Root["info"] ?? throw new FormatException("no info");

        public static TorrentFile Load(byte[] b)
        {
            var t = new TorrentFile { Root = BNode.Parse(b) };
            if (t.Root.Kind != 'd' || t.Root["info"]?.Kind != 'd') throw new FormatException("this is not a torrent: no info");
            // the outer dictionary is written anew, the info always as it was
            t.Root.Raw = null;
            return t;
        }

        static string? Str(BNode? n) => n?.Kind == 's' ? n.Text : null;

        public string Name => Str(Info["name.utf-8"]) ?? Str(Info["name"]) ?? "";
        public long PieceLength => Info["piece length"]?.Int ?? 0;
        public int Pieces => (Info["pieces"]?.Str.Length ?? 0) / 20;
        public bool Private => Info["private"]?.Int == 1;
        public string Source => Str(Info["source"]) ?? "";
        public int Version => (int)(Info["meta version"]?.Int ?? 1);
        public bool HasV1 => Info["pieces"] != null;

        public string InfoHash { get { using (var h = SHA1.Create()) return Hex(h.ComputeHash(Info.Raw ?? Info.Encode())); } }
        public string InfoHashV2 { get { if (Version < 2) return ""; using (var h = SHA256.Create()) return Hex(h.ComputeHash(Info.Raw ?? Info.Encode())); } }
        static string Hex(byte[] b) => string.Concat(b.Select(x => x.ToString("x2")));

        public string CreatedBy => Str(Root["created by"]) ?? "";
        public DateTime? Created => Root["creation date"]?.Kind == 'i' && Root["creation date"]!.Int > 0 && Root["creation date"]!.Int < 253402300799 ? DateTimeOffset.FromUnixTimeSeconds(Root["creation date"]!.Int).LocalDateTime : (DateTime?)null;

        public string Comment
        {
            get => Str(Root["comment.utf-8"]) ?? Str(Root["comment"]) ?? "";
            set { Root.Set("comment.utf-8", null); Root.Set("comment", value.Length > 0 ? BNode.Of(value) : null); }
        }

        public string Announce
        {
            get => Str(Root["announce"]) ?? "";
            set => Root.Set("announce", value.Length > 0 ? BNode.Of(value) : null);
        }

        /// <summary>Tiers of trackers.</summary>
        public List<List<string>> AnnounceList
        {
            get => Root["announce-list"]?.Kind == 'l' ? Root["announce-list"]!.List.Where(t => t.Kind == 'l').Select(t => t.List.Select(Str).Where(x => x != null).Select(x => x!).ToList()).Where(t => t.Count > 0).ToList() : new List<List<string>>();
            set
            {
                var tiers = value.Select(t => t.Where(x => x.Length > 0).ToList()).Where(t => t.Count > 0).ToList();
                Root.Set("announce-list", tiers.Count > 0 ? BNode.Of(tiers.Select(t => BNode.Of(t.Select(BNode.Of)))) : null);
            }
        }

        /// <summary>Web seeds.</summary>
        public List<string> UrlList
        {
            get { var n = Root["url-list"]; return n?.Kind == 's' ? (n.Str.Length > 0 ? new List<string> { n.Text } : new List<string>()) : n?.Kind == 'l' ? n.List.Select(Str).Where(x => x != null).Select(x => x!).ToList() : new List<string>(); }
            set { var l = value.Where(x => x.Length > 0).ToList(); Root.Set("url-list", l.Count == 0 ? null : BNode.Of(l.Select(BNode.Of))); }
        }

        /// <summary>The files: of v1 ("files" or one "length"), else of the v2 "file tree".</summary>
        public List<TorrentEntry> Files
        {
            get
            {
                var r = new List<TorrentEntry>();
                var files = Info["files"];
                if (files?.Kind == 'l')
                {
                    foreach (var f in files.List)
                    {
                        var p = f["path.utf-8"] ?? f["path"];
                        r.Add(new TorrentEntry { Path = p?.Kind == 'l' ? p.List.Select(x => x.Text).ToArray() : new[] { "?" }, Length = f["length"]?.Int ?? 0, Padding = (Str(f["attr"]) ?? "").Contains("p") || p?.List.FirstOrDefault()?.Text == ".pad" });
                    }
                    return r;
                }
                if (Info["length"] != null) { r.Add(new TorrentEntry { Path = new[] { Name }, Length = Info["length"]!.Int }); return r; }
                void walk(BNode d, List<string> path)
                {
                    foreach (var p in d.Dict)
                    {
                        if (p.Key.Length == 0) { r.Add(new TorrentEntry { Path = path.ToArray(), Length = p.Value["length"]?.Int ?? 0 }); continue; }
                        if (p.Value.Kind == 'd') walk(p.Value, path.Concat(new[] { p.Key }).ToList());
                    }
                }
                var tree = Info["file tree"];
                if (tree?.Kind == 'd') walk(tree, new List<string>());
                return r;
            }
        }

        /// <summary>Without the files that only fill the pieces.</summary>
        public long TotalSize => Files.Where(f => !f.Padding).Sum(f => f.Length);

        /// <summary>One file and no folder: the torrent's name is the name of the file.</summary>
        public bool Single => Info["files"] == null && (Info["length"] != null || Info["file tree"]?.Dict.Count == 1 && Info["file tree"]!.Dict[0].Value[""] != null);

        public string Magnet()
        {
            var b = new StringBuilder();
            if (HasV1) b.Append("xt=urn:btih:").Append(InfoHash);
            if (Version >= 2) b.Append(b.Length > 0 ? "&" : "").Append("xt=urn:btmh:1220").Append(InfoHashV2);
            b.Append("&dn=").Append(Uri.EscapeDataString(Name));
            var trackers = new List<string>();
            if (Announce.Length > 0) trackers.Add(Announce);
            trackers.AddRange(AnnounceList.SelectMany(t => t));
            foreach (var t in trackers.Distinct()) b.Append("&tr=").Append(Uri.EscapeDataString(t));
            return "magnet:?" + b;
        }

        public byte[] Save() => Root.Encode();

        /// <summary>Lines into tiers: an empty line begins the next tier.</summary>
        public static List<List<string>> Tiers(string text)
        {
            var r = new List<List<string>> { new List<string>() };
            foreach (var l in text.Replace("\r", "").Split('\n').Select(x => x.Trim()))
            {
                if (l.Length == 0) { if (r[r.Count - 1].Count > 0) r.Add(new List<string>()); continue; }
                r[r.Count - 1].Add(l);
            }
            return r.Where(t => t.Count > 0).ToList();
        }

        public static string TiersText(List<List<string>> tiers) => string.Join("\r\n\r\n", tiers.Select(t => string.Join("\r\n", t)));
    }
}
