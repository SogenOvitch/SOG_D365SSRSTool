using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace D365SSRSTool.Engine.Preview
{
    /// <summary>A dataset of the preview copy: the fields a data table must have.</summary>
    internal sealed class PreviewDataSet
    {
        public string Name { get; set; }

        /// <summary>
        /// The base enum of a dataset that reads the enum data provider (<c>AXENUMDATAPROVIDER</c>, the enum's name as
        /// command text): one row per value, with <c>Name</c>, <c>Value</c> and <c>Label</c>. Null for other datasets.
        /// </summary>
        public string EnumName { get; set; }

        /// <summary>The fields that read a column (calculated fields left out).</summary>
        public List<PreviewColumn> Columns { get; } = new List<PreviewColumn>();
    }

    /// <summary>A dataset field: its name (<c>Fields!Name</c>), the column it reads (<c>DataField</c>), its .NET type (<c>rd:TypeName</c>).</summary>
    internal sealed class PreviewColumn
    {
        public PreviewColumn(string field, string dataField, string typeName)
        {
            Field = field;
            DataField = dataField;
            TypeName = typeName;
        }

        public string Field { get; }

        public string DataField { get; }

        public string TypeName { get; }
    }

    /// <summary>A report parameter of the preview copy and the value the preview gives it.</summary>
    internal sealed class PreviewParameter
    {
        public string Name { get; set; }
        public string DataType { get; set; }
        public string Value { get; set; }

        /// <summary>The prompt, labels already replaced by their text; null when none.</summary>
        public string Prompt { get; set; }

        /// <summary><c>&lt;Hidden&gt;true&lt;/Hidden&gt;</c>: not asked on the report server.</summary>
        public bool Hidden { get; set; }
    }

    /// <summary>
    /// The copy of a server RDL that Microsoft's <c>LocalReport</c> can render without D365. On the report server the
    /// AX data extensions supply the data, the code modules call the AOS, and the RDCE (report definition customization
    /// extension) puts label text, EDT formats and the culture in before each run. Here: data sources become local ones
    /// (the caller binds one table per dataset), code-module calls go to embedded stand-ins (<see cref="CodeModuleStubs"/>),
    /// labels are replaced by their text, <see cref="ReportServerSteps"/> does the formats and the culture, and every
    /// parameter gets a value. Fonts and subreport paths are left as they are.
    /// </summary>
    internal sealed class PreviewRdl
    {
        private const string RdNamespace = "http://schemas.microsoft.com/SQLServer/reporting/reportdesigner";
        private const string EnumProvider = "AXENUMDATAPROVIDER";
        // VB is case-insensitive: shipped designs write labels!@, LABELS!@ as well.
        private static readonly Regex LabelPattern = new Regex(@"Labels!(@[A-Za-z0-9_]+(?::[A-Za-z0-9_]+)?)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex LeftoverPattern = new Regex(@"\bMicrosoft\.Dynamics\.[\w.]+\(", RegexOptions.Compiled);
        // Every call in the corpus names its EDT as a literal: GetExtendedDataTypeFormat("AmountMST", Parameters!AX_RenderingCulture.Value).
        private static readonly Regex ComparedWithNumber = new Regex(@"Parameters!(\w+)\.Value\s*(?:=|<>|<=|>=|<|>)\s*-?\d", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex EdtFormatCall = new Regex(@"\bGetExtendedDataTypeFormat\s*\(\s*""([^""]+)""", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private PreviewRdl() { }

        public string Xml { get; private set; }
        public List<PreviewDataSet> DataSets { get; } = new List<PreviewDataSet>();
        public List<PreviewParameter> Parameters { get; } = new List<PreviewParameter>();

        /// <summary>Code-module methods replaced by stand-ins, as <c>Class.Method</c>, with the number of calls.</summary>
        public SortedDictionary<string, int> StubbedCalls { get; } = new SortedDictionary<string, int>(StringComparer.Ordinal);

        /// <summary>Stubbed methods with no known contract: their stand-in returns Nothing.</summary>
        public SortedSet<string> UnknownMethods { get; } = new SortedSet<string>(StringComparer.Ordinal);

        /// <summary>Calls into D365 assemblies left in the expressions (not in a code module): they will not compile.</summary>
        public SortedSet<string> LeftoverCalls { get; } = new SortedSet<string>(StringComparer.Ordinal);

        public int LabelsResolved { get; private set; }
        public SortedSet<string> LabelsUnresolved { get; } = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>EDTs <c>GetExtendedDataTypeFormat</c> is asked about with no format found (not an EDT, or a string one).</summary>
        public SortedSet<string> EdtsWithoutFormat { get; } = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>The reports the subreports show, as <c>Subreport/ReportName</c> names them (<c>Report.Design</c>).</summary>
        public SortedSet<string> Subreports { get; } = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);

        /// <param name="serverRdl">The server RDL, as the build writes it to <c>&lt;Package&gt;\Reports</c>.</param>
        /// <param name="labelText">The text of a label reference (<c>@SYS6303</c>), null when unknown.</param>
        /// <param name="steps">The report server's formats and culture.</param>
        /// <param name="asSubreport">
        /// The copy runs as a subreport: its parameters get their chosen value as default value, since the report that
        /// holds it passes only some of them.
        /// </param>
        public static PreviewRdl Build(string serverRdl, Func<string, string> labelText, ReportServerSteps steps, bool asSubreport = false)
        {
            var preview = new PreviewRdl();
            XDocument doc = XDocument.Parse(serverRdl);
            XNamespace ns = doc.Root.Name.Namespace;

            preview.ReplaceCodeModules(doc, ns, preview.EdtFormats(doc, steps));
            preview.ReplaceLabels(doc, labelText);
            steps.Apply(doc);
            Dictionary<string, string> providers = DataProviders(doc, ns);
            MakeDataSourcesLocal(doc, ns);
            preview.ReadDataSets(doc, ns, providers);
            preview.ChooseParameterValues(doc, ns);
            if (asSubreport) GiveDefaultValues(doc, ns, preview.Parameters);
            foreach (XElement name in doc.Root.Descendants(ns + "Subreport").Elements(ns + "ReportName"))
                if (!string.IsNullOrWhiteSpace(name.Value)) preview.Subreports.Add(name.Value.Trim());

            foreach (XText text in doc.DescendantNodes().OfType<XText>())
                foreach (Match m in LeftoverPattern.Matches(text.Value)) preview.LeftoverCalls.Add(m.Value.TrimEnd('('));

            preview.Xml = doc.ToString(SaveOptions.DisableFormatting);
            return preview;
        }

        /// <summary>
        /// <c>&lt;Module&gt;[.Namespace].Class.Method(</c> becomes <c>Code.Class_Method(</c> for every code module; the
        /// code modules and instance classes go, the stand-ins are added to the embedded code.
        /// </summary>
        private void ReplaceCodeModules(XDocument doc, XNamespace ns, IReadOnlyDictionary<string, string> edtFormats)
        {
            XElement modules = doc.Root.Element(ns + "CodeModules");
            List<string> names = modules?.Elements(ns + "CodeModule").Select(m => m.Value.Split(',')[0].Trim()).Where(n => n.Length > 0).ToList()
                                 ?? new List<string>();
            modules?.Remove();
            doc.Root.Element(ns + "Classes")?.Remove();
            if (names.Count == 0) return;

            var call = new Regex(@"\b(?:" + string.Join("|", names.Select(Regex.Escape)) + @")(?:\.\w+)*\.(\w+)\.(\w+)\s*\(", RegexOptions.Compiled);
            var used = new SortedDictionary<string, KeyValuePair<string, string>>(StringComparer.Ordinal);
            foreach (XText text in doc.DescendantNodes().OfType<XText>().ToList())
            {
                if (text.Value.IndexOf('(') < 0) continue;
                string rewritten = call.Replace(text.Value, m =>
                {
                    string cls = m.Groups[1].Value, method = m.Groups[2].Value, key = cls + "." + method;
                    used[key] = new KeyValuePair<string, string>(cls, method);
                    StubbedCalls[key] = StubbedCalls.TryGetValue(key, out int n) ? n + 1 : 1;
                    return "Code." + CodeModuleStubs.FunctionName(cls, method) + "(";
                });
                if (rewritten != text.Value) text.Value = rewritten;
            }
            if (used.Count == 0) return;

            foreach (KeyValuePair<string, string> pair in used.Values)
                if (!CodeModuleStubs.TryGetBody(pair.Value, out _)) UnknownMethods.Add(pair.Key + "." + pair.Value);

            string stubs = CodeModuleStubs.BuildCode(used.Values, edtFormats);
            XElement code = doc.Root.Element(ns + "Code");
            if (code == null) doc.Root.Add(new XElement(ns + "Code", stubs));
            else code.Value = code.Value + Environment.NewLine + stubs;
        }

        /// <summary>The format of each EDT the expressions pass to <c>GetExtendedDataTypeFormat</c>, for the rendering culture.</summary>
        private IReadOnlyDictionary<string, string> EdtFormats(XDocument doc, ReportServerSteps steps)
        {
            var formats = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (XText text in doc.DescendantNodes().OfType<XText>())
            {
                if (text.Value.IndexOf("GetExtendedDataTypeFormat", StringComparison.OrdinalIgnoreCase) < 0) continue;
                foreach (Match m in EdtFormatCall.Matches(text.Value))
                {
                    string name = m.Groups[1].Value;
                    if (formats.ContainsKey(name)) continue;
                    formats[name] = steps.FormatOf(name);
                    if (formats[name] == null) EdtsWithoutFormat.Add(name);
                }
            }
            return formats;
        }

        /// <summary>
        /// <c>Labels!@SYS6303</c> becomes the label's text, as the RDCE does on the server. Inside an expression the
        /// reference sits in a Visual Basic string, so quotes are doubled and line breaks become <c>vbCrLf</c>.
        /// </summary>
        private void ReplaceLabels(XDocument doc, Func<string, string> labelText)
        {
            foreach (XText text in doc.DescendantNodes().OfType<XText>().ToList())
            {
                if (text.Value.IndexOf("Labels!@", StringComparison.OrdinalIgnoreCase) < 0) continue;
                bool expression = text.Value.TrimStart().StartsWith("=", StringComparison.Ordinal);
                text.Value = LabelPattern.Replace(text.Value, m =>
                {
                    string value = labelText(m.Groups[1].Value);
                    if (value == null)
                    {
                        LabelsUnresolved.Add(m.Groups[1].Value);
                        return m.Value;
                    }
                    LabelsResolved++;
                    return expression ? value.Replace("\"", "\"\"").Replace("\r\n", "\n").Replace("\n", "\" & vbCrLf & \"") : value;
                });
            }
        }

        /// <summary>
        /// Every data source reads the tables the renderer is given. <c>Transaction</c> goes: on a data source shared by
        /// several datasets (an RDP report's), LocalReport then fills only the first dataset and leaves the others
        /// empty, so <c>First(..., "OtherDS")</c> is blank and <c>CountRows("OtherDS")</c> hides what tests it.
        /// </summary>
        private static void MakeDataSourcesLocal(XDocument doc, XNamespace ns)
        {
            foreach (XElement source in doc.Root.Elements(ns + "DataSources").Elements(ns + "DataSource"))
            {
                source.Element(ns + "DataSourceReference")?.Remove();
                source.Element(ns + "ConnectionProperties")?.Remove();
                source.Element(ns + "Transaction")?.Remove();
                source.AddFirst(new XElement(ns + "ConnectionProperties",
                    new XElement(ns + "DataProvider", "System.Data.DataSet"),
                    new XElement(ns + "ConnectString", "/* Local Connection */")));
            }
        }

        /// <summary>Each data source's provider as the server RDL has it (<c>AXQUERY</c>, <c>AXENUMDATAPROVIDER</c>...).</summary>
        private static Dictionary<string, string> DataProviders(XDocument doc, XNamespace ns) =>
            doc.Root.Elements(ns + "DataSources").Elements(ns + "DataSource")
               .GroupBy(s => (string)s.Attribute("Name") ?? string.Empty, StringComparer.OrdinalIgnoreCase)
               .ToDictionary(g => g.Key, g => (string)g.First().Element(ns + "ConnectionProperties")?.Element(ns + "DataProvider"), StringComparer.OrdinalIgnoreCase);

        private void ReadDataSets(XDocument doc, XNamespace ns, Dictionary<string, string> providers)
        {
            XNamespace rd = RdNamespace;
            foreach (XElement set in doc.Root.Elements(ns + "DataSets").Elements(ns + "DataSet"))
            {
                XElement query = set.Element(ns + "Query");
                string source = (string)query?.Element(ns + "DataSourceName") ?? string.Empty;
                bool isEnum = providers.TryGetValue(source, out string provider) && string.Equals(provider, EnumProvider, StringComparison.OrdinalIgnoreCase);
                var data = new PreviewDataSet
                {
                    Name = (string)set.Attribute("Name"),
                    EnumName = isEnum ? ((string)query.Element(ns + "CommandText"))?.Trim() : null,
                };
                foreach (XElement field in set.Elements(ns + "Fields").Elements(ns + "Field"))
                {
                    string column = (string)field.Element(ns + "DataField");
                    if (string.IsNullOrEmpty(column)) continue;   // a calculated field (<Value>) has no column
                    data.Columns.Add(new PreviewColumn((string)field.Attribute("Name") ?? column, column, (string)field.Element(rd + "TypeName") ?? "System.String"));
                }
                DataSets.Add(data);
            }
        }

        private void ChooseParameterValues(XDocument doc, XNamespace ns)
        {
            // A string parameter the expressions compare with a number holds one (SalesInvoice's CreatedTransactionId,
            // a record id, = 0 for "take it from the data"): "preview" would make the comparison fail.
            var numeric = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (XText text in doc.DescendantNodes().OfType<XText>())
                foreach (Match m in ComparedWithNumber.Matches(text.Value)) numeric.Add(m.Groups[1].Value);

            foreach (XElement p in doc.Root.Elements(ns + "ReportParameters").Elements(ns + "ReportParameter"))
            {
                string name = (string)p.Attribute("Name");
                string type = (string)p.Element(ns + "DataType") ?? "String";
                string firstValidValue = p.Element(ns + "ValidValues")?.Element(ns + "ParameterValues")?
                    .Elements(ns + "ParameterValue").Select(v => (string)v.Element(ns + "Value")).FirstOrDefault(v => v != null);
                Parameters.Add(new PreviewParameter
                {
                    Name = name,
                    DataType = type,
                    Value = firstValidValue ?? ValueFor(name, type == "String" && numeric.Contains(name) ? "Integer" : type),
                    Prompt = (string)p.Element(ns + "Prompt"),
                    Hidden = string.Equals((string)p.Element(ns + "Hidden"), "true", StringComparison.OrdinalIgnoreCase),
                });
            }
        }

        /// <summary>A parameter without a default value gets its chosen value as one (the subreport's own run takes it from there).</summary>
        private static void GiveDefaultValues(XDocument doc, XNamespace ns, List<PreviewParameter> chosen)
        {
            foreach (XElement p in doc.Root.Elements(ns + "ReportParameters").Elements(ns + "ReportParameter"))
            {
                if (p.Element(ns + "DefaultValue") != null) continue;
                string value = chosen.FirstOrDefault(c => c.Name == (string)p.Attribute("Name"))?.Value;
                if (value == null) continue;
                var defaultValue = new XElement(ns + "DefaultValue", new XElement(ns + "Values", new XElement(ns + "Value", value)));
                XElement type = p.Element(ns + "DataType");
                if (type != null) type.AddAfterSelf(defaultValue);
                else p.AddFirst(defaultValue);
            }
        }

        private static string ValueFor(string name, string type)
        {
            switch (name)
            {
                case "AX_CompanyName": return CodeModuleStubs.Company;
                case "AX_RenderingCulture": return "en-US";
                case "AX_UserContext": return "Admin";
                case "AX_PartitionKey": return "initial";
            }
            switch (type)
            {
                case "Boolean": return "False";
                case "Integer": return "0";
                case "Float": return "0";
                case "DateTime": return DateTime.Today.ToString("yyyy-MM-dd");
                default: return "preview";
            }
        }
    }
}
