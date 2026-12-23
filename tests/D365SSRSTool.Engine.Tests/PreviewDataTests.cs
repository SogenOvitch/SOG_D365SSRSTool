using System.Collections.Generic;
using System.Data;
using System.Linq;
using D365SSRSTool.Engine.Preview;
using Xunit;

namespace D365SSRSTool.Engine.Tests
{
    /// <summary>The tables the preview binds: random rows, enum datasets.</summary>
    public sealed class PreviewDataTests
    {
        private static readonly Dictionary<string, IReadOnlyList<EnumRow>> Enums = new Dictionary<string, IReadOnlyList<EnumRow>>
        {
            ["NoYes"] = new[] { new EnumRow("No", 0, "No"), new EnumRow("Yes", 1, "Yes") },
            ["PrePrintLevel"] = new[] { new EnumRow("Original", 0, "Original"), new EnumRow("Copy", 1, "Copy"), new EnumRow("PrePrinted", 2, "Pre-printed") },
        };

        private static PreviewDataSet DataSet(string name, params (string Field, string DataField, string Type)[] columns)
        {
            var set = new PreviewDataSet { Name = name };
            foreach (var c in columns) set.Columns.Add(new PreviewColumn(c.Field, c.DataField, c.Type));
            return set;
        }

        [Fact]
        public void Enum_fields_take_real_values_a_two_value_enum_from_its_second()
        {
            // Designs test NoYes fields for Yes to show a part; PrePrintLevel's first value, Original, shows the header.
            PreviewDataSet set = DataSet("HeaderDS",
                ("ShowTotals", "Header.1.ShowTotals:NAME(NoYes)", "System.String"),
                ("Level", "Header.1.Level:LABEL(PrePrintLevel)", "System.String"));

            DataTable table = RandomData.Build(set, 3, name => Enums.TryGetValue(name, out IReadOnlyList<EnumRow> rows) ? rows : new EnumRow[0]);

            Assert.Equal(new[] { "Yes", "No", "Yes" }, table.Rows.Cast<DataRow>().Select(r => (string)r[0]));
            Assert.Equal(new[] { "Original", "Copy", "Pre-printed" }, table.Rows.Cast<DataRow>().Select(r => (string)r[1]));
        }

        [Fact]
        public void Fields_reading_the_same_column_share_it_typed_from_their_type_name()
        {
            PreviewDataSet set = DataSet("LinesDS",
                ("Qty", "Lines.1.Qty", "System.Decimal"),
                ("QtyAgain", "Lines.1.Qty", "System.Decimal"),
                ("Logo", "Lines.1.Logo", "System.Byte[]"));

            DataTable table = RandomData.EmptyTable(set);

            Assert.Equal(new[] { "Lines.1.Qty", "Lines.1.Logo" }, table.Columns.Cast<DataColumn>().Select(c => c.ColumnName));
            Assert.Equal(typeof(decimal), table.Columns[0].DataType);
            Assert.Equal(typeof(byte[]), table.Columns[1].DataType);
        }

        [Fact]
        public void An_enum_dataset_has_one_row_per_value_in_order()
        {
            PreviewDataSet set = DataSet("PrePrintLevelDS", ("Name", "name", "System.String"), ("Value", "Value", "System.Int32"),
                                         ("Label", "Label", "System.String"));

            DataTable table = EnumData.Build(set, Enums["PrePrintLevel"]);

            Assert.Equal(new[] { "Original", "Copy", "PrePrinted" }, table.Rows.Cast<DataRow>().Select(r => (string)r["name"]));
            Assert.Equal(new[] { 0, 1, 2 }, table.Rows.Cast<DataRow>().Select(r => (int)r["Value"]));
            Assert.Equal("Pre-printed", table.Rows[2]["Label"]);
        }
    }
}
