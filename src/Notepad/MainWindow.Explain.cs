using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using ArtCore.Notepad.Core;

namespace ArtCore.Notepad
{
    /// <summary>Why a query is slow, step by step, and the index that would help.</summary>
    sealed class ExplainWindow : Dialog
    {
        static string Color(int level) => level == 0 ? "saved" : level == 1 ? "accent" : "error";
        static string Glyph(int level) => level == 0 ? Fa.CircleCheck : level == 1 ? Fa.CircleInfo : Fa.TriangleExclamation;

        static TextBlock Words(string t, string color = "text", double size = 12.5) { var b = Ui.Label(t, color, size); b.TextWrapping = TextWrapping.Wrap; b.TextTrimming = TextTrimming.None; b.LineHeight = 18; return b; }

        public ExplainWindow(MainWindow w, ExplainResult r, Action raw) : base(w, Loc.T("ex.title"), 720)
        {
            var q = new TextBox { Text = r.Sql.Trim(), IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = double.NaN, MaxHeight = 96, VerticalContentAlignment = VerticalAlignment.Top, Padding = new Thickness(8, 6, 8, 6), FontFamily = new System.Windows.Media.FontFamily("Consolas"), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 2, 0, 12) };
            Body.Children.Add(q);
            var sum = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            var i = Ui.Icon(Glyph(r.Level), Color(r.Level), 20);
            i.Width = 34;
            sum.Children.Add(i.DockTo(Dock.Left));
            var s = Words(Loc.T(r.Level == 0 ? "ex.good" : r.Level == 1 ? "ex.middle" : "ex.slow") + (r.Work > 0 ? " " + Loc.T("ex.work", r.Work.ToString("N0", Loc.Culture)) : ""), "text", 14);
            s.FontWeight = FontWeights.SemiBold;
            sum.Children.Add(s);
            Body.Children.Add(sum);

            Head("ex.steps");
            int n = 0;
            foreach (var x in r.Steps)
            {
                var c = new StackPanel { Margin = new Thickness(34, 0, 0, 0) };
                var t = Words((r.Steps.Count > 1 ? ++n + ". " : "") + x.Table, "text", 13);
                t.FontWeight = FontWeights.SemiBold;
                if (x.Table.Length > 0) c.Children.Add(t);
                c.Children.Add(Words(x.Text));
                foreach (var o in x.Notes) c.Children.Add(Words(o, "muted"));
                var g = new Grid { Margin = new Thickness(0, 0, 0, 10) };
                var k = Ui.Icon(Glyph(x.Level), Color(x.Level), 13);
                k.HorizontalAlignment = HorizontalAlignment.Left;
                k.VerticalAlignment = VerticalAlignment.Top;
                k.Margin = new Thickness(9, 3, 0, 0);
                g.Children.Add(k);
                g.Children.Add(c);
                Body.Children.Add(g);
            }
            if (r.Tips.Count + r.Remarks.Count > 0) Head("ex.better");
            foreach (var x in r.Remarks) { var t = Words(x); t.Margin = new Thickness(34, 0, 0, 10); Body.Children.Add(t); }
            foreach (var x in r.Tips)
            {
                var p = new StackPanel { Margin = new Thickness(34, 0, 0, 12) };
                p.Children.Add(Words(x.Why));
                var row = new DockPanel { Margin = new Thickness(0, 5, 0, 0) };
                // opened in a tab, not run: an index on a big table takes its time, and the table may stand still
                var b = Ui.TextButton(Loc.T("ex.toTab"), () => { w.SqlTab(x.Sql + ";\r\n"); Close(); }, true);
                row.Children.Add(b.DockTo(Dock.Right));
                row.Children.Add(new TextBox { Text = x.Sql, IsReadOnly = true, FontFamily = new System.Windows.Media.FontFamily("Consolas"), Height = 30 });
                p.Children.Add(row);
                Body.Children.Add(p);
            }
            if (r.Tips.Count > 0) { var t = Words(Loc.T("ex.tipNote"), "muted", 12); t.Margin = new Thickness(34, 0, 0, 0); Body.Children.Add(t); }
            Buttons.Children.Add(Ui.TextButton(Loc.T("ex.raw"), () => { Close(); raw(); }));
            Buttons.Children.Add(Ui.TextButton(Loc.T("close"), Close, true));
            Body.Children.Add(Buttons);
        }

        void Head(string key) { var t = Ui.Label(Loc.T(key), "accent", 12.5); t.FontWeight = FontWeights.SemiBold; t.Margin = new Thickness(0, 10, 0, 6); Body.Children.Add(t); }
    }

    sealed partial class MainWindow
    {
        public void SqlTab(string sql) { NewDoc(sql, "index.sql", Languages.Get("sql")); _view.FocusEditor(); }

        /// <summary>The query under the cursor: selected, from a .sql file, or out of a string of PHP.</summary>
        string QueryHere()
        {
            if (Sci.HasSelection) return Sci.Selected.Trim().TrimEnd(';');
            var t = TextOf(Cur!);
            int at = Utf8Map.ToChar(t, Sci.Caret);
            if (Cur!.Lang.Id == "php") return SqlExplain.FromPhp(t, at);
            var x = SqlText.At(t, at);
            return x == null ? "" : t.Substring(x.Value.from, x.Value.to - x.Value.from);
        }

        internal async System.Threading.Tasks.Task<ExplainWindow?> Explain()
        {
            var sql = QueryHere();
            // a selection in PHP may have the quotes and variables with it
            if (sql.Length > 0 && !SqlExplain.Can(sql) && Cur!.Lang.Id == "php") sql = SqlExplain.FromPhp("<?php " + sql + ";", 8);
            if (sql.Length == 0 || !SqlExplain.Can(sql)) { Say(Loc.T("ex.where")); return null; }
            if (_db == null || _db.Database.Length == 0)
            {
                if (DbSites.Count == 1 && DbSites[0].Database.Length > 0) _db = DbOf(DbSites[0]);
                else if (!SomeDb(out _, out _)) return null;
            }
            var l = _db!;
            Say(Loc.T("db.running"));
            try
            {
                var r = await l.Do(c => SqlExplain.Run(c, sql));
                _stMsg.Text = "";
                var w = new ExplainWindow(this, r, () => { var _ = RunSql(l, "EXPLAIN " + r.Sql); });
                w.Show();
                StepDone("dbExplain");
                return w;
            }
            catch (IOException ex) { _stMsg.Text = ""; Info(Loc.T("ex.failed", l.Database, ex.Message)); return null; }
        }
    }
}
