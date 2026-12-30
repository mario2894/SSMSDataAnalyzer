using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using SsmsDataAnalyzer.Core.Sql;

namespace SsmsDataAnalyzer.Core.Scripting
{
    /// <summary>One column of a "Script as INSERT" script.</summary>
    public sealed class InsertScriptColumn
    {
        public InsertScriptColumn(string name, string sqlType)
        {
            Name = name;
            SqlType = sqlType;
        }

        /// <summary>The grid's column header. Blank, "(No column name)" and duplicates are
        /// renamed by <see cref="InsertScriptBuilder"/>.</summary>
        public string Name { get; }

        /// <summary>Full SQL Server type as described ("nvarchar(50)", "decimal(18,2)"), or
        /// null when it could not be read (the column becomes nvarchar(max)).</summary>
        public string SqlType { get; }
    }

    /// <summary>
    /// "Script as INSERT" (results grid): turns selected rows into
    /// <c>CREATE TABLE #temptable</c> + <c>INSERT INTO #temptable ... VALUES</c> +
    /// <c>DROP TABLE #temptable</c>, so the script runs as-is and changes no real table.
    ///
    /// Works from the grid's DISPLAY TEXT (the portable grid API has no typed values), turned
    /// into literals by <see cref="InsertLiteral"/> according to each column's described type.
    /// Pure: no I/O, no VS types.
    /// </summary>
    public static class InsertScriptBuilder
    {
        /// <summary>SQL Server allows at most 1,000 row constructors in one VALUES list
        /// (error 10738), so longer selections get one INSERT per 1,000 rows.</summary>
        public const int MaxRowsPerInsert = 1000;

        public const string DefaultTableName = "#temptable";

        public static string Build(IReadOnlyList<InsertScriptColumn> columns, IReadOnlyList<IReadOnlyList<string>> rows, string tableName = DefaultTableName)
        {
            if (columns == null) throw new ArgumentNullException(nameof(columns));
            if (rows == null) throw new ArgumentNullException(nameof(rows));
            if (columns.Count == 0) throw new ArgumentException("At least one column is required.", nameof(columns));

            string[] names = UniqueNames(columns);
            string[] createTypes = new string[columns.Count];
            bool anyUnknown = false;
            for (int i = 0; i < columns.Count; i++)
            {
                createTypes[i] = CreateTableType(columns[i].SqlType, rows, i);
                if (string.IsNullOrWhiteSpace(columns[i].SqlType)) anyUnknown = true;
            }

            var sb = new StringBuilder();
            if (anyUnknown)
            {
                sb.Append("-- Some column types could not be read from the query, so those columns are nvarchar(max).\r\n");
            }

            sb.Append("CREATE TABLE ").Append(tableName).Append(" (\r\n");
            for (int i = 0; i < columns.Count; i++)
            {
                sb.Append("    ").Append(SqlIdentifier.Bracket(names[i])).Append(' ').Append(createTypes[i]);
                sb.Append(i < columns.Count - 1 ? ",\r\n" : "\r\n");
            }
            sb.Append(");\r\n\r\n");

            string columnList = string.Join(", ", Array.ConvertAll(names, SqlIdentifier.Bracket));
            for (int start = 0; start < rows.Count; start += MaxRowsPerInsert)
            {
                int end = Math.Min(rows.Count, start + MaxRowsPerInsert);
                sb.Append("INSERT INTO ").Append(tableName).Append(" (").Append(columnList).Append(")\r\nVALUES\r\n");
                for (int r = start; r < end; r++)
                {
                    var row = rows[r];
                    sb.Append("    (");
                    for (int c = 0; c < columns.Count; c++)
                    {
                        if (c > 0) sb.Append(", ");
                        string text = row != null && c < row.Count ? row[c] : null;
                        sb.Append(InsertLiteral.Format(text, columns[c].SqlType));
                    }
                    sb.Append(r < end - 1 ? "),\r\n" : ");\r\n");
                }
                sb.Append("\r\n");
            }

            sb.Append("DROP TABLE ").Append(tableName).Append(";\r\n");
            return sb.ToString();
        }

        /// <summary>Blank and "(No column name)" headers become Column1, Column2... (by
        /// position); repeated names get _2, _3 so CREATE TABLE never fails on a duplicate.</summary>
        internal static string[] UniqueNames(IReadOnlyList<InsertScriptColumn> columns)
        {
            var result = new string[columns.Count];
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < columns.Count; i++)
            {
                string name = columns[i].Name;
                if (string.IsNullOrWhiteSpace(name) || string.Equals(name, "(No column name)", StringComparison.OrdinalIgnoreCase))
                    name = "Column" + (i + 1).ToString(CultureInfo.InvariantCulture);

                string candidate = name;
                for (int n = 2; !used.Add(candidate); n++)
                    candidate = name + "_" + n.ToString(CultureInfo.InvariantCulture);
                result[i] = candidate;
            }
            return result;
        }

        /// <summary>The type written in CREATE TABLE. Mostly the described type unchanged;
        /// timestamp/rowversion become binary(8) (they can't take explicit values), and an
        /// unknown type is nvarchar(max). A decimal/numeric without precision (the static
        /// fallback only knows the bare name) is sized from the data so no digit is lost.</summary>
        internal static string CreateTableType(string sqlType, IReadOnlyList<IReadOnlyList<string>> rows, int column)
        {
            if (string.IsNullOrWhiteSpace(sqlType)) return "nvarchar(max)";
            string type = sqlType.Trim();
            string bare = InsertLiteral.BareType(type);

            switch (bare)
            {
                case "timestamp":
                case "rowversion":
                    return "binary(8)";
                case "xml":
                    return "xml"; // drop any XML schema collection: it may not exist where the script runs
                case "decimal":
                case "numeric":
                    return type.IndexOf('(') >= 0 ? type : InferDecimalType(rows, column);
                case "varchar":
                case "nvarchar":
                case "char":
                case "nchar":
                case "varbinary":
                case "binary":
                    return type.IndexOf('(') >= 0 ? type : bare + "(max)";
                default:
                    return type;
            }
        }

        private static string InferDecimalType(IReadOnlyList<IReadOnlyList<string>> rows, int column)
        {
            int intDigits = 1, scale = 0;
            foreach (var row in rows)
            {
                if (row == null || column >= row.Count) continue;
                string text = row[column];
                if (text == null || !InsertLiteral.IsPlainNumber(text)) continue;
                string digits = text.TrimStart('+', '-');
                int dot = digits.IndexOf('.');
                int whole = dot < 0 ? digits.Length : dot;
                int frac = dot < 0 ? 0 : digits.Length - dot - 1;
                intDigits = Math.Max(intDigits, whole);
                scale = Math.Max(scale, frac);
            }
            int precision = Math.Min(38, intDigits + scale);
            scale = Math.Min(scale, precision);
            return "decimal(" + precision.ToString(CultureInfo.InvariantCulture) + "," + scale.ToString(CultureInfo.InvariantCulture) + ")";
        }
    }

    /// <summary>
    /// Display text → T-SQL literal for <see cref="InsertScriptBuilder"/>. Unlike Go to
    /// source's formatter this never declines: a value it can't prove is a number, a hex
    /// string or a date is written as a quoted string, which SQL Server either converts or
    /// rejects with a visible error when the script runs. It never produces anything that is
    /// not a literal: every quoted value has its quotes doubled.
    /// </summary>
    public static class InsertLiteral
    {
        private static readonly Regex Number = new Regex(@"^[+-]?(\d+(\.\d*)?|\.\d+)([eE][+-]?\d+)?$", RegexOptions.CultureInvariant);
        private static readonly Regex PlainNumber = new Regex(@"^[+-]?\d+(\.\d+)?$", RegexOptions.CultureInvariant);
        private static readonly Regex Hex = new Regex(@"^0x[0-9A-Fa-f]*$", RegexOptions.CultureInvariant);
        private static readonly Regex IsoDateTime = new Regex(@"^(\d{4})-(\d{2})-(\d{2})( (\d{2}:\d{2}(:\d{2}(\.\d+)?)?))?$", RegexOptions.CultureInvariant);

        /// <summary>"nvarchar(50)" → "nvarchar", lower case.</summary>
        public static string BareType(string sqlType)
        {
            if (string.IsNullOrWhiteSpace(sqlType)) return string.Empty;
            string t = sqlType.Trim();
            int paren = t.IndexOf('(');
            if (paren >= 0) t = t.Substring(0, paren);
            return t.Trim().ToLowerInvariant();
        }

        internal static bool IsPlainNumber(string text) => PlainNumber.IsMatch(text);

        /// <summary>SSMS shows a NULL cell as exactly "NULL"; that is written as NULL. (A text
        /// value that really is the word NULL looks the same in the grid and is written as
        /// NULL too: the display text alone can't tell them apart.)</summary>
        public static string Format(string displayText, string sqlType)
        {
            if (displayText == null || string.Equals(displayText, "NULL", StringComparison.Ordinal))
                return "NULL";

            string bare = BareType(sqlType);
            switch (bare)
            {
                case "bit":
                    if (displayText == "1" || string.Equals(displayText, "True", StringComparison.OrdinalIgnoreCase)) return "1";
                    if (displayText == "0" || string.Equals(displayText, "False", StringComparison.OrdinalIgnoreCase)) return "0";
                    return Quote(displayText, unicode: false);

                case "tinyint":
                case "smallint":
                case "int":
                case "bigint":
                case "decimal":
                case "numeric":
                case "money":
                case "smallmoney":
                case "float":
                case "real":
                    return Number.IsMatch(displayText) ? displayText : Quote(displayText, unicode: false);

                case "binary":
                case "varbinary":
                case "image":
                case "timestamp":
                case "rowversion":
                    return Hex.IsMatch(displayText) ? displayText : Quote(displayText, unicode: false);

                case "geography":
                case "geometry":
                case "hierarchyid":
                    // CLR types: the grid shows their binary form; convert explicitly.
                    return Hex.IsMatch(displayText)
                        ? "CAST(" + displayText + " AS " + bare + ")"
                        : Quote(displayText, unicode: true);

                case "datetime":
                case "smalldatetime":
                    return Quote(UnambiguousDateTime(displayText), unicode: false);

                case "date":
                case "datetime2":
                case "datetimeoffset":
                case "time":
                case "uniqueidentifier":
                    return Quote(displayText, unicode: false);

                case "char":
                case "varchar":
                case "text":
                    return Quote(displayText, unicode: false);

                default:
                    // nchar, nvarchar, ntext, sysname, xml, sql_variant, unknown: Unicode-safe.
                    return Quote(displayText, unicode: true);
            }
        }

        /// <summary>datetime/smalldatetime read 'yyyy-mm-dd hh:mm:ss' by the session's
        /// DATEFORMAT (it can swap month and day). The ISO forms 'yyyy-mm-ddThh:mm:ss' and
        /// 'yyyymmdd' are read the same way under every setting.</summary>
        private static string UnambiguousDateTime(string text)
        {
            var m = IsoDateTime.Match(text);
            if (!m.Success) return text;
            if (!m.Groups[4].Success) return m.Groups[1].Value + m.Groups[2].Value + m.Groups[3].Value;
            string time = m.Groups[5].Value + (m.Groups[6].Success ? "" : ":00"); // ISO needs seconds
            return m.Groups[1].Value + "-" + m.Groups[2].Value + "-" + m.Groups[3].Value + "T" + time;
        }

        private static string Quote(string text, bool unicode) =>
            (unicode ? "N'" : "'") + text.Replace("'", "''") + "'";
    }
}
