using System.Xml;
using D365KnowledgeBase.Reports;

namespace D365SSRSTool.Tests;

/// <summary>D365KnowledgeBase.Reports: where a textbox lands and what it is made of.</summary>
public sealed class RdlTextboxTests
{
    private const string Rdl2008 = "http://schemas.microsoft.com/sqlserver/reporting/2008/01/reportdefinition";
    private const string Rdl2016 = "http://schemas.microsoft.com/sqlserver/reporting/2016/01/reportdefinition";

    private static XmlDocument Report2008() => Load($"<Report xmlns='{Rdl2008}'><Body><Height>2in</Height></Body><Width>6.5in</Width></Report>");

    private static XmlDocument Report2016() => Load(
        $"<Report xmlns='{Rdl2016}'><ReportSections><ReportSection><Body><ReportItems /><Height>2in</Height></Body></ReportSection></ReportSections></Report>");

    private static XmlDocument Load(string xml)
    {
        var doc = new XmlDocument();
        doc.LoadXml(xml);
        return doc;
    }

    private static XmlNamespaceManager Ns(XmlDocument doc)
    {
        var nsm = new XmlNamespaceManager(doc.NameTable);
        nsm.AddNamespace("r", doc.DocumentElement!.NamespaceURI);
        return nsm;
    }

    [Fact]
    public void In_the_2008_schema_the_textbox_goes_into_Report_Body_with_new_ReportItems_first()
    {
        XmlDocument doc = Report2008();

        new RdlTextbox("Title", "=Labels!@SYS7149").AddTo(doc);

        XmlNode? items = doc.SelectSingleNode("/r:Report/r:Body/r:ReportItems", Ns(doc));
        Assert.NotNull(items);
        Assert.Same(items, items.ParentNode!.FirstChild);
        Assert.Equal("=Labels!@SYS7149",
                     doc.SelectSingleNode("//r:Textbox[@Name='Title']/r:Paragraphs/r:Paragraph/r:TextRuns/r:TextRun/r:Value", Ns(doc))?.InnerText);
    }

    [Fact]
    public void From_2010_on_the_textbox_goes_into_the_section_body_in_the_document_namespace()
    {
        XmlDocument doc = Report2016();

        new RdlTextbox("Title", "Hello").AddTo(doc);

        XmlNode? box = doc.SelectSingleNode("/r:Report/r:ReportSections/r:ReportSection/r:Body/r:ReportItems/r:Textbox", Ns(doc));
        Assert.NotNull(box);
        Assert.Equal(Rdl2016, box.NamespaceURI);
    }

    [Fact]
    public void Position_size_and_font_are_written_where_the_designer_writes_them()
    {
        XmlDocument doc = Report2016();
        var box = new RdlTextbox("Title", "Hello") { Top = "0.58333in", Left = RdlTextbox.Inches(2.42708), Height = "0.70833in", Width = "4.17083in" };
        box.TextStyle.FontSize = "30pt";
        box.TextStyle.Bold = true;

        box.AddTo(doc);

        XmlNamespaceManager ns = Ns(doc);
        XmlNode textbox = doc.SelectSingleNode("//r:Textbox[@Name='Title']", ns)!;
        Assert.Equal(["CanGrow", "KeepTogether", "Paragraphs", "rd:DefaultName", "Top", "Left", "Height", "Width", "Style"],
                     textbox.ChildNodes.Cast<XmlNode>().Select(n => n.Name));
        Assert.Equal("2.42708in", textbox.SelectSingleNode("r:Left", ns)?.InnerText);
        Assert.Equal("30pt", textbox.SelectSingleNode("r:Paragraphs/r:Paragraph/r:TextRuns/r:TextRun/r:Style/r:FontSize", ns)?.InnerText);
        Assert.Equal("Bold", textbox.SelectSingleNode("r:Paragraphs/r:Paragraph/r:TextRuns/r:TextRun/r:Style/r:FontWeight", ns)?.InnerText);
    }

    [Fact]
    public void A_name_already_used_anywhere_in_the_report_is_refused()
    {
        XmlDocument doc = Report2016();
        new RdlTextbox("Title", "One").AddTo(doc);

        Assert.Throws<InvalidOperationException>(() => new RdlTextbox("Title", "Two").AddTo(doc));
    }

    [Fact]
    public void A_report_without_body_is_refused()
    {
        XmlDocument doc = Load($"<Report xmlns='{Rdl2016}' />");

        Assert.Throws<InvalidOperationException>(() => new RdlTextbox("Title", "x").AddTo(doc));
    }

    [Theory]
    [InlineData(2.42708, "2.42708in")]
    [InlineData(3, "3in")]
    [InlineData(0.123456, "0.12346in")]
    public void Inches_are_written_like_the_designer(double value, string expected)
    {
        Assert.Equal(expected, RdlTextbox.Inches(value));
    }
}
