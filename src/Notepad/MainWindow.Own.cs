using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Controls;
using ArtCore.Notepad.Core;

namespace ArtCore.Notepad
{
    // Commands of the user's own: programs that get the text and give something back.
    sealed partial class MainWindow
    {
        List<OwnCommand> _own = new List<OwnCommand>();
        string _ownError = "", _ownKeys = "";

        void LoadOwn()
        {
            _ownError = "";
            try { _own = OwnCommand.Load(); }
            catch (Exception ex) when (ex is FormatException || ex is IOException || ex is UnauthorizedAccessException) { _ownError = Loc.T("own.broken", ex.Message); }
        }

        /// <summary>They are commands like the others: in the list of commands, in the window of shortcuts, in the menu.</summary>
        void AddOwn()
        {
            _ownKeys = "";
            foreach (var x in _own)
            {
                var id = "own." + x.Name;
                // a plain letter would never reach the text again, and keys of another command stay with it
                var (vk, mods) = Hotkey.Parse(x.Keys);
                bool chord = Hotkey.Chord(x.Keys).first.vk != 0;
                if (x.Keys.Length > 0 && (!chord && (vk == 0 || Hotkey.Refuse(vk, mods).Length > 0) || KeysTakenBy(x.Keys, id).Length > 0)) { _ownKeys = Loc.T("own.keys", x.Name, x.Keys); x.Keys = ""; }
                var keys = OwnKeys(id, x.Keys);
                var c = new Command { Id = id, Title = x.Name, Icon = Fa.PuzzlePiece, Keys = keys, Run = () => { var _ = RunOwn(x); } };
                (c.Vk, c.Mods) = Hotkey.Parse(keys);
                c.Chord = Hotkey.Chord(keys);
                _cmd[id] = c;
            }
        }

        void EditOwn()
        {
            try { if (!File.Exists(OwnCommand.FilePath)) { File.WriteAllText(OwnCommand.FilePath, OwnCommand.Default, new UTF8Encoding(false)); OwnAgain(); } Open(OwnCommand.FilePath); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { Info(ex.Message); }
        }

        void OwnAgain()
        {
            LoadOwn();
            BuildCommands();
            BuildBars();
            if (_ownError.Length + _ownKeys.Length > 0) Info(_ownError.Length > 0 ? _ownError : _ownKeys); else Say(Loc.T("own.again", _own.Count));
        }

        IEnumerable<object> OwnItems()
        {
            if (_ownError.Length > 0) yield return Item(_ownError, Fa.TriangleExclamation, EditOwn);
            foreach (var x in _own) yield return Cmd("own." + x.Name);
            if (_own.Count > 0 || _ownError.Length > 0) yield return new Separator();
            yield return Cmd("ownCommands");
        }

        static string ExeOf(string name)
        {
            if (name.IndexOfAny(new[] { '\\', '/' }) >= 0) return File.Exists(name) ? Path.GetFullPath(name) : "";
            var bare = name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name.Substring(0, name.Length - 4) : name;
            if (Same(bare, "git")) return Git.Exe;
            return Checks.Find(bare, Same(bare, "php") ? S.PhpPath : Same(bare, "node") ? S.NodePath : "");
        }

        internal async Task RunOwn(OwnCommand x)
        {
            var d = Cur!;
            if (d.Page.Length > 0) return;
            if ((x.Output == "replace" || x.Output == "insert") && !Editable()) return;
            if (x.Save && (d.Path.Length == 0 || d.IsDirty) && !Save(d)) return;
            var s = Sci;
            string path = d.Remote == null ? d.Path : "";
            var args = x.Fill(new Dictionary<string, string>
            {
                ["file"] = path, ["name"] = d.Name, ["folder"] = path.Length > 0 ? Path.GetDirectoryName(path)! : S.Folder, ["project"] = S.Folder, ["line"] = (s.CaretLine + 1).ToString(), ["word"] = WordHere(),
            }, out var missing);
            if (args == null) { Info(Loc.T("own.noPlace", missing)); return; }
            var exe = await Task.Run(() => ExeOf(x.Run));
            if (exe.Length == 0) { Info(Loc.T("own.noExe", x.Run), (Loc.T("cmd.ownCommands"), EditOwn)); return; }
            var ext = Path.GetExtension(exe).ToLowerInvariant();
            if ((ext == ".bat" || ext == ".cmd") && args.FirstOrDefault(a => !OwnCommand.SafeForBatch(a)) is string bad) { Info(Loc.T("own.batch", bad)); return; }
            // read after the waiting: this is what the answer takes the place of
            if (Cur != d) return;
            int a0 = s.SelStart, b0 = s.SelEnd, version = d.Version;
            if (x.Input == "text" || a0 == b0) { a0 = 0; b0 = s.Length; }
            var input = x.Input == "none" ? "" : s.Range(a0, b0);
            Say(Loc.T("own.running", x.Name));
            string output, error;
            int code;
            try { (output, error, code) = await Task.Run(() => Start(exe, args, input, path.Length > 0 ? Path.GetDirectoryName(path)! : S.Folder)); }
            catch (TimeoutException) { Info(Loc.T("own.long", x.Name)); return; }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception || ex is IOException || ex is InvalidOperationException) { Info(x.Name + ": " + ex.Message); return; }
            if (code != 0)
            {
                Out(x.Name + "\r\n" + error + output);
                Info(Loc.T("own.failed", x.Name, code) + (error.Trim().Length > 0 ? ": " + error.Trim().Split('\n')[0].Trim() : ""), (Loc.T("cmd.output"), () => ShowBottom("output")));
                return;
            }
            if (error.Trim().Length > 0) Out(x.Name + "\r\n" + error);
            if (x.Output == "panel") { Out(x.Name + "\r\n" + (output.Length > 0 ? output : Loc.T("own.empty"))); ShowBottom("output"); return; }
            if (output.Length == 0) { Say(Loc.T("own.empty")); return; }           // an empty answer never wipes the text
            if (x.Output == "new") { NewDoc(output.Replace("\r\n", "\n").Replace("\n", "\r\n"), "", d.Lang); return; }
            if (Cur != d || d.Version != version || !Editable()) { Out(x.Name + "\r\n" + output); Info(Loc.T("own.changed"), (Loc.T("cmd.output"), () => ShowBottom("output"))); return; }
            output = output.Replace("\r\n", "\n").Replace("\n", TextFile.EolString(d.Eol));
            // a program ends its answer with a new line; the selection had none
            if (x.Output == "insert" || !input.EndsWith("\n") && !input.EndsWith("\r")) output = output.TrimEnd('\r', '\n');
            if (x.Output == "insert") { a0 = b0 = Sci.Caret; }
            Sci.Call(M.BeginUndoAction);
            Sci.Replace(a0, b0, output);
            Sci.Call(M.EndUndoAction);
            int n = Encoding.UTF8.GetByteCount(output);
            if (x.Output == "insert") Sci.Select(a0 + n, a0 + n); else if (b0 - a0 < Sci.Length) Sci.Select(a0, a0 + n);
            _view.FocusEditor();
            Say(Loc.T("own.done", x.Name));
        }

        static (string output, string error, int code) Start(string exe, List<string> args, string input, string dir)
        {
            var utf8 = new UTF8Encoding(false);
            var psi = new ProcessStartInfo(exe, string.Join(" ", args.Select(Git.Quote)))
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = utf8, StandardErrorEncoding = utf8,
                WorkingDirectory = Directory.Exists(dir) ? dir : Path.GetTempPath(),
            };
            using (var p = Process.Start(psi)!)
            {
                Task<string> o = p.StandardOutput.ReadToEndAsync(), e = p.StandardError.ReadToEndAsync();
                var feed = Task.Run(() => { try { var b = utf8.GetBytes(input); p.StandardInput.BaseStream.Write(b, 0, b.Length); p.StandardInput.Close(); } catch (IOException) { } });      // a program may not read it at all
                if (!p.WaitForExit(60000)) { try { p.Kill(); } catch (Exception ex) when (ex is InvalidOperationException || ex is System.ComponentModel.Win32Exception) { } throw new TimeoutException(); }
                return (o.Result, e.Result, p.ExitCode);
            }
        }
    }
}
