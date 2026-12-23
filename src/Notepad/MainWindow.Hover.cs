using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ArtCore.Notepad.Core;

namespace ArtCore.Notepad
{
    // Over the text: what a function does (the pointer rests on its name), its code under the line (Alt+F12), what a changed line was in the last commit.
    sealed partial class MainWindow
    {
        // ------------------------------------------------------------------ a card beside a place of the text

        Popup? _card;
        /// <summary>A card with buttons stays until Esc, a click or typing; the one of a name goes with the pointer.</summary>
        bool _cardStays;
        DateTime _cardAt;
        readonly DispatcherTimer _cardTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };

        /// <summary>Below the line of this place, or above it when there is no room.</summary>
        void ShowCard(SciWindow s, int pos, FrameworkElement content, bool stays)
        {
            CloseCard();
            double dpi = PresentationSource.FromVisual(this)?.CompositionTarget.TransformFromDevice.M22 ?? 1;
            int h = s.Int(M.TextHeight, 0);
            var p = new Native.POINT { X = Math.Max(4, s.Int(M.PointXFromPosition, 0, pos)), Y = s.Int(M.PointYFromPosition, 0, pos) };
            Native.ClientToScreen(s.Handle, ref p);
            var box = new Border { Child = content, MaxWidth = 700, MaxHeight = 440, CornerRadius = new CornerRadius(8) }.Bg("panel").Line(new Thickness(1));
            TextElement.SetFontSize(box, 12.5);
            var line = new Rect(p.X * dpi, p.Y * dpi - 2, 1, h * dpi + 4);
            _card = new Popup { Child = box, Placement = PlacementMode.Bottom, PlacementRectangle = line, StaysOpen = true, AllowsTransparency = true, Focusable = false };
            _card.Placement = PlacementMode.Custom;
            _card.CustomPopupPlacementCallback = (size, target, offset) => new[] { new CustomPopupPlacement(new Point(0, target.Height), PopupPrimaryAxis.Horizontal), new CustomPopupPlacement(new Point(0, -size.Height), PopupPrimaryAxis.Horizontal) };
            box.MouseLeave += (o, e) => { if (!_cardStays) LeaveCard(); };
            _cardStays = stays;
            _cardAt = DateTime.UtcNow;
            _card.IsOpen = true;
        }

        void CloseCard()
        {
            _cardTimer.Stop();
            if (_card == null) return;
            var c = _card;
            _card = null;
            c.IsOpen = false;
            c.Child = null;
        }

        /// <summary>The pointer went from the word: maybe it is on its way into the card.</summary>
        void LeaveCard()
        {
            if (_card == null || _cardStays) return;
            _cardTimer.Stop();
            _cardTimer.Tick -= CardTime;
            _cardTimer.Tick += CardTime;
            _cardTimer.Start();
        }

        void CardTime(object? s, EventArgs e)
        {
            _cardTimer.Stop();
            if (_card?.Child is FrameworkElement f && !f.IsMouseOver) CloseCard();
        }

        /// <summary>The text moved, changed or was clicked. What moved the text to show the card does not close it.</summary>
        void CardOff() { if (_card != null && (DateTime.UtcNow - _cardAt).TotalMilliseconds > 400) CloseCard(); }

        // ------------------------------------------------------------------ what the name at this place is

        /// <summary>The declarations that the word may mean, the most certain first. Kind "php" = a part of PHP itself.</summary>
        List<Definition> NamesAt(SciWindow s, int pos)
        {
            var r = new List<Definition>();
            var d = Cur!;
            if (!MayStyle(d) || s.Length > 2 << 20 || pos < 0) return r;
            if (StyleAt(s, pos) is string css && css.Length > 0) return StylesOf(css);
            if (InScript(s, pos)) return s.Int(M.WordEndPosition, pos, 1) - s.Int(M.WordStartPosition, pos, 1) < 2 ? r : ScriptsAt(s, pos).Take(20).ToList();
            if (d.Lang.Id != "php") return r;
            int a = s.Int(M.WordStartPosition, pos, 1), b = s.Int(M.WordEndPosition, pos, 1);
            if (b - a < 2) return r;
            if (!InPhp(s, a + 1)) return r;
            if (d.Lang.Styles.TryGetValue(s.Int(M.GetStyleIndexAt, a), out var tok) && (tok == Tok.String || tok == Tok.Comment)) return r;
            bool arrow = a > 1 && (s.Range(a - 2, a) == "->" || s.Range(a - 2, a) == "::"), call = s.ByteAt(b) == '(';
            var w = s.Range(a, b).TrimStart('$');
            if (arrow && MemberAt(s, pos) is PhpMember m)
            {
                r.Add(new Definition { Name = m.Name, Class = m.Class, Path = m.Path, Line = m.Line, Kind = m.Path.Length == 0 ? "php" : m.Kind == 'm' ? "function" : m.Kind == 'c' ? "const" : "property", Signature = m.Kind == 'm' ? (m.Path.Length == 0 ? m.Class + "::" : "") + m.Signature : m.Kind == 'c' ? m.Class + "::" + m.Name : (m.Type.Length > 0 ? m.Type + " " : "") + "$" + m.Name });
                return r;
            }
            if (!arrow && (s.ByteAt(a) == '$' || a > 0 && s.ByteAt(a - 1) == '$')) return r;                   // a variable
            bool fits(Definition x) => !x.Js && (arrow ? x.Class.Length > 0 && (call ? x.Kind == "function" : x.Kind == "const") : call && !Regex.IsMatch(s.Range(Math.Max(0, a - 8), a), @"\bnew\s+\\?$") ? x.Kind == "function" && x.Class.Length == 0 || x.Kind != "function" && x.Kind != "const" || Own(s, a) : x.Kind != "function" && x.Class.Length == 0 || Own(s, a));
            r.AddRange(ProjectIndex.Scan(TextOf(d), "x.php").Where(x => Same(x.Name, w) && fits(x)).Select(x => { x.Path = d.Path; return x; }));
            r.AddRange(_index.Find(w).Where(x => !Same(x.Path, d.Path) && fits(x)));
            if (r.Count == 0)
            {
                if (arrow) r.AddRange(Php.Methods(w).Take(3).Select(x => new Definition { Name = w, Kind = "php", Signature = x }));
                else if (call && Php.Get(w) is string f) r.Add(new Definition { Name = w, Kind = "php", Signature = f });
            }
            return r.Take(20).ToList();
        }

        /// <summary>The name stands in its own declaration: "function name(".</summary>
        static bool Own(SciWindow s, int a) => Regex.IsMatch(s.Range(Math.Max(0, a - 14), a), @"\bfunction\s+&?$", RegexOptions.IgnoreCase);

        /// <summary>The text of a file as it is in its tab, or on the disk.</summary>
        string? TextFrom(string path)
        {
            var d = path.Length == 0 ? Cur : _docs.FirstOrDefault(x => Same(x.Path, path));
            if (d != null && (d.Loaded || d == Cur)) return TextOf(d);
            try { return new FileInfo(path).Length > 4 << 20 ? null : TextFile.FromBytes(TextFile.ReadShared(path)).Text; }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException) { return null; }
        }

        // ------------------------------------------------------------------ the pointer rests on a name

        bool NameTip(EditorView v, int pos)
        {
            if (!S.PhpTips || v != _view || v.Doc == null || _peekAt != null && IsOverPeek()) return false;
            FreshIndex();
            var l = NamesAt(v.Sci, pos);
            if (l.Count == 0) return false;
            ShowCard(v.Sci, v.Sci.Int(M.WordStartPosition, pos, 1), NameCard(l), false);
            return true;
        }

        static TextBlock Line(string text, string color = "text") { var t = Ui.Label(text, color); t.TextWrapping = TextWrapping.Wrap; t.TextTrimming = TextTrimming.None; return t; }

        /// <summary>A signature in the colours of the code.</summary>
        static TextBlock Code(string sig)
        {
            var t = Line("");
            t.FontFamily = new FontFamily(App.Settings.Font);
            t.FontSize = 13;
            bool first = true;
            foreach (Match m in Regex.Matches(sig, @"\$\w+|'[^']*'|""[^""]*""|[\w\\]+|\s+|."))
            {
                var r = new Run(m.Value);
                int end = m.Index + m.Length;
                string color = m.Value[0] == '$' ? "variable" : m.Value[0] == '\'' || m.Value[0] == '"' ? "string" : char.IsDigit(m.Value[0]) ? "number"
                             : !(char.IsLetter(m.Value[0]) || m.Value[0] == '_' || m.Value[0] == '\\') ? "operator" : first && end < sig.Length && sig[end] == '(' ? "function" : "type";
                if (color == "function") first = false;
                r.SetResourceReference(TextElement.ForegroundProperty, "c." + color);
                t.Inlines.Add(r);
            }
            return t;
        }

        FrameworkElement NameCard(List<Definition> all)
        {
            var p = new StackPanel { Margin = new Thickness(14, 10, 14, 10) };
            foreach (var x in all.Take(3))
            {
                if (p.Children.Count > 0) p.Children.Add(new Border { Height = 1, Margin = new Thickness(0, 9, 0, 9) }.Bg("border"));
                bool cls = x.Kind != "css" && x.Kind != "variable" && x.Kind != "function" && x.Kind != "php" && x.Kind != "const" && x.Kind != "property";
                p.Children.Add(Code(cls ? x.Kind + " " + x.Name : x.Kind == "function" ? x.Title : x.Signature.Length > 0 ? x.Signature : (x.Class.Length > 0 ? x.Class + "::" : "") + x.Name));
                if (x.Kind == "css") { var rule = Rule(x); if (rule.Length > 0) { var o = Code(rule); o.Margin = new Thickness(0, 6, 0, 0); p.Children.Add(o); } }
                var doc = x.Kind != "css" && x.Kind != "php" && TextFrom(x.Path) is string text ? PhpDoc.Parse(PhpDoc.Above(text, x.Line)) : new PhpDoc();
                if (doc.IsDeprecated) { var o = Line(Loc.T("hover.deprecated") + (doc.Deprecated.Length > 0 ? ": " + doc.Deprecated : ""), "error"); o.Margin = new Thickness(0, 6, 0, 0); p.Children.Add(o); }
                if (doc.Summary.Length > 0) { var o = Line(doc.Summary.Length > 900 ? doc.Summary.Substring(0, 900) + "…" : doc.Summary); o.Margin = new Thickness(0, 6, 0, 0); o.LineHeight = 18; p.Children.Add(o); }
                void row(string name, string type, string about)
                {
                    var o = Line("");
                    o.Margin = new Thickness(0, 3, 0, 0);
                    void run(string s, string color, bool mono) { if (s.Length == 0) return; var r = new Run(s); if (mono) r.FontFamily = new FontFamily(S.Font); r.SetResourceReference(TextElement.ForegroundProperty, "c." + color); o.Inlines.Add(r); }
                    run(name, name.StartsWith("$") ? "variable" : "muted", name.StartsWith("$"));
                    run(type.Length > 0 ? "  " + type : "", "type", true);
                    run(about.Length > 0 ? "  " + about : "", "text", false);
                    p.Children.Add(o);
                }
                int before = p.Children.Count;
                foreach (var a in doc.Params.Where(a => a.text.Length > 0 || a.type.Length > 0).Take(12)) row(a.name, a.type, a.text);
                if (doc.ReturnText.Length > 0 || doc.Return.Length > 0) row(Loc.T("hover.returns"), doc.Return, doc.ReturnText);
                foreach (var a in doc.Throws.Take(4)) row(Loc.T("hover.throws"), "", a);
                if (p.Children.Count > before) ((FrameworkElement)p.Children[before]).Margin = new Thickness(0, 8, 0, 0);
                var foot = new DockPanel { Margin = new Thickness(0, 8, 0, 0), LastChildFill = false };
                TextBlock link(string title, Action a) { var t = Ui.Label(title, "accent", 12); t.Cursor = Cursors.Hand; t.MouseLeftButtonUp += (s, e) => { CloseCard(); a(); }; return t; }
                if (x.Kind == "php") foot.Children.Add(link(Loc.T("cmd.manual").TrimEnd('…'), () => Manual(x.Name)));
                else
                {
                    foot.Children.Add(link((x.Path.Length > 0 ? Path.GetFileName(x.Path) : Cur!.Name) + ":" + x.Line, () => GoTo(x)));
                    if (x == all[0]) { var k = Ui.KeyCap(_cmd["peek"].Keys); k.Margin = new Thickness(12, 0, 6, 0); if (_cmd["peek"].Keys.Length > 0) { foot.Children.Add(k); foot.Children.Add(Ui.Label(Loc.T("hover.peek"), "muted", 12)); } }
                }
                p.Children.Add(foot);
            }
            if (all.Count > 3) { var o = Ui.Label(Loc.T("hover.more", all.Count - 3), "muted", 12); o.Margin = new Thickness(0, 8, 0, 0); p.Children.Add(o); }
            return new ScrollViewer { Content = p, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        }

        /// <summary>What stands in the brackets of a rule, at most a dozen lines.</summary>
        string Rule(Definition x)
        {
            var t = TextFrom(x.Path);
            if (t == null) return "";
            int at = LineStart(t, x.Line), a = t.IndexOf('{', at), b = a < 0 ? -1 : t.IndexOf('}', a);
            if (b < 0) return "";
            var l = Regex.Replace(t.Substring(a + 1, Math.Min(b - a - 1, 2000)), @"/\*.*?\*/", "", RegexOptions.Singleline).Split('\n', ';').Select(y => y.Trim()).Where(y => y.Length > 0).Select(y => y.EndsWith("{") ? y : y + ";").ToList();
            return string.Join("\n", l.Take(12)) + (l.Count > 12 ? "\n…" : "");
        }

        void GoTo(Definition x)
        {
            Remember_Place();
            if (x.Path.Length > 0 && !Same(x.Path, Cur!.Path) && Open(x.Path) == null) return;
            Sci.GoToLine(x.Line - 1);
            // on the name: Shift+F12 goes on from here
            var line = Sci.LineText(x.Line - 1);
            var at = System.Text.RegularExpressions.Regex.Match(line, @"(?<![\w$-])" + System.Text.RegularExpressions.Regex.Escape(x.Name) + @"(?![\w-])");
            if (at.Success && x.Name.Length > 0) Sci.Call(M.GotoPos, Sci.LineStart(x.Line - 1) + Encoding.UTF8.GetByteCount(line.Substring(0, at.Index)) + (x.Kind == "css" ? 1 : 0));
            _view.FocusEditor();
        }

        /// <summary>The same card from the keyboard, for the word at the cursor.</summary>
        void HoverHere()
        {
            var l = NamesAt(Sci, Sci.Caret);
            if (l.Count == 0) { Say(Loc.T("goto.noWord")); return; }
            ShowCard(Sci, Sci.Int(M.WordStartPosition, Sci.Caret, 1), NameCard(l), true);
        }

        // ------------------------------------------------------------------ Alt+F12: the declaration under the line

        sealed class PeekPlace { public Doc Doc = null!; public int Line; public List<Definition> All = new List<Definition>(); public int At; }

        readonly EditorView _peek = new EditorView(false) { Visibility = Visibility.Collapsed, VerticalAlignment = VerticalAlignment.Top };
        PeekPlace? _peekAt;
        const int PeekLines = 13;

        bool IsOverPeek() { Native.GetCursorPos(out var p); return _peek.IsVisible && Native.GetWindowRect(_peek.Sci.Handle, out var r) && p.X >= r.Left && p.X < r.Right && p.Y >= r.Top && p.Y < r.Bottom; }

        async void Peek()
        {
            // pressed again: the next one of several
            if (_peekAt != null && _peekAt.Doc == Cur && _peekAt.All.Count > 1) { _peekAt.At = (_peekAt.At + 1) % _peekAt.All.Count; ShowPeek(); return; }
            if (_peekAt != null) { ClosePeek(); return; }
            var d = Cur!;
            int pos = Sci.Caret, version = d.Version;
            await UpdateIndex();
            _types = null;
            if (Cur != d || d.Version != version || Sci.Caret != pos) return;
            var l = NamesAt(Sci, pos).Where(x => x.Kind != "php").ToList();
            if (l.Count == 0)
            {
                if (NamesAt(Sci, pos).Count > 0) HoverHere(); else Say(WordHere().Length > 0 ? Loc.T("goto.notFound", WordHere()) : Loc.T("goto.noWord"));
                return;
            }
            _peekAt = new PeekPlace { Doc = d, Line = Sci.CaretLine, All = l };
            ShowPeek();
        }

        void ShowPeek()
        {
            var k = _peekAt!;
            var x = k.All[k.At];
            var text = TextFrom(x.Path);
            if (text == null) { ClosePeek(); Info(Loc.T("open.gone", x.Path)); return; }
            CloseCard();
            DropGhost();
            // empty lines under the line make room; the first of them has the name of the file
            string keys(string id) => _cmd[id].Keys;
            var head = "   " + (x.Path.Length > 0 ? Where(x.Path) is var w && w.Length > 0 ? w + "\\" + Path.GetFileName(x.Path) : Path.GetFileName(x.Path) : k.Doc.Name) + ":" + x.Line + (k.All.Count > 1 ? "   " + Loc.T("peek.of", k.At + 1, k.All.Count, keys("peek")) : "") + "   " + Loc.T("peek.keys", keys("definition"));
            Sci.Str(M.AnnotationSetText, k.Line, head + string.Concat(Enumerable.Repeat("\n", PeekLines)));
            Sci.Call(M.AnnotationSetStyle, k.Line, EditorStyle.StyleNote);
            var p = _peek.Sci;
            var lang = Languages.Detect(x.Path.Length > 0 ? x.Path : k.Doc.Name);
            if (lang == Languages.Plain) lang = k.Doc.Lang;
            p.Call(M.SetReadOnly, 0);
            p.Load(text);
            EditorStyle.Document(p, new Doc { Lang = lang, TabSize = k.Doc.TabSize }, S, false);
            EditorStyle.Apply(p, Ui.Theme, lang, S, false);
            p.Call(M.Colourise, 0, -1);
            for (int i = 0; i < 128; i++) p.Call(M.StyleSetBack, i, SciWindow.Bgr(Ui.Theme["panel"]));
            foreach (var m in new[] { EditorStyle.MarginMarks, EditorStyle.MarginChanges, EditorStyle.MarginFold }) p.Call(M.SetMarginWidthN, m, 0);
            p.Call(M.SetWrapMode, C.SC_WRAP_NONE);
            p.Call(M.SetReadOnly, 1);
            Grid.SetColumn(_peek, _view == _ed1 ? 0 : 2);
            _peek.Visibility = Visibility.Visible;
            // the line stays on the screen together with its declaration
            int top = Sci.Int(M.VisibleFromDocLine, k.Line), first = Sci.Int(M.GetFirstVisibleLine), page = Sci.Int(M.LinesOnScreen);
            if (top - first + PeekLines + 2 > page) Sci.Call(M.SetFirstVisibleLine, Math.Max(0, top - Math.Max(1, page - PeekLines - 3)));
            PlacePeek();
            UpdateLayout();
            p.Call(M.GotoLine, x.Line - 1);
            p.Call(M.SetFirstVisibleLine, Math.Max(0, p.Int(M.VisibleFromDocLine, x.Line - 1) - 1));
            p.Call(M.SetXOffset, 0);
            _view.FocusEditor();
        }

        /// <summary>The window of the declaration goes with the line when the text is scrolled.</summary>
        void PlacePeek()
        {
            var k = _peekAt;
            if (k == null || Cur != k.Doc) return;
            var s = Sci;
            double dpi = PresentationSource.FromVisual(this)?.CompositionTarget.TransformFromDevice.M22 ?? 1;
            int h = s.Int(M.TextHeight, 0), notes = s.Int(M.AnnotationGetLines, k.Line);
            if (notes < 2) { ClosePeek(); return; }
            Native.GetClientRect(s.Handle, out var box);
            int y = s.Int(M.PointYFromPosition, 0, s.LineStart(k.Line)) + h * (s.Int(M.WrapCount, k.Line) + 1), bottom = Math.Min(box.Bottom, y + h * (notes - 1)), top = Math.Max(0, y);
            if (bottom - top < h) { _peek.Visibility = Visibility.Hidden; return; }
            int left = Enumerable.Range(0, 4).Sum(m => s.Int(M.GetMarginWidthN, m));
            _peek.Margin = new Thickness(_view.Margin.Left + left * dpi, top * dpi, _view.Margin.Right + SystemParameters.VerticalScrollBarWidth + 8, 0);
            _peek.Height = (bottom - top) * dpi;
            _peek.Visibility = Visibility.Visible;
            Native.SetWindowPos(_peek.Sci.Handle, IntPtr.Zero, 0, 0, 0, 0, 0x13 /* only the order */);
        }

        void ClosePeek()
        {
            var k = _peekAt;
            if (k == null) return;
            _peekAt = null;
            if (_docs.Contains(k.Doc) && k.Doc.Loaded) With(k.Doc, s => s.Call(M.AnnotationClearAll));
            bool had = _peek.Focused;
            _peek.Visibility = Visibility.Collapsed;
            if (had) _view.FocusEditor();
        }

        void PeekGo()
        {
            var x = _peekAt!.All[_peekAt.At];
            // where the reader is in the declaration now
            int line = _peek.Sci.CaretLine + 1;
            ClosePeek();
            GoTo(new Definition { Path = x.Path, Line = line });
        }

        // ------------------------------------------------------------------ what changed since the last commit

        bool _changesBusy, _changesMore;

        /// <summary>The strip beside the numbers: against the last commit for a file of a repository, otherwise what was typed since the file was opened.</summary>
        async void ShowChanges()
        {
            var d = Cur;
            if (d == null || !_ready) return;
            if (_changesBusy) { _changesMore = true; return; }
            _changesBusy = true;
            try
            {
                if (!S.GitMarks || d.Path.Length == 0 || d.Remote != null || d.Huge || d.Page.Length > 0 || d.Picture.Length > 0 || Sci.Length > 2 << 20) d.Base = null;
                else if (!d.BaseAsked)
                {
                    d.BaseAsked = true;
                    d.Base = await Committed(d);
                }
                if (!_ready || !_docs.Contains(d)) return;
                if (d.Base != null)
                {
                    int version = d.Version;
                    var old = d.Base;
                    var text = TextOf(d);
                    var l = await Task.Run(() => LineChange.Between(old, LineChange.Cut(text)));
                    if (!_ready || !_docs.Contains(d) || d.Version != version) { _changesMore = true; return; }
                    d.Changes = l;
                }
                else d.Changes = new List<LineChange>();
                With(d, s => EditorStyle.Changes(s, d.Changes));
                foreach (var v in new[] { _ed1, _ed2 }) if (v.Doc == d) EditorStyle.ChangeStrip(v.Sci, d.Base != null);
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception || ex is IOException || ex is InvalidOperationException) { d.Base = null; }
            finally
            {
                _changesBusy = false;
                if (_changesMore) { _changesMore = false; _changeTimer.Stop(); _changeTimer.Start(); }
            }
        }

        readonly DispatcherTimer _changeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };

        /// <summary>The lines of the file in the last commit; null = git does not know it.</summary>
        static async Task<string[]?> Committed(Doc d)
        {
            var repo = RepoOf(Path.GetDirectoryName(d.Path)!);
            if (repo.Length == 0 || Git.Exe.Length == 0) return null;
            var a = await Git.Run(repo, "", "show", "HEAD:" + d.Path.Substring(repo.Length).TrimStart('\\').Replace('\\', '/'));
            return a.Code != 0 ? null : LineChange.Cut(d.Encoding.Decode(a.Raw).TrimStart('\uFEFF'));
        }

        /// <summary>A commit was made, another branch is there: the committed texts are asked for again.</summary>
        void ChangesAgain()
        {
            foreach (var x in _docs) x.BaseAsked = false;
            ShowChanges();
        }

        /// <summary>The changes as they are at this moment, also of a file without git (against the disk).</summary>
        List<LineChange> ChangesNow()
        {
            var d = Cur!;
            if (d.Page.Length > 0 || d.Picture.Length > 0 || d.Huge) return new List<LineChange>();
            var old = d.Base;
            if (old == null)
            {
                if (d.Path.Length == 0) return new List<LineChange>();
                try { old = LineChange.Cut(d.Encoding.Decode(TextFile.ReadShared(d.Path)).TrimStart('\uFEFF')); }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return new List<LineChange>(); }
            }
            return LineChange.Between(old, LineChange.Cut(TextOf(d)));
        }

        void NextChange(int dir)
        {
            var l = ChangesNow();
            if (l.Count == 0) { Say(Loc.T("chg.none")); return; }
            int cur = Sci.CaretLine;
            int i = dir > 0 ? l.FindIndex(c => Math.Max(0, c.Line) > cur) : l.FindLastIndex(c => Math.Max(0, c.Line) < cur);
            if (i < 0) i = dir > 0 ? 0 : l.Count - 1;
            GoToChange(l, i);
        }

        void GoToChange(List<LineChange> l, int i)
        {
            Sci.GoToLine(Math.Max(0, l[i].Line));
            ShowChange(l, i, Math.Max(0, l[i].Line));
        }

        void ChangeAt(int line)
        {
            var l = ChangesNow();
            int i = l.FindIndex(c => c.Has(line));
            if (i < 0) { if (_card != null) CloseCard(); return; }
            ShowChange(l, i, line);
        }

        void ShowChange(List<LineChange> l, int i, int line)
        {
            var d = Cur!;
            var c = l[i];
            var p = new DockPanel { MinWidth = 360 };
            var head = new DockPanel { Margin = new Thickness(12, 6, 6, 4) };
            head.Children.Add(Ui.IconButton(Fa.Xmark, Loc.T("close") + " (Esc)", CloseCard, 11, 26, 24).DockTo(Dock.Right));
            if (l.Count > 1)
            {
                head.Children.Add(Ui.IconButton(Fa.ArrowDown, _cmd["nextChange"].Title + " (" + _cmd["nextChange"].Keys + ")", () => GoToChange(l, (i + 1) % l.Count), 11, 26, 24).DockTo(Dock.Right));
                head.Children.Add(Ui.IconButton(Fa.ArrowUp, _cmd["prevChange"].Title + " (" + _cmd["prevChange"].Keys + ")", () => GoToChange(l, (i + l.Count - 1) % l.Count), 11, 26, 24).DockTo(Dock.Right));
            }
            var title = Ui.Label(Loc.T(c.Kind == '+' ? "chg.added" : c.Kind == '-' ? "chg.removed" : "chg.changed") + "  ·  " + Loc.T("chg.of", i + 1, l.Count), "text", 12.5);
            title.FontWeight = FontWeights.SemiBold;
            title.Margin = new Thickness(0, 0, 16, 0);
            head.Children.Add(title);
            p.Children.Add(head.DockTo(Dock.Top));
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(4, 8, 12, 10) };
            void button(string key, Action a, bool main = false) { var b = Ui.TextButton(Loc.T(key), () => { CloseCard(); a(); }, main); b.Height = 27; b.Focusable = false; row.Children.Add(b); }
            if (!d.ReadOnly) button("chg.undo", () => UndoChange(c, d.Version), true);
            if (c.Old.Count > 0) button("chg.copy", () => { Copy(string.Join("\r\n", c.Old)); Say(Loc.T("tool.copied")); });
            if (d.Base != null && !d.ReadOnly) button("chg.commit", () => { var m = InputWindow.Ask(this, Loc.T("chg.commit"), ""); if (m != null && Cur == d) { var _ = CommitChange(c, m); } });
            var was = d.Base;
            button("cmp.compare", () => Compare(new CompareSide(Loc.T(was != null ? "cmp.commit" : "cmp.saved", d.Name), was != null ? string.Join("\r\n", was) : TextFrom_Disk(d), d.Lang), SideOf(d)));
            p.Children.Add(row.DockTo(Dock.Bottom));
            if (c.Old.Count == 0) { var t = Ui.Label(Loc.T("chg.wasNot"), "muted"); t.Margin = new Thickness(12, 4, 12, 0); p.Children.Add(t); }
            else
            {
                var t = new TextBlock { FontFamily = new FontFamily(S.Font), FontSize = 13, Padding = new Thickness(12, 5, 12, 6), Text = string.Join("\n", c.Old.Take(300).Select(x => x.Replace("\t", new string(' ', d.TabSize)))) + (c.Old.Count > 300 ? "\n…" : "") }.Fg("text");
                var over = new Border { Opacity = 0.13 }.Bg("error");
                var g = new Grid();
                g.Children.Add(over);
                g.Children.Add(t);
                p.Children.Add(new ScrollViewer { Content = g, MaxHeight = 260, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });
            }
            // under the whole changed place when it is short, so that both texts are seen
            int under = c.Kind == '-' ? line : Math.Min(c.Line + c.Count - 1, line + 8);
            ShowCard(Sci, Sci.LineStart(Math.Min(under, Sci.LineCount - 1)), p, true);
        }

        string TextFrom_Disk(Doc d)
        {
            try { return d.Encoding.Decode(TextFile.ReadShared(d.Path)); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return ""; }
        }

        /// <summary>Puts one place back as it was: one step for Ctrl+Z, the other lines are not touched.</summary>
        void UndoChange(LineChange c, int version)
        {
            var d = Cur!;
            if (d.Version != version || !Editable()) return;
            var s = Sci;
            var eol = TextFile.EolString(d.Eol);
            int at = c.Kind == '-' ? c.Line + 1 : c.Line, end = at + c.Count, lines = s.LineCount;
            int a = at < lines ? s.LineStart(at) : s.Length, b = end < lines ? s.LineStart(end) : s.Length;
            var text = string.Join(eol, c.Old);
            if (c.Old.Count > 0) { if (end < lines) text += eol; else if (at >= lines) text = eol + text; }
            else if (end >= lines && at > 0) a = s.LineEnd(at - 1);              // the last lines go together with the end of the line before
            s.Call(M.BeginUndoAction);
            s.Replace(a, b, text);
            s.Call(M.EndUndoAction);
            s.Call(M.GotoPos, Math.Min(a, s.Length));
            _view.FocusEditor();
            ShowChanges();
        }
    }
}
