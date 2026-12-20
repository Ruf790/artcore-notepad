using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ArtCore.Notepad.Core;

namespace ArtCore.Notepad
{
    /// <summary>The user's own shortcuts: choose a command, press the keys.</summary>
    sealed class KeysWindow : Dialog
    {
        readonly MainWindow _w;
        readonly TextBox _find = new TextBox { ToolTip = Loc.T("keys.find") }, _press = new TextBox { IsReadOnly = true, Height = 34, FontSize = 14 };
        readonly ListBox _list = new ListBox { Height = 360, Margin = new Thickness(-6, 8, -6, 10) };
        readonly TextBlock _note = Ui.Label("", "muted", 12);
        string _asked = "";

        public KeysWindow(MainWindow w) : base(w, Loc.T("cmd.keys"), 620)
        {
            _w = w;
            var top = new DockPanel { Margin = new Thickness(0, 4, 0, 0) };
            top.Children.Add(Ui.Icon(Fa.MagnifyingGlass).DockTo(Dock.Left));
            _find.Margin = new Thickness(10, 0, 0, 0);
            _find.TextChanged += (s, e) => Fill("");
            top.Children.Add(_find);
            Body.Children.Add(top);
            Body.Children.Add(_list);
            _list.SelectionChanged += (s, e) => { _asked = ""; State(); };
            _list.MouseDoubleClick += (s, e) => _press.Focus();
            _press.PreviewKeyDown += Press;
            _press.GotKeyboardFocus += (s, e) => State();
            _press.LostKeyboardFocus += (s, e) => State();
            Body.Children.Add(_press);
            _note.TextWrapping = TextWrapping.Wrap;
            _note.Margin = new Thickness(0, 8, 0, 0);
            _note.MinHeight = 34;
            Body.Children.Add(_note);
            Buttons.Children.Add(Ui.TextButton(Loc.T("keys.none"), () => { if (Id.Length > 0) Set(Id, ""); }));
            Buttons.Children.Add(Ui.TextButton(Loc.T("keys.default"), () => { if (Id.Length > 0) { var other = _w.KeysTakenBy(_w.DefaultKeys(Id), Id); if (other.Length > 0) { _note.Text = Loc.T("keys.defaultTaken", _w.DefaultKeys(Id), _w.CommandTitle(other)); _note.Fg("error"); return; } _w.SetKeys(Id, null); Fill(Id); } }));
            Buttons.Children.Add(Ui.TextButton(Loc.T("keys.allDefault"), () => { if (Msg.Ask(this, Loc.T("keys.allAsk"), Loc.T("keys.allDefault"), Loc.T("cancel")) == 0) { _w.ResetKeys(); Fill(Id); } }));
            Buttons.Children.Add(Ui.TextButton(Loc.T("close"), Close, true));
            Body.Children.Add(Buttons);
            Fill("");
            Loaded += (s, e) => _find.Focus();
        }

        string Id => (_list.SelectedItem as ListBoxItem)?.Tag as string ?? "";
        public string Note => _note.Text;

        void Fill(string select)
        {
            _list.Items.Clear();
            var q = _find.Text.Trim();
            foreach (var (id, title, keys, own) in _w.KeyList())
            {
                if (q.Length > 0 && title.IndexOf(q, StringComparison.CurrentCultureIgnoreCase) < 0 && keys.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0) continue;
                var d = new DockPanel();
                d.Children.Add(Ui.Label(keys, own ? "accent" : "muted").DockTo(Dock.Right));
                d.Children.Add(Ui.Label(title));
                var i = new ListBoxItem { Content = d, Tag = id };
                _list.Items.Add(i);
                if (id == select) { _list.SelectedItem = i; _list.ScrollIntoView(i); }
            }
            State();
        }

        void State()
        {
            _press.IsEnabled = Id.Length > 0;
            _press.Text = Id.Length == 0 ? Loc.T("keys.choose") : _press.IsKeyboardFocused ? Loc.T("keys.press") : _w.KeysOf(Id).Length > 0 ? _w.KeysOf(Id) : Loc.T("keys.click");
            if (_asked.Length == 0) { _note.Text = Loc.T("keys.hint"); _note.Fg("muted"); }
        }

        void Press(object s, KeyEventArgs e)
        {
            var k = e.Key == Key.System ? e.SystemKey : e.Key;
            if (k == Key.Escape) return;
            e.Handled = true;
            if (k == Key.LeftCtrl || k == Key.RightCtrl || k == Key.LeftShift || k == Key.RightShift || k == Key.LeftAlt || k == Key.RightAlt || k == Key.LWin || k == Key.RWin || k == Key.ImeProcessed || k == Key.DeadCharProcessed) return;
            var m = Keyboard.Modifiers;
            Take(KeyInterop.VirtualKeyFromKey(k), (m.HasFlag(ModifierKeys.Control) ? Hotkey.Ctrl : 0) | (m.HasFlag(ModifierKeys.Shift) ? Hotkey.Shift : 0) | (m.HasFlag(ModifierKeys.Alt) ? Hotkey.Alt : 0));
        }

        public void Choose(string id) { _find.Text = ""; Fill(id); }

        /// <summary>Keys of another command are taken only when they are pressed twice.</summary>
        public void Take(int vk, int mods)
        {
            if (Id.Length == 0) return;
            var keys = Hotkey.Text(vk, mods);
            var no = Hotkey.Refuse(vk, mods);
            if (no.Length > 0) { _asked = "?"; _note.Text = (keys.Length > 0 ? keys + ": " : "") + Loc.T(no); _note.Fg("error"); return; }
            var other = _w.KeysTakenBy(keys, Id);
            if (other.Length > 0 && _asked != keys) { _asked = keys; _press.Text = keys; _note.Text = Loc.T("keys.taken", keys, _w.CommandTitle(other)); _note.Fg("error"); return; }
            if (other.Length > 0) _w.SetKeys(other, "");
            Set(Id, keys);
        }

        void Set(string id, string keys)
        {
            _asked = "";
            _w.SetKeys(id, keys);
            Fill(id);
        }
    }

    sealed partial class MainWindow
    {
        /// <summary>The keys that came with the program, by command.</summary>
        readonly Dictionary<string, string> _keys = new Dictionary<string, string>();

        string OwnKeys(string id, string keys)
        {
            _keys[id] = keys;
            var own = S.Keys.FirstOrDefault(k => k.StartsWith(id + "=", StringComparison.Ordinal));
            if (own == null) return keys;
            own = own.Substring(id.Length + 1);
            // a line that somebody changed by hand and that makes no sense is left aside
            if (own.Length == 0) return "";
            var (vk, mods) = Hotkey.Parse(own);
            return vk != 0 && Hotkey.Refuse(vk, mods).Length == 0 ? Hotkey.Text(vk, mods) : keys;
        }

        public string DefaultKeys(string id) => _keys.TryGetValue(id, out var k) ? k : "";
        public string KeysOf(string id) => _cmd[id].Keys;
        public string CommandTitle(string id) => _cmd[id].Title.TrimEnd('…');
        public IEnumerable<(string id, string title, string keys, bool own)> KeyList() => _cmd.Values.Where(c => !c.Native).Select(c => (c.Id, c.Title.TrimEnd('…'), c.Keys, !(c.Keys == DefaultKeys(c.Id) || Hotkey.Same(c.Keys, DefaultKeys(c.Id))))).OrderBy(x => x.Item2, StringComparer.CurrentCultureIgnoreCase);
        /// <summary>F11 belongs to two commands: full screen, and a step while PHP stands still.</summary>
        static bool Pair(string a, string b) => a == "full" && b == "stepInto" || a == "stepInto" && b == "full";
        public string KeysTakenBy(string keys, string but) => keys.Length == 0 ? "" : _cmd.Values.FirstOrDefault(c => c.Id != but && !Pair(c.Id, but) && Hotkey.Same(c.Keys, keys))?.Id ?? "";

        /// <summary>null = as it came, "" = no keys.</summary>
        public void SetKeys(string id, string? keys)
        {
            S.Keys.RemoveAll(k => k.StartsWith(id + "=", StringComparison.Ordinal));
            if (keys != null && !(keys.Length > 0 ? Hotkey.Same(keys, DefaultKeys(id)) : DefaultKeys(id).Length == 0)) S.Keys.Add(id + "=" + keys);
            KeysAgain();
        }

        /// <summary>The page "Default apps" of Windows with this program: there each type of file can be given to it. Windows lets nobody do it by himself.</summary>
        public void DefaultApps()
        {
            const string name = "ArtCore Notepad";
            string? how = null;
            using (var u = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\RegisteredApplications")) if (u?.GetValue(name) != null) how = "registeredAppUser";
            if (how == null) using (var m = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"Software\RegisteredApplications")) if (m?.GetValue(name) != null) how = "registeredAppMachine";
            if (how == null) { Info(Loc.T("assoc.none")); return; }
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ms-settings:defaultapps?" + how + "=" + Uri.EscapeDataString(name)) { UseShellExecute = true }); }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception || ex is InvalidOperationException) { Info(ex.Message); }
        }

        public void ResetKeys() { S.Keys.Clear(); KeysAgain(); }

        void KeysAgain()
        {
            BuildCommands();
            BuildBars();
            try { S.Save(); } catch (Exception ex) when (ex is System.IO.IOException || ex is UnauthorizedAccessException) { Info(ex.Message); }
        }
    }
}
