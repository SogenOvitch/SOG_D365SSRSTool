using System;
using System.Collections.Generic;
using System.Data;
using System.Text.RegularExpressions;
using D365SSRSTool.Contracts;

namespace D365SSRSTool.Engine.Preview
{
    /// <summary>
    /// The "random" data mode: one table per dataset, typed from the fields' <c>rd:TypeName</c>, with D365's edge cases
    /// in the rows (a negative amount, zero, the 1900-01-01 empty date).
    /// </summary>
    internal static class RandomData
    {
        // A 1x1 PNG, for Byte[] fields (logos, QR codes, signatures).
        private static readonly byte[] Pixel = Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");

        private static readonly double[] Amounts = { 1234.5, -12.25, 0 };
        private static readonly DateTime EmptyDate = new DateTime(1900, 1, 1);

        // An enum field as the report data provider names it: <Table>.1.<Field>:NAME(<Enum>) or :LABEL(<Enum>).
        private static readonly Regex EnumField = new Regex(@":(NAME|LABEL)\((\w+)\)$", RegexOptions.Compiled);

        /// <param name="enumValues">
        /// The values of a base enum, for the fields that hold an enum's name or label (<c>ShowTotals:NAME(NoYes)</c>):
        /// they get its values in turn: a two-value enum (NoYes) from its second, Yes, which designs test to show a part
        /// (<c>ShowTotals = "Yes"</c>); others from their first, the default (<c>PrePrintLevel</c> Original, not
        /// PrePrinted, which hides the header). Null: such fields get text like any string.
        /// </param>
        public static DataTable Build(PreviewDataSet dataSet, int rows, Func<string, IReadOnlyList<EnumRow>> enumValues = null)
        {
            DataTable table = EmptyTable(dataSet);

            for (int row = 0; row < rows; row++)
            {
                DataRow r = table.NewRow();
                foreach (DataColumn column in table.Columns) r[column] = EnumValue(column, row, enumValues) ?? Value(column, row);
                table.Rows.Add(r);
            }
            return table;
        }

        private static string EnumValue(DataColumn column, int row, Func<string, IReadOnlyList<EnumRow>> enumValues)
        {
            if (enumValues == null || column.DataType != typeof(string)) return null;
            Match m = EnumField.Match(column.ColumnName);
            if (!m.Success) return null;
            IReadOnlyList<EnumRow> values = enumValues(m.Groups[2].Value);
            if (values.Count == 0) return null;
            EnumRow value = values[(values.Count == 2 ? row + 1 : row) % values.Count];
            return m.Groups[1].Value == "NAME" ? value.Name : value.Label;
        }

        /// <summary>The dataset's table with no rows: one typed column per data field (fields reading the same one share it).</summary>
        public static DataTable EmptyTable(PreviewDataSet dataSet)
        {
            var table = new DataTable(dataSet.Name);
            foreach (PreviewColumn column in dataSet.Columns)
                if (!table.Columns.Contains(column.DataField)) table.Columns.Add(column.DataField, PreviewValues.ClrType(column.TypeName));
            return table;
        }

        private static object Value(DataColumn column, int row)
        {
            Type t = column.DataType;
            if (t == typeof(string)) return $"{column.ColumnName.Substring(column.ColumnName.LastIndexOf('.') + 1)} {row + 1}";
            if (t == typeof(double) || t == typeof(decimal) || t == typeof(float)) return Convert.ChangeType(Amounts[row % Amounts.Length], t);
            if (t == typeof(DateTime)) return row % 3 == 2 ? EmptyDate : new DateTime(2026, 12, 18).AddDays(row);
            if (t == typeof(int) || t == typeof(long) || t == typeof(short) || t == typeof(byte)) return Convert.ChangeType(row + 1, t);
            if (t == typeof(bool)) return row % 2 == 0;
            if (t == typeof(byte[])) return Pixel;
            if (t == typeof(Guid)) return Guid.NewGuid();
            return DBNull.Value;
        }
    }
}
