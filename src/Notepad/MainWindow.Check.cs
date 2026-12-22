using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using ArtCore.Notepad.Core;

namespace ArtCore.Notepad
{
    // Mistakes in the text: checked in the background after a pause in the typing.
    sealed partial class MainWindow
    {
        bool _checkBusy, _checkMore;
        string _checkError = "";
        /// <summary>php / node → the exe, looked for once.</summary>
        readonly Dictionary<string, string> _tools = new Dictionary<string, string>();

        async void StartCheck()
        {
            var d = Cur;
            if (d == null || !_ready) return;
            // the text on the screen first, then the others for the list of problems
            if ((d.CheckedVersion == d.Version || d.TriedVersion == d.Version || d.Page.Length > 0) && !_checkBusy) { ShowProblems(); d = NextToCheck(); if (d == null) return; }
            if (!S.CheckErrors || d.Huge || !Checks.Can(d.Lang, d.Path)) { ShowProblems(); return; }
            if (_checkBusy) { _checkMore = true; return; }
            _checkBusy = true;
            try
            {
                var text = TextOf(d);
                int version = d.TriedVersion = d.Version;
                var lang = d.Lang;
                var tool = Checks.Needs(lang);
                if (tool.Length > 0 && !_tools.ContainsKey(tool))
                {
                    var chosen = tool == "php" ? S.PhpPath : S.NodePath;
                    _tools[tool] = await Task.Run(() => Checks.Find(tool, chosen));
                }
                var exe = tool.Length > 0 ? _tools[tool] : "";
                if (tool == "node" && exe.Length == 0) { ShowProblems(); return; }
                List<Problem> found;
                if (lang.Id == "php" && exe.Length > 0) OwnPhp(exe);
                // scripts inside of a page: when there is node.exe, without asking for it
                bool scripts = (lang.Id == "php" || lang.Id == "html") && text.IndexOf("<script", StringComparison.OrdinalIgnoreCase) >= 0;
                if (scripts && !_tools.ContainsKey("node")) _tools["node"] = await Task.Run(() => Checks.Find("node", S.NodePath));
                var node = scripts ? _tools["node"] : "";
                bool deep = lang.Id == "php" && (S.CheckVars || S.CheckUnused || S.CheckArgs);
                var functions = deep ? Php : null;
                Func<string, List<Definition>>? project = null;
                if (deep && S.CheckArgs && d.Remote == null && d.Path.Length > 0)
                {
                    await Task.WhenAny(UpdateIndex(), Task.Delay(3000));
                    project = _index.Find;
                }
                bool vars = S.CheckVars, unused = S.CheckUnused, args = S.CheckArgs, langs = lang.Id == "php" && S.CheckLang && S.Folder.Length > 0 && d.Path.StartsWith(S.Folder.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase) && text.Contains("$lang->");
                var root = S.Folder;
                try
                {
                    found = await Task.Run(() =>
                    {
                        var r = exe.Length > 0 || tool.Length == 0 ? Checks.Run(lang, text, exe) : new List<Problem>();
                        if (functions != null && !r.Any(p => !p.Warning)) r.AddRange(PhpDeep(text, functions, project, vars, unused, args));
                        if (langs && !r.Any(p => !p.Warning)) { _langs = LangIndex.Read(root, _langs); r.AddRange(_langs.Check(text)); }
                        if (node.Length > 0) r.AddRange(Checks.PageScripts(text, node));
                        return r.OrderBy(p => p.Start).ToList();
                    });
                    _checkError = "";
                }
                catch (Exception ex) when (ex is System.ComponentModel.Win32Exception || ex is IOException || ex is TimeoutException || ex is InvalidOperationException || ex is UnauthorizedAccessException)
                {
                    _checkError = ex.Message;
                    ShowProblems();
                    return;
                }
                // the text went on meanwhile, the tab was closed: this answer is old
                if (d.Version != version || d.Lang != lang || !_docs.Contains(d) || !_ready) return;
                d.Problems = found;
                d.CheckedVersion = version;
                With(d, s => MarkProblems(s, d));
                ShowProblems();
            }
            finally
            {
                _checkBusy = false;
                if (_checkMore || NextToCheck() != null) { _checkMore = false; StartCheck(); }
            }
        }

        /// <summary>After a change in the settings.</summary>
        public void CheckAgain()
        {
            _tools.Clear();
            _checkError = "";
            foreach (var d in _docs)
            {
                d.CheckedVersion = d.TriedVersion = -1;
                if (S.CheckErrors || !d.Loaded) continue;
                d.Problems.Clear();
                With(d, s => MarkProblems(s, d));
            }
            StartCheck();
        }

        static void MarkProblems(SciWindow s, Doc d)
        {
            s.Call(M.MarkerDeleteAll, EditorStyle.MarkError);
            s.Call(M.MarkerDeleteAll, EditorStyle.MarkWarning);
            foreach (var i in new[] { EditorStyle.IndError, EditorStyle.IndWarning })
            {
                s.Call(M.SetIndicatorCurrent, i);
                s.Call(M.IndicatorClearRange, 0, s.Length);
            }
            if (d.Problems.Count == 0) return;
            var map = new Utf8Map(s.Text);
            foreach (var p in d.Problems)
            {
                int a = map.ToByte(p.Start), b = map.ToByte(p.Start + p.Length);
                s.Call(M.SetIndicatorCurrent, p.Warning ? EditorStyle.IndWarning : EditorStyle.IndError);
                s.Call(M.IndicatorFillRange, a, b - a);
                s.Call(M.MarkerAdd, p.Line - 1, p.Warning ? EditorStyle.MarkWarning : EditorStyle.MarkError);
            }
        }

        /// <summary>The number of mistakes in the status bar.</summary>
        void ShowProblems()
        {
            ProblemsChanged();
            var d = Cur;
            if (d == null || _errButton == null) return;
            bool on = S.CheckErrors && d.Page.Length == 0 && !d.Huge && Checks.Can(d.Lang, d.Path);
            _errButton.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            if (!on) return;
            var tool = Checks.Needs(d.Lang);
            if (tool.Length > 0 && _tools.TryGetValue(tool, out var exe) && exe.Length == 0)
            {
                _stErr.Text = Loc.T(tool == "php" ? "check.noPhp" : "check.noNode");
                _errButton.ToolTip = Loc.T("check.tipTool");
                if (d.Problems.Count == 0) return;
            }
            if (_checkError.Length > 0) { _stErr.Text = Loc.T("check.failed", _checkError); _errButton.ToolTip = null; return; }
            if (d.CheckedVersion < 0) { _stErr.Text = ""; return; }
            int e = d.Problems.Count(p => !p.Warning), w = d.Problems.Count - e;
            _stErr.Text = "";
            foreach (var (icon, n) in new[] { (Fa.CircleXmark, e), (Fa.TriangleExclamation, w) })
            {
                _stErr.Inlines.Add(new System.Windows.Documents.Run(icon) { FontFamily = Ui.Icons, FontSize = 10.5 });
                _stErr.Inlines.Add(new System.Windows.Documents.Run(" " + n + (icon == Fa.CircleXmark ? "   " : "")));
            }
            _errButton.ToolTip = e + w > 0 ? ErrorText(d) + "\n" + Loc.T("check.tipList") : Loc.T("check.tipOk", tool.Length > 0 && _tools.TryGetValue(tool, out var x2) ? x2 : Loc.T("check.builtin"));
        }

        void OnErrorButton()
        {
            var tool = Cur == null ? "" : Checks.Needs(Cur.Lang);
            if (tool.Length > 0 && _tools.TryGetValue(tool, out var exe) && exe.Length == 0) ShowSettings("PhpPath");
            else ShowBottom("problems");
        }

        void NextProblem(int dir)
        {
            var d = Cur!;
            // where the marks are now: the text may have moved since the check
            var lines = new SortedSet<int>();
            int bits = 1 << EditorStyle.MarkError | 1 << EditorStyle.MarkWarning;
            for (int l = Sci.Int(M.MarkerNext, 0, bits); l >= 0; l = Sci.Int(M.MarkerNext, l + 1, bits)) lines.Add(l);
            if (lines.Count == 0 || d.Problems.Count == 0) { Say(Loc.T("check.none")); return; }
            int cur = Sci.CaretLine;
            int to = dir > 0 ? lines.Where(l => l > cur).DefaultIfEmpty(lines.Min).First() : lines.Where(l => l < cur).DefaultIfEmpty(lines.Max).Last();
            Sci.GoToLine(to);
            var p = d.Problems.FirstOrDefault(x => x.Line - 1 == to);
            if (p != null && d.CheckedVersion == d.Version)
            {
                int at = new Utf8Map(Sci.Text).ToByte(p.Start);
                Sci.Call(M.GotoPos, at);
                _view.FocusEditor();
                Sci.Str(M.CallTipShow, at, Tip(d, to));
            }
        }

        static string Tip(Doc d, int line) => string.Join("\n", d.Problems.Where(p => p.Line - 1 == line).Select(p => p.Message + (p.Fix.Length > 0 && _fixKeys.Length > 0 ? "  (" + _fixKeys + ")" : "")).Distinct());
        /// <summary>The keys of "Fix…", for the tips.</summary>
        static string _fixKeys = "";

        bool ProblemTip(EditorView v, int pos)
        {
            var d = v.Doc;
            if (d == null || pos < 0 || d.Problems.Count == 0 || d.CheckedVersion != d.Version) return false;
            if (v.Sci.Int(M.IndicatorValueAt, EditorStyle.IndError, pos) == 0 && v.Sci.Int(M.IndicatorValueAt, EditorStyle.IndWarning, pos) == 0) return false;
            var t = Tip(d, v.Sci.LineOf(pos));
            if (t.Length > 0) v.Sci.Str(M.CallTipShow, pos, t);
            return t.Length > 0;
        }
    }
}
