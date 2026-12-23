using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using ArtCore.Notepad.Core;

namespace ArtCore.Notepad
{
    // PHP: selected code as a function, an expression as a variable, the comment over a function; what another version of PHP will not take.
    sealed partial class MainWindow
    {
        /// <summary>Another text in place of this one: only the part that differs is written, one step for Ctrl+Z.</summary>
        void ChangeText(string now)
        {
            var t = Sci.Text;
            int a = 0, e = 0;
            while (a < t.Length && a < now.Length && t[a] == now[a]) a++;
            while (e < t.Length - a && e < now.Length - a && t[t.Length - 1 - e] == now[now.Length - 1 - e]) e++;
            // not through the middle of a pair or between \r and \n
            while (a > 0 && (char.IsHighSurrogate(t[a - 1]) || t[a - 1] == '\r')) a--;
            while (e > 0 && (char.IsLowSurrogate(t[t.Length - e]) || t[t.Length - e] == '\n')) e--;
            var map = new Utf8Map(t);
            Sci.Call(M.BeginUndoAction);
            Sci.Replace(map.ToByte(a), map.ToByte(t.Length - e), now.Substring(a, now.Length - a - e));
            Sci.Call(M.EndUndoAction);
        }

        string OneIndent => Cur!.UseTabs ? "\t" : new string(' ', Cur.TabSize);

        void Done(PhpExtract r, bool select)
        {
            ChangeText(r.Text);
            var m = new Utf8Map(r.Text);
            int a = m.ToByte(r.Start), b = m.ToByte(r.Start + (select ? r.Length : 0));
            Sci.Select(a, b);
            _view.FocusEditor();
            _backupTimer.Start();
        }

        /// <summary>Is this argument of a function taken by reference: PHP itself, or a function of the project.</summary>
        bool ByRef(string name, bool method, int arg)
        {
            bool amp(string sig) { var p = PhpFunctions.Params(sig); return p.Count > 0 && (arg < p.Count ? p[arg] : p[p.Count - 1].Contains("...") ? p[p.Count - 1] : "").Contains("&"); }
            if (!method && Php.ByRef(name, arg) is bool known) return known;
            return ProjectIndex.Scan(TextOf(Cur!), "x.php").Where(d => !d.Js).Concat(_index.Find(name)).Any(d => Same(d.Name, name) && d.Kind == "function" && d.Class.Length > 0 == method && amp(d.Signature)) || method && Php.Methods(name).Any(amp);
        }

        async Task Extract(bool function)
        {
            if (!Editable()) return;
            var d = Cur!;
            if (d.Lang.Id != "php") { Say(Loc.T("ext.php")); return; }
            var t = TextOf(d);
            int a = Utf8Map.ToChar(t, Sci.SelStart), b = Utf8Map.ToChar(t, Sci.SelEnd);
            if (function) { Say(Loc.T("goto.looking")); await UpdateIndex(); _stMsg.Text = ""; if (Cur != d || TextOf(d) != t) return; }
            PhpExtract make(string name) => function
                ? PhpExtract.Function(t, a, b, name, OneIndent, TextFile.EolString(d.Eol), ByRef, n => Php.Get(n) != null || _index.Find(n).Any(x => x.Kind == "function" && x.Class.Length == 0))
                : PhpExtract.Variable(t, a, b, name, TextFile.EolString(d.Eol));
            try
            {
                // what cannot be done is said before the name is asked for
                make("acn_new_name_0");
                var title = Loc.T(function ? "cmd.extractFunction" : "cmd.extractVariable");
                var name = AutoName != null ? AutoName(title) : InputWindow.Ask(this, title, function ? "newFunction" : "value");
                if (name == null) return;
                var r = make(name.Trim().TrimStart('$'));
                Done(r, false);
                Say(Loc.T("ext.done", r.Signature));
            }
            catch (RefactorException ex) { Info(ex.Message); }
        }

        void MakeDoc()
        {
            if (!Editable()) return;
            var d = Cur!;
            if (d.Lang.Id != "php") { Say(Loc.T("ext.php")); return; }
            var t = TextOf(d);
            try { Done(PhpExtract.Doc(t, Utf8Map.ToChar(t, Sci.Caret), TextFile.EolString(d.Eol)), false); }
            catch (RefactorException ex) { Info(ex.Message); }
        }

        // ------------------------------------------------------------------ another version of PHP

        IEnumerable<object> VersionItems() => PhpVersions.All.Reverse().Select(v => (object)Item("PHP " + v, "", () => { var _ = CheckVersion(v); }, null, true, S.PhpTarget == v));

        void AskVersion()
        {
            var m = MenuOf(VersionItems());
            m.Placement = PlacementMode.Bottom;
            m.PlacementTarget = _tabTools;
            m.IsOpen = true;
        }

        /// <summary>The whole folder, or the text when there is none: what this version does not have, calls deprecated or does not know yet.</summary>
        internal async Task CheckVersion(string version)
        {
            if (_ffStop != null) { _ffStop.Cancel(); return; }
            S.PhpTarget = version;
            var cur = Cur!;
            bool folder = Directory.Exists(S.Folder);
            if (!folder && cur.Lang.Id != "php") { PickFolder(); folder = Directory.Exists(S.Folder); if (!folder) return; }
            var stop = _ffStop = new CancellationTokenSource();
            var root = S.Folder;
            var open = _docs.Where(d => d.Path.Length > 0 && d.Loaded).ToDictionary(d => d.Path, TextOf, StringComparer.OrdinalIgnoreCase);
            string single = folder ? "" : TextOf(cur), where = cur.Path.Length > 0 ? cur.Path : cur.Title;
            var errors = new List<string>();
            ShowResults(Loc.T("ver.running", version), new List<FileHit>());
            try
            {
                var (hits, files) = await Task.Run(() =>
                {
                    var texts = folder ? ProjectTexts(root, "*.php;*.inc;*.phtml", open, stop.Token, errors).ToList() : new List<(string path, string text)> { (where, single) };
                    var own = new HashSet<string>(texts.SelectMany(x => ProjectIndex.Scan(x.text, "x.php")).Where(d => !d.Js && d.Kind == "function" && d.Class.Length == 0).Select(d => d.Name), StringComparer.OrdinalIgnoreCase);
                    var l = new List<FileHit>();
                    foreach (var x in texts)
                    {
                        stop.Token.ThrowIfCancellationRequested();
                        foreach (var p in PhpVersions.Check(x.text, version, own.Contains))
                        {
                            var h = HitAt(x.path, x.text, p.Start, p.Length, p.Message);
                            h.Review = "php:" + (p.Warning ? "old" : "gone");
                            l.Add(h);
                        }
                    }
                    return (l, texts.Count);
                });
                var sorted = hits.OrderBy(h => h.Review != "php:gone").ThenBy(h => h.Path, StringComparer.OrdinalIgnoreCase).ThenBy(h => h.Line).ToList();
                int bad = sorted.Count(h => h.Review == "php:gone");
                ShowResults(sorted.Count == 0 ? Loc.T("ver.none", version, files) : Loc.T("ver.found", version, files, bad, sorted.Count - bad), sorted, errors);
            }
            catch (OperationCanceledException) { ShowResults(Loc.T("ff.stopped"), new List<FileHit>()); }
            finally { _ffStop = null; }
        }
    }
}
