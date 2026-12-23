using System.Linq;
using System.Xml.Linq;

namespace D365SSRSTool.Engine.Tests
{
    /// <summary>Small server RDLs (RDL 2016) for the tests: a report body and the parts a test needs.</summary>
    internal static class ServerRdl
    {
        public static readonly XNamespace Ns = "http://schemas.microsoft.com/sqlserver/reporting/2016/01/reportdefinition";
        public static readonly XNamespace Rd = "http://schemas.microsoft.com/SQLServer/reporting/reportdesigner";

        /// <summary>A report with the given top-level parts (DataSources, DataSets, ReportParameters...) and body items.</summary>
        public static string Report(XElement[] parts, params XElement[] bodyItems) =>
            new XDocument(new XElement(Ns + "Report",
                new XAttribute(XNamespace.Xmlns + "rd", Rd.NamespaceName),
                parts,
                new XElement(Ns + "ReportSections", new XElement(Ns + "ReportSection",
                    new XElement(Ns + "Body", new XElement(Ns + "ReportItems", bodyItems), new XElement(Ns + "Height", "2in")),
                    new XElement(Ns + "Width", "6in"),
                    new XElement(Ns + "Page"))))).ToString();

        public static XElement[] Parts(params XElement[] parts) => parts;

        /// <summary>A data source as the server RDL has it: a shared reference, the AX provider, <c>Transaction</c>.</summary>
        public static XElement DataSource(string name, string provider, bool transaction = true) =>
            new XElement(Ns + "DataSource", new XAttribute("Name", name),
                transaction ? new XElement(Ns + "Transaction", "true") : null,
                new XElement(Ns + "ConnectionProperties",
                    new XElement(Ns + "DataProvider", provider),
                    new XElement(Ns + "ConnectString")));

        public static XElement DataSources(params XElement[] sources) => new XElement(Ns + "DataSources", sources);

        public static XElement DataSets(params XElement[] sets) => new XElement(Ns + "DataSets", sets);

        /// <param name="fields">Name, data field (null for a calculated field), rd:TypeName.</param>
        public static XElement DataSet(string name, string source, string commandText, params (string Name, string DataField, string Type)[] fields) =>
            new XElement(Ns + "DataSet", new XAttribute("Name", name),
                new XElement(Ns + "Query",
                    new XElement(Ns + "DataSourceName", source),
                    new XElement(Ns + "CommandText", commandText)),
                new XElement(Ns + "Fields", fields.Select(f =>
                    new XElement(Ns + "Field", new XAttribute("Name", f.Name),
                        f.DataField != null ? new XElement(Ns + "DataField", f.DataField) : new XElement(Ns + "Value", "=1"),
                        new XElement(Rd + "TypeName", f.Type)))));

        public static XElement Parameters(params XElement[] parameters) => new XElement(Ns + "ReportParameters", parameters);

        public static XElement Parameter(string name, string type, params XElement[] more) =>
            new XElement(Ns + "ReportParameter", new XAttribute("Name", name),
                new XElement(Ns + "DataType", type),
                more);

        /// <summary>A textbox with one paragraph and one run holding <paramref name="value"/>, and custom properties.</summary>
        public static XElement Textbox(string name, string value, XElement runStyle = null, XElement paragraphStyle = null,
                                       (string Name, string Value)[] customProperties = null) =>
            new XElement(Ns + "Textbox", new XAttribute("Name", name),
                new XElement(Ns + "Paragraphs", new XElement(Ns + "Paragraph",
                    new XElement(Ns + "TextRuns", new XElement(Ns + "TextRun",
                        new XElement(Ns + "Value", value),
                        runStyle)),
                    paragraphStyle)),
                customProperties == null ? null : new XElement(Ns + "CustomProperties", customProperties.Select(p =>
                    new XElement(Ns + "CustomProperty", new XElement(Ns + "Name", p.Name), new XElement(Ns + "Value", p.Value)))));

        /// <summary>One custom property (<c>AXEDTFormat</c>, <c>Table.Field</c>), for <see cref="Textbox"/>.</summary>
        public static (string Name, string Value)[] Custom(string name, string value) => new[] { (name, value) };

        public static XElement Style(params XElement[] properties) => new XElement(Ns + "Style", properties);

        public static XElement Element(string name, string value) => new XElement(Ns + name, value);
    }
}
