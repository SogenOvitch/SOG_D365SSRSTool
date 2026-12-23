using System.Globalization;
using System.Linq;
using System.Xml.Linq;
using D365KnowledgeBase.Reports;
using D365SSRSTool.Engine.Preview;
using Xunit;
using static D365SSRSTool.Engine.Tests.ServerRdl;

namespace D365SSRSTool.Engine.Tests
{
    /// <summary>The RDCE steps the report server runs before each render: culture, EDT format and alignment.</summary>
    public sealed class ReportServerStepsTests
    {
        private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");
        private static readonly EdtFormat Amount = new EdtFormat { Kind = EdtFormatKind.Real, NoOfDecimals = 2, Alignment = "Right" };

        private static ReportServerSteps Steps() =>
            new ReportServerSteps(edt => edt == "AmountMST" ? Amount : null,
                                  (table, field) => table == "CustInvoiceJour" && field == "InvoiceAmount" ? Amount : null,
                                  German);

        private static XDocument Apply(ReportServerSteps steps, params XElement[] items)
        {
            XDocument doc = XDocument.Parse(Report(Parts(), items));
            steps.Apply(doc);
            return doc;
        }

        private static XElement Box(XDocument doc, string name) =>
            doc.Descendants(Ns + "Textbox").Single(t => (string)t.Attribute("Name") == name);

        private static string RunStyle(XElement box, string property) =>
            (string)box.Descendants(Ns + "TextRun").Single().Element(Ns + "Style")?.Element(Ns + property);

        private static string ParagraphStyle(XElement box, string property) =>
            (string)box.Descendants(Ns + "Paragraph").Single().Element(Ns + "Style")?.Element(Ns + property);

        [Fact]
        public void Text_runs_get_the_rendering_culture_unless_they_name_one()
        {
            XDocument doc = Apply(Steps(),
                Textbox("A", "x"),
                Textbox("B", "y", runStyle: Style(Element("Language", "en-US"))));

            Assert.Equal("de-DE", RunStyle(Box(doc, "A"), "Language"));
            Assert.Equal("en-US", RunStyle(Box(doc, "B"), "Language"));
        }

        [Fact]
        public void A_textbox_naming_its_field_gets_the_EDT_format_where_its_run_has_none()
        {
            ReportServerSteps steps = Steps();
            XDocument doc = Apply(steps,
                Textbox("Amount", "=Fields!InvoiceAmount.Value", customProperties: Custom("AXEDTFormat", "CustInvoiceJour.InvoiceAmount")),
                Textbox("Kept", "=Fields!InvoiceAmount.Value", runStyle: Style(Element("Format", "N0")),
                        customProperties: Custom("AXEDTFormat", "CustInvoiceJour.InvoiceAmount")),
                Textbox("Unknown", "=Fields!X.Value", customProperties: Custom("AXEDTFormat", "CustInvoiceJour.Other")),
                Textbox("NotTableField", "=Fields!X.Value", customProperties: Custom("AXEDTFormat", "InvoiceAmount")));

            string expected = Amount.FormatString(German);
            Assert.False(string.IsNullOrEmpty(expected));
            Assert.Equal(expected, RunStyle(Box(doc, "Amount"), "Format"));
            Assert.Equal("N0", RunStyle(Box(doc, "Kept"), "Format"));
            Assert.Null(RunStyle(Box(doc, "Unknown"), "Format"));
            Assert.Null(RunStyle(Box(doc, "NotTableField"), "Format"));
            Assert.Equal(1, steps.Formats);
            Assert.Equal(expected, steps.FormatOf(" AmountMST "));
            Assert.Null(steps.FormatOf("Name"));
        }

        [Fact]
        public void The_EDT_alignment_replaces_General_but_not_an_alignment_chosen()
        {
            ReportServerSteps steps = Steps();
            XDocument doc = Apply(steps,
                Textbox("None", "1", customProperties: Custom("AXEDTTextAlign", "CustInvoiceJour.InvoiceAmount")),
                Textbox("General", "1", paragraphStyle: Style(Element("TextAlign", "General")),
                        customProperties: Custom("AXEDTTextAlign", "CustInvoiceJour.InvoiceAmount")),
                Textbox("Center", "1", paragraphStyle: Style(Element("TextAlign", "Center")),
                        customProperties: Custom("AXEDTTextAlign", "CustInvoiceJour.InvoiceAmount")));

            Assert.Equal("Right", ParagraphStyle(Box(doc, "None"), "TextAlign"));
            Assert.Equal("Right", ParagraphStyle(Box(doc, "General"), "TextAlign"));
            Assert.Equal("Center", ParagraphStyle(Box(doc, "Center"), "TextAlign"));
            Assert.Equal(2, steps.Alignments);
        }
    }
}
