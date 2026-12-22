using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using ArtCore.Notepad.Core;

namespace ArtCore.Notepad
{
    // Unused code, missing translations, findings that were looked at, the PHP scratch.
    sealed partial class MainWindow
    {
        // ------------------------------------------------------------------ findings that were looked at

        List<FileHit> _resAll = new List<FileHit>();
        string _resHead = "";
        bool _resReviewed;

        static Func<FileHit, bool> NotReviewed(string root) { var well = Reviewed.Of(root); return h => h.Review.Length == 0 || !well.Contains(Reviewed.Id(root, h, h.Review)); }

        List<FileHit> Unreviewed(out string hidden)
        {
            hidden = "";
            if (!_resAll.Any(h => h.Review.Length > 0)) return _resAll;
            var l = _resAll.Where(NotReviewed(S.Folder)).ToList();
            if (l.Count < _resAll.Count) hidden = "  ·  " + Loc.T("rev.hidden", _resAll.Count - l.Count);
            return _resReviewed ? _resAll : l;
        }

        void RefreshHits(int at)
        {
            _ffHits = Unreviewed(out var hidden);
            _resTitle.Text = _resHead + hidden;
            _resList.ItemsSource = _ffHits;
            if (_ffHits.Count > 0) { _resList.SelectedIndex = Math.Min(Math.Max(0, at), _ffHits.Count - 1); _resList.ScrollIntoView(_resList.SelectedItem); }
        }

        internal void Review(FileHit h, bool well)
        {
            int at = _ffHits.IndexOf(h);
            try { Reviewed.Set(S.Folder, Reviewed.Id(S.Folder, h, h.Review), well); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { Info(ex.Message); return; }
            RefreshHits(at);
        }

        List<object> HitItems(FileHit h)
        {
            var l = new List<object> { Item(Loc.T("rev.open"), Fa.FolderOpen, () => OpenHit(h, true)), Item(Loc.T("rev.copy"), Fa.Copy, () => { try { Clipboard.SetText(h.Path + ":" + h.Line + "  " + h.Text); } catch (System.Runtime.InteropServices.ExternalException) { } }) };
            if (h.Review.Length == 0) return l;
            bool open = NotReviewed(S.Folder)(h);
            int n = _resAll.Count - _resAll.Count(NotReviewed(S.Folder));
            l.Add(new Separator());
            l.Add(Item(Loc.T(open ? "rev.well" : "rev.back"), open ? Fa.Check : Fa.RotateLeft, () => Review(h, open)));
            if (n > 0) l.Add(Item(Loc.T(_resReviewed ? "rev.hide" : "rev.show", n), Fa.Eye, () => { _resReviewed = !_resReviewed; RefreshHits(_ffHits.IndexOf(h)); }));
            return l;
        }

        void HitMenu(FileHit h) { var m = MenuOf(HitItems(h)); m.Placement = PlacementMode.MousePoint; m.IsOpen = true; }

        // ------------------------------------------------------------------ what is used nowhere

        public async Task FindDeadCode()
        {
            if (_ffStop != null) { _ffStop.Cancel(); return; }
            if (!Directory.Exists(S.Folder)) { PickFolder(); if (!Directory.Exists(S.Folder)) return; }
            var stop = _ffStop = new CancellationTokenSource();
            var root = S.Folder;
            var open = _docs.Where(d => d.Path.Length > 0 && d.Loaded).ToDictionary(d => d.Path, TextOf, StringComparer.OrdinalIgnoreCase);
            var errors = new List<string>();
            ShowResults(Loc.T("dead.running"), new List<FileHit>());
            try
            {
                var (hits, files) = await Task.Run(() =>
                {
                    var texts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var f in new FolderSearch { Root = root, Masks = "*.php;*.inc;*.phtml;*.js;*.html;*.htm;*.tpl;*.css;*.sql;*.json;*.xml;*.yml;*.bat;*.cmd;*.ps1;*.sh;*.htaccess;*.conf;*.ini" }.EnumerateFiles(stop.Token))
                    {
                        if (f.IndexOf("\\vendor\\", StringComparison.OrdinalIgnoreCase) >= 0 || f.IndexOf("\\node_modules\\", StringComparison.OrdinalIgnoreCase) >= 0 || f.IndexOf(".min.", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                        try
                        {
                            if (!open.TryGetValue(f, out var t)) { if (new FileInfo(f).Length > 4 << 20) continue; var data = TextFile.ReadShared(f); if (TextFile.LooksBinary(data)) continue; t = TextFile.Detect(data).Decode(data); }
                            texts[f] = t;
                        }
                        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { errors.Add(f + ": " + ex.Message); }
                    }
                    var l = new List<FileHit>();
                    var lines = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
                    foreach (var x in DeadCode.Find(root, texts, LangIndex.Read(root, _langs)))
                    {
                        stop.Token.ThrowIfCancellationRequested();
                        if (x.Kind == "file") { l.Add(new FileHit { Path = x.Path, Line = 1, Text = x.Name, Length = x.Name.Length, Note = Loc.T("dead.file"), Review = "dead:file", Tag = x }); continue; }
                        if (!texts.TryGetValue(x.Path, out var t)) continue;
                        if (!lines.TryGetValue(x.Path, out var all)) lines[x.Path] = all = t.Split('\n');
                        var raw = all[Math.Min(x.Line, all.Length) - 1].Trim();
                        var text = raw.Length > 300 ? raw.Substring(0, 300) : raw;
                        var word = x.Kind == "string" ? Regex.Match(x.Name, @"[^'.>]+(?='?[\])]*$)").Value : x.Name;
                        int s = Math.Max(0, text.IndexOf(word, StringComparison.Ordinal)), at = x.Length > 0 ? x.Start : LineStart(t, x.Line);
                        l.Add(new FileHit { Path = x.Path, Line = x.Line, Text = text, Start = s, Length = Math.Min(word.Length, text.Length - s), Index = at, MatchLength = x.Length, Note = Loc.T("dead." + x.Kind), Review = "dead:" + x.Kind, Tag = x });
                    }
                    return (l, texts.Keys.Count(f => f.EndsWith(".php", StringComparison.OrdinalIgnoreCase)));
                });
                var order = new List<string> { "file", "function", "method", "string" };
                var sorted = hits.OrderBy(h => order.IndexOf(((DeadCode.Found)h.Tag!).Kind)).ThenBy(h => h.Path, StringComparer.OrdinalIgnoreCase).ThenBy(h => h.Line).ToList();
                var parts = sorted.Where(NotReviewed(root)).GroupBy(h => ((DeadCode.Found)h.Tag!).Kind).Select(g => Loc.T("dead." + g.Key + "s", g.Count()));
                ShowResults(sorted.Count == 0 ? Loc.T("dead.none", files) : Loc.T("dead.found", files) + "  " + string.Join("  ·  ", parts) + ".  " + Loc.T("dead.warn"), sorted, errors);
            }
            catch (OperationCanceledException) { ShowResults(Loc.T("ff.stopped"), new List<FileHit>()); }
            finally { _ffStop = null; }
        }

        // ------------------------------------------------------------------ a translation that is missing

        LangIndex? _langs;

        /// <summary>The mistake at the cursor that can be put right here; on the line, when there is none right at the cursor.</summary>
        Problem? FixOf()
        {
            var d = Cur;
            if (d == null || d.CheckedVersion != d.Version || d.Problems.Count == 0) return null;
            int line = Sci.CaretLine + 1, at = Utf8Map.ToChar(TextOf(d), Sci.Caret);
            return d.Problems.Where(p => p.Fix.Length > 0 && p.Line == line).OrderBy(p => at >= p.Start && at <= p.Start + p.Length ? 0 : Math.Abs(p.Start - at)).FirstOrDefault();
        }

        bool FixHere()
        {
            var p = FixOf();
            if (p == null || _langs == null) return false;
            var f = p.Fix.Split('\t');
            var w = new TranslateWindow(this, _langs, f[1], f[2], TextOf(Cur!));
            w.ShowDialog();
            if (w.Texts != null) AddStrings(f[1], f[2], w.Texts);
            return true;
        }

        /// <summary>Language → text: the line goes into the file of each. All or nothing.</summary>
        internal bool AddStrings(string group, string key, Dictionary<string, string> texts)
        {
            var ix = _langs = LangIndex.Read(S.Folder, _langs);
            var work = new List<(string path, byte[] old, byte[] now, string text, Doc? doc)>();
            foreach (var x in texts)
            {
                var file = ix.FileOf(x.Key, group, key, TextOf(Cur!));
                if (file == null) { Info(Loc.T("fix.noFile", x.Key, LangIndex.Show(group, key))); return false; }
                var name = x.Key + "\\" + file.Relative;
                var doc = _docs.FirstOrDefault(d => Same(d.Path, file.Path) && d.Loaded);
                try
                {
                    var data = TextFile.ReadShared(file.Path);
                    var l = TextFile.FromBytes(data, doc?.Encoding);
                    if (l.Lossy) { Info(Loc.T("fix.lossy", name)); return false; }
                    var before = doc != null ? TextOf(doc) : l.Text;
                    var now = LangIndex.Add(before, group, key, x.Value, TextFile.EolString(TextFile.DetectEol(before, Eol.Lf)));
                    if (now == null) { Info(Loc.T("fix.noFile", x.Key, LangIndex.Show(group, key))); return false; }
                    if (!l.Encoding.CanEncode(now)) { Info(Loc.T("fix.encoding", name)); return false; }
                    work.Add((file.Path, data, l.Encoding.Encode(now), now, doc));
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { Info(ex.Message); return false; }
            }
            var here = Cur!;
            foreach (var x in work)
            {
                if (x.doc == null)
                {
                    try { FileHistory.Add(x.path, x.old); AppPaths.WriteAtomic(x.path, x.now); }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { Info(ex.Message); return false; }
                    continue;
                }
                // an open file: as if it were typed there, with its undo
                Show(x.doc);
                var t = Sci.Text;
                int a = 0, e = 0;
                while (a < t.Length && a < x.text.Length && t[a] == x.text[a]) a++;
                while (e < t.Length - a && e < x.text.Length - a && t[t.Length - 1 - e] == x.text[x.text.Length - 1 - e]) e++;
                var map = new Utf8Map(t);
                Sci.Replace(map.ToByte(a), map.ToByte(t.Length - e), x.text.Substring(a, x.text.Length - a - e));
                Save(x.doc);
            }
            Show(here);
            here.CheckedVersion = here.TriedVersion = -1;
            StartCheck();
            Say(Loc.T("fix.added", key, string.Join(", ", texts.Keys)));
            return true;
        }

        // ------------------------------------------------------------------ PHP scratch

        bool _phpBusy;

        static bool IsScratch(Doc? d) => d != null && Same(d.Path, PhpScratch.FilePath);

        void OpenScratch()
        {
            try { if (!File.Exists(PhpScratch.FilePath)) File.WriteAllText(PhpScratch.FilePath, PhpScratch.Default, new UTF8Encoding(false)); Open(PhpScratch.FilePath); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { Info(ex.Message); }
        }

        /// <summary>The whole scratch, or the selected code of any PHP text.</summary>
        internal async Task<string> RunPhp()
        {
            var d = Cur!;
            if (_phpBusy) { Say(Loc.T("scr.busy")); return ""; }
            if (!Sci.HasSelection && !IsScratch(d)) { Say(Loc.T("scr.select")); return ""; }
            int first = Sci.HasSelection ? Sci.LineOf(Sci.SelStart) + 1 : 1;
            var code = PhpScratch.Code(Sci.HasSelection ? Sci.Selected : TextOf(d), out int from);
            var name = IsScratch(d) ? Loc.T("scr.name") : d.Name;
            _phpBusy = true;
            string file = Path.Combine(Path.GetTempPath(), "acn-scratch-" + Guid.NewGuid().ToString("N") + ".php"), before = file.Replace("acn-scratch-", "acn-prelude-");
            try
            {
                var exe = await Task.Run(() => Checks.Find("php", S.PhpPath));
                if (exe.Length == 0) { Info(Loc.T("check.noPhp"), (Loc.T("cmd.settings"), () => ShowSettings("PhpPath"))); return ""; }
                File.WriteAllText(file, code, new UTF8Encoding(false));
                File.WriteAllText(before, PhpScratch.Prelude, new UTF8Encoding(false));
                Say(Loc.T("scr.running"));
                var clock = Stopwatch.StartNew();
                var args = new List<string> { "-d", "display_errors=1", "-d", "html_errors=0", "-d", "log_errors=0", "-d", "default_charset=UTF-8", "-d", "auto_prepend_file=" + before, "-f", file };
                var (output, error, exit) = await Task.Run(() => Start(exe, args, "", Directory.Exists(S.Folder) ? S.Folder : Path.GetTempPath()));
                var text = (output + (error.Trim().Length > 0 ? "\n" + error : "")).Replace("\r\n", "\n");
                // mistakes name the line of the text here, not of the file that was run
                text = Regex.Replace(text, Regex.Escape(file) + @"(?:(:| on line |\()(\d+))?", m => name + (m.Groups[2].Success ? m.Groups[1].Value + (int.Parse(m.Groups[2].Value) - from + first) : ""));
                if (text.Length > 200000) text = text.Substring(0, 200000) + "\n" + Loc.T("scr.cut");
                bool bad = exit != 0 || Regex.IsMatch(text, @"^(PHP )?(Fatal|Parse) error:", RegexOptions.Multiline);
                var all = Loc.T(bad ? "scr.failed" : "scr.done", clock.ElapsedMilliseconds) + "\n" + (text.Trim().Length > 0 ? text : Loc.T("scr.nothing"));
                Out(all.Replace("\n", "\r\n"));
                ShowBottom("output");
                _stMsg.Text = "";
                _view.FocusEditor();
                return text;
            }
            catch (TimeoutException) { Info(Loc.T("scr.long")); return ""; }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception || ex is IOException || ex is UnauthorizedAccessException || ex is InvalidOperationException) { Info(ex.Message); return ""; }
            finally
            {
                _phpBusy = false;
                foreach (var f in new[] { file, before }) try { File.Delete(f); } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
            }
        }
    }

    /// <summary>One new string for the languages that do not have it.</summary>
    sealed class TranslateWindow : Dialog
    {
        public Dictionary<string, string>? Texts;

        public TranslateWindow(Window owner, LangIndex ix, string group, string key, string from) : base(owner, Loc.T("fix.lang"), 560)
        {
            var code = Ui.Label(LangIndex.Show(group, key), "accent", 13);
            code.FontFamily = new System.Windows.Media.FontFamily("Consolas");
            Body.Children.Add(code);
            var no = ix.Without(group, key);
            // what another language says already is a beginning
            string have = "";
            foreach (var l in ix.Languages.Except(no))
            {
                var f = ix.FileOf(l, group, key, from);
                try { if (f != null && LangFiles.Read(TextFile.Load(f.Path).Text, false).TryGetValue(key, out var v)) have = v.value; } catch (IOException) { }
                if (have.Length > 0) { var t = Ui.Label(l + ": " + have, "muted", 12); t.TextWrapping = TextWrapping.Wrap; t.Margin = new Thickness(0, 6, 0, 0); Body.Children.Add(t); }
            }
            var boxes = new Dictionary<string, TextBox>();
            foreach (var l in no)
            {
                var r = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
                var t = Ui.Label(l);
                t.Width = 100;
                t.ToolTip = r.ToolTip = ix.FileOf(l, group, key, from)?.Path;
                r.Children.Add(t.DockTo(Dock.Left));
                r.Children.Add(boxes[l] = new TextBox { Text = have });
                Body.Children.Add(r);
            }
            var ok = Ui.TextButton(Loc.T("fix.add"), () => { Texts = boxes.ToDictionary(b => b.Key, b => b.Value.Text); Close(); }, true);
            void can() => ok.IsEnabled = boxes.Values.All(b => b.Text.Trim().Length > 0);
            foreach (var b in boxes.Values) b.TextChanged += (s, e) => can();
            can();
            ok.IsDefault = true;
            Buttons.Children.Add(ok);
            Buttons.Children.Add(Ui.TextButton(Loc.T("cancel"), Close));
            Body.Children.Add(Buttons);
            Loaded += (s, e) => { var b = boxes.Values.FirstOrDefault(); if (b != null) { b.Focus(); b.SelectAll(); } };
        }
    }
}
