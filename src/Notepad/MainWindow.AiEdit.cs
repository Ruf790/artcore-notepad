using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using ArtCore.Notepad.Core;

namespace ArtCore.Notepad
{
    // The local model changes the selected code; what it proposes is seen beside the code before anything is written. It also says what a commit is about.
    sealed partial class MainWindow
    {
        /// <summary>What the model is to change: the selected lines, otherwise the function around the cursor. Bytes; null = nothing here.</summary>
        (int a, int b)? EditPiece()
        {
            var s = Sci;
            if (s.HasSelection)
            {
                int x = s.LineOf(s.SelStart), y = s.LineOf(s.SelEnd);
                if (y > x && s.SelEnd == s.LineStart(y)) y--;
                return (s.LineStart(x), s.LineEnd(y));
            }
            // the block that begins with the nearest "function"
            int line = s.CaretLine;
            for (int l = (s.Int(M.GetFoldLevel, line) & C.SC_FOLDLEVELHEADERFLAG) != 0 ? line : s.Int(M.GetFoldParent, line); l >= 0; l = s.Int(M.GetFoldParent, l))
            {
                int h = l;
                if (Trimmed(s, h) == "{" && h > 0) h--;
                if (!System.Text.RegularExpressions.Regex.IsMatch(s.LineText(h), @"\b(function|fn|def|func|sub)\b|=>\s*\{|^\s*(public|private|protected|static|internal|async)\b.*\(")) continue;
                return (s.LineStart(h), s.LineEnd(s.Int(M.GetLastChild, l, -1)));
            }
            return s.LineText(line).Trim().Length > 0 ? (s.LineStart(line), s.LineEnd(line)) : ((int, int)?)null;
        }

        internal async Task<CompareWindow?> AiEdit()
        {
            if (!Editable()) return null;
            var d = Cur!;
            var p = EditPiece();
            if (p == null) { Say(Loc.T("ai.selectCode")); return null; }
            var (a, b) = p.Value;
            var code = Sci.Range(a, b);
            if (code.Length > 24000) { Info(Loc.T("ai.long")); return null; }
            Sci.Select(a, b);
            var wish = AutoName != null ? AutoName("ai.edit") : InputWindow.Ask(this, Loc.T("ai.editAsk"), S.AiWish);
            if (wish == null) return null;
            S.AiWish = wish;
            var c = await Ai(false);
            if (c == null || Cur != d) return null;
            _aiStop?.Cancel();
            var stop = _aiStop = new CancellationTokenSource();
            int version = d.Version, got = 0;
            string before = Sci.Range(Math.Max(0, a - 6000), a), after = Sci.Range(b, Math.Min(Sci.Length, b + 3000));
            var bar = Info(Loc.T("ai.thinking"), (Loc.T("cancel"), () => stop.Cancel()));
            string t;
            try { t = await Task.Run(() => c.Edit(code, wish, d.Lang.Title, d.Name, before, after, x => { got += x.Length; Dispatcher.BeginInvoke(new Action(() => { if (!stop.IsCancellationRequested) Say(Loc.T("ai.letters", got)); })); }, stop.Token)); }
            catch (OperationCanceledException) { return null; }
            catch (IOException ex) { Info(Loc.T("ai.failed", ex.Message), (Loc.T("cmd.settings"), () => ShowSettings("AiUrl"))); return null; }
            finally { _infos.Children.Remove(bar); }
            _stMsg.Text = "";
            if (t.Length == 0) { Say(Loc.T("ai.nothing")); return null; }
            if (t == code) { Say(Loc.T("ai.same")); return null; }
            if (!_docs.Contains(d) || d.Version != version) { Info(Loc.T("ai.moved")); return null; }
            // the whole text on both sides: the colours are right and the numbers are the ones of the file. Pieces can be taken one by one, or all at once
            bool put(string now)
            {
                if (!_docs.Contains(d) || d.Version != version) { Msg.Ask(_compare ?? (Window)this, Loc.T("ai.moved"), "OK"); return false; }
                With(d, s => s.ReplaceAllText(now));
                version = d.Version;
                return true;
            }
            var text = TextOf(d);
            int from = Utf8Map.ToChar(text, a);
            var full = text.Substring(0, from) + t + text.Substring(from + code.Length);
            var w = new CompareWindow(this, new CompareSide(d.Name + "  ·  " + Loc.T("ai.now"), text, d.Lang, x => put(x)), new CompareSide(Loc.T("ai.proposed") + "  ·  " + wish, full, d.Lang), () =>
            {
                if (!put(full)) return false;
                Show(d);
                Sci.Select(a, a + Encoding.UTF8.GetByteCount(t));
                Say(Loc.T("ai.taken"));
                return true;
            });
            _compare = w;
            w.Show();
            return w;
        }

        internal async Task CommitText()
        {
            if (_repo.Length == 0) return;
            await LoadGit();
            var files = _git.Files.Where(f => !_gitOff.Contains(f.Path)).ToList();
            if (files.Count == 0) { Say(Loc.T("git.noFiles")); return; }
            var c = await Ai(false);
            if (c == null) return;
            _aiStop?.Cancel();
            var stop = _aiStop = new CancellationTokenSource();
            Say(Loc.T("ai.thinking"));
            try
            {
                var known = files.Where(f => f.State != '?').SelectMany(f => f.From.Length > 0 ? new[] { f.Path, f.From } : new[] { f.Path }).ToArray();
                var diff = new StringBuilder();
                foreach (var f in files.Take(100)) diff.Append(f.State == '?' ? "new" : f.State == 'D' ? "deleted" : f.State == 'R' ? "renamed" : "changed").Append(": ").Append(f.Path).Append('\n');
                if (known.Length > 0 && known.Length < 300)
                {
                    // what is said about whole files is short, so that the model sees something of each of them
                    var a = await Git.Run(_repo, "", new[] { "--literal-pathspecs", "diff", "--no-color", "--no-ext-diff", "-U1", "HEAD", "--" }.Concat(known).ToArray());
                    if (a.Code == 0)
                    {
                        var parts = System.Text.RegularExpressions.Regex.Split(a.Out, @"(?=^diff --git )", System.Text.RegularExpressions.RegexOptions.Multiline).Where(x => x.Trim().Length > 0).ToList();
                        int each = Math.Max(700, 12000 / Math.Max(1, parts.Count));
                        foreach (var x in parts) diff.Append(x.Length > each ? x.Substring(0, each) + "\n…\n" : x);
                    }
                }
                foreach (var f in files.Where(f => f.State == '?' && File.Exists(Full(f.Path))).Take(5))
                {
                    var data = new FileInfo(Full(f.Path)).Length < 200000 ? TextFile.ReadShared(Full(f.Path)) : new byte[] { 0 };
                    if (!TextFile.LooksBinary(data)) { var t = TextFile.FromBytes(data).Text; diff.Append("\n+++ ").Append(f.Path).Append('\n').Append(t.Length > 900 ? t.Substring(0, 900) + "…" : t).Append('\n'); }
                }
                var last = (await Git.Run(_repo, "", "log", "-8", "--no-merges", "--format=%s")).Out.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
                var m = await Task.Run(() => c.CommitMessage(diff.ToString(), last, Loc.Lang == "en" ? "English" : "Russian", stop.Token));
                if (stop.IsCancellationRequested) return;
                _stMsg.Text = "";
                if (m.Length == 0) { Say(Loc.T("ai.nothing")); return; }
                _gitMessage.Text = m.Replace("\r", "").Replace("\n", "\r\n");
                _gitMessage.Focus();
                _gitMessage.CaretIndex = _gitMessage.Text.Length;
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { Info(Loc.T("ai.failed", ex.Message), (Loc.T("cmd.settings"), () => ShowSettings("AiUrl"))); }
        }
    }
}
