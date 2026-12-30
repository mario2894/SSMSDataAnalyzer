using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.SqlServer.Management.UI.Grid;
using Microsoft.SqlServer.Management.UI.VSIntegration.Editors;

namespace SsmsDataAnalyzer.Vsix.ResultsGrid
{
    /// <summary>Everything needed to act on a right-clicked results-grid cell, captured once
    /// in BeforeQueryStatus (docs/resultsgrid-api.md section 4.3 — by Invoke time the mouse
    /// has moved to the menu item, so HitTest must not be repeated there).
    ///
    /// v0.8.0 ("build against the older API" decision): <see cref="Value"/> is now the
    /// grid's DISPLAY TEXT (string, from IGridStorage.GetCellDataAsString), not a typed
    /// value — see docs/newer-grid-api.md for what the previous IGridResultSet-based
    /// implementation gave us and how to restore it on a newer SSMS 22 build.</summary>
    internal sealed class ClickedGridCell
    {
        public GridControl Grid;
        public long Row;
        /// <summary>GRID column index (1..N; 0 is the row-number gutter) — the convention
        /// <see cref="IGridStorage.GetCellDataAsString"/>, <see cref="IGridControl.GetHeaderInfo"/>
        /// and the DM's column_ordinal all use (re-verified live for the portable API — see
        /// GridClickCapture's class doc comment).</summary>
        public int GridCol;
        public string ColumnName;
        /// <summary>Display text (was a typed value pre-v0.8.0 — see docs/newer-grid-api.md).</summary>
        public object Value;
        public int NumberOfDataColumns;
        /// <summary>More than one cell was selected when the command ran. Go to source still
        /// uses exactly one value (the clicked or current cell), so the status bar names the
        /// row it came from rather than leaving the user to guess.</summary>
        public bool SelectionHasMultipleCells;
        /// <summary>The selection covers the clicked row AND at least one other row, so Peek /
        /// Go to source use every selected row's value of the clicked column (IN list). Cheap:
        /// block sizes only, no cell is read.</summary>
        public bool SelectionHasSeveralRows;
        /// <summary>Every data column's name, in grid order (index 0 = grid column 1) —
        /// needed to full-shape-match a described batch against the WHOLE grid, not just the
        /// clicked column (v0.7.4, see ResultsGridGoToSourceResolver).</summary>
        public string[] AllColumnNames;
        public SqlScriptEditorControl Editor;
    }

    /// <summary>
    /// CONTRACT.md Amendment 16, docs/resultsgrid-api.md sections 4 and 6.4. Every member used
    /// here is public (no reflection into internal SSMS types).
    ///
    /// v0.7.4 amendment (supersedes Amendment 16's original gates 1+2): this class no longer
    /// checks how many result grids share the clicked grid's tab. A user's ordinary "two
    /// near-identical SELECTs, differing only in a WHERE value, run together" script has two
    /// grids in one tab and was being refused entirely — the original "tab holds exactly one
    /// grid" rule was a proxy for "we can't tell which query produced this," but HitTest
    /// already answers that precisely regardless of how many sibling grids exist. The real
    /// safety property (never resolve to the wrong table) is now enforced downstream, in
    /// ResultsGridGoToSourceResolver, by describing every GO-separated batch and requiring
    /// every shape-matching candidate to agree on the clicked column's actual source — a
    /// direct test of what makes an answer ambiguous, not a same-tab-count proxy for it.
    ///
    /// v0.8.0 ("build against the older API" decision — user's call, lead's investigation:
    /// Microsoft.SqlServer.GridControl.dll is byte-for-byte identical between SSMS 21 and
    /// every SSMS 22 build; only SQLEditors.dll's IGridResultSet is version-specific and
    /// missing from the user's 22.3): this class now reads cells and column metadata through
    /// IGridStorage/IGridControl only. The previous IGridResultSet-based implementation
    /// (typed values, no display-text round-trip) is preserved verbatim, with restore
    /// instructions, in docs/newer-grid-api.md — also recoverable from git history at the
    /// v0.7.6 commit that removed it.
    ///
    /// INDEX CONVENTION, re-verified live rather than assumed (the previous convention does
    /// NOT carry over automatically — "do not assume they match the old ones" was the
    /// explicit brief, since this exact class of assumption has bitten this codebase twice
    /// already): a real GridControl was built, populated and hit-tested at known pixel
    /// coordinates in a throwaway WinForms harness (PortableGridHarness, scratchpad-only).
    /// HitTest.ColumnIndex, IGridStorage.GetCellDataAsString's column parameter, and
    /// IGridControl.GetHeaderInfo's index parameter are confirmed to share ONE index space
    /// (IL-traced: HitTest's public return value and GetHeaderInfo both resolve through the
    /// same GridControl.m_Columns collection via GetUIColumnIndexByStorageIndex/
    /// GetStorageColumnIndexByUIIndex — they are not independent conventions). Combined with
    /// this project's own long-established, live-verified fact that HitTest.ColumnIndex is
    /// 0 for the row-number gutter and 1..N for real columns in an ACTUAL SSMS results grid,
    /// this means: GetCellDataAsString and GetHeaderInfo both take that SAME 0-gutter/1..N
    /// index DIRECTLY, with NO extra +1/-1 translation of their own — a real change from the
    /// old IGridResultSet.ColumnNames/GetSchemaRow, which needed "grid index - 1" because
    /// they lived in a genuinely different, data-only index space. IGridControl.ColumnsNumber
    /// therefore counts the gutter too, so NumberOfDataColumns = grid.ColumnsNumber - 1, not
    /// ColumnsNumber directly.
    /// </summary>
    internal static class GridClickCapture
    {
        [DllImport("user32.dll")]
        private static extern IntPtr GetFocus();

        /// <summary>Just "which GridControl (if any) currently has keyboard focus" — no cell,
        /// no gates. Used by Find (which does not need TryCapture's Go-to-source-specific
        /// safety gates — it never resolves a base table, only searches what's on screen).</summary>
        public static GridControl TryGetFocusedGrid()
        {
            try
            {
                return Control.FromHandle(GetFocus()) as GridControl;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>True when the selection covers more than one cell (a block wider or taller
        /// than one cell, or several blocks). Best effort: any failure reads as "single".</summary>
        private static bool HasMultipleSelectedCells(GridControl grid)
        {
            try
            {
                int blocks = 0;
                foreach (Microsoft.SqlServer.Management.UI.Grid.BlockOfCells block in grid.SelectedCells)
                {
                    if (block == null || block.IsEmpty) continue;
                    if (block.Right > block.X || block.Bottom > block.Y) return true;
                    if (++blocks > 1) return true;
                }
            }
            catch
            {
            }
            return false;
        }

        /// <summary>Upper bound on selected rows read for an IN list: one column, on the UI
        /// thread, at execute time only.</summary>
        internal const long MaxSelectedRowsRead = 100000;

        /// <summary>True when some block contains <paramref name="row"/> and the blocks together
        /// span more than one row. Containment is by ROW, like PivotRowsCommand: selecting
        /// whole rows and right-clicking any cell of them counts. Best effort.</summary>
        private static bool SelectionSpansSeveralRowsIncluding(GridControl grid, long row)
        {
            try
            {
                bool containsRow = false;
                long minRow = long.MaxValue, maxRow = long.MinValue;
                foreach (BlockOfCells block in grid.SelectedCells)
                {
                    if (block == null || block.IsEmpty || block.Bottom < block.Y) continue;
                    if (row >= block.Y && row <= block.Bottom) containsRow = true;
                    minRow = Math.Min(minRow, block.Y);
                    maxRow = Math.Max(maxRow, block.Bottom);
                    if (containsRow && maxRow > minRow) return true;
                }
            }
            catch
            {
            }
            return false;
        }

        /// <summary>
        /// The clicked column's display text in every selected row (each row once, grid order),
        /// for Peek / Go to source with an IN list. Null when the selection does not span
        /// several rows including the clicked one: the caller then uses the single clicked
        /// value, exactly as before. UI thread; reads one column only, and declines rather than
        /// reading more than <see cref="MaxSelectedRowsRead"/> rows.
        /// </summary>
        internal static IReadOnlyList<string> TryReadSelectedColumnValues(ClickedGridCell cell, out string declineReason)
        {
            declineReason = null;
            if (cell?.Grid == null || !cell.SelectionHasSeveralRows) return null;

            var storage = cell.Grid.GridStorage;
            if (storage == null) return null;
            long rowCount = storage.NumRows();

            var ranges = new List<(long From, long To)>();
            long upperBound = 0;
            bool containsClicked = false;
            foreach (BlockOfCells block in cell.Grid.SelectedCells)
            {
                if (block == null || block.IsEmpty || block.Bottom < block.Y) continue;
                long from = Math.Max(0L, block.Y);
                long to = Math.Min(rowCount - 1, block.Bottom);
                if (to < from) continue;
                ranges.Add((from, to));
                upperBound += to - from + 1;
                if (cell.Row >= from && cell.Row <= to) containsClicked = true;
            }

            if (!containsClicked || upperBound < 2) return null;
            if (upperBound > MaxSelectedRowsRead)
            {
                declineReason = "more than " + MaxSelectedRowsRead.ToString("N0", System.Globalization.CultureInfo.CurrentCulture)
                    + " rows are selected. Select fewer rows.";
                return new string[0];
            }

            ranges.Sort((a, b) => a.From.CompareTo(b.From));
            HashSet<long> seen = ranges.Count > 1 ? new HashSet<long>() : null;
            var values = new List<string>((int)upperBound);
            foreach (var range in ranges)
            {
                for (long row = range.From; row <= range.To; row++)
                {
                    if (seen != null && !seen.Add(row)) continue;
                    values.Add(storage.GetCellDataAsString(row, cell.GridCol));
                }
            }
            return values;
        }

        /// <summary>The query editor that owns <paramref name="grid"/> (its results pane is a
        /// child of the editor control), or null.</summary>
        internal static SqlScriptEditorControl TryFindEditor(GridControl grid)
        {
            Control cursor = grid;
            while (cursor != null)
            {
                if (cursor is SqlScriptEditorControl editor) return editor;
                cursor = cursor.Parent;
            }
            return null;
        }

        public static bool TryCapture(out ClickedGridCell cell, out string declineReason)
        {
            cell = null;
            declineReason = null;
            try
            {
                var focused = Control.FromHandle(GetFocus()) as GridControl;
                if (focused == null)
                {
                    declineReason = "no results grid is focused";
                    return false;
                }

                // Index convention (re-verified live for the portable API — see the class doc
                // comment): HitTest/GetCellDataAsString/GetHeaderInfo all take the SAME GRID
                // column index; 0 is the row-number gutter.
                // Which cell? From the context menu it's the one under the mouse. From a keyboard
                // shortcut (v0.13.3 field report: Ctrl+Shift+đ did nothing) the mouse can be
                // anywhere — use the grid's current cell instead, the one the keyboard focus is
                // on. A modifier held while VS queries command status means a shortcut; a
                // right-click carries none. Same rule as PivotRowsCommand's right-click capture.
                long hitRow;
                int hitCol;
                var p = focused.PointToClient(Control.MousePosition);
                bool keyboardInvoked = Control.ModifierKeys != Keys.None || !focused.ClientRectangle.Contains(p);
                if (keyboardInvoked)
                {
                    // The current cell is the one with the focus rectangle: the last cell clicked
                    // or moved to with the arrow keys, even inside a multi-cell selection.
                    focused.GetCurrentCell(out hitRow, out hitCol);
                }
                else
                {
                    var mouseHit = focused.HitTest(p.X, p.Y);
                    hitRow = mouseHit?.RowIndex ?? -1;
                    hitCol = mouseHit?.ColumnIndex ?? -1;
                }

                if (hitCol < 1 || hitRow < 0)
                {
                    declineReason = keyboardInvoked ? "no current data cell in the grid" : "not over a data cell";
                    return false;
                }

                var storage = focused.GridStorage;
                if (storage == null)
                {
                    declineReason = "grid has no readable result set";
                    return false;
                }

                // ColumnsNumber counts the gutter too (see class doc comment) — 1..N are the
                // real data columns.
                int numberOfDataColumns = focused.ColumnsNumber - 1;
                if (hitCol > numberOfDataColumns)
                {
                    declineReason = "column index out of range";
                    return false;
                }

                // v0.7.4 amendment (lead's ruling, supersedes Amendment 16's original gates
                // 1+2): NOT checked anymore whether this grid is alone in its tab. HitTest
                // above already identifies the CLICKED grid precisely and unambiguously —
                // "which grid is this" was never actually in doubt, multiple grids or not.
                // The real question ("what is the source table/column for the clicked
                // column") is answered downstream by describing every candidate batch and
                // requiring them to AGREE on that answer (ResultsGridGoToSourceResolver) —
                // a direct test of the thing that actually makes an answer ambiguous, rather
                // than a same-tab-grid-count proxy that also blocked the completely ordinary
                // case of two near-identical SELECTs (e.g. differing only in a WHERE value)
                // in one script.
                Control editorCursor = focused;
                SqlScriptEditorControl editor = null;
                while (editorCursor != null)
                {
                    if (editorCursor is SqlScriptEditorControl sse) { editor = sse; break; }
                    editorCursor = editorCursor.Parent;
                }
                if (editor == null)
                {
                    declineReason = "couldn't locate the query editor";
                    return false;
                }

                // GetHeaderInfo shares HitTest's index space directly (see class doc comment)
                // — column 1..N, no -1 translation, unlike the old ColumnNames[dataIndex].
                string clickedColumnName = GetHeaderText(focused, hitCol);
                var allColumnNames = new string[numberOfDataColumns];
                for (int i = 0; i < numberOfDataColumns; i++)
                {
                    allColumnNames[i] = GetHeaderText(focused, i + 1);
                }

                cell = new ClickedGridCell
                {
                    Grid = focused,
                    Row = hitRow,
                    GridCol = hitCol,
                    ColumnName = clickedColumnName,
                    AllColumnNames = allColumnNames,
                    Value = storage.GetCellDataAsString(hitRow, hitCol), // display text, not a typed value — see docs/newer-grid-api.md
                    NumberOfDataColumns = numberOfDataColumns,
                    SelectionHasMultipleCells = HasMultipleSelectedCells(focused),
                    SelectionHasSeveralRows = SelectionSpansSeveralRowsIncluding(focused, hitRow),
                    Editor = editor
                };
                return true;
            }
            catch (Exception ex)
            {
                // Never let a shape surprise in SSMS's UI graph take down the whole context
                // menu (docs/resultsgrid-api.md risk #12) — decline instead.
                declineReason = "internal error: " + ex.Message;
                return false;
            }
        }

        /// <summary>IGridControl.GetHeaderInfo's real signature takes `out` params (confirmed
        /// by the compiler, not just the interop dump — its listing shows `ref` but that
        /// doesn't distinguish IL's `out` parameter flag) — a thin wrapper so call sites
        /// don't repeat the out-locals dance.</summary>
        internal static string GetHeaderText(GridControl grid, int gridCol)
        {
            grid.GetHeaderInfo(gridCol, out string text, out System.Drawing.Bitmap bmp);
            return text;
        }
    }
}
