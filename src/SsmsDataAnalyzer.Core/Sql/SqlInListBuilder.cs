using System;
using System.Collections.Generic;
using System.Text;

namespace SsmsDataAnalyzer.Core.Sql
{
    /// <summary>Turns one cell's display text into a SQL literal, or explains why it can't be.
    /// In the extension this is SqlLiteralFormatter.TryFormatDisplayText bound to the column's
    /// described type; it is a delegate so this class stays pure and unit-testable.</summary>
    public delegate bool SqlLiteralFormat(string displayText, out string literal, out string declineReason);

    /// <summary>What <see cref="SqlInListBuilder.Collect"/> made of a set of selected values.</summary>
    public sealed class SqlInListValues
    {
        /// <summary>Distinct literals, in the order first seen. Empty when nothing usable.</summary>
        public IReadOnlyList<string> Literals { get; internal set; } = new string[0];

        /// <summary>Cells that showed NULL. Never sent: <c>IN (NULL)</c> matches nothing.</summary>
        public int NullCount { get; internal set; }

        /// <summary>Cells the formatter declined (unreadable for this type).</summary>
        public int DeclinedCount { get; internal set; }

        /// <summary>The formatter's reason for the first declined cell, or null. Can quote the
        /// display text: status bar only, never logged.</summary>
        public string FirstDeclineReason { get; internal set; }

        /// <summary>More distinct values than the limit. <see cref="Literals"/> then holds only
        /// the first limit + 1, and must not be used.</summary>
        public bool TooMany { get; internal set; }
    }

    /// <summary>
    /// "Peek source" / "Go to source" for several selected values at once
    /// (docs/multi-value-source-analysis.md): collect the values once, then filter with
    /// <c>= literal</c> for one value or <c>IN (...)</c> for several.
    ///
    /// Every value goes through the same literal formatter a single cell already does, so a
    /// longer list never weakens the safety rules: nothing is concatenated that the formatter
    /// did not produce. No ORDER BY is added (user's call: performance over order).
    /// </summary>
    public static class SqlInListBuilder
    {
        /// <summary>How many values go on one line of the generated IN list, so a long list in a
        /// query tab stays readable.</summary>
        public const int ValuesPerLine = 10;

        /// <summary>Formats, de-duplicates (by literal, ordinal) and counts the values. A cell
        /// whose display text is exactly NULL is counted as NULL and skipped; any other value
        /// the formatter declines is counted and skipped. Stops reading as soon as more than
        /// <paramref name="maxDistinct"/> distinct values have been seen.</summary>
        public static SqlInListValues Collect(IEnumerable<string> displayTexts, SqlLiteralFormat format, int maxDistinct)
        {
            if (displayTexts == null) throw new ArgumentNullException(nameof(displayTexts));
            if (format == null) throw new ArgumentNullException(nameof(format));
            if (maxDistinct < 1) throw new ArgumentOutOfRangeException(nameof(maxDistinct));

            var result = new SqlInListValues();
            var literals = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);

            foreach (string text in displayTexts)
            {
                if (text == null || string.Equals(text, "NULL", StringComparison.Ordinal))
                {
                    result.NullCount++;
                    continue;
                }

                if (!format(text, out string literal, out string declineReason) || string.IsNullOrEmpty(literal))
                {
                    result.DeclinedCount++;
                    if (result.FirstDeclineReason == null) result.FirstDeclineReason = declineReason;
                    continue;
                }

                if (!seen.Add(literal)) continue;
                literals.Add(literal);
                if (literals.Count > maxDistinct)
                {
                    result.TooMany = true;
                    break;
                }
            }

            result.Literals = literals;
            return result;
        }

        /// <summary>The predicate after the column: <c>= 42</c> for one literal, otherwise
        /// <c>IN (42, 57, 103)</c>, wrapped every <see cref="ValuesPerLine"/> values.</summary>
        public static string BuildPredicate(IReadOnlyList<string> literals)
        {
            if (literals == null) throw new ArgumentNullException(nameof(literals));
            if (literals.Count == 0) throw new ArgumentException("At least one literal is required.", nameof(literals));
            if (literals.Count == 1) return "= " + literals[0];

            var sb = new StringBuilder("IN (");
            bool wrap = literals.Count > ValuesPerLine;
            for (int i = 0; i < literals.Count; i++)
            {
                if (i > 0)
                {
                    sb.Append(',');
                    sb.Append(wrap && i % ValuesPerLine == 0 ? "\r\n    " : " ");
                }
                else if (wrap)
                {
                    sb.Append("\r\n    ");
                }
                sb.Append(literals[i]);
            }
            if (wrap) sb.Append("\r\n");
            sb.Append(')');
            return sb.ToString();
        }

        /// <summary>A one-line summary of what was skipped, for the status bar: empty when
        /// nothing was, otherwise e.g. " (2 NULL and 1 unreadable value skipped)". Counts only,
        /// never values.</summary>
        public static string DescribeSkipped(SqlInListValues values)
        {
            if (values == null) return string.Empty;
            var parts = new List<string>();
            if (values.NullCount > 0) parts.Add(values.NullCount + " NULL");
            if (values.DeclinedCount > 0) parts.Add(values.DeclinedCount + (values.DeclinedCount == 1 ? " unreadable value" : " unreadable values"));
            return parts.Count == 0 ? string.Empty : " (" + string.Join(" and ", parts) + " skipped)";
        }
    }
}
