using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Controls;
using System.Windows.Shapes;
using ArtCore.Notepad.Core;

namespace ArtCore.Notepad
{
    /// <summary>An open tab: a text with its file, encoding and place. The text itself lives in a Scintilla document.</summary>
    sealed class Doc
    {
        public string Path = "", Title = "";
        public TextEnc Encoding = TextEnc.All[0];
        public Eol Eol = Eol.CrLf;
        public Language Lang = Languages.Plain;
        /// <summary>The language was chosen by hand: saving under another name does not change it.</summary>
        public bool LangChosen;
        public int TabSize = 4;
        public bool UseTabs;
        public bool ReadOnly, Pinned;
        /// <summary>Opened for a look: the next one takes this tab, a change or a double click makes it an ordinary one.</summary>
        public bool Preview;
        /// <summary>"welcome", "settings": a page of the program instead of a text; "" for the others.</summary>
        public string Page = "";
        public System.Windows.FrameworkElement? PageView;
        /// <summary>The path again when the tab shows a picture, "" for a text.</summary>
        public string Picture = "";
        /// <summary>A file of a server: Path is its copy here.</summary>
        public RemoteFile? Remote;

        /// <summary>The Scintilla document; zero until the tab is shown for the first time (quick start with many tabs).</summary>
        public IntPtr Ptr;
        public bool Loaded => Ptr != IntPtr.Zero;
        public bool Huge;
        public bool Dirty;
        /// <summary>The text differs from the disk although Scintilla's undo does not know it (restored from a backup, another encoding chosen).</summary>
        public bool ForcedDirty;
        /// <summary>Grows with every change of the text.</summary>
        public int Version = 1;
        public int SavedVersion, BackupVersion;
        public string Backup = "";
        /// <summary>Last write time of the file when the text was read or written (UTC ticks), 0 = no file yet.</summary>
        public long Stamp;
        /// <summary>A change on the disk that the user has been asked about already.</summary>
        public long AskedStamp;

        // the place in the text while the tab is not shown
        public int Caret, Anchor, FirstLine;
        public List<int> Folds = new List<int>(), Marks = new List<int>(), Breaks = new List<int>();
        /// <summary>For every one of Breaks: "?condition", "!text to write" or "".</summary>
        public List<string> BreakNotes = new List<string>();
        /// <summary>The same for the breakpoints in the loaded text, by the handle of the marker.</summary>
        public readonly Dictionary<int, string> NoteOf = new Dictionary<int, string>();

        /// <summary>What stands under a line (over the function in the next one) and behind a line; for the text of HintsVersion.</summary>
        public Dictionary<int, string> Lens = new Dictionary<int, string>(), Hints = new Dictionary<int, string>();
        public int HintsVersion = -1;

        // caches for this Version
        public string? Text;
        public int TextVersion = -1;
        public List<OutlineItem> Outline = new List<OutlineItem>();
        public string[] Words = new string[0];
        public int AnalysedVersion = -1;

        public List<Problem> Problems = new List<Problem>();
        public int CheckedVersion = -1;
        /// <summary>The version that was looked at, whether the check worked or not.</summary>
        public int TriedVersion = -1;

        /// <summary>Who wrote each line; for the text of BlameVersion. Null = not asked yet or not in a repository.</summary>
        public List<BlameLine>? Blame;
        public int BlameVersion = -1;

        /// <summary>The lines of the last commit; null = not a file of a repository.</summary>
        public string[]? Base;
        public bool BaseAsked;
        public List<LineChange> Changes = new List<LineChange>();

        // the tab on the strip
        public Border? Tab;
        public TextBlock? TabTitle, TabIcon, TabClose, TabPin;
        public Border? TabNote;
        public Ellipse? TabDot;

        public string Name => Remote != null ? Remote.Path.Substring(Remote.Path.LastIndexOf('/') + 1) : Path.Length > 0 ? System.IO.Path.GetFileName(Path) : Title;
        public bool IsDirty => Dirty || ForcedDirty;

        public static long StampOf(string path)
        {
            try { var f = new FileInfo(path); return f.Exists ? f.LastWriteTimeUtc.Ticks : 0; }
            catch (Exception) { return 0; }
        }
    }
}
