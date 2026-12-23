using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Xml.Linq;
using D365KnowledgeBase.Reports;

namespace D365SSRSTool.Engine.Preview
{
    /// <summary>
    /// The report server's RDCE steps (report definition customization extension, <c>Microsoft.Dynamics.AX.Framework.
    /// Reports.Shared</c> 7.0.7606.56) that change what a page shows, done on the preview copy: each text run gets the
    /// rendering culture (<c>RDLLanguageStep</c>; the RDL's own <c>Language</c> is en-US), and each textbox with the
    /// custom properties <c>AXEDTFormat</c> / <c>AXEDTTextAlign</c> (<c>Table.Field</c>) gets its EDT's <c>Format</c>
    /// and <c>TextAlign</c> (<c>ExtendedDataTypeFormatStep</c>, <c>ExtendedDataTypeTextAlignStep</c>). Also answers the
    /// stand-in of <c>GetExtendedDataTypeFormat("AmountMST", culture)</c>. Labels are another step
    /// (<see cref="PreviewRdl"/>); fonts, direction and subreport paths are not done.
    /// </summary>
    internal sealed class ReportServerSteps
    {
        private const string FormatProperty = "AXEDTFormat";
        private const string TextAlignProperty = "AXEDTTextAlign";

        private readonly Func<string, EdtFormat> _edt;
        private readonly Func<string, string, EdtFormat> _field;

        /// <param name="edt">The format of an EDT by name; null when unknown.</param>
        /// <param name="field">The format of a table field's EDT (table, field); null when it has none.</param>
        /// <param name="culture">The rendering culture (<c>AX_RenderingCulture</c>).</param>
        public ReportServerSteps(Func<string, EdtFormat> edt, Func<string, string, EdtFormat> field, CultureInfo culture)
        {
            _edt = edt;
            _field = field;
            Culture = culture;
        }

        public CultureInfo Culture { get; }

        /// <summary>Text runs given a format.</summary>
        public int Formats { get; private set; }

        /// <summary>Paragraphs given an alignment.</summary>
        public int Alignments { get; private set; }

        public void Apply(XDocument doc)
        {
            XNamespace ns = doc.Root.Name.Namespace;
            foreach (XElement run in doc.Root.Descendants(ns + "TextRun").Concat(doc.Root.Descendants(ns + "Chart")).ToList())
            {
                XElement style = StyleOf(run, ns);
                if (style.Element(ns + "Language") == null) style.Add(new XElement(ns + "Language", Culture.Name));
            }

            foreach (XElement textbox in doc.Root.Descendants(ns + "Textbox"))
            {
                Dictionary<string, string> properties = textbox.Elements(ns + "CustomProperties").Elements(ns + "CustomProperty")
                    .GroupBy(p => (string)p.Element(ns + "Name") ?? string.Empty, StringComparer.Ordinal)
                    .ToDictionary(g => g.Key, g => (string)g.First().Element(ns + "Value"), StringComparer.Ordinal);

                if (properties.TryGetValue(FormatProperty, out string formatField))
                {
                    string format = FieldFormat(formatField)?.FormatString(Culture);
                    if (!string.IsNullOrEmpty(format)) SetFormat(textbox, ns, format);
                }
                if (properties.TryGetValue(TextAlignProperty, out string alignField))
                {
                    string align = FieldFormat(alignField)?.TextAlign;
                    if (!string.IsNullOrEmpty(align)) SetTextAlign(textbox, ns, align);
                }
            }
        }

        /// <summary>What <c>GetExtendedDataTypeFormat(name, culture)</c> returns for the rendering culture; null when the EDT has none.</summary>
        public string FormatOf(string edtName) => string.IsNullOrWhiteSpace(edtName) ? null : _edt(edtName.Trim())?.FormatString(Culture);

        // CustomPropertiesHelper.TryParseCustomPropertyEDTValue: exactly Table.Field.
        private EdtFormat FieldFormat(string value)
        {
            string[] parts = (value ?? string.Empty).Split(new[] { '.' }, StringSplitOptions.RemoveEmptyEntries);
            return parts.Length == 2 ? _field(parts[0], parts[1]) : null;
        }

        // ExtendedDataTypeFormatStep.AddFormatValue: every run of the textbox, unless it has a format already.
        private void SetFormat(XElement textbox, XNamespace ns, string format)
        {
            foreach (XElement run in textbox.Elements(ns + "Paragraphs").Elements(ns + "Paragraph").Elements(ns + "TextRuns").Elements(ns + "TextRun"))
            {
                XElement style = StyleOf(run, ns);
                XElement existing = style.Element(ns + "Format");
                if (existing == null) style.Add(new XElement(ns + "Format", format));
                else if (string.IsNullOrEmpty(existing.Value)) existing.Value = format;
                else continue;
                Formats++;
            }
        }

        // ExtendedDataTypeTextAlignStep.AddTextAlignValue: every paragraph, unless aligned other than General.
        private void SetTextAlign(XElement textbox, XNamespace ns, string align)
        {
            foreach (XElement paragraph in textbox.Elements(ns + "Paragraphs").Elements(ns + "Paragraph"))
            {
                XElement style = StyleOf(paragraph, ns);
                XElement existing = style.Element(ns + "TextAlign");
                if (existing == null) style.Add(new XElement(ns + "TextAlign", align));
                else if (string.Equals(existing.Value, "General", StringComparison.OrdinalIgnoreCase)) existing.Value = align;
                else continue;
                Alignments++;
            }
        }

        private static XElement StyleOf(XElement owner, XNamespace ns)
        {
            XElement style = owner.Element(ns + "Style");
            if (style == null) owner.Add(style = new XElement(ns + "Style"));
            return style;
        }
    }
}
