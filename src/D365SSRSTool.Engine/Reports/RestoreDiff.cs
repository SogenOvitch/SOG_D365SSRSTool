using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using D365SSRSTool.Contracts;
using Microsoft.Dynamics.AX.Metadata.MetaModel;               // AxReport, AxReportDataSet, AxReportParameter...

namespace D365SSRSTool.Engine.Reports
{
    /// <summary>
    /// What a dataset Restore changed in a report element: each field, dataset parameter and report parameter added,
    /// removed or changed, its properties compared one by one (read by reflection, so a property the metadata gains
    /// later is compared too). A dataset added is listed with what it brings, one taken away in one line.
    /// </summary>
    internal static class RestoreDiff
    {
        public static List<RestoreChange> Compare(AxReport before, AxReport after)
        {
            var changes = new List<RestoreChange>();
            foreach (string dataSet in Names(before.DataSets.Select(d => d.Name), after.DataSets.Select(d => d.Name)))
            {
                AxReportDataSet old = before.DataSets.FirstOrDefault(d => Same(d.Name, dataSet));
                AxReportDataSet now = after.DataSets.FirstOrDefault(d => Same(d.Name, dataSet));
                if (old is null || now is null)
                {
                    AxReportDataSet one = old ?? now;
                    changes.Add(new RestoreChange
                    {
                        Area = RestoreChange.DataSetArea, DataSet = dataSet, Name = one.Name, Change = old is null ? RestoreChange.Added : RestoreChange.Removed,
                        Details = Join(one.Query, $"{one.Fields.Count} fields", $"{one.Parameters.Count} parameters"),
                    });
                    if (now is null) continue;
                }
                Compare(changes, RestoreChange.FieldArea, dataSet,
                        old?.Fields.Cast<AxReportDataSetField>().ToList(), now?.Fields.Cast<AxReportDataSetField>().ToList(), f => f.Name,
                        f => Join(f.DataType, f.Alias is null || Same(f.Alias, f.Name) ? null : "alias " + f.Alias));
                Compare(changes, RestoreChange.DataSetParameterArea, dataSet,
                        old?.Parameters.Cast<AxReportDataSetParameter>().ToList(), now?.Parameters.Cast<AxReportDataSetParameter>().ToList(), p => p.Name,
                        p => Join(p.DataType, p.Parameter is null ? null : "bound to " + p.Parameter));
            }
            Compare(changes, RestoreChange.ReportParameterArea, null, ReportParameters(before.DefaultParameterGroup),
                    ReportParameters(after.DefaultParameterGroup), p => p.Name, p => Join(p.DataType, string.IsNullOrEmpty(p.PromptString) ? null : "prompt " + p.PromptString));
            return changes;
        }

        /// <summary>The report parameters of a group and the groups inside it.</summary>
        public static List<AxReportParameter> ReportParameters(AxReportParameterGroup group)
        {
            var parameters = new List<AxReportParameter>();
            if (group?.ReportParameterBases is null) return parameters;
            foreach (AxReportParameterBase item in group.ReportParameterBases)
            {
                if (item is AxReportParameter parameter) parameters.Add(parameter);
                else if (item is AxReportParameterGroup inner) parameters.AddRange(ReportParameters(inner));
            }
            return parameters;
        }

        private static void Compare<T>(List<RestoreChange> changes, string area, string dataSet, IList<T> before, IList<T> after,
                                       Func<T, string> name, Func<T, string> summary) where T : class
        {
            before ??= new List<T>();
            after ??= new List<T>();
            foreach (string key in Names(before.Select(name), after.Select(name)))
            {
                T old = before.FirstOrDefault(x => Same(name(x), key));
                T now = after.FirstOrDefault(x => Same(name(x), key));
                if (old is null)
                {
                    changes.Add(new RestoreChange { Area = area, DataSet = dataSet, Name = name(now), Change = RestoreChange.Added, Details = summary(now) });
                }
                else if (now is null)
                {
                    changes.Add(new RestoreChange { Area = area, DataSet = dataSet, Name = name(old), Change = RestoreChange.Removed, Details = summary(old) });
                }
                else
                {
                    Dictionary<string, string> was = Properties(old), @is = Properties(now);
                    List<string> differences = was.Keys.Union(@is.Keys)
                        .Where(p => !string.Equals(Value(was, p), Value(@is, p), StringComparison.Ordinal))
                        .Select(p => $"{p}: {Value(was, p) ?? "(none)"} -> {Value(@is, p) ?? "(none)"}")
                        .ToList();
                    if (differences.Count > 0)
                        changes.Add(new RestoreChange { Area = area, DataSet = dataSet, Name = name(now), Change = RestoreChange.Changed, Details = string.Join("; ", differences) });
                }
            }
        }

        /// <summary>The element's properties as text, the ones holding an object flattened as "DefaultValue.Values".</summary>
        public static Dictionary<string, string> Properties(object element)
        {
            var properties = new Dictionary<string, string>(StringComparer.Ordinal);
            Flatten(element, string.Empty, properties, depth: 0);
            return properties;
        }

        private static void Flatten(object value, string prefix, Dictionary<string, string> into, int depth)
        {
            foreach (PropertyInfo property in value.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                // A nested object's Name is its metadata key (UnboundDefault, DataboundValue), not a value anyone set.
                if (property.GetIndexParameters().Length > 0 || property.Name == "Tags" || (depth > 0 && property.Name == "Name")) continue;
                object item;
                try { item = property.GetValue(value); }
                catch (TargetInvocationException) { continue; }
                string key = prefix + property.Name;
                if (item is null) continue;
                if (IsSimple(item.GetType())) into[key] = Convert.ToString(item, System.Globalization.CultureInfo.InvariantCulture);
                else if (item is IEnumerable sequence) into[key] = "[" + string.Join(", ", sequence.Cast<object>().Select(Describe)) + "]";
                else if (depth < 2) Flatten(item, key + ".", into, depth + 1);
            }
        }

        private static string Describe(object item)
        {
            if (item is null) return "null";
            if (IsSimple(item.GetType())) return Convert.ToString(item, System.Globalization.CultureInfo.InvariantCulture);
            Dictionary<string, string> properties = Properties(item);
            return "{" + string.Join(", ", properties.Select(p => p.Key + "=" + p.Value)) + "}";
        }

        private static bool IsSimple(Type type) => type.IsPrimitive || type.IsEnum || type == typeof(string) || type == typeof(decimal);

        private static string Value(Dictionary<string, string> properties, string name) =>
            properties.TryGetValue(name, out string value) && value.Length > 0 ? value : null;   // an empty text and none are the same

        private static IEnumerable<string> Names(IEnumerable<string> before, IEnumerable<string> after) =>
            before.Concat(after).Where(n => n != null).Distinct(StringComparer.OrdinalIgnoreCase);

        private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        private static string Join(params string[] parts) => string.Join(", ", parts.Where(p => !string.IsNullOrEmpty(p)));
    }
}
