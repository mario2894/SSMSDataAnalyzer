using System;
using System.Collections.Generic;
using Microsoft.Data.SqlClient;
using SsmsDataAnalyzer.Core.Scripting;
using Xunit;

namespace SsmsDataAnalyzer.Tests.Integration
{
    /// <summary>
    /// "Script as INSERT": a fake that only compares strings would hide a literal SQL Server
    /// rejects, so the generated script is run for real. It touches nothing but its own
    /// #temptable in tempdb (dropped by the script itself); no user database is involved.
    /// The display texts are what the SSMS grid shows for each type.
    /// </summary>
    public class InsertScriptRunsTests
    {
        private const string TempDb = "Server=.;Database=tempdb;Integrated Security=true;TrustServerCertificate=true";

        [Fact]
        public void GeneratedScript_RunsAndRoundTripsEveryCommonType()
        {
            var columns = new[]
            {
                new InsertScriptColumn("Id", "int"),
                new InsertScriptColumn("Name", "nvarchar(50)"),
                new InsertScriptColumn("Code", "varchar(10)"),
                new InsertScriptColumn("Amount", "decimal(18,2)"),
                new InsertScriptColumn("Price", "money"),
                new InsertScriptColumn("Ratio", "float"),
                new InsertScriptColumn("Active", "bit"),
                new InsertScriptColumn("Created", "datetime"),
                new InsertScriptColumn("Moment", "datetime2(7)"),
                new InsertScriptColumn("Day", "date"),
                new InsertScriptColumn("At", "time(7)"),
                new InsertScriptColumn("Offset", "datetimeoffset(7)"),
                new InsertScriptColumn("Guid", "uniqueidentifier"),
                new InsertScriptColumn("Bytes", "varbinary(10)"),
                new InsertScriptColumn("Version", "timestamp"),
                new InsertScriptColumn("Doc", "xml"),
                new InsertScriptColumn("(No column name)", null),
            };
            var rows = new List<IReadOnlyList<string>>
            {
                new[] { "1", "Čučković O'Brien", "AB'C", "-12345.67", "12.3400", "1.5E-05", "1",
                        "2024-05-01 13:45:10.123", "2024-05-01 13:45:10.1234567", "2024-05-01", "13:45:10.1234567",
                        "2024-05-01 13:45:10.0000000 +02:00", "6F9619FF-8B86-D011-B42D-00C04FC964FF", "0x0A0B",
                        "0x00000000000007D1", "<a>1</a>", "x" },
                new[] { "2", "NULL", "NULL", "NULL", "NULL", "NULL", "NULL", "NULL", "NULL", "NULL", "NULL",
                        "NULL", "NULL", "NULL", "NULL", "NULL", "NULL" },
            };

            string script = InsertScriptBuilder.Build(columns, rows);

            // Read the rows back before the script's own DROP.
            script = script.Replace("DROP TABLE #temptable;",
                "SELECT [Name], [Code], [Amount], [Created], [Moment], [Day], [Bytes], [Active], [Offset] FROM #temptable ORDER BY [Id];\r\nDROP TABLE #temptable;");

            using (var connection = new SqlConnection(TempDb))
            {
                connection.Open();
                // A DATEFORMAT that would swap month and day of an ambiguous datetime literal.
                using (var set = new SqlCommand("SET DATEFORMAT dmy; SET LANGUAGE British;", connection)) set.ExecuteNonQuery();

                using (var command = new SqlCommand(script, connection))
                using (var reader = command.ExecuteReader())
                {
                    Assert.True(reader.Read());
                    Assert.Equal("Čučković O'Brien", reader.GetString(0));
                    Assert.Equal("AB'C", reader.GetString(1));
                    Assert.Equal(-12345.67m, reader.GetDecimal(2));
                    Assert.Equal(new DateTime(2024, 5, 1, 13, 45, 10, 123), reader.GetDateTime(3));
                    Assert.Equal(new DateTime(2024, 5, 1, 13, 45, 10).AddTicks(1234567), reader.GetDateTime(4));
                    Assert.Equal(new DateTime(2024, 5, 1), reader.GetDateTime(5));
                    Assert.Equal(new byte[] { 0x0A, 0x0B }, (byte[])reader.GetValue(6));
                    Assert.True(reader.GetBoolean(7));
                    Assert.Equal(TimeSpan.FromHours(2), reader.GetDateTimeOffset(8).Offset);

                    Assert.True(reader.Read());
                    for (int i = 0; i < reader.FieldCount; i++) Assert.True(reader.IsDBNull(i));
                    Assert.False(reader.Read());
                }
            }
        }

        [Fact]
        public void GeneratedScript_WithMoreThanAThousandRows_Runs()
        {
            var columns = new[] { new InsertScriptColumn("Id", "int") };
            var rows = new List<IReadOnlyList<string>>();
            for (int i = 1; i <= 2345; i++) rows.Add(new[] { i.ToString() });

            string script = InsertScriptBuilder.Build(columns, rows)
                .Replace("DROP TABLE #temptable;", "SELECT COUNT(*) FROM #temptable;\r\nDROP TABLE #temptable;");

            using (var connection = new SqlConnection(TempDb))
            using (var command = new SqlCommand(script, connection))
            {
                connection.Open();
                Assert.Equal(2345, (int)command.ExecuteScalar());
            }
        }
    }
}
