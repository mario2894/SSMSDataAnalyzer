using System;
using System.Collections.Generic;
using System.ComponentModel.Design;
using System.Globalization;
using System.Linq;
using System.Threading;
using Microsoft.SqlServer.Management.Smo.RegSvrEnum;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using SsmsDataAnalyzer.Core.ResultShape;
using SsmsDataAnalyzer.Core.Scripting;
using SsmsDataAnalyzer.Vsix.GoToSource;
using SsmsDataAnalyzer.Vsix.ObjectExplorer;
using Task = System.Threading.Tasks.Task;

namespace SsmsDataAnalyzer.Vsix.ResultsGrid
{
    /// <summary>
    /// "Script as INSERT" (user request): the selected rows of a results grid become
    /// <c>CREATE TABLE #temptable</c> + <c>INSERT INTO #temptable ... VALUES</c> +
    /// <c>DROP TABLE #temptable</c> in a new query window, for copying data elsewhere, test
    /// data, or saving rows before a change. Only the selected columns are scripted.
    ///
    /// Column types come from describing the query that produced the grid, the same
    /// describe-and-match-the-shape step Go to source uses (so the 2nd SELECT of a batch, a
    /// query shortcut and a #temp source work the same way). When the grid can't be matched,
    /// the script still opens, with nvarchar(max) columns and a comment saying so.
    ///
    /// The script is opened, NEVER run (the "Automatically execute" option does not apply):
    /// it is the user's to review and edit. Values are read on the UI thread at execute time
    /// only, bounded by <see cref="MaxCells"/>; nothing is logged but counts and exception
    /// kinds (cell values never reach the ActivityLog).
    ///
    /// Same shell/core split as AggregateSelectionCommand (ResultsGridCapability), and always
    /// visible for the same cold-session reason.
    /// </summary>
    internal sealed class ScriptAsInsertCommand
    {
        private const string StatusPrefix = "Script as INSERT: ";

        /// <summary>Same cap as Aggregate selection. A script of a million values is already
        /// slow to open; past that, bcp / the Import and Export Wizard are the right tools.</summary>
        internal const long MaxCells = 1_000_000;

        private readonly AsyncPackage _package;

        public static ScriptAsInsertCommand Instance { get; private set; }

        public static async Task InitializeAsync(AsyncPackage package)
        {
            await package.JoinableTaskFactory.SwitchToMainThreadAsync();

            var commandService = await package.GetServiceAsync(typeof(IMenuCommandService)) as OleMenuCommandService;
            if (commandService == null)
            {
                OeDiagnostics.Error("'Script as INSERT' command could not be registered: no IMenuCommandService.");
                return;
            }
            Instance = new ScriptAsInsertCommand(package, commandService);
        }

        private ScriptAsInsertCommand(AsyncPackage package, OleMenuCommandService commandService)
        {
            _package = package;
            var command = new OleMenuCommand(Execute, new CommandID(PackageGuids.CommandSetGuid, PackageIds.ScriptAsInsertCommandId));
            command.BeforeQueryStatus += (s, e) =>
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                if (s is OleMenuCommand c) { c.Visible = true; c.Enabled = true; }
            };
            commandService.AddCommand(command);
        }

        /// <summary>SHELL — no results-grid type referenced.</summary>
        private void Execute(object sender, EventArgs e)
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            if (!ResultsGridCapability.IsSupported)
            {
                SetStatus(ResultsGridCapability.UserFacingMessage("Script as INSERT"));
                return;
            }

            try
            {
                ExecuteCore();
            }
            catch (Exception ex)
            {
                var compat = ResultsGridCapability.DescribeIfCompatibilityException(ex, "Script as INSERT");
                if (compat != null) { SetStatus(compat); return; }
                OeDiagnostics.Error("'Script as INSERT' failed", ex);
                SetStatus(StatusPrefix + "failed (" + ex.GetType().Name + ").");
            }
        }

        /// <summary>What was read from the grid on the UI thread, handed to the async part.</summary>
        private sealed class Snapshot
        {
            public UIConnectionInfo Connection;
            public string EditorConnectionString;
            public string QueryText;
            public string AlternateQueryText;
            public int NumberOfDataColumns;
            public string[] AllColumnNames;
            public int[] SelectedColumns;          // grid ordinals 1..N, ascending
            public List<IReadOnlyList<string>> Rows;
        }

        /// <summary>CORE — only entered when ResultsGridCapability.IsSupported.</summary>
        private void ExecuteCore()
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            var grid = GridClickCapture.TryGetFocusedGrid();
            if (grid == null) { SetStatus(StatusPrefix + "click in a results grid and select rows first."); return; }

            var storage = grid.GridStorage;
            if (storage == null) { SetStatus(StatusPrefix + "this grid has no readable result set."); return; }

            int lastDataCol = grid.ColumnsNumber - 1; // the row-number gutter is column 0
            long rowCount = storage.NumRows();
            if (lastDataCol < 1 || rowCount < 1) { SetStatus(StatusPrefix + "the grid has no rows."); return; }

            // Rows and columns of the selection. Whole rows (row header) cover every column;
            // otherwise only the selected columns are scripted, as the user asked. Several
            // blocks (Ctrl+click) are merged: every selected row, every selected column.
            var rowRanges = new List<(long From, long To)>();
            var columns = new SortedSet<int>();
            var selectedCells = grid.SelectedCells;
            if (selectedCells != null)
            {
                foreach (Microsoft.SqlServer.Management.UI.Grid.BlockOfCells block in selectedCells)
                {
                    if (block == null || block.IsEmpty || block.Bottom < block.Y) continue;
                    long from = Math.Max(0L, block.Y), to = Math.Min(rowCount - 1, block.Bottom);
                    if (to < from) continue;
                    int colFrom = Math.Max(block.X, 1), colTo = Math.Min(block.Right, lastDataCol);
                    if (block.X <= 0 && block.Right <= 0) { colFrom = 1; colTo = lastDataCol; } // gutter only = whole row
                    if (colTo < colFrom) continue;
                    rowRanges.Add((from, to));
                    for (int c = colFrom; c <= colTo; c++) columns.Add(c);
                }
            }

            if (rowRanges.Count == 0 || columns.Count == 0)
            {
                SetStatus(StatusPrefix + "select the rows to script first (Ctrl+A selects everything).");
                return;
            }

            var rows = new SortedSet<long>();
            long rowUpperBound = 0;
            foreach (var r in rowRanges) rowUpperBound += r.To - r.From + 1;
            if (rowUpperBound * columns.Count > MaxCells)
            {
                SetStatus(StatusPrefix + "more than " + MaxCells.ToString("N0", CultureInfo.CurrentCulture)
                    + " cells are selected. For that much data use the Import and Export Wizard or bcp.");
                return;
            }
            foreach (var r in rowRanges)
                for (long row = r.From; row <= r.To; row++) rows.Add(row);

            var editor = GridClickCapture.TryFindEditor(grid);
            var connection = editor?.Connection;
            if (connection == null) { SetStatus(StatusPrefix + "this results grid has no connected query window."); return; }

            if (!GridConnectionInfo.TryBuild(connection, null, out string editorConnectionString))
            {
                SetStatus(StatusPrefix + "this connection's sign-in type (e.g. Microsoft Entra token) can't be reused for a new query window yet.");
                return;
            }

            int[] selectedColumns = columns.ToArray();
            var data = new List<IReadOnlyList<string>>(rows.Count);
            foreach (long row in rows)
            {
                var values = new string[selectedColumns.Length];
                for (int i = 0; i < selectedColumns.Length; i++)
                    values[i] = storage.GetCellDataAsString(row, selectedColumns[i]);
                data.Add(values);
            }

            var allNames = new string[lastDataCol];
            for (int i = 0; i < lastDataCol; i++) allNames[i] = GridClickCapture.GetHeaderText(grid, i + 1);

            var snapshot = new Snapshot
            {
                Connection = connection,
                EditorConnectionString = editorConnectionString,
                QueryText = ExecutedQueryTextTracker.TryGetForActiveDocument() ?? ResultsGridSourceCommand.GetSelectionOrFullText(editor),
                AlternateQueryText = ExecutedQueryTextTracker.TryGetQueryShortcutTarget(),
                NumberOfDataColumns = lastDataCol,
                AllColumnNames = allNames,
                SelectedColumns = selectedColumns,
                Rows = data
            };

            SetStatus(StatusPrefix + "scripting " + data.Count.ToString("N0", CultureInfo.CurrentCulture) + " row(s)...");
            _package.JoinableTaskFactory.RunAsync(() => BuildAndOpenAsync(snapshot))
                .FileAndForget("SsmsDataAnalyzer/ResultsGrid/ScriptAsInsert");
        }

        private async Task BuildAndOpenAsync(Snapshot snapshot)
        {
            try
            {
                IReadOnlyList<DescribedColumn> described = await DescribeAsync(snapshot).ConfigureAwait(true);

                var columns = new InsertScriptColumn[snapshot.SelectedColumns.Length];
                for (int i = 0; i < columns.Length; i++)
                {
                    int ordinal = snapshot.SelectedColumns[i];
                    DescribedColumn d = described?.FirstOrDefault(x => x.Ordinal == ordinal);
                    string type = d?.FullTypeName ?? d?.SystemTypeName;
                    columns[i] = new InsertScriptColumn(snapshot.AllColumnNames[ordinal - 1], type);
                }

                string script = await Task.Run(() => InsertScriptBuilder.Build(columns, snapshot.Rows)).ConfigureAwait(true);

                await _package.JoinableTaskFactory.SwitchToMainThreadAsync();
                var open = await QueryWindowAccessor.TryOpenAsync(script, snapshot.EditorConnectionString, snapshot.Connection, allowAutoExecute: false).ConfigureAwait(true);
                if (!open.Success)
                {
                    SetStatus(StatusPrefix + "could not open a query window: " + open.Reason);
                    return;
                }

                bool typesKnown = described != null;
                OeDiagnostics.Info("'Script as INSERT' opened a script (" + snapshot.Rows.Count + " rows, " + columns.Length + " columns, types " + (typesKnown ? "described" : "unknown") + ").");
                SetStatus(StatusPrefix + snapshot.Rows.Count.ToString("N0", CultureInfo.CurrentCulture) + " row(s), "
                    + columns.Length.ToString(CultureInfo.CurrentCulture) + " column(s)."
                    + (typesKnown ? "" : " Column types could not be read from the query, so they are nvarchar(max)."));
            }
            catch (Exception ex)
            {
                OeDiagnostics.Error("'Script as INSERT' failed while building the script (" + ex.GetType().Name + ").");
                await _package.JoinableTaskFactory.SwitchToMainThreadAsync();
                SetStatus(StatusPrefix + "failed (" + ex.GetType().Name + ").");
            }
        }

        /// <summary>The grid's described columns (index by Ordinal), or null when the query
        /// that produced the grid can't be matched. Several matching statements must agree on
        /// a column's type, otherwise that column's type is left unknown.</summary>
        private static async System.Threading.Tasks.Task<IReadOnlyList<DescribedColumn>> DescribeAsync(Snapshot snapshot)
        {
            try
            {
                Func<string, string> buildForDatabase = db => GridConnectionInfo.TryBuild(snapshot.Connection, db, out var cs) ? cs : null;
                string firstName = snapshot.AllColumnNames.Length > 0 ? snapshot.AllColumnNames[0] : null;

                ShapeMatch shape = await ResultsGridGoToSourceResolver.DescribeAndMatchAsync(
                    snapshot.EditorConnectionString, snapshot.QueryText, snapshot.NumberOfDataColumns,
                    snapshot.AllColumnNames, 1, firstName, buildForDatabase, 15, CancellationToken.None).ConfigureAwait(true);

                if (!shape.IsMatch
                    && !string.IsNullOrWhiteSpace(snapshot.AlternateQueryText)
                    && !string.Equals(snapshot.AlternateQueryText, snapshot.QueryText, StringComparison.Ordinal))
                {
                    var alternate = await ResultsGridGoToSourceResolver.DescribeAndMatchAsync(
                        snapshot.EditorConnectionString, snapshot.AlternateQueryText, snapshot.NumberOfDataColumns,
                        snapshot.AllColumnNames, 1, firstName, buildForDatabase, 15, CancellationToken.None).ConfigureAwait(true);
                    if (alternate.IsMatch) shape = alternate;
                }

                if (!shape.IsMatch || shape.Matches.Count == 0) return null;

                var result = new List<DescribedColumn>();
                for (int ordinal = 1; ordinal <= snapshot.NumberOfDataColumns; ordinal++)
                {
                    string agreed = null;
                    bool conflict = false;
                    DescribedColumn first = null;
                    foreach (var match in shape.Matches)
                    {
                        var row = match.Rows.FirstOrDefault(r => r.Ordinal == ordinal);
                        string type = row?.FullTypeName ?? row?.SystemTypeName;
                        if (first == null) { first = row; agreed = type; }
                        else if (!string.Equals(agreed, type, StringComparison.OrdinalIgnoreCase)) conflict = true;
                    }
                    if (first != null && !conflict) result.Add(first);
                }
                return result;
            }
            catch (Exception ex)
            {
                // A describe failure only costs the types; the script still opens.
                OeDiagnostics.Info("'Script as INSERT': could not describe the query (" + ex.GetType().Name + "); using nvarchar(max).");
                return null;
            }
        }

        private void SetStatus(string message)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            try
            {
                var statusBar = ((IServiceProvider)_package).GetService(typeof(SVsStatusbar)) as IVsStatusbar;
                statusBar?.SetText(message);
            }
            catch (Exception ex)
            {
                OeDiagnostics.Error("'Script as INSERT': could not set the status bar text", ex);
            }
        }
    }
}
