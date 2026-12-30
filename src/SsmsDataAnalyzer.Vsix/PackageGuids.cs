using System;

namespace SsmsDataAnalyzer.Vsix
{
    /// <summary>
    /// Single source of truth for every GUID this package declares. Referenced from the
    /// .vsct file (as the equivalent hex literals — keep in sync if either side changes)
    /// and from the C# attributes on <see cref="DataAnalyzerPackage"/>.
    /// </summary>
    internal static class PackageGuids
    {
        /// <summary>DataAnalyzerPackage's own GUID (ProvideAutoLoad / package registration).</summary>
        public const string PackageGuidString = "b7e4f6a2-8f2f-4a7a-9e1a-3c7f7b8a9d10";
        public static readonly Guid PackageGuid = new Guid(PackageGuidString);

        /// <summary>guidSsmsDataAnalyzerCommandSet in VSCommandTable.vsct.</summary>
        public const string CommandSetGuidString = "e2d9f1c4-5b6a-4c8e-9a1b-7d6e2f3a8c55";
        public static readonly Guid CommandSetGuid = new Guid(CommandSetGuidString);

        /// <summary>guidToolWindowPersistence — identifies ProfileToolWindow's persisted frame.</summary>
        public const string ToolWindowPersistenceGuidString = "f4a6c8d0-2e3b-4f5a-8c7d-1a9b3e5f7c22";
        public static readonly Guid ToolWindowPersistenceGuid = new Guid(ToolWindowPersistenceGuidString);

        /// <summary>v0.7.2: GridFindToolWindow's persistence GUID. Results-grid Find moved
        /// from a floating WPF Window to a real VS ToolWindowPane after the floating window
        /// proved unable to reliably own keyboard focus/routing inside the SSMS host — see
        /// GridFindToolWindow's doc comment.</summary>
        public const string GridFindToolWindowPersistenceGuidString = "a1b2c3d4-5e6f-4a7b-8c9d-0e1f2a3b4c5d";
        public static readonly Guid GridFindToolWindowPersistenceGuid = new Guid(GridFindToolWindowPersistenceGuidString);

        /// <summary>PivotToolWindow's persistence GUID — docs/pivot-plan.md section 10's
        /// "Allocated IDs" table (lead-assigned, do not change).</summary>
        public const string PivotToolWindowPersistenceGuidString = "1de89e5c-9c40-455e-9ad7-3441a767b7f9";
        public static readonly Guid PivotToolWindowPersistenceGuid = new Guid(PivotToolWindowPersistenceGuidString);

        /// <summary>"Peek source for this value" — PeekToolWindow's persistence GUID. A
        /// single, floating, transient instance (id 0), re-targeted per peek, the same shape
        /// as GridFindToolWindow.</summary>
        public const string PeekToolWindowPersistenceGuidString = "7c2e9a4f-3d5b-4e8a-9f1c-6b0d2e4f8a37";
        public static readonly Guid PeekToolWindowPersistenceGuid = new Guid(PeekToolWindowPersistenceGuidString);

        /// <summary>"Aggregate selection…" — AggregateSelectionToolWindow's persistence GUID.
        /// Same "single floating transient instance (id 0), re-targeted per invocation" shape
        /// as PeekToolWindow/GridFindToolWindow.</summary>
        public const string AggregateSelectionToolWindowPersistenceGuidString = "9d3b5f7a-1c4e-4a6d-8b2f-3e5a7c9d1b64";
        public static readonly Guid AggregateSelectionToolWindowPersistenceGuid = new Guid(AggregateSelectionToolWindowPersistenceGuidString);

        /// <summary>Ctrl+click "Script object" popup — ScriptObjectToolWindow's persistence GUID.
        /// Same single floating transient instance (id 0) shape as PeekToolWindow.</summary>
        public const string ScriptObjectToolWindowPersistenceGuidString = "4b8e2d61-7a3c-4f95-b1d8-2c6e9a0f5d73";
        public static readonly Guid ScriptObjectToolWindowPersistenceGuid = new Guid(ScriptObjectToolWindowPersistenceGuidString);

        /// <summary>SSMS's own "SQL Query Editor" editor factory (Extensions\Application\SQLEditors.pkgdef,
        /// [$RootKey$\Editors\{B5A506EB-...}]). Its GUID is the key-binding scope that keeps our F12
        /// binding to SQL query windows only (VSCommandTable.vsct KeyBindings).</summary>
        public const string SqlQueryEditorFactoryGuidString = "b5a506eb-11be-4782-9a18-21265c2ca0b4";

        /// <summary>docs/query-history-plan.md §8.7 (lead-assigned, do not change) --
        /// QueryHistoryToolWindow's persistence GUID.</summary>
        public const string QueryHistoryToolWindowPersistenceGuidString = "5f3a1c72-8d46-4b09-a2e7-6c81d4f9b3e5";
        public static readonly Guid QueryHistoryToolWindowPersistenceGuid = new Guid(QueryHistoryToolWindowPersistenceGuidString);

        /// <summary>docs/source-control-sync-plan.md §13.9 (lead-assigned, do not change) --
        /// SourceControlToolWindow's persistence GUID.</summary>
        public const string SourceControlToolWindowPersistenceGuidString = "c3e8a1f4-6b2d-4e97-8a53-0f1d9b7e2c46";
        public static readonly Guid SourceControlToolWindowPersistenceGuid = new Guid(SourceControlToolWindowPersistenceGuidString);
    }

    /// <summary>Numeric command/menu/group IDs used inside VSCommandTable.vsct.</summary>
    internal static class PackageIds
    {
        public const int AnalyzeDataMenuGroup = 0x1020;
        public const int AnalyzeDataToolbarGroup = 0x1021;
        public const int AnalyzeDataMenu = 0x1030;
        public const int AnalyzeDataCommandId = 0x0100;

        /// <summary>CONTRACT.md Amendment 16 — results-grid "Go to source for this value".
        /// Group is parented (in VSCommandTable.vsct only — never referenced from C#) to the
        /// external GUID_SQLEditorGroup:IDM_SQLWB_SQLRESGRID_CONTEXT = {33F13AC3-80BB-4ECB-85BC-225435603A5E}:0x0070.</summary>
        public const int ResultsGridMenuGroup = 0x1040;
        public const int GoToSourceForValueCommandId = 0x0200;

        /// <summary>"Peek source for this value" — shows the referenced record in a small,
        /// immediately-closable floating tool window instead of opening a new query tab.
        /// Second choice alongside GoToSourceForValueCommandId; same "offered only when a
        /// cell was captured" gating (see ResultsGridPeekCommand). Same results-grid menu
        /// group, right after Go to source.</summary>
        public const int PeekSourceForValueCommandId = 0x0203;

        /// <summary>User request: "Find... on right click in result grid of SSMS." Same
        /// results-grid menu group as GoToSourceForValueCommandId.</summary>
        public const int GridFindCommandId = 0x0201;

        /// <summary>docs/pivot-plan.md "Pivot selected rows..." — same results-grid menu
        /// group as GoToSourceForValueCommandId/GridFindCommandId, plus a Tools-menu
        /// CommandPlacement (VSCommandTable.vsct). Lead-allocated ID, plan section 10.</summary>
        public const int PivotRowsCommandId = 0x0202;

        /// <summary>"Aggregate selection…" — COUNT/DISTINCT/SUM/AVERAGE/MIN/MAX of the
        /// selected results-grid cells, shown in a small floating popup (like Redgate SQL
        /// Prompt's status-bar aggregates). Same results-grid menu group as
        /// PivotRowsCommandId, plus a Tools-menu CommandPlacement.</summary>
        public const int AggregateSelectionCommandId = 0x0204;

        /// <summary>"Script as INSERT" — selected results-grid rows as a #temptable script.</summary>
        public const int ScriptAsInsertCommandId = 0x0205;

        /// <summary>User request: "Paste as SQL IN (...)" in the query editor. This group is
        /// parented (in VSCommandTable.vsct only) to the STANDARD VS code-window context menu,
        /// guidSHLMainMenu:IDM_VS_CTXT_CODEWIN — SSMS's T-SQL editor is a VS code window, so
        /// unlike the results-grid commands this depends on no SSMS-build-specific API.</summary>
        public const int QueryEditorMenuGroup = 0x1050;
        public const int PasteAsSqlInCommandId = 0x0300;
        public const int PasteAsNumericSqlInCommandId = 0x0301;

        /// <summary>"Script object as ALTER" (F12 in SQL query windows) — same query-editor
        /// context-menu group as the paste commands, plus a Tools-menu CommandPlacement.</summary>
        public const int ScriptObjectAsAlterCommandId = 0x0302;

        /// <summary>"Analyze Data..." on the query editor's right-click menu: profiles the table
        /// under the caret on the query window's own connection, so the table does not have to be
        /// found in Object Explorer first. See QueryEditor\AnalyzeTableAtCaretCommand.cs.</summary>
        public const int AnalyzeTableAtCaretCommandId = 0x0303;

        /// <summary>docs/query-history-plan.md §8.7 (lead-assigned, do not change) --
        /// "Query History…" on the Tools menu, CanonicalName "SsmsDataAnalyzer.QueryHistory".</summary>
        public const int QueryHistoryCommandId = 0x0400;

        /// <summary>docs/query-history-plan.md §8.7 -- reserved for Phase 2's SSMS Data Analyzer
        /// toolbar button; not wired into VSCommandTable.vsct in Phase 1.</summary>
        public const int QueryHistoryToolbar = 0x1060;
        public const int QueryHistoryToolbarGroup = 0x1061;

        /// <summary>docs/source-control-sync-plan.md §13.9 (lead-assigned, do not change) --
        /// "Check source control…" on the Tools menu, CanonicalName "SsmsDataAnalyzer.CheckSourceControl".</summary>
        public const int CheckSourceControlCommandId = 0x0500;
    }
}
