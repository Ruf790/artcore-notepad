using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Controls.Primitives;
using ArtCore.Notepad.Core;

namespace ArtCore.Notepad
{
    // JavaScript and CSS as members of the project: where a function or a class is declared, where it is used, what can follow a point.
    sealed partial class MainWindow
    {
        static bool MayStyle(Doc d) => d.Lang.Id == "php" || d.Lang.Id == "html" || JsCode.IsJs(d.Lang.Id) || d.Lang.Id == "css" || d.Lang.Id == "scss" || d.Lang.Id == "less";
        static string NameOf(Doc d) => d.Path.Length > 0 ? d.Path : "x." + (d.Lang.Ext.Length > 0 ? d.Lang.Ext[0] : "txt");

        /// <summary>The class (.x) or the id (#x) at this byte of the text; "" = there is none.</summary>
        string StyleAt(SciWindow s, int pos)
        {
            var d = Cur!;
            if (!MayStyle(d) || s.Length > 2 << 20) return "";
            var t = TextOf(d);
            return CssCode.NameAt(t, Utf8Map.ToChar(t, pos), NameOf(d));
        }

        /// <summary>A script file, or a place inside of a script or onclick="…" of a page.</summary>
        bool InScript(SciWindow s, int pos)
        {
            var d = Cur!;
            if (JsCode.IsJs(d.Lang.Id)) return true;
            if (d.Lang.Id != "php" && d.Lang.Id != "html" || s.Length > 2 << 20 || InPhp(s, pos)) return false;
            var t = TextOf(d);
            int i = Utf8Map.ToChar(t, pos);
            // the last tag before the place tells it without reading the whole page
            int a = t.LastIndexOf("<script", Math.Max(0, Math.Min(i, t.Length - 1)), StringComparison.OrdinalIgnoreCase), b = t.LastIndexOf("</script", Math.Max(0, Math.Min(i, t.Length - 1)), StringComparison.OrdinalIgnoreCase);
            if (a > b && t.IndexOf('>', a) is int g && g >= 0 && g < i) return true;
            var line = t.Substring(t.LastIndexOf('\n', Math.Max(0, i - 1)) + 1, i - t.LastIndexOf('\n', Math.Max(0, i - 1)) - 1);
            return Regex.IsMatch(line, @"\son[a-z]+\s*=\s*\\?(?:""[^""<>]*|'[^'<>]*)$|javascript:[^""'<>]*$", RegexOptions.IgnoreCase);
        }

        static Definition StyleDefinition(CssName c) => new Definition { Name = c.Name, Kind = "css", Signature = c.Selector, Path = c.Path, Line = c.Line, Js = true };

        /// <summary>The rules for a class: first the ones of this text, as it is now.</summary>
        List<Definition> StylesOf(string name)
        {
            var d = Cur!;
            var own = CssCode.Scan(Sci.Length < 2 << 20 ? TextOf(d) : "", NameOf(d)).Where(c => c.Name == name).OrderByDescending(c => c.Main).Select(c => { c.Path = d.Path; return c; });
            return own.Concat(_index.FindCss(name).Where(c => !Same(c.Path, d.Path))).GroupBy(c => (c.Path, c.Line)).Select(g => StyleDefinition(g.First())).Take(30).ToList();
        }

        /// <summary>The functions of scripts under the word at the place; after a point the ones of what stands before it, when that is known.</summary>
        List<Definition> ScriptsAt(SciWindow s, int pos)
        {
            var d = Cur!;
            int a = s.Int(M.WordStartPosition, pos, 1), b = s.Int(M.WordEndPosition, pos, 1);
            if (b <= a) return new List<Definition>();
            // $ is a part of a name here
            while (a > 0 && s.ByteAt(a - 1) == '$') a--;
            var w = s.Range(a, b);
            var t = TextOf(d);
            var owner = JsCode.Before(t, Utf8Map.ToChar(t, b));
            var l = ProjectIndex.Scan(t, NameOf(d)).Where(x => x.Js && x.Name == w).Select(x => { x.Path = d.Path; return x; }).Concat(_index.FindJs(w).Where(x => !Same(x.Path, d.Path))).ToList();
            if (owner == null) return l.OrderBy(x => x.Class.Length == 0).ToList();
            if (owner.Length == 0) { var free = l.Where(x => x.Class.Length == 0).ToList(); return free.Count > 0 ? free : l; }
            var known = l.Where(x => x.Class == owner).ToList();
            return known.Count > 0 ? known : l.Where(x => x.Class.Length > 0).ToList();
        }

        /// <summary>F12 on a class of CSS or a function of a script. False = something else is here.</summary>
        async Task<bool> GoToScript()
        {
            var d = Cur!;
            var s = Sci;
            int pos = s.Caret;
            var style = StyleAt(s, pos);
            bool sheet = d.Lang.Id == "css" || d.Lang.Id == "scss" || d.Lang.Id == "less";
            if (style.Length == 0 && !InScript(s, pos)) return sheet;
            var w = style.Length > 0 ? style : WordHere();
            Say(Loc.T("goto.looking"));
            await UpdateIndex();
            _stMsg.Text = "";
            if (Cur != d) return true;
            var l = style.Length > 0 ? StylesOf(style) : ScriptsAt(s, pos);
            int line = s.LineOf(pos) + 1;
            // in the style sheet itself: the other rules, or the pages
            if (sheet) { l = l.Where(x => x.Line != line || !Same(x.Path, d.Path)).ToList(); if (l.Count == 0) { Usages(); return true; } }
            if (l.Count == 0) { Say(Loc.T("goto.notFound", w)); return true; }
            if (l.Count == 1 || style.Length > 0 && l.Skip(1).All(x => x.Signature != style && l[0].Signature == style)) { GoTo(l[0]); return true; }
            var m = MenuOf(l.Select(x => (object)Item((x.Kind == "css" ? x.Signature : x.Title) + "   " + (x.Path.Length > 0 ? Path.GetFileName(x.Path) : d.Name) + ":" + x.Line, "", () => GoTo(x))));
            m.Placement = PlacementMode.Relative;
            m.PlacementTarget = _editors;
            m.HorizontalOffset = 60;
            m.VerticalOffset = 20;
            m.IsOpen = true;
            return true;
        }

        /// <summary>The texts of the project that can hold scripts, pages and styles: the open ones as they are now.</summary>
        IEnumerable<(string path, string text)> ProjectTexts(string root, string masks, Dictionary<string, string> open, CancellationToken stop, List<string> errors)
        {
            foreach (var f in new FolderSearch { Root = root, Masks = masks }.EnumerateFiles(stop))
            {
                if (f.IndexOf("\\vendor\\", StringComparison.OrdinalIgnoreCase) >= 0 || f.IndexOf("\\node_modules\\", StringComparison.OrdinalIgnoreCase) >= 0 || f.IndexOf(".min.", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                string t;
                try
                {
                    if (!open.TryGetValue(f, out t!))
                    {
                        if (new FileInfo(f).Length > 4 << 20) continue;
                        var data = TextFile.ReadShared(f);
                        if (TextFile.LooksBinary(data)) continue;
                        t = TextFile.Detect(data).Decode(data);
                    }
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { errors.Add(f + ": " + ex.Message); continue; }
                yield return (f, t);
            }
        }

        /// <summary>A place of a text as a line of the results.</summary>
        internal static FileHit HitAt(string path, string text, int start, int length, string note = "")
        {
            int a = start > 0 ? text.LastIndexOf('\n', Math.Min(start, text.Length) - 1) + 1 : 0, b = text.IndexOf('\n', Math.Min(start, text.Length));
            if (b < 0) b = text.Length;
            int line = 1;
            for (int i = 0; i < a; i++) if (text[i] == '\n') line++;
            while (a < start && char.IsWhiteSpace(text[a])) a++;
            if (start - a > 120) a = start - 60;
            var show = text.Substring(a, Math.Min(300, b - a)).TrimEnd('\r');
            int s = Math.Min(start - a, show.Length);
            return new FileHit { Path = path, Line = line, Text = show, Start = s, Length = Math.Max(0, Math.Min(length, show.Length - s)), Index = start, MatchLength = length, Note = note };
        }

        const string PageMasks = "*.php;*.inc;*.phtml;*.html;*.htm;*.tpl;*.js;*.mjs;*.jsx;*.ts;*.tsx;*.vue";

        /// <summary>Where a function of a script or a class of CSS is used: real places, not every text with the same letters. False = not here.</summary>
        bool ScriptUsages()
        {
            var s = Sci;
            var d = Cur!;
            int pos = s.HasSelection ? s.SelStart : s.Caret;
            var style = StyleAt(s, pos);
            if (style.Length == 0 && !InScript(s, pos)) return false;
            var w = style.Length > 0 ? style : WordHere();
            if (w.Length == 0) return false;
            var _ = ShowUses(w, style.Length > 0);
            return true;
        }

        internal async Task ShowUses(string w, bool style)
        {
            if (_ffStop != null) { _ffStop.Cancel(); return; }
            var d = Cur!;
            var stop = _ffStop = new CancellationTokenSource();
            var open = _docs.Where(x => x.Path.Length > 0 && x.Loaded).ToDictionary(x => x.Path, TextOf, StringComparer.OrdinalIgnoreCase);
            var errors = new List<string>();
            var root = IndexRoot;
            string here = d.Path.Length > 0 ? d.Path : d.Title, name = NameOf(d), text = TextOf(d);
            bool alone = root.Length == 0 || !Directory.Exists(root) || d.Path.Length == 0;
            ShowResults(Loc.T("ff.searching"), new List<FileHit>());
            try
            {
                var hits = await Task.Run(() =>
                {
                    var r = new List<FileHit>();
                    foreach (var (path, t) in alone ? new[] { (here, text) } : ProjectTexts(root, PageMasks + (style ? ";*.css;*.scss;*.less" : ""), open, stop.Token, errors))
                    {
                        var p = path == here ? name : path;
                        if (style)
                        {
                            foreach (var c in CssCode.Scan(t, p).Where(c => c.Name == w)) r.Add(HitAt(path, t, c.Start, c.Length, Loc.T("use.rule")));
                            if (!CssCode.IsStyle(p)) foreach (var u in CssCode.Uses(t, w)) r.Add(HitAt(path, t, u.start, u.length));
                        }
                        else
                        {
                            var at = new HashSet<int>(JsCode.Scan(JsCode.CodeOf(t, p, out _), p).Where(x => x.Name == w).Select(x => x.Line));
                            foreach (var u in JsCode.Uses(t, p, w)) { var h = HitAt(path, t, u.start, u.length); if (at.Remove(h.Line)) h.Note = Loc.T("use.declared"); r.Add(h); }
                        }
                    }
                    return r.OrderBy(h => h.Note.Length == 0).ThenBy(h => h.Path, StringComparer.OrdinalIgnoreCase).ThenBy(h => h.Line).ToList();
                });
                ShowResults(hits.Count == 0 ? Loc.T("goto.notFound", w) : Loc.T("use.found", w, hits.Count(h => h.Note.Length == 0), hits.Select(h => h.Path).Distinct().Count()), hits, errors);
            }
            catch (OperationCanceledException) { ShowResults(Loc.T("ff.stopped"), new List<FileHit>()); }
            finally { _ffStop = null; }
        }

        /// <summary>Classes that have rules, but no page and no script names them.</summary>
        internal async Task UnusedStyles()
        {
            if (_ffStop != null) { _ffStop.Cancel(); return; }
            if (!Directory.Exists(S.Folder)) { PickFolder(); if (!Directory.Exists(S.Folder)) return; }
            var stop = _ffStop = new CancellationTokenSource();
            var root = S.Folder;
            var open = _docs.Where(x => x.Path.Length > 0 && x.Loaded).ToDictionary(x => x.Path, TextOf, StringComparer.OrdinalIgnoreCase);
            var errors = new List<string>();
            ShowResults(Loc.T("dead.running"), new List<FileHit>());
            try
            {
                var (hits, all) = await Task.Run(() =>
                {
                    var names = new List<CssName>();
                    var texts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var (path, t) in ProjectTexts(root, PageMasks + ";*.css;*.scss;*.less;*.json;*.xml;*.sql;*.txt;*.md;*.twig;*.latte;*.cshtml;*.svg", open, stop.Token, errors))
                    {
                        texts[path] = t;
                        names.AddRange(CssCode.Scan(t, path));
                    }
                    // the <style> of a page has the names as words too: they are not a use
                    var pages = texts.Where(x => !CssCode.IsStyle(x.Key)).Select(x => Regex.Replace(x.Value, @"<style\b.*?</style\s*>", " ", RegexOptions.IgnoreCase | RegexOptions.Singleline));
                    var l = CssCode.Unused(names, pages).Select(c => { var h = HitAt(c.Path, texts[c.Path], c.Start, c.Length); h.Review = "css:" + c.Name; return h; }).ToList();
                    return (l, names.Where(n => !n.Foreign && n.Name[0] == '.').Select(n => n.Name).Distinct().Count());
                });
                ShowResults(all == 0 ? Loc.T("css.nothing") : hits.Count == 0 ? Loc.T("css.none", all) : Loc.T("css.found", hits.Count, all) + "  " + Loc.T("dead.warn"), hits, errors);
            }
            catch (OperationCanceledException) { ShowResults(Loc.T("ff.stopped"), new List<FileHit>()); }
            finally { _ffStop = null; }
        }

        // ------------------------------------------------------------------ while typing

        /// <summary>Classes in class="…", functions of the project in a script, members after a point. False = nothing of this is here.</summary>
        bool ScriptWords(bool asked)
        {
            var s = Sci;
            var d = Cur!;
            if (!MayStyle(d) || s.Length > 2 << 20) return false;
            int pos = s.Caret;
            var t = TextOf(d);
            int i = Utf8Map.ToChar(t, pos), a = i;
            FreshIndex();
            if (d.Lang.Id != "css" && d.Lang.Id != "scss" && d.Lang.Id != "less")
            {
                while (a > 0 && (char.IsLetterOrDigit(t[a - 1]) || t[a - 1] == '-' || t[a - 1] == '_')) a--;
                var place = CssCode.PlaceAt(t, a);
                char sign = place == 'c' ? '.' : place == 'i' ? '#' : place == 's' && a > 0 && (t[a - 1] == '.' || t[a - 1] == '#') ? t[a - 1] : ' ';
                if (sign != ' ')
                {
                    var pre = t.Substring(a, i - a);
                    if (!asked && pre.Length < 1) return false;
                    return Offer(pre, _index.CssNames.Concat(CssCode.Scan(t, NameOf(d)).Select(c => c.Name)).Where(n => n[0] == sign).Select(n => n.Substring(1)));
                }
            }
            if (!InScript(s, pos)) return false;
            a = i;
            while (a > 0 && (char.IsLetterOrDigit(t[a - 1]) || t[a - 1] == '_' || t[a - 1] == '$')) a--;
            if (a < 1 || t[a - 1] != '.') return false;
            var owner = JsCode.Before(t, i);
            if (string.IsNullOrEmpty(owner)) return false;
            var own = ProjectIndex.Scan(t, NameOf(d)).Where(x => x.Js);
            return Offer(t.Substring(a, i - a), own.Concat(_index.Js).Where(x => x.Class == owner && x.Name[0] != '#').Select(x => x.Kind == "function" ? x.Name + "()" : x.Name));
        }

        bool Offer(string pre, IEnumerable<string> words)
        {
            var l = words.Where(w => w.StartsWith(pre, StringComparison.OrdinalIgnoreCase) && w != pre && w.IndexOf(' ') < 0).Distinct(StringComparer.Ordinal).Take(400).ToList();
            if (l.Count == 0) { if (Sci.Int(M.AutoCActive) != 0) Sci.Call(M.AutoCCancel); return false; }
            Sci.Str(M.AutoCShow, Encoding.UTF8.GetByteCount(pre), string.Join(" ", l));
            return true;
        }

        /// <summary>The parameters of a function of the project while its call is typed.</summary>
        bool ScriptSignature()
        {
            var s = Sci;
            var d = Cur!;
            int pos = s.Caret;
            if (!S.PhpTips || s.Length > 2 << 20 || !InScript(s, pos)) return false;
            var t = TextOf(d);
            var c = JsCode.CallAt(d.Lang.Id == "php" || d.Lang.Id == "html" ? JsCode.CodeOf(t, NameOf(d), out _) : t, Utf8Map.ToChar(t, pos));
            if (c == null) { CloseTip(); return true; }
            var l = ProjectIndex.Scan(t, NameOf(d)).Where(x => x.Js && x.Name == c.Value.name).Concat(_index.FindJs(c.Value.name).Where(x => !Same(x.Path, d.Path))).Where(x => x.Signature.Length > 0).ToList();
            l = c.Value.owner.Length == 0 ? l.Where(x => x.Class.Length == 0).ToList() : l.Any(x => x.Class == c.Value.owner) ? l.Where(x => x.Class == c.Value.owner).ToList() : l.Where(x => x.Class.Length > 0).ToList();
            var sigs = l.Select(x => x.Title).Distinct().Take(4).ToList();
            if (sigs.Count == 0) { CloseTip(); return true; }
            ShowSignature(string.Join("\n", sigs), new Utf8Map(t).ToByte(Math.Min(c.Value.open, t.Length)), sigs.Count == 1 ? c.Value.arg : -1);
            return true;
        }

        /// <summary>A signature over the call, the parameter that is being typed marked; -1 = none.</summary>
        void ShowSignature(string text, int at, int arg)
        {
            var sig = Wrap(text);
            Sci.Str(M.CallTipShow, at, sig);
            _tip = true;
            if (arg < 0) return;
            var p = PhpFunctions.ParamRanges(sig);
            if (p.Count == 0) return;
            var r = p[Math.Min(arg, p.Count - 1)];
            if (arg >= p.Count && !sig.Substring(r.start, r.len).Contains("...")) return;
            var inner = sig.Substring(r.start, r.len);
            int a = Encoding.UTF8.GetByteCount(sig.Substring(0, r.start + inner.Length - inner.TrimStart().Length));
            Sci.Call(M.CallTipSetHlt, a, a + Encoding.UTF8.GetByteCount(inner.Trim()));
        }
    }
}
