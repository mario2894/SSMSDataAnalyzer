# Peek / Go to source for several values (IN list): analysis

Status: **built in 0.31.0** (decisions below). Requested 2026-12-08: "when I peek for multi row,
can you make peek or go to… with an IN statement?"

## 1. What the user wants

Today, Peek source and Go to source follow **one** cell's foreign key:

```sql
SELECT * FROM [dbo].[Customer] WHERE [CustomerID] = 42;
```

The request is to select **several rows** in a results grid, then right-click a linked column
and get every referenced record at once:

```sql
SELECT * FROM [dbo].[Customer] WHERE [CustomerID] IN (42, 57, 103);
```

In Peek, those records show side by side (Peek already displays several rows as columns, like a
pivot). In Go to source, they open in one query tab.

## 2. What exists today (and is reused)

| Piece | Where | What it already does |
|---|---|---|
| Column → FK resolution | `ResultsGridGoToSourceResolver.ResolveAsync` | Describe the query, match the grid shape, find the base column, check that it is a single-column declared FK. **Does not depend on the value**, so it runs once for all values. |
| Value → literal | `SqlLiteralFormatter.TryFormatDisplayText` | Turns one cell's display text into a safe literal. Declines NULL-vs-"NULL" ambiguity, float/real, binary, and MAX types. Reused per value. |
| SQL building | `ResultsGridGoToSourceResolver.TryBuildJump` | Builds `WHERE [col] = literal`. **The only place that changes shape.** |
| Selection reading | `AggregateSelectionCommand`, `PivotRowsCommand` | Walk `grid.SelectedCells` (`BlockOfCells`), bounded and synchronous. The same pattern reads one column of the selection. |
| Multi-cell awareness | `GridClickCapture.SelectionHasMultipleCells` | Already detects a multi-cell selection. Today it only adds "(value from row N)" to the status bar. |
| Multi-row display | `PeekRunner` | Already reads up to the pivot row limit (default 100, max 500) and shows "first N shown" when there are more. **Nothing to change.** |
| Back / deeper links | `PeekToolWindow` | Works for any record set; a multi-value peek is just another step in the trail. |
| Dynamic menu captions | `.vsct`: `TextChanges` on both commands | The menu item can say "Peek source for 12 values" without new commands. |

**Conclusion:** this is mostly "collect N values instead of one, and emit `IN` instead of `=`".
FK detection, static resolution (#temp, `SELECT *`), safety gates, connections and the Peek window
are untouched.

## 3. Proposed behaviour

### 3.1 Which values are taken

- **The column comes from the cell you right-clicked; the values come from every selected row.**
  This means you can select whole rows (the row header, or Shift+click), then right-click the
  `CustomerID` cell, and get every customer of those rows. You don't have to select precisely
  inside one column.
- Several blocks (Ctrl+click ranges) count; a row covered twice is read once.
- **Duplicates are removed** (exact text match). 40 orders from 3 customers give `IN` of 3 values.
- **NULL cells are skipped** and counted, not sent: `IN (NULL)` never matches anything anyway.
- A value the formatter would decline for a single cell (for example "NULL" text ambiguity) is
  skipped and counted. If **every** value is skipped, the command declines with the
  single-value reason.
- Selection of one cell, or one value after removing duplicates: **exactly today's behaviour**
  (`=`, same caption, same status text). Nothing changes for current users.

### 3.2 Limits

| Limit | Proposal | Why |
|---|---|---|
| Rows read from the selection | 100,000 | Reading one column on the UI thread; the same order of magnitude as Aggregate's 1,000,000-cell cap, but for one column. |
| Distinct values, **Go to source** | 1,000 | Long `IN` lists of literals compile slowly and become unreadable in a query tab. Above the cap, decline: "select at most 1,000 distinct values". |
| Distinct values, **Peek** | the pivot row limit (default 100, max 500) | Peek shows one record per column; more than that is unreadable and would be cut anyway. Above the cap, decline rather than silently showing a subset. |

The 2,100 limit does **not** apply: these are literals, not parameters. Literals are what Go to
source already emits, and the formatter is what makes them safe.

### 3.3 Generated SQL

```sql
SELECT * FROM [dbo].[Customer]
WHERE [CustomerID] IN (42, 57, 103)
ORDER BY [CustomerID];
```

- Values are wrapped about 10 per line in a query tab, so a long list stays readable.
- `ORDER BY` the key column gives a stable, predictable order. The alternative is to keep the
  grid's order, which needs `ORDER BY CASE …` or a `VALUES` join. That's more SQL for a small
  gain, so it's not proposed (see the open questions).
- Peek's caption and banner never list the values: `Peek: [dbo].[Customer] where [CustomerID] IN
  (3 values)`. That keeps them short, and it follows the existing rule that cell values never
  reach the ActivityLog.

### 3.4 Menu and status text

- Same two commands, same shortcuts (**Ctrl+Alt+Q, P** and **G**). The caption changes only when
  more than one value is selected: **"Peek source for 12 values"**, **"Go to source for 12
  values"**. In `BeforeQueryStatus` the count must be cheap: an upper bound from block sizes
  (rows), never reading cells. The exact distinct count is computed only when the command runs.
- Status bar after the run: `Resolved to [dbo].[Customer]: 3 values (37 duplicates, 2 NULL
  skipped).`

### 3.5 Pivot window (phase 2)

In a pivot, one pivot row is one source column across several records, and the pivot already has
cell selection (`SelectionUnit="Cell"`, `Extended`). The equivalent is to select several cells in
one pivot row, then right-click → **Peek source for N values** / **Go to source for N values**.
The 🔍 icon in a cell stays single-value. This reuses `PivotFkLinkMap`, which already holds the
resolved column, so no describe round trip is needed.

Inside the Peek window, the same applies: multi-select in one row, then peek deeper with `IN`.

## 4. Work breakdown

| # | Item | Where | Size |
|---|---|---|---|
| 1 | `SqlInListBuilder`: format N values, remove duplicates, skip NULLs and declined values, wrap lines, report counts. Pure, unit tested. | Core (no VS) | S |
| 2 | `TryBuildJump` overload for N literals: `=` for one value, `IN` + `ORDER BY` for more. | `ResultsGridGoToSourceResolver` | S |
| 3 | `GridClickCapture`: read the clicked column across all selected rows (bounded, removing duplicates), plus a cheap row upper bound for the caption. | Vsix | M |
| 4 | Results-grid Peek and Go to source: pass the value list, dynamic caption, caps, status text. | `ResultsGridPeekCommand`, `ResultsGridSourceCommand` | M |
| 5 | `PeekRunner`: `FilterDescription` as "IN (N values)". Display is unchanged. | Vsix | S |
| 6 | Pivot and Peek windows: multi-cell selection in one pivot row → `IN` (phase 2). | `PivotView`, `PivotViewModel`, `PivotFkLinks` | M |
| 7 | README (Feature 3), VERSION.md, tests | docs | S |

Phase 1 = items 1–5 and 7 (results grid). Phase 2 = item 6.

## 5. Risks

- **Surprise from a changed meaning.** Today a multi-cell selection silently uses the clicked
  cell. The new caption ("…for 12 values") makes the change visible before you click, and a
  single cell is unchanged.
- **UI-thread reading.** It's bounded by the 100,000-row cap and reads one column only. It runs
  only on execute, never in `BeforeQueryStatus`.
- **Case-insensitive collations.** `'abc'` and `'ABC'` stay two literals after removing
  duplicates by exact text. That's harmless: the server matches both to the same rows.
- **Selection API shape.** The same `SelectedCells`/`BlockOfCells` route Pivot and Aggregate
  already use in the field, so there's no new SSMS API.

## 6. Decisions (Mario, 2026-12-08)

1. No ORDER BY: performance over order.
2. Peek declines above the pivot row limit (default 100); Go to source above 1,000.
3. Whole-row selection: the clicked column from every selected row (a selection inside one
   column works the same way).
4. Pivot and Peek windows in the same release.
5. Menu captions stay as they are: no value count.

## 7. Original open questions

1. **Order of records:** by key (`ORDER BY [CustomerID]`, proposed) or in the order they appear in
   your grid?
2. **Caps:** 1,000 for Go to source and the pivot row limit (default 100) for Peek. Decline above
   them (proposed), or show the first N with a warning?
3. **Whole-row selection:** take the right-clicked column from every selected row (proposed), or
   require the selection to be inside that one column?
4. **Pivot / Peek windows** (phase 2): wanted in the same release, or results grid first?
