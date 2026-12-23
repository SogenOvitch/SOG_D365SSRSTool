using System.Linq;
using System.Xml.Linq;
using D365SSRSTool.Engine.Reports;
using Xunit;
using static D365SSRSTool.Engine.Tests.ServerRdl;

namespace D365SSRSTool.Engine.Tests
{
    /// <summary>The schema check of a design before it is saved: the report definition schema of its version.</summary>
    public sealed class RdlSchemaValidatorTests
    {
        private static string Positioned(params XElement[] extra)
        {
            XElement title = Textbox("Title", "=Labels!@SYS7149");
            title.Add(new XElement(Ns + "Top", "0.1in"), new XElement(Ns + "Left", "0.1in"),
                      new XElement(Ns + "Height", "0.25in"), new XElement(Ns + "Width", "2in"), extra);
            return Report(Parts(), title);
        }

        [Fact]
        public void A_well_formed_2016_report_is_valid_against_the_2016_schema()
        {
            Assert.Empty(RdlSchemaValidator.Validate(Positioned(), out string schema));
            Assert.Equal(Ns.NamespaceName, schema);
        }

        [Fact]
        public void An_element_the_schema_does_not_have_is_an_error_with_its_line()
        {
            string error = Assert.Single(RdlSchemaValidator.Validate(Positioned(new XElement(Ns + "Bogus", "1")), out _));
            Assert.Matches(@"^\(line \d+, \d+\) .*Bogus", error);
        }

        [Fact]
        public void A_size_is_a_string_to_the_schema_so_the_editor_checks_sizes_itself()
        {
            string rdl = Positioned().Replace("<Top>0.1in</Top>", "<Top>tall</Top>");
            Assert.Empty(RdlSchemaValidator.Validate(rdl, out _));
        }

        [Fact]
        public void The_designer_elements_are_left_to_the_schema()
        {
            Assert.Empty(RdlSchemaValidator.Validate(Positioned(new XElement(Rd + "DefaultName", "Textbox1")), out _));
        }

        [Fact]
        public void A_namespace_with_no_schema_is_not_checked()
        {
            Assert.Empty(RdlSchemaValidator.Validate("<Report xmlns=\"urn:other\"><Bogus /></Report>", out string schema));
            Assert.Null(schema);
            Assert.Contains("http://schemas.microsoft.com/sqlserver/reporting/2008/01/reportdefinition", RdlSchemaValidator.Namespaces.ToList());
        }
    }
}
