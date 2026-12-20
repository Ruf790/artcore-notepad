using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using ArtCore.Notepad.Core;

namespace ArtCore.Notepad
{
    /// <summary>All the places where a name stands, with ticks: nothing is written before the button is pressed.</summary>
    sealed class RenameWindow : Dialog
    {
        public readonly List<(Occurrence o, CheckBox box)> Rows = new List<(Occurrence, CheckBox)>();
        public List<Occurrence>? Chosen;
        readonly Button _go;

        public RenameWindow(Window owner, string from, string to, string root, List<Occurrence> all, bool clash) : base(owner, Loc.T("ren.title", from, to), 820)
        {
            var note = Ui.Label(Loc.T(all.Any(o => o.Doubt) ? "ren.doubt" : "ren.sure"), "muted", 12);
            note.TextWrapping = TextWrapping.Wrap;
            Body.Children.Add(note);
            if (clash) { var c = Ui.Label(Loc.T("ren.clash", to), "error", 12.5); c.TextWrapping = TextWrapping.Wrap; c.Margin = new Thickness(0, 6, 0, 0); Body.Children.Add(c); }
            var list = new ListBox { Height = Math.Min(460, 60 + all.Count * 26), Margin = new Thickness(-6, 8, -6, 0) };
            _go = Ui.TextButton("", () => { Chosen = Rows.Where(r => r.box.IsChecked == true).Select(r => r.o).ToList(); Close(); }, true);
            foreach (var f in all.GroupBy(o => o.Path))
            {
                var head = Ui.Label(root.Length > 0 && f.Key.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? f.Key.Substring(root.Length).TrimStart('\\') : Path.GetFileName(f.Key), "accent");
                head.FontWeight = FontWeights.SemiBold;
                var mine = f.ToList();
                var all_ = new ListBoxItem { Content = head, Cursor = System.Windows.Input.Cursors.Hand, ToolTip = Loc.T("ren.file") };
                all_.PreviewMouseLeftButtonUp += (s, e) => { var r = Rows.Where(x => mine.Contains(x.o)).ToList(); bool on = r.Any(x => x.box.IsChecked != true); foreach (var x in r) x.box.IsChecked = on; Count(); };
                list.Items.Add(all_);
                foreach (var o in mine)
                {
                    var t = new TextBlock { FontFamily = new System.Windows.Media.FontFamily("Consolas"), TextTrimming = TextTrimming.CharacterEllipsis };
                    var l = new System.Windows.Documents.Run(o.Line.ToString().PadLeft(5) + "  ");
                    l.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "c.muted");
                    t.Inlines.Add(l);
                    t.Inlines.Add(new System.Windows.Documents.Run(o.Text));
                    var c = new CheckBox { IsChecked = !o.Doubt, Content = t, Focusable = false };
                    c.Click += (s, e) => Count();
                    Rows.Add((o, c));
                    list.Items.Add(new ListBoxItem { Content = c });
                }
            }
            Body.Children.Add(list);
            Buttons.Children.Add(_go);
            Buttons.Children.Add(Ui.TextButton(Loc.T("cancel"), Close));
            Body.Children.Add(Buttons);
            Count();
        }

        void Count()
        {
            int n = Rows.Count(r => r.box.IsChecked == true);
            _go.Content = Loc.Plural("ren.go", n);
            _go.IsEnabled = n > 0;
        }
    }

    // A name changed everywhere, the text put in order, abbreviations of HTML and CSS.
    sealed partial class MainWindow
    {
        /// <summary>The self-test types the new name by itself.</summary>
        internal static Func<string, string?>? AutoName;
        internal static Func<RenameWindow, List<Occurrence>?>? AutoRename;

        async Task RenameSymbol()
        {
            if (!Editable()) return;
            var d = Cur!;
            if (d.Lang.Lexer.Length == 0 || d.Huge) { Say(Loc.T("ren.no")); return; }
            var text = TextOf(d);
            int pos = Utf8Map.ToChar(text, Sci.Caret);
            string key = d.Path.Length > 0 ? d.Path : d.Title, old;
            PhpName? php = null;
            if (d.Lang.Id == "php" && InPhp(Sci, Sci.Caret + 1))
            {
                php = PhpName.At(text, pos);
                if (php == null) { Say(Loc.T("ren.no")); return; }
                old = php.Name;
            }
            else old = WordHere();
            if (!PhpName.Good(old)) { Say(Loc.T("goto.noWord")); return; }
            var name = AutoName != null ? AutoName(old) : InputWindow.Ask(this, Loc.T("ren.ask", old), old);
            if (name == null) return;
            name = name.Trim().TrimStart('$');
            if (name == old) return;
            if (!PhpName.Good(name)) { Info(Loc.T("ren.bad", name)); return; }
            List<Occurrence> all;
            bool clash;
            if (php != null && php.Local) { all = php.Find(text, key); clash = php.Named(name).Find(text, key).Count > 0; }
            else
            {
                Say(Loc.T("goto.looking"));
                var open = _docs.Where(x => x.Path.Length > 0 && x.Remote == null && (x.Loaded || x.Backup.Length > 0)).ToDictionary(x => x.Path, TextOf, StringComparer.OrdinalIgnoreCase);
                var own = php == null ? OwnWords(d, text, old, key) : null;
                var root = IndexRoot;
                var masks = php != null ? "*.php;*.inc;*.phtml;*.php5" : "*" + System.IO.Path.GetExtension(d.Path);
                bool folder = d.Remote == null && d.Path.Length > 0 && root.Length > 0 && (php != null || System.IO.Path.GetExtension(d.Path).Length > 1);
                (all, clash) = await Task.Run(() =>
                {
                    var r = own ?? php!.Find(text, key);
                    bool c = php != null && php.Named(name).Find(text, key).Any(o => !o.Doubt);
                    if (!folder) return (r, c);
                    foreach (var f in new FolderSearch { Root = root, Masks = masks }.EnumerateFiles(CancellationToken.None))
                    {
                        if (Same(f, d.Path)) continue;
                        if (!open.TryGetValue(f, out var t))
                            try
                            {
                                if (new FileInfo(f).Length > 4 << 20) continue;
                                var data = TextFile.ReadShared(f);
                                if (TextFile.LooksBinary(data)) continue;
                                t = TextFile.Detect(data).Decode(data);
                            }
                            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { continue; }
                        if (php != null) { r.AddRange(php.Find(t, f)); c |= php.Named(name).Find(t, f).Any(o => !o.Doubt); }
                        else r.AddRange(Words(t, old, f));
                        if (r.Count > 20000) break;
                    }
                    return (r, c);
                });
                _stMsg.Text = "";
                if (Cur != d || TextOf(d) != text) return;
            }
            if (all.Count == 0) { Say(Loc.T("ren.no")); return; }
            var w = new RenameWindow(this, old, name, S.Folder, all, clash);
            List<Occurrence>? go;
            if (AutoRename != null) go = AutoRename(w); else { w.ShowDialog(); go = w.Chosen; }
            if (go == null || go.Count == 0) return;
            int files = 0, n = 0;
            var errors = new List<string>();
            foreach (var f in go.GroupBy(o => o.Path))
                try { n += Apply(f.Key, f.OrderByDescending(o => o.Start).ToList(), old, name); files++; }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { errors.Add(Path.GetFileName(f.Key) + ": " + ex.Message); }
            _backupTimer.Start();
            if (errors.Count > 0) Info(Loc.T("ren.done", n, files) + "  " + string.Join("  ", errors)); else Say(Loc.T("ren.done", n, files));
        }

        /// <summary>An open text changes in its tab, with undo; the others on the disk, their old text goes to the history of versions.</summary>
        int Apply(string path, List<Occurrence> l, string old, string name)
        {
            var d = _docs.FirstOrDefault(x => Same(x.Path, path) || x.Path.Length == 0 && x.Title == path);
            if (d != null && (d.Loaded || d.Backup.Length > 0))
            {
                if (d.ReadOnly) throw new IOException(Loc.T("edit.readonly"));
                var t = TextOf(d);
                if (l.Any(o => o.Start + o.Length > t.Length || !Same(t.Substring(o.Start, o.Length), old))) throw new IOException(Loc.T("ren.moved"));
                var map = new Utf8Map(t);
                var bytes = l.OrderBy(o => o.Start).Select(o => (a: map.ToByte(o.Start), b: map.ToByte(o.Start + o.Length))).Reverse().ToList();
                With(d, s =>
                {
                    s.Call(M.BeginUndoAction);
                    foreach (var x in bytes) s.Replace(x.a, x.b, name);
                    s.Call(M.EndUndoAction);
                });
                // the hidden window sends no notifications
                d.Version++;
                if (_ed1.Doc != d && _ed2.Doc != d) { d.Dirty = true; UpdateTab(d); }
                return l.Count;
            }
            var data = TextFile.ReadShared(path);
            var f = TextFile.FromBytes(data);
            var b = new StringBuilder(f.Text);
            foreach (var o in l)
            {
                if (o.Start + o.Length > f.Text.Length || !Same(f.Text.Substring(o.Start, o.Length), old)) throw new IOException(Loc.T("ren.moved"));
                b.Remove(o.Start, o.Length).Insert(o.Start, name);
            }
            if (f.Lossy) throw new IOException(Loc.T("files.lossy"));
            if (!f.Encoding.CanEncode(b.ToString())) throw new IOException(Loc.T("files.cantEncode", f.Encoding.Title));
            FileHistory.Add(path, data);
            TextFile.Save(path, b.ToString(), f.Encoding);
            return l.Count;
        }

        static List<Occurrence> Words(string text, string word, string path)
        {
            var hits = new List<FileHit>();
            FolderSearch.FindIn(path, text, new Regex(@"(?<![\p{L}\p{N}_$])" + Regex.Escape(word) + @"(?![\p{L}\p{N}_$])"), hits);
            return hits.Select(h => new Occurrence { Path = path, Start = h.Index, Length = h.MatchLength, Line = h.Line, Text = h.Text, Doubt = true }).ToList();
        }

        /// <summary>The word in this text: in strings and comments it is only a suspicion.</summary>
        List<Occurrence> OwnWords(Doc d, string text, string word, string path)
        {
            var r = Words(text, word, path);
            Sci.Call(M.Colourise, 0, -1);
            var map = new Utf8Map(text);
            foreach (var o in r)
            {
                var k = d.Lang.Styles.TryGetValue(Sci.Int(M.GetStyleIndexAt, map.ToByte(o.Start)), out var tok) ? tok : Tok.Text;
                o.Doubt = k == Tok.String || k == Tok.Comment;
            }
            return r;
        }

        // ------------------------------------------------------------------ format

        void FormatText()
        {
            if (!Editable()) return;
            var d = Cur!;
            if (!Formatter.Can(d.Lang)) { Say(Loc.T("fmt.no", d.Lang.Id == "txt" ? Loc.T("lang.text") : d.Lang.Title)); return; }
            var old = TextOf(d);
            string t;
            try { t = Formatter.Format(d.Lang, old, d.UseTabs ? "\t" : new string(' ', d.TabSize), TextFile.EolString(d.Eol)); }
            catch (FormatException ex) { Info(Loc.T("fmt.failed", ex.Message)); return; }
            if (t == old) { Say(Loc.T("fmt.same")); return; }
            var s = Sci;
            var a = LineOps.Split(old);
            var b = LineOps.Split(t);
            int line = s.CaretLine, first = s.Int(M.GetFirstVisibleLine);
            if (a.Count != b.Count) s.ReplaceAllText(t);
            else
            {
                // only the lines that changed: bookmarks and breakpoints stay where they are
                s.Call(M.BeginUndoAction);
                for (int i = 0; i < a.Count && i < s.LineCount; i++) if (a[i] != b[i]) s.Replace(s.LineStart(i), s.LineEnd(i), b[i]);
                s.Call(M.EndUndoAction);
            }
            s.Call(M.GotoPos, s.Int(M.GetLineIndentPosition, Math.Min(line, s.LineCount - 1)));
            s.Call(M.SetFirstVisibleLine, first);
            Say(Loc.T("fmt.done"));
        }

        // ------------------------------------------------------------------ Emmet

        bool EmmetKey()
        {
            if (!S.Emmet) return false;
            var lang = SnippetLang();
            bool css = lang == "css" || lang == "scss";
            if (!css && lang != "html" && lang != "xml") return false;
            var s = Sci;
            int pos = s.Caret;
            var line = s.Range(s.LineStart(s.CaretLine), pos);
            string a;
            string? text;
            if (css)
            {
                a = Regex.Match(line, @"(?<=^|[\s;{])[a-z][a-z0-9.#-]*$").Value;
                if (a.Length == 0) return false;
                // "a" of a selector is not a property: only between { and }
                int k = s.LineStart(s.CaretLine) + Encoding.UTF8.GetByteCount(line.Substring(0, line.Length - a.Length)), depth = 0;
                for (int i = k - 1; i >= 0 && i > k - 20000; i--) { var c = s.ByteAt(i); if (c == '}') depth--; else if (c == '{' && ++depth > 0) break; }
                if (depth <= 0) return false;
                text = Emmet.Css(a);
            }
            else
            {
                a = Emmet.Before(line);
                text = Emmet.Html(a);
            }
            if (text == null) return false;
            Insert(text, pos - Encoding.UTF8.GetByteCount(a), pos);
            return true;
        }
    }
}
