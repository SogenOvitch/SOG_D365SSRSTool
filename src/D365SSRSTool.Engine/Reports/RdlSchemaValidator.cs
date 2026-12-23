using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Xml;
using System.Xml.Schema;
using Microsoft.Reporting.WinForms;

namespace D365SSRSTool.Engine.Reports
{
    /// <summary>
    /// Checks a design's RDL against the report definition schema of its version, as the report server does when it
    /// publishes a report: the schemas are those ReportViewer compiles reports with, read from its assembly
    /// (<c>Microsoft.ReportViewer.Common</c>, resources <c>...ReportPublishing.ReportDefinition*.xsd</c>).
    /// </summary>
    /// <remarks>
    /// Elements of other namespaces (the designer's <c>rd:</c>) are left to the schema's own wildcards. Only errors
    /// are reported, not the warnings about elements no schema describes.
    /// </remarks>
    internal static class RdlSchemaValidator
    {
        public const int MaxErrors = 50;

        // Resource name tail -> namespace, read once: 2016 and 2010 with its 2011 to 2013 extensions as published, the
        // 2008 and 2005 schemas kept for upgrades.
        private static readonly string[] SchemaResources =
        {
            "ReportProcessing.ReportPublishing.ReportDefinition.xsd",
            "ReportProcessing.ReportPublishing.ReportDefinition2010.xsd",
            "ReportProcessing.ReportPublishing.ReportDefinition2011.xsd",
            "ReportProcessing.ReportPublishing.ReportDefinition2012.xsd",
            "ReportProcessing.ReportPublishing.ReportDefinition2013.xsd",
            "RdlObjectModel.RdlUpgrade.Rdl2008ObjectModel.ReportDefinition.xsd",
            "ReportProcessing.ReportDefinition.xsd",
        };

        private static readonly Lazy<XmlSchemaSet> Schemas = new Lazy<XmlSchemaSet>(Load);

        /// <summary>The namespaces a schema is known for.</summary>
        public static IEnumerable<string> Namespaces =>
            Schemas.Value.Schemas().Cast<XmlSchema>().Select(s => s.TargetNamespace);

        /// <summary>
        /// The schema errors of <paramref name="rdl"/>, at most <see cref="MaxErrors"/>, each <c>(line 12, 5) message</c>;
        /// <paramref name="schema"/> is the namespace checked against, null when no schema is known for the report's
        /// namespace (nothing is checked then). Throws <see cref="XmlException"/> when the text is not well-formed.
        /// </summary>
        public static List<string> Validate(string rdl, out string schema)
        {
            var errors = new List<string>();
            schema = null;

            string reportNamespace;
            using (XmlReader probe = XmlReader.Create(new StringReader(rdl), new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null }))
            {
                probe.MoveToContent();
                reportNamespace = probe.NamespaceURI;
            }
            if (!Namespaces.Contains(reportNamespace)) return errors;
            schema = reportNamespace;

            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Ignore,
                XmlResolver = null,
                ValidationType = ValidationType.Schema,
                Schemas = Schemas.Value,
                ValidationFlags = XmlSchemaValidationFlags.ReportValidationWarnings,
            };
            settings.ValidationEventHandler += (_, e) =>
            {
                if (e.Severity != XmlSeverityType.Error || errors.Count >= MaxErrors) return;
                errors.Add($"(line {e.Exception.LineNumber}, {e.Exception.LinePosition}) {e.Message}");
            };
            using (XmlReader reader = XmlReader.Create(new StringReader(rdl), settings))
            {
                while (reader.Read()) { }
            }
            return errors;
        }

        private static XmlSchemaSet Load()
        {
            Assembly common = typeof(LocalReport).Assembly.GetReferencedAssemblies()
                .Where(name => name.Name == "Microsoft.ReportViewer.Common")
                .Select(Assembly.Load)
                .FirstOrDefault() ?? typeof(LocalReport).Assembly;
            string[] names = common.GetManifestResourceNames();

            var set = new XmlSchemaSet { XmlResolver = null };
            foreach (string tail in SchemaResources)
            {
                string name = names.FirstOrDefault(n => n.EndsWith("." + tail, StringComparison.Ordinal));
                if (name == null) continue;
                using (Stream stream = common.GetManifestResourceStream(name))
                using (XmlReader reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null }))
                {
                    XmlSchema schema = XmlSchema.Read(reader, null);
                    if (!set.Contains(schema.TargetNamespace)) set.Add(schema);
                }
            }
            set.Compile();
            return set;
        }
    }
}
