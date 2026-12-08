using System.Linq;
using SsmsDataAnalyzer.Core.Sql;
using Xunit;

namespace SsmsDataAnalyzer.Tests.SqlGeneration
{
    public class SqlInListBuilderTests
    {
        /// <summary>Integers only, like an int FK column; anything else declines.</summary>
        private static bool IntFormat(string text, out string literal, out string reason)
        {
            if (int.TryParse(text, out int n)) { literal = n.ToString(System.Globalization.CultureInfo.InvariantCulture); reason = null; return true; }
            literal = null;
            reason = "is not a number";
            return false;
        }

        [Fact]
        public void Collect_RemovesDuplicates_KeepsFirstSeenOrder()
        {
            var result = SqlInListBuilder.Collect(new[] { "57", "42", "57", "103", "42" }, IntFormat, 100);

            Assert.Equal(new[] { "57", "42", "103" }, result.Literals);
            Assert.False(result.TooMany);
        }

        [Fact]
        public void Collect_DeduplicatesByLiteral_NotDisplayText()
        {
            // "042" and "42" format to the same literal: one value.
            var result = SqlInListBuilder.Collect(new[] { "42", "042" }, IntFormat, 100);
            Assert.Single(result.Literals);
        }

        [Fact]
        public void Collect_SkipsAndCountsNullAndDeclined()
        {
            var result = SqlInListBuilder.Collect(new[] { "NULL", "1", null, "x", "y", "2" }, IntFormat, 100);

            Assert.Equal(new[] { "1", "2" }, result.Literals);
            Assert.Equal(2, result.NullCount);
            Assert.Equal(2, result.DeclinedCount);
            Assert.Equal("is not a number", result.FirstDeclineReason);
        }

        [Fact]
        public void Collect_NullNeverReachesTheFormatter()
        {
            bool called = false;
            SqlLiteralFormat spy = (string t, out string l, out string r) => { called = true; l = "1"; r = null; return true; };

            SqlInListBuilder.Collect(new[] { "NULL" }, spy, 10);

            Assert.False(called);
        }

        [Fact]
        public void Collect_AboveTheLimit_IsTooMany_AndStopsReading()
        {
            int reads = 0;
            var values = Enumerable.Range(1, 1000).Select(i => { reads++; return i.ToString(); });

            var result = SqlInListBuilder.Collect(values, IntFormat, 100);

            Assert.True(result.TooMany);
            Assert.Equal(101, reads);
        }

        [Fact]
        public void Collect_ExactlyAtTheLimit_IsAllowed()
        {
            var result = SqlInListBuilder.Collect(Enumerable.Range(1, 100).Select(i => i.ToString()), IntFormat, 100);

            Assert.False(result.TooMany);
            Assert.Equal(100, result.Literals.Count);
        }

        [Fact]
        public void Collect_DuplicatesDoNotCountTowardsTheLimit()
        {
            var result = SqlInListBuilder.Collect(Enumerable.Repeat("7", 5000), IntFormat, 1);

            Assert.False(result.TooMany);
            Assert.Single(result.Literals);
        }

        [Fact]
        public void BuildPredicate_OneValue_IsEquals()
        {
            Assert.Equal("= 42", SqlInListBuilder.BuildPredicate(new[] { "42" }));
        }

        [Fact]
        public void BuildPredicate_SeveralValues_IsInOnOneLine()
        {
            Assert.Equal("IN (42, 57, N'a''b')", SqlInListBuilder.BuildPredicate(new[] { "42", "57", "N'a''b'" }));
        }

        [Fact]
        public void BuildPredicate_LongList_WrapsEveryTenValues()
        {
            var literals = Enumerable.Range(1, 12).Select(i => i.ToString()).ToArray();

            string predicate = SqlInListBuilder.BuildPredicate(literals);

            Assert.Equal("IN (\r\n    1, 2, 3, 4, 5, 6, 7, 8, 9, 10,\r\n    11, 12\r\n)", predicate);
        }

        [Fact]
        public void BuildPredicate_NoValues_Throws()
        {
            Assert.Throws<System.ArgumentException>(() => SqlInListBuilder.BuildPredicate(new string[0]));
        }

        [Fact]
        public void DescribeSkipped_CountsOnly()
        {
            var result = SqlInListBuilder.Collect(new[] { "NULL", "NULL", "x", "1" }, IntFormat, 10);

            Assert.Equal(" (2 NULL and 1 unreadable value skipped)", SqlInListBuilder.DescribeSkipped(result));
            Assert.Equal(string.Empty, SqlInListBuilder.DescribeSkipped(SqlInListBuilder.Collect(new[] { "1" }, IntFormat, 10)));
        }
    }
}
