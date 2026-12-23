using System;
using System.Collections.Generic;
using System.Data;

namespace D365SSRSTool.Engine.Preview
{
    /// <summary>A value of a base enum, as the enum data provider gives it: name, integer, label text.</summary>
    internal sealed class EnumRow
    {
        public EnumRow(string name, int value, string label)
        {
            Name = name;
            Value = value;
            Label = label;
        }

        public string Name { get; }
        public int Value { get; }
        public string Label { get; }
    }

    /// <summary>
    /// The rows of an enum dataset (<see cref="PreviewDataSet.EnumName"/>), as the report server's enum data provider
    /// (<c>AXENUMDATAPROVIDER</c>) fills them: one per value, in the enum's order, then its extensions'. Such datasets
    /// fill a parameter's drop-down or a <c>Lookup</c> from value to label.
    /// </summary>
    internal static class EnumData
    {
        public static DataTable Build(PreviewDataSet dataSet, IEnumerable<EnumRow> values)
        {
            DataTable table = RandomData.EmptyTable(dataSet);
            foreach (EnumRow value in values)
            {
                DataRow row = table.NewRow();
                Set(row, "Name", value.Name);
                Set(row, "Value", value.Value);
                Set(row, "Label", value.Label);
                table.Rows.Add(row);
            }
            return table;
        }

        private static void Set(DataRow row, string columnName, object value)
        {
            foreach (DataColumn column in row.Table.Columns)
            {
                if (!string.Equals(column.ColumnName, columnName, StringComparison.OrdinalIgnoreCase)) continue;
                row[column] = column.DataType == typeof(string) ? Convert.ToString(value) : Convert.ChangeType(value, column.DataType);
                return;
            }
        }
    }
}
