using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using ArtCore.Notepad.Core;

namespace ArtCore.Notepad
{
    // Said beside the code: how often a function is used (over it), what the values of a call mean (behind the line). The tags of a page that belong together.
    sealed partial class MainWindow
    {
        // ------------------------------------------------------------------ over the functions, behind the calls

        DateTime _hintsIndexed;
        string _hintsRoot = "";
        bool _hintsBusy, _hintsMore;

        /// <summary>After a pause in typing, after another tab. now = the project is read again whatever the time.</summary>
        async void ShowHints(bool now = false)
        {
            var d = Cur;
            if (d == null || !_ready) return;
            if (_hintsBusy) { _hintsMore = true; return; }
            _hintsBusy = true;
            try
            {
                bool on = d.Lang.Id == "php" && !d.Huge && d.Page.Length == 0 && d.Picture.Length == 0 && Sci.Length < 1 << 20 && !IsScratch(d);
                if (!on || !S.Lens && !S.ParamHints) { if (d.Lens.Count + d.Hints.Count > 0) { d.Lens.Clear(); d.Hints.Clear(); PutHints(d); } return; }
                var root = IndexRoot;
                bool project = root.Length > 0 && Directory.Exists(root);
                if (project && (now || root != _hintsRoot || (DateTime.UtcNow - _hintsIndexed).TotalSeconds > 60))
                {
                    await UpdateIndex();
                    _hintsRoot = root;
                    _hintsIndexed = DateTime.UtcNow;
                }
                if (Cur != d || !_ready) return;
                int version = d.Version;
                string text = TextOf(d), path = d.Path;
                bool lens = S.Lens, pars = S.ParamHints, whole = project && InProject(d);
                var php = Php;
                var (l, h) = await Task.Run(() =>
                {
                    var over = new Dictionary<int, string>();
                    if (lens)
                    {
                        var own = PhpUses.Count(text);
                        foreach (var x in ProjectIndex.Scan(text, "x.php"))
                        {
                            var key = PhpUses.KeyOf(x);
                            if (x.Js || key.Length == 0 || x.Line < 2 || x.Name.StartsWith("__") || over.ContainsKey(x.Line - 2)) continue;
                            int n = project ? _index.Uses(key, path, own) : own.TryGetValue(key, out var k) ? k : 0;
                            // a file outside the open folder: nobody knows who else calls it
                            if (n == 0 && !whole) continue;
                            bool many = x.Class.Length > 0 && _index.Find(x.Name).Where(y => y.Kind == "function" && y.Class.Length > 0).Select(y => y.Class).Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1;
                            over[x.Line - 2] = n == 0 ? Loc.T("lens.none") : (many ? "≈ " : "") + Loc.Plural("lens.count", n) + (whole ? "" : " " + Loc.T("lens.here"));
                        }
                    }
                    return (over, pars ? PhpHints.Find(text, php, project ? _index.Find : (Func<string, List<Definition>>?)null) : new Dictionary<int, string>());
                });
                if (!_ready || !_docs.Contains(d)) return;
                if (d.Version != version) { _hintsMore = true; return; }
                // over a line go its spaces, so that the words stand over the function
                var lines = text.Split('\n');
                d.Lens = l.ToDictionary(x => x.Key, x => Regex.Match(x.Key + 1 < lines.Length ? lines[x.Key + 1] : "", @"^[ \t]*").Value.Replace("\t", new string(' ', d.TabSize)) + x.Value);
                d.Hints = h;
                d.HintsVersion = version;
                PutHints(d);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidOperationException) { }
            finally
            {
                _hintsBusy = false;
                if (_hintsMore) { _hintsMore = false; _hintsTimer.Stop(); _hintsTimer.Start(); }
            }
        }

        readonly System.Windows.Threading.DispatcherTimer _hintsTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };

        /// <summary>Writes them into the document. What is read now stays where it is on the screen.</summary>
        void PutHints(Doc d)
        {
            if (!d.Loaded || !_docs.Contains(d)) return;
            var views = new[] { _ed1, _ed2 }.Where(v => v.Doc == d).Select(v => { int f = v.Sci.Int(M.GetFirstVisibleLine), top = v.Sci.Int(M.DocLineFromVisible, f); return (v, f, top, off: f - v.Sci.Int(M.VisibleFromDocLine, top)); }).ToList();
            With(d, s =>
            {
                int busy = _peekAt?.Doc == d ? _peekAt.Line : _ghost?.Doc == d ? _ghost.Line : -1, n = s.LineCount;
                for (int l = 0; l < n; l++)
                {
                    if (l == busy) continue;
                    if (d.Lens.TryGetValue(l, out var t)) SetLens(s, l, t);
                    else if (s.Int(M.AnnotationGetLines, l) > 0) s.Call(M.AnnotationSetText, l, 0);
                }
                s.Call(M.EOLAnnotationClearAll);
                foreach (var x in d.Hints) SetHint(s, x.Key, x.Value);
            });
            bool note = _noteDoc == d;
            if (note) { _noteLine = -1; _noteDoc = null; }
            foreach (var x in views) if (x.f > 0) { int f = x.v.Sci.Int(M.VisibleFromDocLine, x.top) + x.off; if (f != x.v.Sci.Int(M.GetFirstVisibleLine)) x.v.Sci.Call(M.SetFirstVisibleLine, f); }
            if (note) { if (_ghost?.Doc == d) LineNote(d, _ghost.Line, _ghost.First); else ShowBlame(); }
        }

        static void SetLens(SciWindow s, int line, string text) { s.Str(M.AnnotationSetText, line, text); s.Call(M.AnnotationSetStyle, line, EditorStyle.StyleHint); }
        static void SetHint(SciWindow s, int line, string text) { s.Str(M.EOLAnnotationSetText, line, "    " + text); s.Call(M.EOLAnnotationSetStyle, line, EditorStyle.StyleHint); }

        /// <summary>A line gives back the room that a declaration or a proposal had under it.</summary>
        void FreeUnder(Doc d, int line)
        {
            if (!_docs.Contains(d) || !d.Loaded) return;
            With(d, s =>
            {
                // the line may have moved meanwhile: everything that is not said over a function goes
                for (int l = 0, n = s.LineCount; l < n; l++)
                    if (s.Int(M.AnnotationGetLines, l) > (d.HintsVersion == d.Version && d.Lens.ContainsKey(l) ? 1 : 0) || l == line) s.Call(M.AnnotationSetText, l, 0);
                if (d.HintsVersion == d.Version && d.Lens.TryGetValue(line, out var t)) SetLens(s, line, t);
            });
        }

        /// <summary>A click on "7 places" over a function: the places.</summary>
        bool LensClick(EditorView v, int x, int y)
        {
            var d = v.Doc;
            var s = v.Sci;
            if (d == null || d.Lens.Count == 0) return false;
            int line = s.LineOf(s.Int(M.PositionFromPoint, x, y)), h = Math.Max(1, s.Int(M.TextHeight, 0));
            if (s.Int(M.AnnotationGetLines, line) != 1 || _peekAt?.Doc == d && _peekAt.Line == line || _ghost?.Doc == d && _ghost.Line == line) return false;
            int row = (y - s.Int(M.PointYFromPosition, 0, s.LineStart(line))) / h;
            if (row != s.Int(M.WrapCount, line)) return false;
            var over = ProjectIndex.Scan(TextOf(d), "x.php").FirstOrDefault(q => !q.Js && q.Line == line + 2 && PhpUses.KeyOf(q).Length > 0);
            if (over == null) return false;
            var said = d.Lens.TryGetValue(line, out var t) ? t : "";
            int left = Enumerable.Range(0, 4).Sum(m => s.Int(M.GetMarginWidthN, m)) - s.Int(M.GetXOffset);
            if (x < left || said.Length > 0 && x > left + s.Str(M.TextWidth, EditorStyle.StyleHint, said) + 12) return false;
            UseView(v);
            var _ = ShowPhpUses(over);
            return true;
        }

        internal async Task ShowPhpUses(Definition x)
        {
            if (_ffStop != null) { _ffStop.Cancel(); return; }
            var d = Cur!;
            var stop = _ffStop = new CancellationTokenSource();
            var open = _docs.Where(q => q.Path.Length > 0 && q.Loaded).ToDictionary(q => q.Path, TextOf, StringComparer.OrdinalIgnoreCase);
            var errors = new List<string>();
            var root = IndexRoot;
            string here = d.Path.Length > 0 ? d.Path : d.Title, text = TextOf(d), key = PhpUses.KeyOf(x);
            bool alone = root.Length == 0 || !Directory.Exists(root) || d.Path.Length == 0, whole = !alone && InProject(d);
            ShowResults(Loc.T("ff.searching"), new List<FileHit>());
            try
            {
                var hits = await Task.Run(() => (alone ? new[] { (here, text) } : ProjectTexts(root, "*.php;*.inc;*.phtml", open, stop.Token, errors))
                    .SelectMany(f => f.Item2.IndexOf(x.Name, StringComparison.OrdinalIgnoreCase) < 0 ? Enumerable.Empty<FileHit>() : PhpUses.Scan(f.Item2).Where(u => u.Key == key).Select(u => HitAt(f.Item1, f.Item2, u.Start, u.Length)))
                    .OrderBy(q => q.Path, StringComparer.OrdinalIgnoreCase).ThenBy(q => q.Line).ToList());
                ShowResults(hits.Count == 0 ? Loc.T(whole ? "lens.nobody" : "lens.nobodyHere", x.Title) : Loc.T("use.found", x.Name, hits.Count, hits.Select(q => q.Path).Distinct().Count()), hits, errors);
            }
            catch (OperationCanceledException) { ShowResults(Loc.T("ff.stopped"), new List<FileHit>()); }
            finally { _ffStop = null; }
        }

        // ------------------------------------------------------------------ tags

        static bool HasTags(Doc d) => d.Lang.Id == "html" || d.Lang.Id == "php" || d.Lang.Id == "xml";

        /// <summary>The end of a tag typed: its closing one is written behind the cursor; after "&lt;/" the name.</summary>
        bool TagTyped(SciWindow s, Doc d, char ch)
        {
            if (!S.CloseTags || !HasTags(d) || s.Length > 1 << 20 || ch != '>' && ch != '/') return false;
            int pos = s.Caret;
            if (ch == '/' && (pos < 2 || s.ByteAt(pos - 2) != '<')) return false;
            if (d.Lang.Id == "php" && InPhp(s, pos - 1)) return false;
            var t = TextOf(d);
            int at = Utf8Map.ToChar(t, pos);
            var add = ch == '>' ? HtmlTags.Close(t, at, d.Lang.Id == "xml") : HtmlTags.End(t, at, d.Lang.Id == "xml");
            if (add.Length == 0) return false;
            s.Str(M.InsertText, pos, add);
            if (ch == '/') s.Call(M.GotoPos, pos + Encoding.UTF8.GetByteCount(add));
            return true;
        }

        sealed class TagPair { public Doc Doc = null!; public int At, Other, Length, OtherLength; public bool Dirty; }
        TagPair? _tags;
        bool _tagsBusy;
        // the same change of the other tag is taken back together with the typed one
        readonly List<(Doc doc, int at, int other)> _tagsDone = new List<(Doc, int, int)>(), _tagsUndone = new List<(Doc, int, int)>();
        int _tagsMore;

        /// <summary>Something was typed, deleted or taken back.</summary>
        void TagsModified(Doc d, int pos, int length, bool insert, int kind)
        {
            if (_tagsBusy) return;
            if ((kind & C.SC_PERFORMED_UNDO) != 0)
            {
                _tags = null;
                if (_tagsDone.Count > 0 && _tagsDone[_tagsDone.Count - 1] is var x && x.doc == d && x.other == pos) { _tagsDone.RemoveAt(_tagsDone.Count - 1); _tagsUndone.Add(x); _tagsMore = M.Undo; }
                return;
            }
            if ((kind & C.SC_PERFORMED_REDO) != 0)
            {
                _tags = null;
                if (_tagsUndone.Count > 0 && _tagsUndone[_tagsUndone.Count - 1] is var x && x.doc == d && x.at == pos) { _tagsUndone.RemoveAt(_tagsUndone.Count - 1); _tagsDone.Add(x); _tagsMore = M.Redo; }
                return;
            }
            _tagsUndone.Clear();
            var p = _tags;
            if (p == null || p.Doc != d) return;
            bool inside = insert ? pos >= p.At && pos <= p.At + p.Length : pos >= p.At && pos + length <= p.At + p.Length;
            if (!inside) { if (pos < Math.Max(p.At + p.Length, p.Other + p.OtherLength)) _tags = null; return; }
            int by = insert ? length : -length;
            p.Length += by;
            if (p.Other > p.At) p.Other += by;
            p.Dirty = true;
            _tagsAt = pos;
        }

        int _tagsAt;

        /// <summary>Scintilla is quiet again: the other tag gets the same name.</summary>
        void TagsMoved(SciWindow s, Doc d)
        {
            if (_tagsBusy) return;
            if (_tagsMore != 0)
            {
                int m = _tagsMore;
                _tagsMore = 0;
                _tagsBusy = true;
                try
                {
                    int at = s.Caret, was = s.Length;
                    bool behind = m == M.Redo && _tagsDone.Count > 0 && _tagsDone[_tagsDone.Count - 1].other < at;
                    s.Call(m);
                    // the cursor stays at the typed letter, not at the other tag
                    if (m == M.Redo) s.Call(M.GotoPos, at + (behind ? s.Length - was : 0));
                }
                finally { _tagsBusy = false; }
                return;
            }
            if (!S.CloseTags || !HasTags(d) || s.Int(M.GetSelections) > 1 || s.Length > 1 << 20 || d.ReadOnly) { _tags = null; return; }
            var p = _tags;
            if (p != null && p.Dirty && p.Doc == d)
            {
                p.Dirty = false;
                var name = s.Range(p.At, p.At + p.Length);
                if (!Regex.IsMatch(name, @"^(?:[A-Za-z][\w:.-]*)?$")) { _tags = null; return; }
                _tagsBusy = true;
                try { s.Replace(p.Other, p.Other + p.OtherLength, name); } finally { _tagsBusy = false; }
                _tagsDone.Add((d, _tagsAt, p.Other));
                if (_tagsDone.Count > 500) _tagsDone.RemoveAt(0);
                if (p.Other < p.At) p.At += p.Length - p.OtherLength;
                p.OtherLength = p.Length;
                return;
            }
            int c = s.Caret;
            if (p != null && p.Doc == d && c >= p.At && c <= p.At + p.Length) return;
            _tags = null;
            // most places are not in the name of a tag: that is seen without reading the page
            int a = c;
            bool part(byte b) => b >= 'a' && b <= 'z' || b >= 'A' && b <= 'Z' || b >= '0' && b <= '9' || b == '-' || b == ':' || b == '_' || b == '.';
            while (a > 0 && c - a < 80 && part(s.ByteAt(a - 1))) a--;
            if (a == 0 || s.ByteAt(a - 1) != '<' && !(s.ByteAt(a - 1) == '/' && a > 1 && s.ByteAt(a - 2) == '<')) return;
            if (d.Lang.Id == "php" && InPhp(s, a)) return;
            var t = TextOf(d);
            var r = HtmlTags.Partner(t, Utf8Map.ToChar(t, c), d.Lang.Id == "xml");
            if (r == null) return;
            var map = new Utf8Map(t);
            _tags = new TagPair { Doc = d, At = map.ToByte(r.Value.at), Other = map.ToByte(r.Value.other), Length = r.Value.length, OtherLength = r.Value.length };
        }
    }
}
