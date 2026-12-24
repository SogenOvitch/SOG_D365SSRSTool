using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using D365SSRSTool.Contracts;
using Microsoft.Dynamics.AX.Metadata.Core.MetaModel;          // DataSourceType
using Microsoft.Dynamics.AX.Metadata.MetaModel;               // AxReport, AxReportDataSet, AxReportParameter...

namespace D365SSRSTool.Engine.Reports
{
    /// <summary>Elements of a report made, or taken away, as Visual Studio's report designer does.</summary>
    internal static class ReportElements
    {
        /// <summary>A dataset without its fields and parameters, which its Restore brings.</summary>
        public static AxReportDataSet DataSet(NewDataSet dataSet)
        {
            if (string.IsNullOrWhiteSpace(dataSet?.Name) || string.IsNullOrWhiteSpace(dataSet.Source)) throw new ArgumentException("a dataset needs a name and what it reads.");
            if (!Enum.TryParse(dataSet.SourceType, out DataSourceType type)) throw new ArgumentException($"{dataSet.SourceType} is not a kind of dataset.");
            string source = dataSet.Source.Trim();
            if (type == DataSourceType.ReportDataProvider && !Regex.IsMatch(source, @"^\w+\.\w+$"))
                throw new ArgumentException($"{source} is not a data provider class and its table, as in SalesInvoiceDP.SalesInvoiceTmp.");
            return new AxReportDataSet
            {
                Name = dataSet.Name.Trim(),
                DataSourceType = type,
                Query = type == DataSourceType.EnumProvider ? source : "SELECT * FROM " + source,
                DynamicFilters = dataSet.DynamicFilters,
            };
        }

        /// <summary>A report parameter of that type (null or empty: a text), without a default.</summary>
        public static AxReportParameter Parameter(string name, string dataType)
        {
            var parameter = new AxReportParameter { Name = name, DefaultValue = new AxReportParameterDefault() };
            if (!string.IsNullOrEmpty(dataType)) parameter.DataType = dataType;
            return parameter;
        }

        /// <summary>
        /// Takes the report parameters away that only <paramref name="removed"/> was bound to and that no design and no
        /// other parameter names: without it, nothing would give them a value. Those of the framework (<c>AX_...</c>) stay.
        /// </summary>
        public static void RemoveParametersOf(AxReportDataSet removed, AxReport report)
        {
            var bound = new HashSet<string>(removed.Parameters.Select(p => p.Parameter).Where(p => !string.IsNullOrEmpty(p)), StringComparer.OrdinalIgnoreCase);
            bound.ExceptWith(report.DataSets.SelectMany(d => d.Parameters).Select(p => p.Parameter).Where(p => p != null));
            string designs = string.Join("\n", report.Designs.OfType<AxReportPrecisionDesign>().Select(d => d.Text));
            foreach (AxReportParameter parameter in RestoreDiff.ReportParameters(report.DefaultParameterGroup))
            {
                if (!bound.Contains(parameter.Name) || parameter.Name.StartsWith("AX_", StringComparison.OrdinalIgnoreCase)) continue;
                bool named = Names(designs, parameter.Name)
                             || RestoreDiff.ReportParameters(report.DefaultParameterGroup).Any(p => p != parameter && RestoreDiff.Properties(p).Values.Any(v => Names(v, parameter.Name)));
                if (!named) Remove(report.DefaultParameterGroup, parameter);
            }
        }

        /// <summary>Takes a parameter out of its group, this one or one inside it.</summary>
        public static bool Remove(AxReportParameterGroup group, AxReportParameter parameter) =>
            group.ReportParameterBases.Remove(parameter) || group.ReportParameterBases.OfType<AxReportParameterGroup>().Any(inner => Remove(inner, parameter));

        // Parameters!Name or Parameters("Name").
        private static bool Names(string text, string parameter) =>
            text != null && Regex.IsMatch(text, @"\bParameters\s*(!|\(\s*(""|&quot;))\s*" + Regex.Escape(parameter) + @"\b", RegexOptions.IgnoreCase);
    }
}
