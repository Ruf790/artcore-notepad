using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using ArtCore.Notepad.Core;

namespace ArtCore.Notepad
{
    sealed partial class MainWindow
    {
        readonly List<TorrentWindow> _torrents = new List<TorrentWindow>();
        public IReadOnlyList<TorrentWindow> Torrents => _torrents;

        /// <summary>A .torrent opens in its own window; false = it is not one, and opens as text.</summary>
        bool OpenTorrent(string path)
        {
            var open = _torrents.FirstOrDefault(x => Same(x.Path, path));
            if (open != null) { open.Activate(); return true; }
            TorrentFile t;
            try
            {
                if (new FileInfo(path).Length > 64 << 20) return false;
                t = TorrentFile.Load(File.ReadAllBytes(path));
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is FormatException) { return false; }
            void show()
            {
                var w = new TorrentWindow(this, path, t);
                w.Closed += (s, e) => _torrents.Remove(w);
                _torrents.Add(w);
                w.Show();
            }
            if (IsLoaded) show(); else Loaded += (s, e) => show();
            S.AddRecent(path);
            return true;
        }

        /// <summary>A text in a new tab that does not ask to be saved.</summary>
        public void ShowText(string text, string title)
        {
            var d = NewDoc(text, title);
            d.ForcedDirty = false;
            UpdateTab(d);
        }
    }
}
