using System;
using System.Collections.Generic;
using System.Linq;
using ArtCore.Notepad.Core;

namespace ArtCore.Notepad
{
    /// <summary>Colours, margins and behaviour of a Scintilla window: everything that belongs to the window, and what belongs to the document.</summary>
    static class EditorStyle
    {
        public const int MarkBookmark = 1, MarkView = 2, MarkError = 3, MarkWarning = 4, MarkBreak = 5, MarkStop = 6, MarkStopBack = 7, MarkOurs = 8, MarkTheirs = 9, MarkAdded = 10, MarkChanged = 11, MarkGone = 12, MarkBreakIf = 13, MarkBreakLog = 14;
        public const int IndWord = 8, IndFind = 9, IndError = 10, IndWarning = 11, IndColor = 12, IndBracket = 13 /* and 14, 15 */, IndSpell = 16, IndFound = 17;
        /// <summary>The grey text after a line; no lexer uses this number.</summary>
        public const int StyleNote = 240;
        /// <summary>The same on the ground that PHP code has.</summary>
        public const int StyleHint = 241;
        public const int MarginLines = 0, MarginMarks = 1, MarginChanges = 2, MarginFold = 3;

        /// <summary>Called once for a new window.</summary>
        public static void Init(SciWindow s, bool mini)
        {
            s.Call(M.SetTechnology, C.SC_TECHNOLOGY_DIRECTWRITE);
            s.Call(M.SetBufferedDraw, 0);
            s.Call(M.SetModEventMask, C.SC_MOD_INSERTTEXT | C.SC_MOD_DELETETEXT);
            s.Call(M.UsePopUp, 0);
            s.Call(M.SetMultipleSelection, 1);
            s.Call(M.SetAdditionalSelectionTyping, 1);
            s.Call(M.SetMultiPaste, C.SC_MULTIPASTE_EACH);
            s.Call(M.SetVirtualSpaceOptions, C.SCVS_RECTANGULARSELECTION);
            s.Call(M.SetMouseSelectionRectangularSwitch, 1);
            s.Call(M.SetScrollWidthTracking, 1);
            s.Call(M.SetScrollWidth, 100);
            s.Call(M.SetEndAtLastLine, mini ? 1 : 0);
            s.Call(M.SetMouseDwellTime, 10000000);
            s.Call(M.SetIdleStyling, C.SC_IDLESTYLING_AFTERVISIBLE);
            s.Call(M.SetLayoutCache, C.SC_CACHE_PAGE);
            s.Call(M.SetCommandEvents, 0);
            // the letters of Ctrl+… are the program's: Scintilla's own meaning goes (Ctrl+D, L, T, U …); Z Y X C V A stay
            foreach (var c in "BDEFGHIJKLMNOPQRSTUW")
            {
                s.Call(M.ClearCmdKey, c | C.SCMOD_CTRL << 16);
                s.Call(M.ClearCmdKey, c | (C.SCMOD_CTRL | C.SCMOD_SHIFT) << 16);
            }
            s.Call(M.AssignCmdKey, 'Z' | (C.SCMOD_CTRL | C.SCMOD_SHIFT) << 16, M.Redo);
            for (int i = 0; i < 5; i++) s.Call(M.SetMarginWidthN, i, 0);
            if (mini)
            {
                s.Call(M.SetHScrollBar, 0);
                s.Call(M.SetVScrollBar, 0);
                s.Call(M.SetCaretStyle, 0);
                s.Call(M.SetCursor, C.SC_CURSORARROW);
                s.Call(M.SetMarginLeft, 0, 4);
                s.Call(M.MarkerDefine, MarkView, C.SC_MARK_BACKGROUND);
                s.Call(M.MarkerDefine, MarkError, C.SC_MARK_EMPTY);
                foreach (var m in new[] { MarkWarning, MarkBreak, MarkStop, MarkStopBack, MarkOurs, MarkTheirs, MarkAdded, MarkChanged, MarkGone, MarkBreakIf, MarkBreakLog }) s.Call(M.MarkerDefine, m, C.SC_MARK_EMPTY);
                for (int i = 0; i < 4; i++) s.Call(M.IndicSetStyle, IndBracket + i, C.INDIC_HIDDEN);
                s.Call(M.IndicSetStyle, IndError, C.INDIC_FULLBOX);
                s.Call(M.IndicSetStyle, IndWarning, C.INDIC_HIDDEN);
                s.Call(M.IndicSetStyle, IndColor, C.INDIC_HIDDEN);
                s.Call(M.SetExtraAscent, 0);
                return;
            }
            s.Call(M.SetMarginTypeN, MarginLines, C.SC_MARGIN_NUMBER);
            s.Call(M.SetMarginTypeN, MarginMarks, C.SC_MARGIN_SYMBOL);
            s.Call(M.SetMarginMaskN, MarginMarks, 1 << MarkBookmark | 1 << MarkError | 1 << MarkWarning | 1 << MarkBreak | 1 << MarkStop | 1 << MarkBreakIf | 1 << MarkBreakLog);
            s.Call(M.SetMarginSensitiveN, MarginMarks, 1);
            s.Call(M.SetMarginTypeN, MarginChanges, C.SC_MARGIN_SYMBOL);
            s.Call(M.SetMarginMaskN, MarginChanges, 0xF << C.SC_MARKNUM_HISTORY_REVERTED_TO_ORIGIN);
            s.Call(M.SetMarginTypeN, MarginFold, C.SC_MARGIN_SYMBOL);
            s.Call(M.SetMarginMaskN, MarginFold, 0xFE000000);
            s.Call(M.SetMarginSensitiveN, MarginFold, 1);
            s.Call(M.SetAutomaticFold, C.SC_AUTOMATICFOLD_SHOW | C.SC_AUTOMATICFOLD_CLICK | C.SC_AUTOMATICFOLD_CHANGE);
            s.Call(M.SetFoldFlags, C.SC_FOLDFLAG_LINEAFTER_CONTRACTED);
            s.Call(M.MarkerDefine, MarkBookmark, C.SC_MARK_BOOKMARK);
            s.Call(M.MarkerDefine, MarkView, C.SC_MARK_EMPTY);
            s.Call(M.MarkerDefine, MarkError, C.SC_MARK_CIRCLE);
            s.Call(M.MarkerDefine, MarkWarning, C.SC_MARK_CIRCLE);
            s.Call(M.MarkerDefine, MarkBreak, C.SC_MARK_ROUNDRECT);
            s.Call(M.MarkerDefine, MarkBreakIf, C.SC_MARK_CHARACTER + '?');
            s.Call(M.MarkerDefine, MarkBreakLog, C.SC_MARK_CHARACTER + '!');
            s.Call(M.MarkerDefine, MarkStop, C.SC_MARK_SHORTARROW);
            s.Call(M.MarkerDefine, MarkStopBack, C.SC_MARK_BACKGROUND);
            s.Call(M.MarkerDefine, MarkOurs, C.SC_MARK_BACKGROUND);
            s.Call(M.MarkerDefine, MarkTheirs, C.SC_MARK_BACKGROUND);
            foreach (var m in new[] { MarkStopBack, MarkOurs, MarkTheirs }) s.Call(M.MarkerSetLayer, m, C.SC_LAYER_UNDER_TEXT);
            s.Call(M.IndicSetStyle, IndSpell, C.INDIC_DOTS);
            s.Call(M.IndicSetUnder, IndSpell, 1);
            for (int i = 0; i < 3; i++) s.Call(M.IndicSetStyle, IndBracket + i, C.INDIC_TEXTFORE);
            s.Call(M.EOLAnnotationSetVisible, C.EOLANNOTATION_STANDARD);
            s.Call(M.AnnotationSetVisible, C.ANNOTATION_STANDARD);
            s.Call(M.IndicSetStyle, IndError, C.INDIC_SQUIGGLE);
            s.Call(M.IndicSetStyle, IndWarning, C.INDIC_SQUIGGLE);
            // the bar under #d4453c has the colour that is its value
            s.Call(M.IndicSetStyle, IndColor, C.INDIC_COMPOSITIONTHICK);
            s.Call(M.IndicSetFlags, IndColor, C.SC_INDICFLAG_VALUEFORE);
            s.Call(M.IndicSetAlpha, IndColor, 255);
            s.Call(M.IndicSetOutlineAlpha, IndColor, 255);
            s.Call(M.SetMouseDwellTime, 350);
            s.Call(M.CallTipUseStyle, 0);
            s.Call(M.SetMarginSensitiveN, MarginChanges, 1);
            s.Call(M.SetMarginCursorN, MarginChanges, C.SC_CURSORARROW);
            ChangeStrip(s, false);
            s.Call(M.MarkerDefine, C.SC_MARKNUM_FOLDEROPEN, C.SC_MARK_BOXMINUS);
            s.Call(M.MarkerDefine, C.SC_MARKNUM_FOLDER, C.SC_MARK_BOXPLUS);
            s.Call(M.MarkerDefine, C.SC_MARKNUM_FOLDERSUB, C.SC_MARK_VLINE);
            s.Call(M.MarkerDefine, C.SC_MARKNUM_FOLDERTAIL, C.SC_MARK_LCORNER);
            s.Call(M.MarkerDefine, C.SC_MARKNUM_FOLDEREND, C.SC_MARK_BOXPLUSCONNECTED);
            s.Call(M.MarkerDefine, C.SC_MARKNUM_FOLDEROPENMID, C.SC_MARK_BOXMINUSCONNECTED);
            s.Call(M.MarkerDefine, C.SC_MARKNUM_FOLDERMIDTAIL, C.SC_MARK_TCORNER);
            s.Call(M.IndicSetStyle, IndWord, C.INDIC_ROUNDBOX);
            s.Call(M.IndicSetStyle, IndFind, C.INDIC_ROUNDBOX);
            s.Call(M.IndicSetStyle, IndFound, C.INDIC_ROUNDBOX);
            foreach (var i in new[] { IndWord, IndFind, IndFound }) s.Call(M.IndicSetUnder, i, 1);
            s.Call(M.AutoCSetIgnoreCase, 1);
            s.Call(M.AutoCSetStyle, C.SC_AUTOCOMPLETE_FIXED_SIZE);       // a resizable one has a white strip at the top
            s.Call(M.AutoCSetOrder, C.SC_ORDER_PERFORMSORT);
            s.Call(M.AutoCSetMaxHeight, 10);
            s.Call(M.AutoCSetDropRestOfWord, 0);
        }

        static readonly int[] HistoryMarks = { C.SC_MARKNUM_HISTORY_REVERTED_TO_ORIGIN, C.SC_MARKNUM_HISTORY_SAVED, C.SC_MARKNUM_HISTORY_MODIFIED, C.SC_MARKNUM_HISTORY_REVERTED_TO_MODIFIED };

        /// <summary>The narrow strip shows either the changes since the last commit or the ones since the file was opened. A mark without a margin would colour the whole line, so the others are made empty.</summary>
        public static void ChangeStrip(SciWindow s, bool git)
        {
            foreach (var m in HistoryMarks) s.Call(M.MarkerDefine, m, git ? C.SC_MARK_EMPTY : C.SC_MARK_FULLRECT);
            foreach (var m in new[] { MarkAdded, MarkChanged }) s.Call(M.MarkerDefine, m, git ? C.SC_MARK_FULLRECT : C.SC_MARK_EMPTY);
            s.Call(M.MarkerDefine, MarkGone, git ? C.SC_MARK_ARROW : C.SC_MARK_EMPTY);
            s.Call(M.SetMarginMaskN, MarginChanges, git ? 1 << MarkAdded | 1 << MarkChanged | 1 << MarkGone : 0xF << C.SC_MARKNUM_HISTORY_REVERTED_TO_ORIGIN);
        }

        /// <summary>The marks of the changed lines, in the document.</summary>
        public static void Changes(SciWindow s, List<LineChange> l)
        {
            foreach (var m in new[] { MarkAdded, MarkChanged, MarkGone }) s.Call(M.MarkerDeleteAll, m);
            foreach (var c in l)
                if (c.Kind == '-') s.Call(M.MarkerAdd, Math.Max(0, c.Line), MarkGone);
                else for (int i = 0; i < c.Count; i++) s.Call(M.MarkerAdd, c.Line + i, c.Kind == '+' ? MarkAdded : MarkChanged);
        }

        /// <summary>The styles of the PHP part of the lexer "hypertext": &lt;?php ?&gt;, the code, its strings, words, comments, variables.</summary>
        static readonly int[] PhpStyles = { 18, 104, 118, 119, 120, 121, 122, 123, 124, 125, 126, 127 };

        /// <summary>Colours and options of the window for this document.</summary>
        public static void Apply(SciWindow s, ThemeDef t, Language lang, Settings o, bool mini)
        {
            long c(string key) => SciWindow.Bgr(t[key]);
            int def = C.STYLE_DEFAULT;
            s.Str(M.StyleSetFont, def, o.Font);
            if (mini) s.Call(M.StyleSetSizeFractional, def, 200); else s.Call(M.StyleSetSize, def, o.FontSize);
            s.Call(M.StyleSetFore, def, c("text"));
            s.Call(M.StyleSetBack, def, c("editor"));
            s.Call(M.StyleSetBold, def, 0);
            s.Call(M.StyleSetItalic, def, 0);
            s.Call(M.StyleClearAll);
            foreach (var p in lang.Styles)
            {
                s.Call(M.StyleSetFore, p.Key, SciWindow.Bgr(t.Token(p.Value)));
                if (p.Value == Tok.Header) s.Call(M.StyleSetBold, p.Key, 1);
            }
            // PHP inside a page: the styles of the lexer for PHP get a ground of their own, to the end of each line
            if (o.PhpTint && lang.Lexer == "hypertext")
            {
                int e = t["editor"], x = 0xF5C518, r = 0;
                double k = t.Dark ? 0.055 : 0.06;
                for (int sh = 0; sh <= 16; sh += 8) r |= (int)((e >> sh & 255) * (1 - k) + (x >> sh & 255) * k) << sh;
                var back = SciWindow.Bgr(r);
                foreach (var st in PhpStyles) { s.Call(M.StyleSetBack, st, back); s.Call(M.StyleSetEOLFilled, st, 1); }
            }
            s.Call(M.SetSelectionLayer, C.SC_LAYER_UNDER_TEXT);
            foreach (var e in new[] { C.SC_ELEMENT_SELECTION_BACK, C.SC_ELEMENT_SELECTION_ADDITIONAL_BACK, C.SC_ELEMENT_SELECTION_INACTIVE_BACK, C.SC_ELEMENT_SELECTION_SECONDARY_BACK })
                s.Call(M.SetElementColour, e, SciWindow.Abgr(t["selection"]));
            if (mini)
            {
                s.Call(M.MarkerSetBack, MarkView, c("selection"));
                s.Call(M.IndicSetFore, IndError, c("error"));
                s.Call(M.IndicSetAlpha, IndError, 200);
                s.Call(M.SetIndentationGuides, 0);
                s.Call(M.SetZoom, 0);
                return;
            }
            s.Call(M.SetElementColour, C.SC_ELEMENT_CARET, SciWindow.Abgr(t["text"]));
            s.Call(M.SetElementColour, C.SC_ELEMENT_CARET_ADDITIONAL, SciWindow.Abgr(t["accent"]));
            s.Call(M.SetCaretWidth, 2);
            // the line of the cursor is the ground: drawn over it, the selection and the marks of the line stay seen
            s.Call(M.SetCaretLineLayer, C.SC_LAYER_BASE);
            if (o.CaretLine) s.Call(M.SetElementColour, C.SC_ELEMENT_CARET_LINE_BACK, SciWindow.Abgr(t["caretLine"]));
            else s.Call(M.ResetElementColour, C.SC_ELEMENT_CARET_LINE_BACK);
            s.Call(M.SetCaretLineVisibleAlways, o.CaretLine ? 1 : 0);
            s.Call(M.SetElementColour, C.SC_ELEMENT_WHITE_SPACE, SciWindow.Abgr(t["lineNumber"], 150));
            s.Call(M.SetElementColour, C.SC_ELEMENT_FOLD_LINE, SciWindow.Abgr(t["border"]));
            s.Call(M.SetElementColour, C.SC_ELEMENT_LIST, SciWindow.Abgr(t["text"]));
            s.Call(M.SetElementColour, C.SC_ELEMENT_LIST_BACK, SciWindow.Abgr(t["panel"]));
            s.Call(M.SetElementColour, C.SC_ELEMENT_LIST_SELECTED, SciWindow.Abgr(t["accentText"]));
            s.Call(M.SetElementColour, C.SC_ELEMENT_LIST_SELECTED_BACK, SciWindow.Abgr(t["accent"]));

            s.Call(M.StyleSetFore, C.STYLE_LINENUMBER, c("lineNumber"));
            s.Call(M.StyleSetBack, C.STYLE_LINENUMBER, c("editor"));
            s.Call(M.StyleSetFore, C.STYLE_INDENTGUIDE, c("indentGuide"));
            s.Call(M.StyleSetFore, C.STYLE_BRACELIGHT, c("accent"));
            s.Call(M.StyleSetBack, C.STYLE_BRACELIGHT, c("hover"));
            s.Call(M.StyleSetBold, C.STYLE_BRACELIGHT, 1);
            s.Call(M.StyleSetFore, C.STYLE_BRACEBAD, c("error"));
            s.Call(M.SetFoldMarginColour, 1, c("editor"));
            s.Call(M.SetFoldMarginHiColour, 1, c("editor"));
            for (int m = C.SC_MARKNUM_FOLDEREND; m <= C.SC_MARKNUM_FOLDEROPEN; m++)
            {
                s.Call(M.MarkerSetFore, m, c("editor"));
                s.Call(M.MarkerSetBack, m, c("lineNumber"));
            }
            foreach (var e in new[] { (MarkError, IndError, "error"), (MarkWarning, IndWarning, "changed") })
            {
                s.Call(M.MarkerSetFore, e.Item1, c(e.Item3));
                s.Call(M.MarkerSetBack, e.Item1, c(e.Item3));
                s.Call(M.IndicSetFore, e.Item2, c(e.Item3));
            }
            s.Call(M.MarkerSetFore, MarkBreak, SciWindow.Bgr(0xe51400));
            s.Call(M.MarkerSetBack, MarkBreak, SciWindow.Bgr(0xe51400));
            foreach (var m in new[] { MarkBreakIf, MarkBreakLog }) { s.Call(M.MarkerSetFore, m, 0xFFFFFF); s.Call(M.MarkerSetBack, m, SciWindow.Bgr(0xe51400)); }
            s.Call(M.MarkerSetFore, MarkStop, SciWindow.Bgr(0xe0a800));
            s.Call(M.MarkerSetBack, MarkStop, SciWindow.Bgr(0xffcc00));
            s.Call(M.MarkerSetBack, MarkStopBack, SciWindow.Bgr(t.Dark ? 0x4b4a1d : 0xfff3b0));
            s.Call(M.MarkerSetBack, MarkOurs, SciWindow.Bgr(t.Dark ? 0x1f3a2a : 0xdff5e3));
            s.Call(M.MarkerSetBack, MarkTheirs, SciWindow.Bgr(t.Dark ? 0x23344f : 0xdcebfd));
            s.Call(M.IndicSetFore, IndSpell, SciWindow.Bgr(0x4f8ff7));
            foreach (var b in new[] { (0, "number"), (1, "function"), (2, "keyword") }) s.Call(M.IndicSetFore, IndBracket + b.Item1, c(b.Item2));
            s.Call(M.StyleSetFore, StyleNote, c("muted"));
            s.Call(M.StyleSetItalic, StyleNote, 1);
            s.Call(M.StyleSetFore, StyleHint, c("muted"));
            s.Call(M.StyleSetItalic, StyleHint, 1);
            s.Call(M.StyleSetBack, StyleHint, s.Int(M.StyleGetBack, lang.Lexer == "hypertext" ? 118 : C.STYLE_DEFAULT));
            s.Str(M.StyleSetFont, C.STYLE_CALLTIP, "Segoe UI");
            s.Call(M.StyleSetSize, C.STYLE_CALLTIP, 10);
            s.Call(M.StyleSetFore, C.STYLE_CALLTIP, c("text"));
            s.Call(M.StyleSetBack, C.STYLE_CALLTIP, c("panel"));
            s.Call(M.CallTipSetFore, c("text"));
            s.Call(M.CallTipSetBack, c("panel"));
            s.Call(M.CallTipSetForeHlt, c("accent"));
            s.Call(M.CallTipSetPosition, 1);
            s.Call(M.MarkerSetFore, MarkBookmark, c("accent"));
            s.Call(M.MarkerSetBack, MarkBookmark, c("accent"));
            void hist(int m, string key) { s.Call(M.MarkerSetBack, m, c(key)); s.Call(M.MarkerSetFore, m, c(key)); }
            hist(C.SC_MARKNUM_HISTORY_MODIFIED, "changed");
            hist(C.SC_MARKNUM_HISTORY_SAVED, "saved");
            hist(C.SC_MARKNUM_HISTORY_REVERTED_TO_MODIFIED, "changed");
            hist(C.SC_MARKNUM_HISTORY_REVERTED_TO_ORIGIN, "border");
            hist(MarkAdded, "saved");
            hist(MarkChanged, "changed");
            hist(MarkGone, "error");
            s.Call(M.IndicSetFore, IndWord, c("wordMatch"));
            s.Call(M.IndicSetAlpha, IndWord, 60);
            s.Call(M.IndicSetOutlineAlpha, IndWord, 130);
            s.Call(M.IndicSetFore, IndFind, c("match"));
            s.Call(M.IndicSetAlpha, IndFind, t.Dark ? 90 : 130);
            s.Call(M.IndicSetOutlineAlpha, IndFind, 200);
            // the match that find went to: seen also while the find window has the focus
            s.Call(M.IndicSetFore, IndFound, c("accent"));
            s.Call(M.IndicSetAlpha, IndFound, t.Dark ? 110 : 90);
            s.Call(M.IndicSetOutlineAlpha, IndFound, 255);

            s.Call(M.SetViewWS, o.ShowSpaces ? C.SCWS_VISIBLEALWAYS : C.SCWS_INVISIBLE);
            s.Call(M.SetWhitespaceSize, 2);
            s.Call(M.SetViewEOL, o.ShowEol ? 1 : 0);
            s.Call(M.SetWrapMode, o.WordWrap ? C.SC_WRAP_WORD : C.SC_WRAP_NONE);
            s.Call(M.SetWrapVisualFlags, C.SC_WRAPVISUALFLAG_END);
            s.Call(M.SetWrapIndentMode, C.SC_WRAPINDENT_SAME);
            s.Call(M.SetIndentationGuides, o.IndentGuides ? C.SC_IV_LOOKBOTH : C.SC_IV_NONE);
            // in PHP a click on the number sets a breakpoint, elsewhere it selects the line
            s.Call(M.SetMarginSensitiveN, MarginLines, lang.Id == "php" ? 1 : 0);
            s.Call(M.SetMarginWidthN, MarginMarks, 16);
            s.Call(M.SetMarginWidthN, MarginChanges, 6);
            s.Call(M.SetMarginWidthN, MarginFold, lang.Lexer.Length > 0 ? 13 : 0);
            s.Call(M.SetMarginLeft, 0, 6);
            s.Call(M.SetZoom, o.Zoom);
            LineNumberWidth(s, o);
            Native.DarkScrollBars(s.Handle, t.Dark);
        }

        public static void LineNumberWidth(SciWindow s, Settings o)
        {
            if (!o.LineNumbers) { s.Call(M.SetMarginWidthN, MarginLines, 0); return; }
            int digits = Math.Max(3, s.LineCount.ToString().Length);
            s.Call(M.SetMarginWidthN, MarginLines, s.Str(M.TextWidth, C.STYLE_LINENUMBER, "_" + new string('9', digits)));
        }

        /// <summary>The language and the options that Scintilla keeps in the document itself.</summary>
        public static void Document(SciWindow s, Doc d, Settings o, bool huge)
        {
            s.Call(M.SetCodePage, C.SC_CP_UTF8);
            s.Call(M.SetEOLMode, d.Eol == Eol.CrLf ? C.SC_EOL_CRLF : d.Eol == Eol.Lf ? C.SC_EOL_LF : C.SC_EOL_CR);
            s.Call(M.SetTabWidth, d.TabSize);
            s.Call(M.SetIndent, 0);
            s.Call(M.SetUseTabs, d.UseTabs || d.Lang.Id == "make" ? 1 : 0);
            s.Call(M.SetTabIndents, 1);
            s.Call(M.SetBackSpaceUnIndents, 1);
            var l = d.Lang;
            s.Call(M.SetILexer, 0, l.Lexer.Length == 0 || huge ? 0 : SciWindow.CreateLexer(l.Lexer).ToInt64());
            s.Call(M.ClearDocumentStyle);
            if (l.Lexer.Length == 0 || huge) return;
            void p(string k, string v) => s.StrW(M.SetProperty, k, v);
            p("fold", "1");
            p("fold.compact", "0");
            p("fold.comment", "1");
            p("fold.html", "1");
            p("fold.hypertext.comment", "1");
            p("fold.preprocessor", "1");
            p("fold.quotes.python", "1");
            p("lexer.cpp.track.preprocessor", "0");
            p("lexer.cpp.backquoted.strings", l.Id == "js" || l.Id == "ts" || l.Id == "go" ? "1" : "0");
            p("lexer.css.scss.language", l.Id == "scss" ? "1" : "0");
            p("lexer.json.allow.comments", "1");
            p("lexer.json.escape.sequence", "1");
            p("lexer.props.allow.initial.spaces", "1");
            p("sql.backslash.escapes", "1");
            p("lexer.sql.backticks.identifier", "1");
            p("lexer.sql.numbersign.comment", "1");
            for (int i = 0; i < l.Keywords.Length && i < 9; i++) s.Str(M.SetKeyWords, i, l.Keywords[i]);
            s.Call(M.Colourise, 0, Math.Min(s.Length, 200000));
        }
    }
}
