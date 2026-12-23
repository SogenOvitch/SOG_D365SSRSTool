using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using D365SSRSTool.Contracts;

namespace D365SSRSTool.Engine.Preview
{
    /// <summary>
    /// The "given rows" data mode, and the way back: a dataset's rows as text (a data profile, captured data) turned
    /// into its typed table, and any table turned into text again for the answer.
    /// </summary>
    internal static class SuppliedData
    {
        /// <summary>
        /// The table of <paramref name="dataSet"/> filled with <paramref name="rows"/>. Columns match fields by name (or
        /// data field); fields not given have no value; given columns without a field are reported in <paramref name="notes"/>.
        /// </summary>
        /// <exception cref="PreviewException">A value is not of its field's type.</exception>
        public static DataTable Build(PreviewDataSet dataSet, DataSetRows rows, ICollection<string> notes)
        {
            DataTable table = RandomData.EmptyTable(dataSet);
            List<string> columns = rows.Columns ?? new List<string>();
            var targets = new PreviewColumn[columns.Count];
            for (int c = 0; c < columns.Count; c++)
            {
                targets[c] = dataSet.Columns.FirstOrDefault(f => string.Equals(f.Field, columns[c], StringComparison.OrdinalIgnoreCase))
                             ?? dataSet.Columns.FirstOrDefault(f => string.Equals(f.DataField, columns[c], StringComparison.OrdinalIgnoreCase));
            }

            string[] unknown = columns.Where((name, c) => targets[c] == null).ToArray();
            if (unknown.Length > 0)
                notes.Add($"Data for {dataSet.Name}: no field {string.Join(", ", unknown)} (left out).");

            int number = 0;
            foreach (List<string> values in rows.Rows ?? new List<List<string>>())
            {
                number++;
                DataRow row = table.NewRow();
                for (int c = 0; c < targets.Length && c < (values?.Count ?? 0); c++)
                {
                    if (targets[c] == null) continue;
                    DataColumn column = table.Columns[targets[c].DataField];
                    if (!PreviewValues.TryParse(values[c], column.DataType, out object value))
                        throw new PreviewException(
                            $"Data for {dataSet.Name}, row {number}, {targets[c].Field}: \"{values[c]}\" is not {PreviewValues.Expected(column.DataType)}.");
                    row[column] = value;
                }
                table.Rows.Add(row);
            }
            return table;
        }

        /// <summary>The rows of <paramref name="table"/> as text, one column per field of <paramref name="dataSet"/>.</summary>
        public static DataSetRows ToRows(PreviewDataSet dataSet, DataTable table)
        {
            var rows = new DataSetRows(dataSet.Name);
            rows.Columns.AddRange(dataSet.Columns.Select(c => c.Field));
            foreach (DataRow row in table.Rows)
                rows.Rows.Add(dataSet.Columns.Select(c => PreviewValues.Format(row[c.DataField])).ToList());
            return rows;
        }
    }
}
