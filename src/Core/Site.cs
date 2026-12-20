using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;

namespace ArtCore.Notepad.Core
{
    /// <summary>Which folder is the site of a file, and the address of the file in it.</summary>
    public static class SiteRun
    {
        static readonly string[] Public = { "public", "public_html", "www", "htdocs", "web" };

        /// <summary>The project's folder, or its "public" when the entry page is there.</summary>
        public static string Root(string folder, string file)
        {
            if (folder.Length == 0 || !Inside(folder, file)) return Path.GetDirectoryName(file) ?? "";
            if (!File.Exists(Path.Combine(folder, "index.php")) && !File.Exists(Path.Combine(folder, "index.html")))
                foreach (var p in Public)
                {
                    var d = Path.Combine(folder, p);
                    if ((File.Exists(Path.Combine(d, "index.php")) || File.Exists(Path.Combine(d, "index.html"))) && (file.Length == 0 || Inside(d, file) || !File.Exists(file))) return d;
                }
            return folder;
        }

        static bool Inside(string folder, string file) => file.Length == 0 || file.StartsWith(folder.TrimEnd('\\', '/') + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

        public static string Address(string site, string root, string file)
        {
            site = site.TrimEnd('/') + "/";
            if (file.Length == 0 || !Inside(root, file)) return site;
            var rel = file.Substring(root.TrimEnd('\\', '/').Length + 1).Split('\\', '/');
            return site + string.Join("/", rel.Select(Uri.EscapeDataString));
        }

        public static int FreePort(int from)
        {
            for (int p = from; p < from + 100; p++)
            {
                try { var l = new TcpListener(IPAddress.Loopback, p) { ExclusiveAddressUse = true }; l.Start(); l.Stop(); return p; }
                catch (SocketException) { }
            }
            return from;
        }

        public const string XdebugFlags = " -d opcache.jit=off -d xdebug.mode=debug -d xdebug.start_with_request=yes -d xdebug.client_host=127.0.0.1 -d xdebug.client_port=";
    }
}
