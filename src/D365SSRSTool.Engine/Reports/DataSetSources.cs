using System;
using System.Collections.Generic;
using System.Linq;
using D365SSRSTool.Contracts;
using D365SSRSTool.Engine.Metadata;
using Microsoft.Dynamics.AX.Metadata.MetaModel;               // AxClass, AxAttribute

namespace D365SSRSTool.Engine.Reports
{
    /// <summary>
    /// What a new dataset can read, by part of its name: queries, enums, and the tables of data provider classes (the
    /// methods with <c>SRSReportDataSet</c>, as Visual Studio lists them). Only the classes whose name matches are read:
    /// reading them all takes Visual Studio a while. Needs <see cref="MetaModelUtils.Init"/> first.
    /// </summary>
    internal static class DataSetSources
    {
        public static SourcesResponse Find(SourcesRequest request)
        {
            string text = (request.Text ?? string.Empty).Trim();
            int maximum = Math.Max(1, request.Maximum);
            IEnumerable<string> found;
            switch (request.SourceType)
            {
                case NewDataSet.Query:
                    found = Matching(MetaModelUtils.MetaModelService.GetQueryNames(), text);
                    break;
                case NewDataSet.Enum:
                    found = Matching(MetaModelUtils.MetaModelService.GetEnumNames(), text);
                    break;
                default:
                    // Class.Table typed or chosen: the class is what is looked for, the table filters what it gives.
                    string[] parts = text.Split('.');
                    found = Matching(MetaModelUtils.MetaModelService.GetClassNames(), parts[0].Trim()).SelectMany(Tables)
                            .Where(s => parts.Length < 2 || s.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0);
                    break;
            }
            List<string> names = found.Take(maximum + 1).ToList();
            return new SourcesResponse { Sources = names.Take(maximum).ToList(), More = names.Count > maximum };
        }

        // Those starting with the text first.
        private static IEnumerable<string> Matching(IEnumerable<string> names, string text) =>
            names.Where(n => n.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0).Distinct(StringComparer.OrdinalIgnoreCase)
                 .OrderBy(n => n.StartsWith(text, StringComparison.OrdinalIgnoreCase) ? 0 : 1).ThenBy(n => n, StringComparer.OrdinalIgnoreCase);

        private static IEnumerable<string> Tables(string className)
        {
            AxClass type = MetaModelUtils.MetaModelService.GetClass(className);
            if (type is null) return [];
            return type.Methods.SelectMany(m => m.Attributes).Where(IsDataSet).Select(a => $"{type.Name}.{Argument(a)}").Distinct(StringComparer.OrdinalIgnoreCase);
        }

        private static bool IsDataSet(AxAttribute attribute) =>
            attribute.Parameters.Count > 0 && (Same(attribute.Name, "SRSReportDataSet") || Same(attribute.Name, "SRSReportDataSetAttribute"));

        // The dataset's name: "Name", or the argument of tableStr(Name).
        private static string Argument(AxAttribute attribute)
        {
            AxAttributeParameter first = attribute.Parameters[0];
            string value = first.TypeValue ?? string.Empty;
            if (value.EndsWith("str", StringComparison.OrdinalIgnoreCase) && first.AdditionalData.Count > 0) value = first.AdditionalData[0].TypeValue ?? string.Empty;
            return value.Trim('\'', '"');
        }

        private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    }
}
