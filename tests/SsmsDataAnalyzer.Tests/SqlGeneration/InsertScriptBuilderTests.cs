using System.Collections.Generic;
using System.Linq;
using SsmsDataAnalyzer.Core.Scripting;
using Xunit;

namespace SsmsDataAnalyzer.Tests.SqlGeneration
{
    public class InsertScriptBuilderTests
    {
        private static IReadOnlyList<IReadOnlyList<string>> Rows(params string[][] rows) => rows;

        [Fact]
        public void Build_HasCreateInsertAndDrop()
        {
            var columns = new[] { new InsertScriptColumn("Id", "int"), new InsertScriptColumn("Name", "nvarchar(50)") };

            string script = InsertScriptBuilder.Build(columns, Rows(new[] { "1", "Ana" }, new[] { "2", "O'Brien" }));

            Assert.Equal(
                "CREATE TABLE #temptable (\r\n" +
                "    [Id] int,\r\n" +
                "    [Name] nvarchar(50)\r\n" +
                ");\r\n\r\n" +
                "INSERT INTO #temptable ([Id], [Name])\r\n" +
                "VALUES\r\n" +
                "    (1, N'Ana'),\r\n" +
                "    (2, N'O''Brien');\r\n\r\n" +
                "DROP TABLE #temptable;\r\n",
                script);
        }

        [Fact]
        public void Build_SplitsEveryThousandRows()
        {
            var columns = new[] { new InsertScriptColumn("Id", "int") };
            var rows = Enumerable.Range(1, 2500).Select(i => (IReadOnlyList<string>)new[] { i.ToString() }).ToList();

            string script = InsertScriptBuilder.Build(columns, rows);

            Assert.Equal(3, CountOf(script, "INSERT INTO #temptable"));
            Assert.Contains("    (1000);\r\n", script);
            Assert.Contains("    (1001),\r\n", script);
        }

        [Fact]
        public void Build_RenamesBlankAndDuplicateColumns()
        {
            var columns = new[]
            {
                new InsertScriptColumn("(No column name)", "int"),
                new InsertScriptColumn("Name", "int"),
                new InsertScriptColumn("name", "int"),
                new InsertScriptColumn("", "int"),
            };

            string script = InsertScriptBuilder.Build(columns, Rows(new[] { "1", "2", "3", "4" }));

            Assert.Contains("([Column1], [Name], [name_2], [Column4])", script);
        }

        [Fact]
        public void Build_UnknownType_IsNvarcharMax_WithComment()
        {
            string script = InsertScriptBuilder.Build(new[] { new InsertScriptColumn("X", null) }, Rows(new[] { "5" }));

            Assert.StartsWith("-- Some column types could not be read", script);
            Assert.Contains("[X] nvarchar(max)", script);
            Assert.Contains("(N'5')", script);
        }

        [Fact]
        public void Build_RowversionBecomesBinary8()
        {
            string script = InsertScriptBuilder.Build(new[] { new InsertScriptColumn("rv", "timestamp") }, Rows(new[] { "0x00000000000007D1" }));

            Assert.Contains("[rv] binary(8)", script);
            Assert.Contains("(0x00000000000007D1)", script);
        }

        [Fact]
        public void Build_DecimalWithoutPrecision_IsSizedFromData()
        {
            string script = InsertScriptBuilder.Build(new[] { new InsertScriptColumn("Amount", "decimal") }, Rows(new[] { "12345.678" }, new[] { "-1.5" }, new[] { "NULL" }));

            Assert.Contains("[Amount] decimal(8,3)", script);
        }

        [Fact]
        public void Build_StringWithoutLength_IsMax()
        {
            Assert.Contains("[S] varchar(max)", InsertScriptBuilder.Build(new[] { new InsertScriptColumn("S", "varchar") }, Rows(new[] { "a" })));
        }

        [Fact]
        public void Build_XmlSchemaCollectionIsDropped()
        {
            Assert.Contains("[X] xml\r\n", InsertScriptBuilder.Build(new[] { new InsertScriptColumn("X", "xml(CONTENT dbo.Schema)") }, Rows(new[] { "<a/>" })));
        }

        [Theory]
        [InlineData("NULL", "int", "NULL")]
        [InlineData("NULL", "nvarchar(10)", "NULL")]
        [InlineData("42", "int", "42")]
        [InlineData("-12.50", "decimal(10,2)", "-12.50")]
        [InlineData("1.5E-05", "float", "1.5E-05")]
        [InlineData("12.3400", "money", "12.3400")]
        [InlineData("abc", "int", "'abc'")]
        [InlineData("1", "bit", "1")]
        [InlineData("False", "bit", "0")]
        [InlineData("text", "varchar(10)", "'text'")]
        [InlineData("čćž", "nvarchar(10)", "N'čćž'")]
        [InlineData("it's", "nchar(5)", "N'it''s'")]
        [InlineData("<a>1</a>", "xml", "N'<a>1</a>'")]
        [InlineData("x", null, "N'x'")]
        [InlineData("0x0A0B", "varbinary(10)", "0x0A0B")]
        [InlineData("0x0A0B'", "varbinary(10)", "'0x0A0B'''")]
        [InlineData("0xE6100000", "geography", "CAST(0xE6100000 AS geography)")]
        [InlineData("2024-05-01 13:45:10.123", "datetime", "'2024-05-01T13:45:10.123'")]
        [InlineData("2024-05-01 13:45", "smalldatetime", "'2024-05-01T13:45:00'")]
        [InlineData("2024-05-01", "datetime", "'20240501'")]
        [InlineData("2024-05-01 13:45:10.1234567", "datetime2(7)", "'2024-05-01 13:45:10.1234567'")]
        [InlineData("2024-05-01", "date", "'2024-05-01'")]
        [InlineData("2024-05-01 13:45:10.0000000 +02:00", "datetimeoffset(7)", "'2024-05-01 13:45:10.0000000 +02:00'")]
        [InlineData("6F9619FF-8B86-D011-B42D-00C04FC964FF", "uniqueidentifier", "'6F9619FF-8B86-D011-B42D-00C04FC964FF'")]
        public void Literal(string text, string type, string expected)
        {
            Assert.Equal(expected, InsertLiteral.Format(text, type));
        }

        private static int CountOf(string text, string part)
        {
            int count = 0, at = 0;
            while ((at = text.IndexOf(part, at, System.StringComparison.Ordinal)) >= 0) { count++; at += part.Length; }
            return count;
        }
    }
}
