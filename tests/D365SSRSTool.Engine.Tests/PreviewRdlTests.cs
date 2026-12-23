using System.Globalization;
using System.Linq;
using System.Xml.Linq;
using D365SSRSTool.Engine.Preview;
using Xunit;
using static D365SSRSTool.Engine.Tests.ServerRdl;

namespace D365SSRSTool.Engine.Tests
{
    /// <summary>The preview copy of a server RDL: what LocalReport needs in place of the report server's.</summary>
    public sealed class PreviewRdlTests
    {
        private static readonly ReportServerSteps NoFormats = new ReportServerSteps(_ => null, (_, __) => null, CultureInfo.GetCultureInfo("en-US"));

        private static PreviewRdl Build(string rdl, bool asSubreport = false) =>
            PreviewRdl.Build(rdl, label => label == "@SYS6303" ? "Invoice \"total\"" : null, NoFormats, asSubreport);

        [Fact]
        public void Data_sources_read_local_tables_and_lose_Transaction()
        {
            // With <Transaction>, LocalReport fills only the first dataset of a shared data source.
            string rdl = Report(Parts(
                DataSources(DataSource("AXRDP", "AXREPORTDATAPROVIDER")),
                DataSets(
                    DataSet("HeaderDS", "AXRDP", "SELECT * FROM X.Header", ("InvoiceId", "Header.1.InvoiceId", "System.String")),
                    DataSet("LinesDS", "AXRDP", "SELECT * FROM X.Lines", ("ItemId", "Lines.1.ItemId", "System.String")))));

            XElement source = XDocument.Parse(Build(rdl).Xml).Descendants(Ns + "DataSource").Single();

            Assert.Null(source.Element(Ns + "Transaction"));
            Assert.Equal("System.Data.DataSet", (string)source.Element(Ns + "ConnectionProperties").Element(Ns + "DataProvider"));
        }

        [Fact]
        public void Datasets_list_the_columns_they_read_and_an_enum_provider_names_its_enum()
        {
            string rdl = Report(Parts(
                DataSources(DataSource("AXRDP", "AXREPORTDATAPROVIDER"), DataSource("Enums", "AXENUMDATAPROVIDER", transaction: false)),
                DataSets(
                    DataSet("HeaderDS", "AXRDP", "SELECT * FROM X.Header",
                        ("InvoiceId", "Header.1.InvoiceId", "System.String"),
                        ("Total", null, "System.Decimal"),                                  // calculated: no column
                        ("Printed", "Header.1.Printed:NAME(NoYes)", "System.String")),
                    DataSet("NoYesDS", "Enums", " NoYes ", ("Name", "Name", "System.String"), ("Value", "Value", "System.Int32")))));

            PreviewRdl preview = Build(rdl);

            PreviewDataSet header = preview.DataSets[0];
            Assert.Null(header.EnumName);
            Assert.Equal(new[] { "Header.1.InvoiceId", "Header.1.Printed:NAME(NoYes)" }, header.Columns.Select(c => c.DataField));
            Assert.Equal("NoYes", preview.DataSets[1].EnumName);
        }

        [Fact]
        public void Parameters_get_a_value_of_their_type_and_one_compared_with_a_number_gets_0()
        {
            string rdl = Report(
                Parts(Parameters(
                    Parameter("AX_CompanyName", "String"),
                    Parameter("CreatedTransactionId", "String"),
                    Parameter("Title", "String"),
                    Parameter("ShowTotals", "Boolean"),
                    Parameter("Copies", "Integer"))),
                Textbox("Header", "=IIF(Parameters!CreatedTransactionId.Value = 0, \"all\", \"one\")"));

            PreviewRdl preview = Build(rdl);

            Assert.Equal(new[] { "DAT", "0", "preview", "False", "0" }, preview.Parameters.Select(p => p.Value));
        }

        [Fact]
        public void As_a_subreport_parameters_without_a_default_get_the_chosen_value_as_default()
        {
            string rdl = Report(Parts(Parameters(
                Parameter("Title", "String"),
                Parameter("Copies", "Integer", new XElement(Ns + "DefaultValue", new XElement(Ns + "Values", new XElement(Ns + "Value", "2")))))));

            XDocument doc = XDocument.Parse(Build(rdl, asSubreport: true).Xml);

            string[] defaults = doc.Descendants(Ns + "ReportParameter")
                                   .Select(p => (string)p.Element(Ns + "DefaultValue").Descendants(Ns + "Value").Single())
                                   .ToArray();
            Assert.Equal(new[] { "preview", "2" }, defaults);
            Assert.Equal(Ns + "DefaultValue", doc.Descendants(Ns + "DataType").First().ElementsAfterSelf().First().Name);
        }

        [Fact]
        public void Labels_become_their_text_quoted_inside_an_expression()
        {
            string rdl = Report(Parts(),
                Textbox("Plain", "Labels!@SYS6303"),
                Textbox("Expression", "=LABELS!@SYS6303 & Fields!X.Value"),
                Textbox("Unknown", "=Labels!@SYS99999"));

            PreviewRdl preview = Build(rdl);

            string[] values = XDocument.Parse(preview.Xml).Descendants(Ns + "Value").Select(v => v.Value).ToArray();
            Assert.Equal("Invoice \"total\"", values[0]);
            Assert.Equal("=Invoice \"\"total\"\" & Fields!X.Value", values[1]);
            Assert.Equal("=Labels!@SYS99999", values[2]);
            Assert.Equal(2, preview.LabelsResolved);
            Assert.Equal(new[] { "@SYS99999" }, preview.LabelsUnresolved);
        }

        [Fact]
        public void Subreports_are_listed_by_the_name_they_give()
        {
            string rdl = Report(Parts(),
                new XElement(Ns + "Subreport", new XAttribute("Name", "Prepayment"), new XElement(Ns + "ReportName", " CustPrepayment.Report ")));

            Assert.Equal(new[] { "CustPrepayment.Report" }, Build(rdl).Subreports);
        }
    }
}
