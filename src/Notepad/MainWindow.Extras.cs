using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ArtCore.Notepad.Core;

namespace ArtCore.Notepad
{
    // Macros, snippets, colours, the Markdown preview, printing and export.
    sealed partial class MainWindow
    {
        // ------------------------------------------------------------------ macros

        List<MacroStep>? _recording;
        List<MacroStep> _macro = new List<MacroStep>();
        int _mute;
        Dictionary<string, List<MacroStep>>? _macros;
        Dictionary<string, List<MacroStep>> SavedMacros => _macros ??= Macros.Load();

        /// <summary>What the program does by itself (indents, brackets, its commands) is not recorded message by message.</summary>
        void Muted(Action a) { _mute++; try { a(); } finally { _mute--; } }

        unsafe void OnMacro(ref SCNotification n)
        {
            if (_recording == null || _mute > 0) return;
            // places in the text mean nothing in another line
            if (n.message == M.GotoPos || n.message == M.GotoLine || n.message == M.SetSel || n.message == M.InsertText) return;
            var st = new MacroStep { Message = n.message, W = n.wParam.ToInt64() };
            if (n.message == M.ReplaceSel && n.lParam != IntPtr.Zero)
            {
                int len = 0;
                byte* p = (byte*)n.lParam;
                while (p[len] != 0) len++;
                var b = new byte[len];
                Marshal.Copy(n.lParam, b, 0, len);
                st.Text = Encoding.UTF8.GetString(b);
                st.W = 0;
                var last = _recording.Count > 0 ? _recording[_recording.Count - 1] : null;
                if (last != null && last.Message == M.ReplaceSel && last.Command.Length == 0) { last.Text += st.Text; return; }
            }
            _recording.Add(st);
        }

        void RecordMacro()
        {
            if (_recording == null)
            {
                _recording = new List<MacroStep>();
                foreach (var v in new[] { _ed1, _ed2 }) v.Sci.Call(M.StartRecord);
                Say(Loc.T("macro.recording"));
            }
            else
            {
                foreach (var v in new[] { _ed1, _ed2 }) v.Sci.Call(M.StopRecord);
                if (_recording.Count > 0) _macro = _recording;
                _recording = null;
                Say(Loc.Plural("macro.recorded", _macro.Count));
            }
            BuildBars();
            UpdateStatus();
        }

        void Play(List<MacroStep> m)
        {
            foreach (var s in m)
            {
                if (s.Command.Length > 0) { if (_cmd.TryGetValue(s.Command, out var c)) c.Run(); }
                else if (s.Text != null) foreach (var ch in s.Text) Native.SendMessage(Sci.Handle, Native.WM_CHAR, new IntPtr(ch), IntPtr.Zero);       // typed again: brackets and indents work as then
                else Sci.Call(s.Message, s.W);
            }
        }

        void PlayMacro(int times = 1, List<MacroStep>? m = null)
        {
            m ??= _macro;
            if (_recording != null) { Say(Loc.T("macro.stopFirst")); return; }
            if (m.Count == 0) { Say(Loc.T("macro.none")); return; }
            if (!Editable()) return;
            int done = 0;
            var tip = S.PhpTips; var complete = S.AutoComplete;
            S.PhpTips = S.AutoComplete = false;
            Sci.Call(M.BeginUndoAction);
            try
            {
                if (times > 0) for (; done < times; done++) Play(m);
                else
                    // to the end of the text: while the cursor goes down
                    for (int line = Sci.CaretLine; done < 200000; done++)
                    {
                        Play(m);
                        int now = Sci.CaretLine;
                        if (now <= line || now >= Sci.LineCount - 1) { done++; break; }
                        line = now;
                    }
            }
            finally { Sci.Call(M.EndUndoAction); S.PhpTips = tip; S.AutoComplete = complete; }
            if (done > 1) Say(Loc.T("macro.played", done));
        }

        IEnumerable<object> MacroItems()
        {
            foreach (var x in List("macroRecord macroPlay macroTimes macroEnd macroSave")) yield return x;
            if (SavedMacros.Count == 0) yield break;
            yield return new Separator();
            foreach (var m in SavedMacros)
                yield return SubOf(m.Key, () => new object[]
                {
                    Item(Loc.T("macro.play"), Fa.Play, () => PlayMacro(1, m.Value)), Item(Loc.T("cmd.macroEnd"), "", () => PlayMacro(0, m.Value)), new Separator(),
                    Item(Loc.T("macro.delete"), Fa.TrashCan, () => { SavedMacros.Remove(m.Key); SaveMacros(); }),
                });
        }

        void SaveMacros() { try { Macros.Save(SavedMacros); } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { Info(ex.Message); } }

        void SaveMacro()
        {
            if (_macro.Count == 0) { Say(Loc.T("macro.none")); return; }
            var n = InputWindow.Ask(this, Loc.T("macro.name"), "");
            if (n == null) return;
            SavedMacros[n] = _macro;
            SaveMacros();
        }

        void PlayTimes()
        {
            var n = InputWindow.Ask(this, Loc.T("macro.times"), "10");
            if (n != null && int.TryParse(n, out var k) && k > 0) PlayMacro(Math.Min(k, 100000));
        }

        // ------------------------------------------------------------------ snippets

        /// <summary>The fields of the snippet being filled in: each with all its copies, in bytes.</summary>
        List<List<(int a, int b)>>? _fields;
        int _field;
        bool _fieldsBusy;

        bool SnippetKey()
        {
            var s = Sci;
            if (s.Int(M.AutoCActive) != 0) return false;
            if (_ghost != null && TakeGhost()) return true;
            if (_fields != null) { NextField(); return true; }
            if (s.HasSelection || s.Int(M.GetSelections) > 1 || Cur!.ReadOnly) return false;
            return Snippet() || EmmetKey();
        }

        bool Snippet()
        {
            var s = Sci;
            int pos = s.Caret, a = pos;
            while (a > 0 && (char.IsLetterOrDigit((char)s.ByteAt(a - 1)) || s.ByteAt(a - 1) == '_') && s.ByteAt(a - 1) < 128) a--;
            if (a == pos || a > 0 && (s.ByteAt(a - 1) == '$' || s.ByteAt(a - 1) == '>' || s.ByteAt(a - 1) >= 128)) return false;
            var text = Snippets.Get(SnippetLang(), s.Range(a, pos));
            if (text == null) return false;
            Insert(text, a, pos);
            return true;
        }

        /// <summary>In a PHP page the snippets depend on the place: HTML, script, PHP.</summary>
        string SnippetLang()
        {
            var l = Cur!.Lang;
            if (l.Lexer != "hypertext") return l.Id;
            int st = Sci.Int(M.GetStyleIndexAt, Math.Max(0, Sci.Caret - 1));
            return st >= 104 ? "php" : st >= 40 && st < 54 ? "js" : "html";
        }

        void Insert(string snippet, int a, int b)
        {
            var s = Sci;
            var line = s.LineText(s.LineOf(a));
            var indent = line.Substring(0, line.Length - line.TrimStart().Length);
            var x = Snippets.Expand(snippet, indent, Cur!.UseTabs ? "\t" : new string(' ', Cur.TabSize), TextFile.EolString(Cur.Eol));
            _fieldsBusy = true;
            s.Call(M.BeginUndoAction);
            s.Replace(a, b, x.Text);
            s.Call(M.EndUndoAction);
            _fieldsBusy = false;
            _fields = x.All.Select(f => f.Select(r => { int p = a + Encoding.UTF8.GetByteCount(x.Text.Substring(0, r.start)); return (p, p + Encoding.UTF8.GetByteCount(x.Text.Substring(r.start, r.len))); }).ToList()).ToList();
            _field = -1;
            NextField();
        }

        void NextField()
        {
            if (_fields == null) return;
            _field++;
            var f = _fields[_field];
            bool last = _field == _fields.Count - 1;
            if (last) _fields = null;
            Sci.Call(M.SetSelection, f[0].b, f[0].a);
            for (int i = 1; i < f.Count; i++) Sci.Call(M.AddSelection, f[i].b, f[i].a);
            if (f.Count > 1) Sci.Call(M.SetMainSelection, 0);
            Sci.Call(M.ScrollCaret);
        }

        /// <summary>The text changed: the fields move and grow with it.</summary>
        void MoveFields(int pos, int len, bool insert)
        {
            if (_fields == null || _fieldsBusy) return;
            for (int i = 0; i < _fields.Count; i++)
                for (int k = 0; k < _fields[i].Count; k++)
                {
                    var (a, b) = _fields[i][k];
                    if (insert)
                    {
                        if (pos < a || pos == a && i != _field) a += len;
                        if (pos < b || pos == b && i == _field) b += len;
                        if (b < a) b = a;
                    }
                    else
                    {
                        a = pos + len <= a ? a - len : Math.Min(a, pos);
                        b = pos + len <= b ? b - len : Math.Min(b, pos);
                    }
                    _fields[i][k] = (a, b);
                }
        }

        void CheckFields()
        {
            if (_fields == null || _field < 0) return;
            int p = Sci.Caret;
            if (!_fields[_field].Any(f => p >= f.a && p <= f.b)) _fields = null;
        }

        void EditSnippets()
        {
            try { if (!File.Exists(Snippets.FilePath)) File.WriteAllText(Snippets.FilePath, Snippets.Default, new UTF8Encoding(false)); Open(Snippets.FilePath); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { Info(ex.Message); }
        }

        void LoadSnippets()
        {
            try { Snippets.Load(); }
            catch (Exception ex) when (ex is FormatException || ex is IOException || ex is UnauthorizedAccessException) { Info(Loc.T("snip.broken", ex.Message)); }
        }

        IEnumerable<object> SnippetItems()
        {
            var lang = SnippetLang();
            foreach (var w in Snippets.Words(lang)) yield return Item(w, "", () => { if (Editable()) Insert(Snippets.Get(lang, w)!, Sci.SelStart, Sci.SelEnd); }, "Tab");
            yield return new Separator();
            yield return Cmd("snippets");
        }

        // ------------------------------------------------------------------ colours

        static readonly HashSet<string> ColorLangs = new HashSet<string> { "css", "scss", "html", "php", "js", "ts", "xml", "json" };

        void MarkColors(Doc d)
        {
            var s = Sci;
            s.Call(M.SetIndicatorCurrent, EditorStyle.IndColor);
            s.Call(M.IndicatorClearRange, 0, s.Length);
            if (!S.CssColors || !ColorLangs.Contains(d.Lang.Id) || s.Length > 1 << 20) return;
            var t = TextOf(d);
            var map = new Utf8Map(t);
            foreach (var c in CssColors.Find(t))
            {
                s.Call(M.SetIndicatorValue, SciWindow.Bgr(c.rgb) | C.SC_INDICVALUEBIT);
                int a = map.ToByte(c.start);
                s.Call(M.IndicatorFillRange, a, map.ToByte(c.start + c.len) - a);
            }
        }

        public void ColorsAgain() { if (Cur != null) MarkColors(Cur); }

        (int a, int b, int rgb)? ColorHere()
        {
            var s = Sci;
            int line = s.CaretLine, col = s.Caret - s.LineStart(line);
            var t = s.LineText(line);
            var map = new Utf8Map(t);
            foreach (var c in CssColors.Find(t)) { int a = map.ToByte(c.start), b = map.ToByte(c.start + c.len); if (col >= a && col <= b) return (s.LineStart(line) + a, s.LineStart(line) + b, c.rgb); }
            return null;
        }

        static readonly int[] CustomColors = Enumerable.Repeat(0xFFFFFF, 16).ToArray();

        void PickColor()
        {
            if (!Editable()) return;
            var c = ColorHere();
            var got = Native.ChooseColor(Hwnd, c?.rgb ?? Ui.Theme["accent"], CustomColors);
            if (got == null) return;
            if (c == null) { Sci.Str(M.ReplaceSel, 0, "#" + got.Value.ToString("x6")); return; }
            var old = Sci.Range(c.Value.a, c.Value.b);
            Sci.Call(M.BeginUndoAction);
            Sci.Replace(c.Value.a, c.Value.b, CssColors.Replace(old, got.Value));
            Sci.Call(M.EndUndoAction);
        }

        // ------------------------------------------------------------------ preview

        FlowDocumentScrollViewer? _md;
        readonly List<(int line, Block block)> _mdLines = new List<(int, Block)>();

        void Preview()
        {
            var d = Cur!;
            if (d.Lang.Id == "markdown" || _md != null) { TogglePreview(); return; }
            // a page needs a real browser
            if (d.Lang.Id != "html" && d.Lang.Id != "php" && d.Lang.Id != "xml") { Say(Loc.T("prev.no")); return; }
            if (d.Lang.Id == "php") { var _ = RunSite(false); return; }
            if (d.Path.Length == 0 || d.IsDirty && d.Remote != null) { Info(Loc.T("prev.save")); return; }
            if (d.IsDirty) Save(d);
            var b = ArtCoreBrowser();
            if (b.Length > 0) System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(b, "\"" + new Uri(d.Path).AbsoluteUri + "\"") { UseShellExecute = false });
            else Shell(d.Path);
        }

        static string ArtCoreBrowser()
        {
            foreach (var root in new[] { Microsoft.Win32.Registry.CurrentUser, Microsoft.Win32.Registry.LocalMachine })
                using (var k = root.OpenSubKey(@"Software\Classes\Applications\ArtCoreBrowser.exe\shell\open\command"))
                {
                    var m = Regex.Match(k?.GetValue("") as string ?? "", "^\"([^\"]+)\"");
                    if (m.Success && File.Exists(m.Groups[1].Value)) return m.Groups[1].Value;
                }
            return "";
        }

        void TogglePreview()
        {
            if (_md != null)
            {
                _editors.Children.Remove(_md);
                _md = null;
                _editors.ColumnDefinitions[1].Width = _editors.ColumnDefinitions[2].Width = new GridLength(0);
            }
            else
            {
                if (_split) Split();
                _md = new FlowDocumentScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, IsToolBarVisible = false, Zoom = 100 };
                _md.Bg("editor");
                _editors.Children.Add(_md.At(0, 2));
                _editors.ColumnDefinitions[1].Width = new GridLength(3);
                _editors.ColumnDefinitions[2].Width = new GridLength(1, GridUnitType.Star);
                UpdatePreview();
            }
            BuildBars();
        }

        void UpdatePreview()
        {
            if (_md == null || Cur == null) return;
            if (Cur.Lang.Id != "markdown") { _md.Document = new FlowDocument(); return; }
            _mdLines.Clear();
            var dir = Cur.Path.Length > 0 ? Path.GetDirectoryName(Cur.Path)! : "";
            var f = new FlowDocument { PagePadding = new Thickness(26, 18, 26, 30), FontFamily = new FontFamily("Segoe UI"), FontSize = 14.5, TextAlignment = TextAlignment.Left };
            f.SetResourceReference(FlowDocument.ForegroundProperty, "c.text");
            MdView.Add(f.Blocks, Markdown.Parse(TextOf(Cur)), dir, _mdLines, Link_);
            _md.Document = f;
            SyncPreview();
        }

        void Link_(string to)
        {
            if (Regex.IsMatch(to, @"^(https?|mailto):", RegexOptions.IgnoreCase)) { Shell(to); return; }
            var file = Uri.UnescapeDataString(to.Split('#')[0]);
            if (file.Length == 0 || Cur == null || Cur.Path.Length == 0) return;
            var p = Path.Combine(Path.GetDirectoryName(Cur.Path)!, file.Replace('/', '\\'));
            // only what opens as a text here: a link in a file from somewhere must not start programs
            if (File.Exists(p) && Ui.IconKey(p) != "bin" && !Ui.IsPicture(p)) Open(p); else Say(Loc.T("open.gone", p));
        }

        void SyncPreview()
        {
            if (_md == null || _mdLines.Count == 0) return;
            int line = Sci.Int(M.DocLineFromVisible, Sci.Int(M.GetFirstVisibleLine)) + 1;
            var b = _mdLines.LastOrDefault(x => x.line <= line).block;
            if (line <= 1) b = _mdLines[0].block;
            b?.BringIntoView();
        }

        // ------------------------------------------------------------------ print, HTML

        /// <summary>The text in pieces of one style: (text, colour, bold). In the colours of the light theme.</summary>
        List<(string text, int color, bool bold)> Runs()
        {
            var s = Sci;
            s.Call(M.Colourise, 0, -1);
            var t = ThemeDef.Pick("light", false);
            var l = Cur!.Lang;
            var bytes = Encoding.UTF8.GetBytes(s.Text);
            var r = new List<(string, int, bool)>();
            int from = 0, st = -1;
            for (int i = 0; i <= bytes.Length; i++)
            {
                int x = i < bytes.Length ? s.Int(M.GetStyleIndexAt, i) : -2;
                if (x == st && i < bytes.Length || i < bytes.Length && (bytes[i] & 0xC0) == 0x80) continue;
                if (i > from) { var tok = l.Styles.TryGetValue(st, out var k) ? k : Tok.Text; r.Add((Encoding.UTF8.GetString(bytes, from, i - from), t.Token(tok), tok == Tok.Header)); }
                from = i;
                st = x;
            }
            return r;
        }

        string Html(bool page)
        {
            var b = new StringBuilder();
            foreach (var r in Runs())
            {
                var t = TextTools.HtmlEncode(r.text);
                if (r.text.Trim().Length == 0 || r.color == ThemeDef.Pick("light", false)["text"] && !r.bold) b.Append(t);
                else b.Append("<span style=\"color:#").Append(r.color.ToString("x6")).Append(r.bold ? ";font-weight:bold" : "").Append("\">").Append(t).Append("</span>");
            }
            var pre = "<pre style=\"font-family:Consolas,'Courier New',monospace;font-size:13px;line-height:1.4;tab-size:" + Cur!.TabSize + "\">" + b + "</pre>";
            return page ? "<!DOCTYPE html>\r\n<html>\r\n<head>\r\n<meta charset=\"utf-8\">\r\n<title>" + TextTools.HtmlEncode(Cur.Name) + "</title>\r\n</head>\r\n<body>\r\n" + pre + "\r\n</body>\r\n</html>\r\n" : pre;
        }

        void ExportHtml()
        {
            var dlg = new Microsoft.Win32.SaveFileDialog { FileName = Clean(Cur!.Name) + ".html", Filter = "HTML|*.html" };
            if (dlg.ShowDialog(this) != true) return;
            try { File.WriteAllText(dlg.FileName, Html(true), new UTF8Encoding(false)); Info(Loc.T("save.done", dlg.FileName), (Loc.T("tree.open"), () => Shell(dlg.FileName))); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { Info(Loc.T("save.failed", dlg.FileName, ex.Message)); }
        }

        FlowDocument PrintDocument(double width, double height)
        {
            var f = new FlowDocument { PageWidth = width, PageHeight = height, ColumnWidth = double.PositiveInfinity, PagePadding = new Thickness(48, 44, 40, 44), FontFamily = new FontFamily(S.Font), FontSize = 11, TextAlignment = TextAlignment.Left, Foreground = Brushes.Black };
            int digits = Sci.LineCount.ToString().Length, line = 1;
            var p = new Paragraph { Margin = new Thickness(0), LineHeight = 14.5 };
            void number() { p.Inlines.Add(new Run(line.ToString().PadLeft(digits) + "  ") { Foreground = Brushes.Gray }); }
            number();
            foreach (var r in Runs())
            {
                var parts = LineOps.Split(r.text.Replace("\t", new string(' ', Cur!.TabSize)));
                for (int i = 0; i < parts.Count; i++)
                {
                    if (i > 0)
                    {
                        line++;
                        // a paragraph of 200 lines: one of the whole text would be laid out again for every page
                        if (line % 200 == 0) { f.Blocks.Add(p); p = new Paragraph { Margin = new Thickness(0), LineHeight = 14.5 }; } else p.Inlines.Add(new LineBreak());
                        number();
                    }
                    if (parts[i].Length > 0) p.Inlines.Add(new Run(parts[i]) { Foreground = Ui.Brush(r.color), FontWeight = r.bold ? FontWeights.Bold : FontWeights.Normal });
                }
            }
            f.Blocks.Add(p);
            return f;
        }

        void Print()
        {
            if (Sci.LineCount > 30000) { Info(Loc.T("print.big")); return; }
            var d = new PrintDialog();
            if (d.ShowDialog() != true) return;
            try
            {
                var f = PrintDocument(d.PrintableAreaWidth, d.PrintableAreaHeight);
                d.PrintDocument(((IDocumentPaginatorSource)f).DocumentPaginator, Cur!.Name);
            }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.ExternalException || ex is InvalidOperationException || ex is IOException) { Info(ex.Message); }
        }
    }

    /// <summary>Markdown as a document of Windows: no browser inside of the program.</summary>
    static class MdView
    {
        public static void Add(BlockCollection to, List<MdBlock> blocks, string dir, List<(int, Block)> lines, Action<string> open)
        {
            foreach (var b in blocks)
            {
                Block x;
                switch (b.Kind)
                {
                    case MdKind.Heading:
                    {
                        var p = new Paragraph { FontSize = new[] { 27, 22, 18.5, 16, 14.5, 13.5 }[b.Level - 1], FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, b.Level < 3 ? 18 : 14, 0, 8) };
                        Inline(p.Inlines, b.Text, dir, open);
                        if (b.Level < 3) { p.BorderThickness = new Thickness(0, 0, 0, 1); p.Padding = new Thickness(0, 0, 0, 6); p.SetResourceReference(Block.BorderBrushProperty, "c.border"); }
                        x = p;
                        break;
                    }
                    case MdKind.Code:
                    {
                        var p = new Paragraph(new Run(b.Text)) { FontFamily = new FontFamily("Consolas"), FontSize = 13.5, Padding = new Thickness(12, 9, 12, 9), Margin = new Thickness(0, 4, 0, 12) };
                        p.SetResourceReference(Block.BackgroundProperty, "c.hover");
                        x = p;
                        break;
                    }
                    case MdKind.Quote:
                    {
                        var s = new Section { BorderThickness = new Thickness(3, 0, 0, 0), Padding = new Thickness(14, 2, 0, 0), Margin = new Thickness(0, 4, 0, 12) };
                        s.SetResourceReference(Block.BorderBrushProperty, "c.accent");
                        s.SetResourceReference(Block.ForegroundProperty, "c.muted");
                        Add(s.Blocks, b.Children, dir, new List<(int, Block)>(), open);
                        x = s;
                        break;
                    }
                    case MdKind.List:
                    {
                        var l = new List { MarkerStyle = b.Flag ? TextMarkerStyle.Decimal : b.Children.All(i => i.Checked != null) ? TextMarkerStyle.None : TextMarkerStyle.Disc, StartIndex = Math.Max(1, b.Level), Margin = new Thickness(0, 0, 0, 10), Padding = new Thickness(26, 0, 0, 0) };
                        foreach (var i in b.Children)
                        {
                            var li = new ListItem();
                            Add(li.Blocks, i.Children, dir, new List<(int, Block)>(), open);
                            if (li.Blocks.Count == 0) li.Blocks.Add(new Paragraph());
                            foreach (var q in li.Blocks.OfType<Paragraph>()) q.Margin = new Thickness(0, 2, 0, 3);
                            if (i.Checked != null && li.Blocks.FirstBlock is Paragraph fp) { var r = new Run(i.Checked.Value ? "☑ " : "☐ "); if (fp.Inlines.FirstInline != null) fp.Inlines.InsertBefore(fp.Inlines.FirstInline, r); else fp.Inlines.Add(r); }
                            l.ListItems.Add(li);
                        }
                        x = l;
                        break;
                    }
                    case MdKind.Table:
                    {
                        var t = new Table { CellSpacing = 0, Margin = new Thickness(0, 4, 0, 14), BorderThickness = new Thickness(1, 1, 0, 0) };
                        t.SetResourceReference(Block.BorderBrushProperty, "c.border");
                        var g = new TableRowGroup();
                        foreach (var r in b.Children)
                        {
                            var tr = new TableRow();
                            if (r.Flag) { tr.FontWeight = FontWeights.SemiBold; tr.SetResourceReference(TextElement.BackgroundProperty, "c.hover"); }
                            for (int c = 0; c < r.Children.Count && c < b.Info.Length; c++)
                            {
                                var p = new Paragraph { Margin = new Thickness(0), TextAlignment = b.Info[c] == 'c' ? TextAlignment.Center : b.Info[c] == 'r' ? TextAlignment.Right : TextAlignment.Left };
                                Inline(p.Inlines, r.Children[c].Text, dir, open);
                                var td = new TableCell(p) { Padding = new Thickness(9, 5, 9, 5), BorderThickness = new Thickness(0, 0, 1, 1) };
                                td.SetResourceReference(TableCell.BorderBrushProperty, "c.border");
                                tr.Cells.Add(td);
                            }
                            g.Rows.Add(tr);
                        }
                        t.RowGroups.Add(g);
                        x = t;
                        break;
                    }
                    case MdKind.Rule:
                        x = new Paragraph { BorderThickness = new Thickness(0, 1, 0, 0), Margin = new Thickness(0, 14, 0, 14), FontSize = 1 };
                        x.SetResourceReference(Block.BorderBrushProperty, "c.border");
                        break;
                    default:
                    {
                        var p = new Paragraph { Margin = new Thickness(0, 0, 0, 11), LineHeight = 22 };
                        Inline(p.Inlines, b.Text, dir, open);
                        x = p;
                        break;
                    }
                }
                to.Add(x);
                lines.Add((b.Line, x));
            }
        }

        static void Inline(InlineCollection to, string text, string dir, Action<string> open)
        {
            foreach (var s in Markdown.Inline(text))
            {
                Inline x;
                if (s.Text == "\n") { to.Add(new LineBreak()); continue; }
                if (s.Image.Length > 0) x = Picture(s, dir);
                else
                {
                    var r = new Run(s.Text);
                    if (s.Bold) r.FontWeight = FontWeights.Bold;
                    if (s.Italic) r.FontStyle = FontStyles.Italic;
                    if (s.Strike) r.TextDecorations = TextDecorations.Strikethrough;
                    if (s.Code) { r.FontFamily = new FontFamily("Consolas"); r.SetResourceReference(TextElement.BackgroundProperty, "c.hover"); }
                    x = r;
                }
                if (s.Link.Length > 0)
                {
                    var h = new Hyperlink(x) { ToolTip = s.Link };
                    h.SetResourceReference(TextElement.ForegroundProperty, "c.accent");
                    var to1 = s.Link;
                    h.Click += (o, e) => open(to1);
                    x = h;
                }
                to.Add(x);
            }
        }

        /// <summary>Pictures of the folder; one from the internet is only named, nothing is loaded behind the user's back.</summary>
        static Inline Picture(MdSpan s, string dir)
        {
            try
            {
                var p = dir.Length > 0 && !s.Image.Contains(":") ? Path.GetFullPath(Path.Combine(dir, Uri.UnescapeDataString(s.Image).Replace('/', '\\').TrimStart('\\'))) : "";
                if (p.Length > 0 && !p.StartsWith(@"\\") && File.Exists(p) && Ui.IsPicture(p))
                {
                    var b = new BitmapImage();
                    b.BeginInit();
                    b.CacheOption = BitmapCacheOption.OnLoad;
                    b.UriSource = new Uri(p);
                    b.EndInit();
                    return new InlineUIContainer(new Image { Source = b, MaxWidth = Math.Min(900, b.Width), Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, ToolTip = s.Text });
                }
            }
            catch (Exception) { }           // a broken picture
            var r = new Run("🖼 " + (s.Text.Length > 0 ? s.Text : s.Image)) { ToolTip = s.Image };
            r.SetResourceReference(TextElement.ForegroundProperty, "c.muted");
            return r;
        }
    }
}
