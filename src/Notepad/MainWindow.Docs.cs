using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Shapes;
using System.Windows.Threading;
using ArtCore.Notepad.Core;
using Microsoft.Win32;

namespace ArtCore.Notepad
{
    // Tabs, files, the session.
    sealed partial class MainWindow
    {
        readonly List<Doc> _docs = new List<Doc>();
        /// <summary>The order in which the tabs were looked at, the newest first (Ctrl+Tab).</summary>
        readonly List<Doc> _mru = new List<Doc>();
        readonly List<SessionTab> _closed = new List<SessionTab>();
        int _activeAtStart;
        const int HugeSize = 24 << 20;

        // ------------------------------------------------------------------ Scintilla documents

        /// <summary>Gives the text of a tab to a Scintilla window, wherever the document is now.</summary>
        T With<T>(Doc d, Func<SciWindow, T> f)
        {
            if (_ed1.Doc == d) return f(_ed1.Sci);
            if (_ed2.Doc == d) return f(_ed2.Sci);
            Materialise(d);
            if (_scratchDoc != d) { _scratch.Call(M.SetDocPointer, 0, d.Ptr.ToInt64()); _scratchDoc = d; }
            return f(_scratch);
        }

        void With(Doc d, Action<SciWindow> f) => With<object?>(d, s => { f(s); return null; });

        string TextOf(Doc d)
        {
            if (!d.Loaded) Materialise(d);
            if (d.Text == null || d.TextVersion != d.Version) { d.Text = With(d, s => s.Text); d.TextVersion = d.Version; }
            return d.Text;
        }

        /// <summary>Makes the Scintilla document with the text from the backup or from the disk.</summary>
        void Materialise(Doc d, string? text = null)
        {
            if (d.Loaded) return;
            bool forced = d.ForcedDirty;
            if (text == null)
            {
                text = d.Backup.Length > 0 ? SessionData.ReadBackup(d.Backup) : null;
                if (text != null) forced = true;
                else if (d.Picture.Length > 0 || d.Page.Length > 0) text = "";
                else if (d.Path.Length > 0)
                {
                    try { text = ReadFile(d, d.Encoding); }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                    {
                        Info(Loc.T("open.failed", d.Path, ex.Message));
                        text = "";
                        d.ReadOnly = true;          // an empty page must never be saved over the file
                        d.Stamp = 0;
                    }
                }
                else text = "";
            }
            d.Huge = text.Length > HugeSize;
            d.Ptr = new IntPtr(_scratch.Call(M.CreateDocument, Encoding.UTF8.GetMaxByteCount(Math.Min(text.Length, 1 << 20)), d.Huge ? C.SC_DOCUMENTOPTION_STYLES_NONE : C.SC_DOCUMENTOPTION_DEFAULT));
            _scratch.Call(M.SetDocPointer, 0, d.Ptr.ToInt64());
            _scratchDoc = d;
            _scratch.Call(M.SetUndoCollection, 0);
            _scratch.Load(text);
            EditorStyle.Document(_scratch, d, S, d.Huge);
            _scratch.Call(M.SetUndoCollection, 1);
            _scratch.Call(M.EmptyUndoBuffer);
            _scratch.Call(M.SetSavePoint);
            _scratch.Call(M.SetChangeHistory, d.Huge ? 0 : C.SC_CHANGE_HISTORY_ENABLED | C.SC_CHANGE_HISTORY_MARKERS);
            foreach (var m in d.Marks) _scratch.Call(M.MarkerAdd, m, EditorStyle.MarkBookmark);
            d.NoteOf.Clear();
            for (int i = 0; i < d.Breaks.Count; i++)
            {
                int h = _scratch.Int(M.MarkerAdd, d.Breaks[i], EditorStyle.MarkBreak);
                if (h >= 0 && i < d.BreakNotes.Count && d.BreakNotes[i].Length > 0) d.NoteOf[h] = d.BreakNotes[i];
            }
            PaintNotes(d, _scratch);
            d.Version++;
            d.SavedVersion = forced ? -1 : d.Version;
            d.BackupVersion = forced && d.Backup.Length > 0 ? d.Version : -1;
            d.ForcedDirty = forced;
            d.Dirty = false;
            UpdateTab(d);
        }

        string ReadFile(Doc d, TextEnc? enc)
        {
            d.Stamp = Doc.StampOf(d.Path);
            var t = TextFile.Load(d.Path, enc, S.NewEolValue);
            d.Encoding = t.Encoding;
            d.Eol = t.Eol;
            if (t.Lossy)
            {
                d.ReadOnly = true;
                Info(Loc.T("open.lossy", d.Name, t.Encoding.Title), (Loc.T("open.editAnyway"), () => { d.ReadOnly = false; With(d, s => s.Call(M.SetReadOnly, 0)); UpdateTab(d); UpdateStatus(); }));
            }
            return t.Text;
        }

        // ------------------------------------------------------------------ showing a tab

        void Show(Doc d) => Show(d, _view);

        void Show(Doc d, EditorView v)
        {
            if (v.Doc == d && d.Loaded) { SelectTab(d); return; }
            CloseCard();
            ClosePeek();
            if (v.Doc != null) { StorePlace(v); if (v == _view) ClearFound(); }
            Materialise(d);
            if (_scratchDoc == d) { _scratch.Call(M.SetDocPointer, 0, 0); _scratchDoc = null; }
            v.Doc = d;
            v.Sci.Call(M.SetDocPointer, 0, d.Ptr.ToInt64());
            // the window has a switch of its own for the history of changes; the history itself is in the document and stays
            v.Sci.Call(M.SetChangeHistory, d.Huge ? 0 : C.SC_CHANGE_HISTORY_ENABLED | C.SC_CHANGE_HISTORY_MARKERS);
            EditorStyle.Apply(v.Sci, Ui.Theme, d.Lang, S, false);
            EditorStyle.ChangeStrip(v.Sci, d.Base != null);
            v.Sci.Call(M.SetReadOnly, d.ReadOnly ? 1 : 0);
            // a window remembers how wide the widest line was: start again for the new text
            v.Sci.Call(M.SetScrollWidth, 100);
            if (d.Folds.Count > 0)
            {
                v.Sci.Call(M.Colourise, 0, -1);
                foreach (var f in d.Folds) if (f < v.Sci.LineCount && v.Sci.Int(M.GetFoldExpanded, f) != 0) v.Sci.Call(M.ToggleFold, f);
            }
            int len = v.Sci.Length;
            v.Sci.Call(M.SetSel, Math.Min(d.Anchor, len), Math.Min(d.Caret, len));
            v.Sci.Call(M.SetFirstVisibleLine, v.Sci.Int(M.VisibleFromDocLine, d.FirstLine));
            if (v == _view)
            {
                SelectTab(d);
                _map.Doc = d;
                _map.Sci.Call(M.SetDocPointer, 0, d.Ptr.ToInt64());
                EditorStyle.Apply(_map.Sci, Ui.Theme, d.Lang, S, true);
                _wordHits = "";
                if (_findRow.Visibility == Visibility.Visible) MarkAll();
                if (d.AnalysedVersion != d.Version) _analyseTimer.Start();
                else if (d.CheckedVersion != d.Version) StartCheck();
                _fields = null;
                ShowOutline();
                ShowMarks();
                ShowHistory();
                GitFollows();
                UpdatePreview();
                MarkColors(d);
                MarkBrackets(d);
                ShowPicture(d);
                ShowPages();
                ShowChanges();
                ShowConflicts(d);
                CheckSpelling(d);
                UpdateStatus();
                UpdateMap();
                UpdateSticky();
                _wordTimer.Start();
                _backupTimer.Start();
            }
            else ShowPages();
        }

        void StorePlace(EditorView v)
        {
            var d = v.Doc;
            if (d == null || !d.Loaded) return;
            d.Caret = v.Sci.Caret;
            d.Anchor = v.Sci.Anchor;
            d.FirstLine = v.Sci.Int(M.DocLineFromVisible, v.Sci.Int(M.GetFirstVisibleLine));
            d.Folds.Clear();
            for (int l = v.Sci.Int(M.ContractedFoldNext, 0); l >= 0 && d.Folds.Count < 2000; l = v.Sci.Int(M.ContractedFoldNext, l + 1)) d.Folds.Add(l);
            d.Marks = MarksOf(v.Sci);
            d.Breaks = MarksOf(v.Sci, EditorStyle.MarkBreak);
            d.BreakNotes = d.Breaks.Select(l => NoteAt(d, v.Sci, l)).ToList();
        }

        static List<int> MarksOf(SciWindow s, int mark = EditorStyle.MarkBookmark)
        {
            var r = new List<int>();
            for (int l = s.Int(M.MarkerNext, 0, 1 << mark); l >= 0; l = s.Int(M.MarkerNext, l + 1, 1 << mark)) r.Add(l);
            return r;
        }

        /// <summary>The half of the split window that the commands work on.</summary>
        void UseView(EditorView v)
        {
            if (_view == v || v.Doc == null) return;
            CloseCard();
            ClosePeek();
            _view = v;
            _map.Doc = v.Doc;
            _map.Sci.Call(M.SetDocPointer, 0, v.Doc.Ptr.ToInt64());
            EditorStyle.Apply(_map.Sci, Ui.Theme, v.Doc.Lang, S, true);
            SelectTab(v.Doc);
            if (v.Doc.AnalysedVersion != v.Doc.Version) _analyseTimer.Start();
            ShowOutline();
            UpdateStatus();
            UpdateMap();
            ShowPages();
        }

        void Split()
        {
            if (_md != null) TogglePreview();
            _split = !_split;
            _editors.ColumnDefinitions[1].Width = new GridLength(_split ? 3 : 0);
            _editors.ColumnDefinitions[2].Width = _split ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
            _editors.ColumnDefinitions[0].Width = new GridLength(1, GridUnitType.Star);
            _ed2.Visibility = _split ? Visibility.Visible : Visibility.Collapsed;
            var d = Cur!;
            if (_split)
            {
                // the other half shows the tab that was used before this one
                StorePlace(_ed1);
                Show(_mru.FirstOrDefault(x => x != d) ?? _docs.FirstOrDefault(x => x != d) ?? d, _ed2);
            }
            else
            {
                StorePlace(_view);
                var keep = _view;
                _view = _ed1;
                if (keep == _ed2) { _ed1.Doc = null; Show(d, _ed1); }
                _ed2.Doc = null;
                _ed2.Sci.Call(M.SetDocPointer, 0, 0);
            }
            ShowPages();
            BuildBars();
            _view.FocusEditor();
        }

        // ------------------------------------------------------------------ the strip of tabs

        void AddTab(Doc d, int at)
        {
            d.TabIcon = new TextBlock { FontSize = 12.5, Width = 18, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            d.TabTitle = Ui.Label("", "muted", 12.5);
            d.TabTitle.MaxWidth = 190;
            d.TabTitle.Margin = new Thickness(6, 0, 8, 0);
            d.TabClose = Ui.Icon(Fa.Xmark, "muted", 11);
            d.TabDot = new Ellipse { Width = 8, Height = 8 };
            d.TabDot.SetResourceReference(Shape.FillProperty, "c.accent");
            var end = new Grid { Width = 18, Height = 18, Background = System.Windows.Media.Brushes.Transparent };
            end.Children.Add(d.TabClose);
            end.Children.Add(d.TabDot);
            d.TabPin = Ui.Icon(Fa.Thumbtack, "accent", 11);
            d.TabPin.ToolTip = Loc.T("tab.unpin");
            end.Children.Add(d.TabPin);
            d.TabNote = new Border { CornerRadius = new CornerRadius(4), Padding = new Thickness(5, 0, 5, 1), Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center, Child = Ui.Label(Loc.T("tab.preview"), "muted", 10.5) }.Line(new Thickness(1));
            var row = new DockPanel { Margin = new Thickness(10, 0, 8, 2) };
            row.Children.Add(d.TabIcon.DockTo(Dock.Left));
            row.Children.Add(end.DockTo(Dock.Right));
            row.Children.Add(d.TabNote.DockTo(Dock.Right));
            row.Children.Add(d.TabTitle);
            var tab = new Border { Height = TabHeight, MinWidth = 90, Child = row, Tag = d, Background = System.Windows.Media.Brushes.Transparent };
            d.Tab = tab;
            Point start = default;
            bool down = false;
            tab.MouseEnter += (s, e) => { UpdateTab(d); };
            tab.MouseLeave += (s, e) => { UpdateTab(d); };
            tab.MouseLeftButtonDown += (s, e) =>
            {
                if (end.IsMouseOver) { e.Handled = true; return; }
                Show(d);
                if (e.ClickCount == 2) Keep(d);
                start = e.GetPosition(_tabs);
                down = true;
                tab.CaptureMouse();
                e.Handled = true;
            };
            tab.MouseMove += (s, e) =>
            {
                if (!down || e.LeftButton != MouseButtonState.Pressed) return;
                var p = e.GetPosition(_tabs);
                if (Math.Abs(p.X - start.X) < 8 && Math.Abs(p.Y - start.Y) < TabHeight) return;
                MoveTab(d, p);
            };
            tab.MouseLeftButtonUp += (s, e) =>
            {
                tab.ReleaseMouseCapture();
                if (!down && end.IsMouseOver) { if (d.Pinned) Pin(d); else CloseDoc(d); }
                down = false;
                e.Handled = true;
                _view.FocusEditor();
            };
            tab.LostMouseCapture += (s, e) => down = false;
            tab.MouseDown += (s, e) => { if (e.ChangedButton == MouseButton.Middle) { CloseDoc(d); e.Handled = true; } };
            tab.MouseRightButtonUp += (s, e) => { Show(d); OpenMenu(TabContext(d), tab, PlacementMode.Bottom); e.Handled = true; };
            _docs.Insert(at, d);
            _tabs.Children.Insert(at, tab);
            UpdateTab(d);
        }

        void MoveTab(Doc d, Point at)
        {
            int from = _docs.IndexOf(d), to = from;
            for (int i = 0; i < _docs.Count; i++)
            {
                // with several rows of tabs the row counts too
                var p = _docs[i].Tab!.TranslatePoint(new Point(0, 0), _tabs);
                double w = _docs[i].Tab!.ActualWidth, x = at.X, left = p.X;
                if (at.Y >= 0 && at.Y < _tabs.ActualHeight && (at.Y < p.Y || at.Y >= p.Y + TabHeight)) continue;
                if (x >= left && x < left + w) { to = i; if (to > from && x < left + w / 2 || to < from && x > left + w / 2) to = from; break; }
            }
            if (to == from || _docs[to].Pinned != d.Pinned) return;
            _docs.RemoveAt(from);
            _docs.Insert(to, d);
            // moved as a child the tab would lose the mouse: the neighbours go around it instead
            var others = _docs.Select(q => (UIElement)q.Tab!).ToList();
            int n = _tabs.Children.IndexOf(d.Tab);
            while (n < to) { var o = _tabs.Children[n + 1]; _tabs.Children.RemoveAt(n + 1); _tabs.Children.Insert(n, o); n++; }
            while (n > to) { var o = _tabs.Children[n - 1]; _tabs.Children.RemoveAt(n - 1); _tabs.Children.Insert(n, o); n--; }
            _backupTimer.Start();
            ShowOpenEditors();
        }

        void UpdateTab(Doc d)
        {
            if (d.Tab == null) return;
            bool on = Cur == d, over = d.Tab.IsMouseOver;
            d.TabTitle!.Text = d.Name;
            d.TabTitle.Fg(on ? "text" : "muted");
            Ui.SetFileIcon(d.TabIcon!, d.Lang.IconKey);
            if (d.Remote != null) { d.TabIcon!.Text = Fa.Server; d.TabIcon.FontFamily = Ui.Icons; }
            if (d.Page.Length > 0) { d.TabIcon!.Text = d.Page == "settings" ? Fa.Gear : Fa.PenNib; d.TabIcon.FontFamily = Ui.Icons; d.TabIcon.Fg("accent"); }
            d.TabTitle.FontStyle = d.Preview ? FontStyles.Italic : FontStyles.Normal;
            d.TabNote!.Visibility = d.Preview ? Visibility.Visible : Visibility.Collapsed;
            d.Tab.BorderThickness = new Thickness(0, 2, 1, 0);
            d.Tab.SetResourceReference(Border.BorderBrushProperty, "c." + (on ? "accent" : "border"));
            if (on) d.Tab.Bg("editor");
            else if (over) d.Tab.Bg("hover");
            else d.Tab.Background = System.Windows.Media.Brushes.Transparent;
            d.TabDot!.Visibility = d.IsDirty && !over ? Visibility.Visible : Visibility.Collapsed;
            d.TabPin!.Visibility = d.Pinned && (!d.IsDirty || over) ? Visibility.Visible : Visibility.Collapsed;
            d.TabClose!.Visibility = d.Pinned || d.IsDirty && !over ? Visibility.Collapsed : Visibility.Visible;
            d.Tab.ToolTip = (d.Remote != null ? d.Remote.Path + (d.Remote.Waiting ? "\n" + Loc.T("server.waiting") : "") : d.Path.Length > 0 ? d.Path : d.Title) + (d.ReadOnly && d.Page.Length == 0 ? "\n" + Loc.T("tab.readonly") : "");
            ShowOpenEditors();
        }

        void SelectTab(Doc d)
        {
            _mru.Remove(d);
            _mru.Insert(0, d);
            foreach (var x in _docs) UpdateTab(x);
            Dispatcher.BeginInvoke(new Action(() => d.Tab?.BringIntoView()), DispatcherPriority.Background);
            Title = d.Name + " - " + AppInfo.Name;
            if (S.SideView == "folder") SelectInTree(d.Remote != null ? "" : d.Path);
        }

        ContextMenu TabContext(Doc d)
        {
            var m = new ContextMenu();
            void add(string key, string icon, Action a, bool on = true) => m.Items.Add(Item(Loc.T(key), icon, a, null, on));
            if (d.Preview) { add("tab.keep", Fa.Check, () => Keep(d)); m.Items.Add(new Separator()); }
            add("tab.close", Fa.Xmark, () => CloseDoc(d));
            add("tab.closeOthers", "", () => CloseMany(_docs.Where(x => x != d && !x.Pinned)), _docs.Count > 1);
            add("tab.closeRight", "", () => CloseMany(_docs.Skip(_docs.IndexOf(d) + 1).Where(x => !x.Pinned)), _docs.IndexOf(d) < _docs.Count - 1);
            add("tab.closeSaved", "", () => CloseMany(_docs.Where(x => !x.IsDirty && !x.Pinned)));
            m.Items.Add(new Separator());
            if (d.Page.Length > 0) { add(d.Pinned ? "tab.unpin" : "tab.pin", Fa.Thumbtack, () => Pin(d)); return m; }
            add("cmd.save", Fa.FloppyDisk, () => Save(d));
            add("cmd.saveAs", "", () => SaveAs(d));
            add("tab.rename", Fa.Pen, () => RenameFile(d), d.Path.Length > 0 && d.Remote == null);
            m.Items.Add(Sub("cmd.compare", Fa.CodeCompare, CompareItems));
            add(d.Pinned ? "tab.unpin" : "tab.pin", Fa.Thumbtack, () => Pin(d));
            add(d.ReadOnly ? "tab.writable" : "tab.makeReadonly", Fa.Lock, () => { d.ReadOnly = !d.ReadOnly; With(d, s => s.Call(M.SetReadOnly, d.ReadOnly ? 1 : 0)); UpdateTab(d); });
            m.Items.Add(new Separator());
            add("tab.copyPath", Fa.Copy, () => Copy(d.Remote?.Path ?? d.Path), d.Path.Length > 0);
            add("tab.copyName", "", () => Copy(d.Name));
            add("tab.explorer", Fa.FolderOpen, () => ShowInExplorer(d.Path), d.Path.Length > 0);
            add("tab.folder", Fa.FolderTree, () => SetFolder(System.IO.Path.GetDirectoryName(d.Path)!), d.Path.Length > 0);
            return m;
        }

        void Pin(Doc d)
        {
            d.Pinned = !d.Pinned;
            d.Preview = false;
            int i = _docs.IndexOf(d);
            _docs.RemoveAt(i);
            _tabs.Children.RemoveAt(i);
            int to = _docs.Count(x => x.Pinned);
            _docs.Insert(to, d);
            _tabs.Children.Insert(to, d.Tab!);
            UpdateTab(d);
            _backupTimer.Start();
        }

        void ShowTabList(UIElement at)
        {
            var m = new ContextMenu();
            foreach (var d in _docs.OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase))
            {
                var icon = new TextBlock { FontSize = 12.5 };
                Ui.SetFileIcon(icon, d.Lang.IconKey);
                var i = new MenuItem { Header = Plain(d.Name + (d.IsDirty ? " •" : "")), Icon = icon, FontWeight = d == Cur ? FontWeights.SemiBold : FontWeights.Normal, ToolTip = d.Path.Length > 0 ? d.Path : null };
                i.Click += (s, e) => { Show(d); _view.FocusEditor(); };
                m.Items.Add(i);
            }
            OpenMenu(m, at, PlacementMode.Bottom);
        }

        static TextBlock Plain(string s) => new TextBlock { Text = s };

        // ------------------------------------------------------------------ new, open

        Doc NewDoc(string text = "", string title = "", Language? lang = null)
        {
            if (title.Length == 0)
            {
                int n = 1;
                while (_docs.Any(x => x.Path.Length == 0 && x.Title == Loc.T("doc.new", n))) n++;
                title = Loc.T("doc.new", n);
            }
            var d = new Doc { Title = title, Encoding = TextEnc.Get(S.NewEncoding), Eol = S.NewEolValue, Lang = lang ?? Languages.Get(S.NewLanguage), TabSize = S.TabSize, UseTabs = S.UseTabs, ForcedDirty = text.Length > 0 };
            AddTab(d, _docs.Count);
            Materialise(d, text);
            Show(d);
            _view.FocusEditor();
            return d;
        }

        static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        /// <summary>Opens a file or shows its tab. Null when it could not be read.</summary>
        public Doc? Open(string path, TextEnc? enc = null, bool preview = false)
        {
            try { path = System.IO.Path.GetFullPath(path); }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException) { Info(Loc.T("open.failed", path, ex.Message)); return null; }
            var d = _docs.FirstOrDefault(x => Same(x.Path, path));
            if (d != null) { Show(d); _view.FocusEditor(); return d; }
            if (enc == null && path.EndsWith(".torrent", StringComparison.OrdinalIgnoreCase) && File.Exists(path) && OpenTorrent(path)) return null;
            if (!File.Exists(path))
            {
                if (Msg.Ask(this, Loc.T("open.notFound", path), Loc.T("open.create"), Loc.T("cancel")) != 0) return null;
                try { File.WriteAllBytes(path, TextEnc.Get(S.NewEncoding).Encode("")); }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { Info(Loc.T("save.failed", path, ex.Message)); return null; }
            }
            string text;
            d = new Doc { Path = path, TabSize = S.TabSize, UseTabs = S.UseTabs, Picture = enc == null && Ui.IsPicture(path) ? path : "" };
            if (d.Picture.Length > 0) d.ReadOnly = true;
            try
            {
                if (new FileInfo(path).Length > 700L << 20) { Info(Loc.T("open.tooBig", path)); return null; }
                text = d.Picture.Length > 0 ? "" : ReadFile(d, enc);
                if (d.Picture.Length > 0) d.Stamp = Doc.StampOf(path);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is OutOfMemoryException) { Info(Loc.T("open.failed", path, ex.Message)); return null; }
            d.Lang = Languages.Detect(path, text.Substring(0, Math.Min(200, text.Length)));
            GuessIndent(d, text);
            UseConfig(d, text.Length == 0 && d.Picture.Length == 0);
            // an untouched empty page gives its place to the first opened file, a tab for a look to the next one
            var empty = _docs.Count == 1 && _docs[0].Path.Length == 0 && !_docs[0].IsDirty && _docs[0].Page != "settings" && _started ? _docs[0] : null;
            var last = preview ? _docs.FirstOrDefault(x => x.Preview && !x.IsDirty) : null;
            d.Preview = preview;
            AddTab(d, last != null ? _docs.IndexOf(last) : Cur != null && _started ? _docs.IndexOf(Cur) + 1 : _docs.Count);
            if (_docs.Count > 1 && d != _docs[_docs.Count - 1] && _docs.Skip(_docs.IndexOf(d) + 1).Any(x => x.Pinned)) MoveAfterPinned(d);
            Materialise(d, text);
            Show(d);
            if (empty != null) Remove(empty, false);
            if (last != null && last != empty) Remove(last, true);
            S.AddRecent(path);
            TwinNote(d);
            _view.FocusEditor();
            return d;
        }

        /// <summary>The tab for a look becomes an ordinary one.</summary>
        void Keep(Doc d)
        {
            if (!d.Preview) return;
            d.Preview = false;
            UpdateTab(d);
            _backupTimer.Start();
        }

        void MoveAfterPinned(Doc d)
        {
            int i = _docs.IndexOf(d);
            _docs.RemoveAt(i);
            _tabs.Children.RemoveAt(i);
            int to = _docs.Count(x => x.Pinned);
            _docs.Insert(to, d);
            _tabs.Children.Insert(to, d.Tab!);
        }

        /// <summary>Tabs or spaces, and how many, as the file has them already.</summary>
        static void GuessIndent(Doc d, string text)
        {
            int tabs = 0, spaces = 0, lines = 0, prev = 0;
            var steps = new int[9];
            foreach (var line in text.Substring(0, Math.Min(text.Length, 100000)).Split('\n'))
            {
                if (++lines > 2000) break;
                if (line.Trim().Length == 0) continue;
                if (line[0] == '\t') { tabs++; continue; }
                int n = line.Length - line.TrimStart(' ').Length;
                if (n > 0) spaces++;
                int step = Math.Abs(n - prev);
                if (step >= 2 && step <= 8) steps[step]++;
                prev = n;
            }
            if (tabs + spaces < 3) return;
            d.UseTabs = tabs > spaces;
            if (d.UseTabs) return;
            int best = 0;
            foreach (var s in new[] { 2, 4, 8 }) if (steps[s] > (best == 0 ? 2 : steps[best])) best = s;
            if (best > 0) d.TabSize = best;
        }

        void OpenDialog()
        {
            var dlg = new OpenFileDialog { Multiselect = true, Filter = Loc.T("files.all") + "|*.*|" + Languages.Filter(), CheckFileExists = true };
            var dir = Cur?.Path.Length > 0 ? System.IO.Path.GetDirectoryName(Cur.Path) : S.Folder;
            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir)) dlg.InitialDirectory = dir;
            if (dlg.ShowDialog(this) == true) foreach (var f in dlg.FileNames) if (Open(f) is Doc d) FollowFolder(d);
        }

        // ------------------------------------------------------------------ save

        bool Save(Doc d) => d.Path.Length == 0 ? SaveAs(d) : Write(d, d.Path, d.Encoding);

        bool SaveAs(Doc d)
        {
            if (d.Page.Length > 0) return true;
            var dlg = new SaveFileDialog { Filter = Loc.T("files.all") + "|*.*|" + Languages.Filter(), FileName = d.Path.Length > 0 ? d.Name : Clean(d.Title) + (d.Lang.Ext.Length > 0 ? "." + d.Lang.Ext[0] : ".txt"), AddExtension = true, OverwritePrompt = true };
            var dir = d.Path.Length > 0 ? System.IO.Path.GetDirectoryName(d.Path) : S.Folder;
            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir)) dlg.InitialDirectory = dir;
            if (dlg.ShowDialog(this) != true) return false;
            var other = _docs.FirstOrDefault(x => x != d && Same(x.Path, dlg.FileName));
            if (other != null) { Info(Loc.T("save.openElsewhere", other.Name)); return false; }
            return Write(d, dlg.FileName, d.Encoding);
        }

        public static string Clean(string name) => string.Concat(name.Select(c => System.IO.Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));

        bool Write(Doc d, string path, TextEnc enc)
        {
            if (d.Picture.Length > 0) { Say(Loc.T("edit.readonly")); return false; }
            if (!d.Loaded) Materialise(d);
            if (d.ReadOnly && Same(path, d.Path)) { Info(Loc.T("save.readonly", d.Name)); return false; }
            var project = ConfigOf(d, path);
            if (S.TrimOnSave && project.Trim == null && d.Lang.Id != "markdown" && d.Lang.Id != "diff") With(d, s => s.ReplaceAllText(LineOps.TrimEnd(s.Text)));
            ConfigText(d, project);
            if (project.Charset.Length > 0 && !Same(path, d.Path) && !File.Exists(path)) enc = TextEnc.Get(project.Charset);
            // Scintilla changes the version through a notification; the hidden window has none
            d.TextVersion = -1;
            var text = TextOf(d);
            if (!enc.CanEncode(text))
            {
                int a = Msg.Ask(this, Loc.T("save.cantEncode", enc.Title), Loc.T("save.asUtf8"), Loc.T("save.anyway"), Loc.T("cancel"));
                if (a == 0) enc = TextEnc.Get("utf-8");
                else if (a != 1) return false;
            }
            // what was in the file goes to its history first
            try { if (File.Exists(path)) FileHistory.Add(path, TextFile.ReadShared(path)); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
            try { TextFile.Save(path, text, enc); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is NotSupportedException) { Info(Loc.T("save.failed", path, ex.Message), (Loc.T("cmd.saveAs"), () => SaveAs(d))); return false; }
            bool renamed = !Same(path, d.Path);
            d.Preview = false;
            d.Path = path;
            d.Encoding = enc;
            d.Stamp = Doc.StampOf(path);
            d.ForcedDirty = false;
            d.Dirty = false;
            With(d, s => s.Call(M.SetSavePoint));
            d.SavedVersion = d.Version;
            SessionData.DeleteBackup(d.Backup);
            d.Backup = "";
            d.BackupVersion = -1;
            if (renamed)
            {
                d.BaseAsked = false;
                d.Remote = null;          // saved under another name: a file of its own now
                d.ReadOnly = false;
                if (!d.LangChosen) SetLanguage(d, Languages.Detect(path, text.Substring(0, Math.Min(200, text.Length))), false);
                S.AddRecent(path);
                RefreshTree(System.IO.Path.GetDirectoryName(path)!);
                if (d == Cur) SelectTab(d);
            }
            UpdateTab(d);
            UpdateStatus();
            _backupTimer.Start();
            Say(Loc.T("save.done", d.Name));
            _noRepo.Remove(path);
            _indexedAt = DateTime.MinValue;
            _hintsRoot = "";
            _hintsTimer.Start();
            if (Same(path, Snippets.FilePath)) LoadSnippets();
            if (Same(path, OwnCommand.FilePath)) OwnAgain();
            if (d.Remote != null) { var _ = SendRemote(d); }
            if (S.SidePanel && S.SideView == "git") { var _ = LoadGit(); }
            ShowHistory();
            return true;
        }

        void SaveAll()
        {
            foreach (var d in _docs.Where(x => x.IsDirty).ToList())
            {
                if (d.Path.Length == 0) Show(d);
                if (!Save(d)) return;
            }
        }

        void RenameFile(Doc d)
        {
            var name = InputWindow.Ask(this, Loc.T("tab.rename"), d.Name);
            if (name != null) RenamePath(d.Path, name);
        }

        // ------------------------------------------------------------------ close

        /// <summary>False = the user changed his mind.</summary>
        bool CloseDoc(Doc d)
        {
            if (d.IsDirty && !(d.Path.Length == 0 && TextOf(d).Length == 0))
            {
                Show(d);
                int a = Msg.Ask(this, Loc.T("close.ask", d.Name), Loc.T("cmd.save"), Loc.T("close.dont"), Loc.T("cancel"));
                if (a < 0 || a == 2 || a == 0 && !Save(d)) return false;
            }
            Remove(d, true);
            return true;
        }

        void CloseMany(IEnumerable<Doc> docs)
        {
            foreach (var d in docs.ToList()) if (!CloseDoc(d)) return;
        }

        void Remove(Doc d, bool remember)
        {
            foreach (var v in new[] { _ed1, _ed2 }) if (v.Doc == d) StorePlace(v);
            if (remember && d.Path.Length > 0)
            {
                _closed.Add(ToSession(d));
                if (_closed.Count > 30) _closed.RemoveAt(0);
            }
            int i = _docs.IndexOf(d);
            _docs.RemoveAt(i);
            _tabs.Children.RemoveAt(i);
            _mru.Remove(d);
            if (_docs.Count == 0) { ReleaseViews(d); NewDoc(); }
            else foreach (var v in new[] { _ed1, _ed2 })
                if (v.Doc == d) { v.Doc = null; Show(_mru.FirstOrDefault() ?? _docs[Math.Min(i, _docs.Count - 1)], v); }
            if (_map.Doc == d) { _map.Doc = null; _map.Sci.Call(M.SetDocPointer, 0, 0); }
            if (_scratchDoc == d) { _scratch.Call(M.SetDocPointer, 0, 0); _scratchDoc = null; }
            if (d.Loaded) { _scratch.Call(M.ReleaseDocument, 0, d.Ptr.ToInt64()); d.Ptr = IntPtr.Zero; }
            SessionData.DeleteBackup(d.Backup);
            _backupTimer.Start();
            ShowOpenEditors();
            ShowProblems();
        }

        void ReleaseViews(Doc d)
        {
            foreach (var v in new[] { _ed1, _ed2, _map }) if (v.Doc == d) { v.Doc = null; v.Sci.Call(M.SetDocPointer, 0, 0); }
        }

        void Reopen()
        {
            while (_closed.Count > 0)
            {
                var t = _closed[_closed.Count - 1];
                _closed.RemoveAt(_closed.Count - 1);
                if (!File.Exists(t.Path) || _docs.Any(x => Same(x.Path, t.Path))) continue;
                var d = Open(t.Path);
                if (d == null) continue;
                _view.Sci.Call(M.SetSel, t.Anchor, t.Caret);
                _view.Sci.Call(M.SetFirstVisibleLine, t.FirstLine);
                return;
            }
            Say(Loc.T("reopen.none"));
        }

        void OnClosing(object? s, System.ComponentModel.CancelEventArgs e)
        {
            if (!_ready || _closing) return;
            if (!KeepChanges()) { e.Cancel = true; return; }
            if (!S.KeepSession)
                foreach (var d in _docs.Where(x => x.IsDirty).ToList())
                    if (!CloseDoc(d)) { e.Cancel = true; return; }
            try { SaveSession(true); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                // the texts could not be kept: closing now would lose them
                if (_docs.Any(x => x.IsDirty) && Msg.Ask(this, Loc.T("session.failed", ex.Message), Loc.T("session.closeAnyway"), Loc.T("cancel")) != 0) { e.Cancel = true; return; }
            }
            _closing = true;
            CloseTerminals();
            _logTimer.Stop();
            CloseDbs();
            _dbg?.Dispose();
            _dbg = null;
            if (_zen) Zen();
            S.Maximized = WindowState == WindowState.Maximized && !_full;
            var r = RestoreBounds;
            if (!r.IsEmpty && !_full) { S.X = (int)r.X; S.Y = (int)r.Y; S.W = (int)r.Width; S.H = (int)r.Height; }
            try { S.Save(); } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
            _ready = false;
            ComponentDispatcher_Off();
            if (_installOnClose.Length > 0) Updater.Install(_installOnClose);
        }

        void ComponentDispatcher_Off() => System.Windows.Interop.ComponentDispatcher.ThreadFilterMessage -= OnMessage;

        // ------------------------------------------------------------------ session

        SessionTab ToSession(Doc d) => new SessionTab
        {
            Path = d.Path, Remote = d.Remote?.ToString() ?? "", Title = d.Title, Language = d.LangChosen || d.Path.Length == 0 ? d.Lang.Id : "", Encoding = d.Encoding.Id, Eol = d.Eol.ToString(), Backup = d.Backup,
            Caret = d.Caret, Anchor = d.Anchor, FirstLine = d.FirstLine, Pinned = d.Pinned, Preview = d.Preview, Stamp = d.Stamp, Folds = d.Folds.ToList(), Marks = d.Marks.ToList(), Breaks = d.Breaks.ToList(), BreakNotes = d.BreakNotes.ToList(),
        };

        /// <summary>Writes the texts that are not on the disk yet and the list of tabs. Throws when the disk refuses (only when closing).</summary>
        void SaveSession(bool closing)
        {
            if (!_ready || !_started) return;
            try
            {
                foreach (var v in new[] { _ed1, _ed2 }) StorePlace(v);
                foreach (var d in _docs)
                {
                    if (!d.Loaded) continue;
                    if (d.IsDirty)
                    {
                        if (d.BackupVersion == d.Version) continue;
                        if (d.Huge && !closing) continue;        // a very big text only at the end
                        if (d.Backup.Length == 0) d.Backup = Guid.NewGuid().ToString("N") + ".txt";
                        SessionData.WriteBackup(d.Backup, TextOf(d));
                        d.BackupVersion = d.Version;
                    }
                    else if (d.Backup.Length > 0) { SessionData.DeleteBackup(d.Backup); d.Backup = ""; d.BackupVersion = -1; }
                }
                var s = new SessionData { Active = _docs.IndexOf(Cur!) };
                foreach (var d in _docs)
                    if (S.KeepSession || d.IsDirty) s.Tabs.Add(ToSession(d));
                s.Save();
                if (closing) { SessionData.CleanBackups(new HashSet<string>(_docs.Select(x => x.Backup).Concat(ProjectBackups()))); }
                _backupFailed = false;
            }
            catch (Exception ex) when (!closing && (ex is IOException || ex is UnauthorizedAccessException))
            {
                if (!_backupFailed) Info(Loc.T("session.failed", ex.Message));
                _backupFailed = true;
            }
        }

        bool _backupFailed;

        void RestoreSession() => Restore(SessionData.Load());

        void Restore(SessionData s)
        {
            foreach (var t in s.Tabs)
            {
                bool backup = t.Backup.Length > 0 && File.Exists(SessionData.BackupPath(t.Backup));
                if (t.Path.Length == 0 && !backup) continue;             // an empty page
                if (t.Path.Length > 0 && !backup && !File.Exists(t.Path)) continue;
                var d = new Doc
                {
                    Path = t.Path, Remote = t.Remote.Length > 0 ? RemoteFile.Parse(t.Remote) : null, Title = t.Title, Encoding = TextEnc.Get(t.Encoding), Eol = Enum.TryParse<Eol>(t.Eol, out var e) ? e : Eol.CrLf, Backup = backup ? t.Backup : "",
                    Caret = t.Caret, Anchor = t.Anchor, FirstLine = t.FirstLine, Folds = t.Folds, Picture = !backup && Ui.IsPicture(t.Path) ? t.Path : "", ReadOnly = !backup && Ui.IsPicture(t.Path), Marks = t.Marks, Breaks = t.Breaks, BreakNotes = t.BreakNotes, Pinned = t.Pinned, Preview = t.Preview, Stamp = t.Stamp, ForcedDirty = backup,
                    TabSize = S.TabSize, UseTabs = S.UseTabs, LangChosen = t.Language.Length > 0 && t.Path.Length > 0,
                };
                d.Lang = t.Language.Length > 0 ? Languages.Get(t.Language) : Languages.Detect(t.Path);
                AddTab(d, _docs.Count);
                if (s.Tabs.IndexOf(t) == s.Active) _activeAtStart = _docs.Count - 1;
                if (d.Remote?.Waiting == true) Info(Loc.T("server.notSent", d.Name), (Loc.T("server.send"), () => { var _ = SendRemote(d); }));
            }
        }

        // ------------------------------------------------------------------ changes made by other programs

        bool _checking;

        void CheckDisk()
        {
            if (_checking || !_ready) return;
            _checking = true;
            try
            {
                foreach (var d in _docs.ToList())
                {
                    if (d.Path.Length == 0 || !d.Loaded || d.Stamp == 0 || d.Remote != null) continue;
                    long now = Doc.StampOf(d.Path);
                    if (now == d.Stamp || now == d.AskedStamp) continue;
                    if (d.Picture.Length > 0 && now != 0) { Reload(d, null); continue; }
                    d.AskedStamp = now;
                    if (now == 0)
                    {
                        d.ForcedDirty = true;
                        UpdateTab(d);
                        Info(Loc.T("disk.deleted", d.Name), (Loc.T("cmd.save"), () => Save(d)), (Loc.T("tab.close"), () => Remove(d, false)));
                    }
                    else Info(Loc.T(d.IsDirty ? "disk.changedDirty" : "disk.changed", d.Name), (Loc.T("disk.reload"), () => Reload(d, d.Encoding)), (Loc.T("disk.keep"), () => { d.ForcedDirty = true; UpdateTab(d); }));
                }
            }
            finally { _checking = false; }
        }

        void Reload(Doc d, TextEnc? enc)
        {
            if (d.Path.Length == 0) return;
            if (d.Picture.Length > 0) { d.Stamp = Doc.StampOf(d.Path); if (d == Cur) ShowPicture(d); return; }
            string text;
            bool ro = d.ReadOnly;
            d.ReadOnly = false;
            try { text = ReadFile(d, enc); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { d.ReadOnly = ro; Info(Loc.T("open.failed", d.Path, ex.Message)); return; }
            With(d, s =>
            {
                s.Call(M.SetReadOnly, 0);
                s.ReplaceAllText(text);
                s.Call(M.SetEOLMode, d.Eol == Eol.CrLf ? C.SC_EOL_CRLF : d.Eol == Eol.Lf ? C.SC_EOL_LF : C.SC_EOL_CR);
                s.Call(M.SetSavePoint);
                s.Call(M.SetReadOnly, d.ReadOnly ? 1 : 0);
            });
            d.Version++;
            d.SavedVersion = d.Version;
            d.Dirty = d.ForcedDirty = false;
            d.AskedStamp = 0;
            UpdateTab(d);
            UpdateStatus();
            _analyseTimer.Start();
            _backupTimer.Start();
        }

        // ------------------------------------------------------------------ language, encoding, line ends

        void SetLanguage(Doc d, Language l, bool chosen)
        {
            d.Lang = l;
            if (chosen) d.LangChosen = true;
            With(d, s => EditorStyle.Document(s, d, S, d.Huge));
            foreach (var v in new[] { _ed1, _ed2, _map }) if (v.Doc == d) { EditorStyle.Apply(v.Sci, Ui.Theme, l, S, v.Mini); v.Sci.Call(M.Colourise, 0, Math.Min(v.Sci.Length, 200000)); }
            d.AnalysedVersion = d.CheckedVersion = -1;
            d.Problems.Clear();
            With(d, s => MarkProblems(s, d));
            _analyseTimer.Start();
            UpdateTab(d);
            UpdateStatus();
        }

        void SetEncoding(Doc d, TextEnc e)
        {
            if (e == d.Encoding) return;
            d.Encoding = e;
            if (d.Path.Length > 0) d.ForcedDirty = true;
            if (!e.CanEncode(TextOf(d))) Info(Loc.T("enc.warn", e.Title));
            UpdateTab(d);
            UpdateStatus();
        }

        void SetEol(Doc d, Eol e)
        {
            d.Eol = e;
            int mode = e == Eol.CrLf ? C.SC_EOL_CRLF : e == Eol.Lf ? C.SC_EOL_LF : C.SC_EOL_CR;
            With(d, s => { s.Call(M.SetEOLMode, mode); s.Call(M.ConvertEOLs, mode); });
            if (_scratchDoc == d) d.Version++;
            UpdateStatus();
        }

        // ------------------------------------------------------------------ updates of the program

        string _installOnClose = "";

        async void AutoUpdate()
        {
            if (!S.AutoUpdate || S.LastUpdateCheck == DateTime.Today.ToString("yyyy-MM-dd")) return;
            await Task.Delay(4000);
            await CheckUpdate(true);
        }

        public async Task CheckUpdate(bool quiet)
        {
            try
            {
                var u = await Updater.Check();
                S.LastUpdateCheck = DateTime.Today.ToString("yyyy-MM-dd");
                if (u == null) { if (!quiet) Info(Loc.T("update.none", AppInfo.Version)); return; }
                var notes = (Loc.T("update.notes"), (Action)(() => Shell(u.Page)));
                if (AppPaths.IsPortable) Info(Loc.T("update.found", u.Version), (Loc.T("update.page"), () => Shell(u.Page)));
                else Info(Loc.T("update.found", u.Version), (Loc.T("update.install"), () => InstallUpdate(u)), notes);
            }
            catch (Exception ex) when (ex is System.Net.WebException || ex is IOException || ex is FormatException) { if (!quiet) Info(Loc.T("update.failed", ex.Message)); }
        }

        async void InstallUpdate(UpdateInfo u)
        {
            try
            {
                var path = await Updater.Download(u, p => Dispatcher.BeginInvoke(new Action(() => Say(Loc.T("update.loading", p)))));
                _installOnClose = path;
                Close();
                if (!_closing) _installOnClose = "";
            }
            catch (Exception ex) when (ex is System.Net.WebException || ex is IOException || ex is UnauthorizedAccessException) { Info(Loc.T("update.failed", ex.Message)); }
        }

        internal void Shell(string what)
        {
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(what) { UseShellExecute = true }); }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception || ex is InvalidOperationException) { Info(ex.Message); }
        }

        static void ShowInExplorer(string path) => System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + path + "\"");

        void Copy(string text)
        {
            try { Clipboard.SetDataObject(text, true); }
            catch (System.Runtime.InteropServices.COMException) { Say(Loc.T("clipboard.busy")); }
        }
    }
}
