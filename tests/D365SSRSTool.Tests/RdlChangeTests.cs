using System.Xml;
using D365KnowledgeBase.Reports;

namespace D365SSRSTool.Tests;

/// <summary>D365KnowledgeBase.Reports <see cref="RdlChange"/>: the edits of a design, undone to the very text it was read from.</summary>
public sealed class RdlChangeTests
{
    private const string Rdl =
        "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n" +
        "<Report xmlns=\"http://schemas.microsoft.com/sqlserver/reporting/2016/01/reportdefinition\" xmlns:rd=\"http://schemas.microsoft.com/SQLServer/reporting/reportdesigner\">\n" +
        "  <ReportSections>\n" +
        "    <ReportSection>\n" +
        "      <Body>\n" +
        "        <ReportItems>\n" +
        "          <Textbox Name=\"Title\">\n" +
        "            <Paragraphs>\n" +
        "              <Paragraph>\n" +
        "                <TextRuns>\n" +
        "                  <TextRun>\n" +
        "                    <Value>=Labels!@SYS7149 &amp; \"x\"</Value>\n" +
        "                    <Style />\n" +
        "                  </TextRun>\n" +
        "                </TextRuns>\n" +
        "              </Paragraph>\n" +
        "            </Paragraphs>\n" +
        "            <Top>0.1in</Top>\n" +
        "            <Left>0.2in</Left>\n" +
        "            <Height>0.3in</Height>\n" +
        "            <Width>2in</Width>\n" +
        "          </Textbox>\n" +
        "        </ReportItems>\n" +
        "        <Height>2in</Height>\n" +
        "      </Body>\n" +
        "      <Width>6in</Width>\n" +
        "    </ReportSection>\n" +
        "  </ReportSections>\n" +
        "</Report>";

    private static (RdlDocument Document, RdlReportItem Title) Open()
    {
        RdlDocument document = RdlDocument.Parse(Rdl);
        return (document, document.FindItem("Title"));
    }

    [Fact]
    public void A_text_set_then_undone_writes_the_text_read()
    {
        (RdlDocument document, RdlReportItem title) = Open();
        RdlChange change = RdlChange.SetText(title.TextRuns[0].ValueElement, "=Fields!Name.Value & \"<b>\"")!;

        Assert.Contains("<Value>=Fields!Name.Value &amp; \"&lt;b&gt;\"</Value>", document.ToText());
        Assert.Equal("=Labels!@SYS7149 & \"x\"", change.OldText);

        change.Undo();
        Assert.Equal(Rdl, document.ToText());
        change.Redo();
        Assert.Equal("=Fields!Name.Value & \"<b>\"", title.TextRuns[0].Value);
    }

    [Fact]
    public void The_same_text_again_is_no_change()
    {
        (_, RdlReportItem title) = Open();
        Assert.Null(RdlChange.SetText(title.TextRuns[0].ValueElement, "=Labels!@SYS7149 & \"x\""));
        Assert.Null(RdlChange.SetProperty(title.Element, "Top", "0.1in"));
    }

    [Fact]
    public void A_property_that_exists_has_its_text_set()
    {
        (RdlDocument document, RdlReportItem title) = Open();
        RdlChange change = RdlChange.SetProperty(title.Element, "Top", "1.25in")!;

        Assert.Equal("1.25in", title.Top);
        Assert.Contains("            <Top>1.25in</Top>\n", document.ToText());
        change.Undo();
        Assert.Equal(Rdl, document.ToText());
    }

    [Fact]
    public void A_missing_property_is_created_on_its_own_line_indented_as_its_siblings()
    {
        (RdlDocument document, RdlReportItem title) = Open();
        RdlChange change = RdlChange.SetProperty(title.Element, "Style/FontWeight", "Bold")!;

        Assert.Null(change.OldText);
        Assert.Equal("Bold", title.Style.FontWeight);
        Assert.Contains(
            "            <Width>2in</Width>\n" +
            "            <Style>\n" +
            "              <FontWeight>Bold</FontWeight>\n" +
            "            </Style>\n" +
            "          </Textbox>", document.ToText());

        change.Undo();
        Assert.Equal(Rdl, document.ToText());
        change.Redo();
        Assert.Equal("Bold", title.Style.FontWeight);
    }

    [Fact]
    public void A_property_under_an_empty_element_leaves_it_empty_once_undone()
    {
        (RdlDocument document, RdlReportItem title) = Open();
        RdlChange change = RdlChange.SetProperty(title.TextRuns[0].Element, "Style/Format", "N2")!;

        Assert.Contains("<Style>\n                      <Format>N2</Format>\n                    </Style>", document.ToText());
        change.Undo();
        Assert.Equal(Rdl, document.ToText());                 // <Style /> again, not <Style></Style>
    }

    [Fact]
    public void A_removed_property_goes_with_its_line_and_comes_back_on_undo()
    {
        (RdlDocument document, RdlReportItem title) = Open();
        RdlChange change = RdlChange.SetProperty(title.Element, "Left", null)!;

        Assert.Null(title.Left);
        Assert.Contains("            <Top>0.1in</Top>\n            <Height>0.3in</Height>\n", document.ToText());
        change.Undo();
        Assert.Equal(Rdl, document.ToText());
    }

    [Fact]
    public void The_last_property_removed_leaves_its_parent_without_a_blank_line_and_undo_puts_it_back()
    {
        (RdlDocument document, RdlReportItem title) = Open();
        RdlChange added = RdlChange.SetProperty(title.TextRuns[0].Element, "Style/Format", "N2")!;
        string withFormat = document.ToText();

        RdlChange removed = RdlChange.SetProperty(title.TextRuns[0].Element, "Style/Format", null)!;
        Assert.Contains("<Value>=Labels!@SYS7149 &amp; \"x\"</Value>\n                    <Style></Style>\n", document.ToText());

        removed.Undo();
        Assert.Equal(withFormat, document.ToText());
        added.Undo();
        Assert.Equal(Rdl, document.ToText());
    }

    [Fact]
    public void A_property_created_in_an_RDL_on_one_line_is_written_on_that_line()
    {
        RdlDocument document = RdlDocument.Parse(Rdl.Replace("\n", string.Empty).Replace("  ", string.Empty));
        RdlReportItem title = document.FindItem("Title");

        RdlChange.SetProperty(title.TextRuns[0].Element, "Style/Format", "N2");

        Assert.Contains("<Style><Format>N2</Format></Style></TextRun>", document.ToText());
    }

    [Fact]
    public void Changes_undone_in_reverse_order_restore_the_text()
    {
        (RdlDocument document, RdlReportItem title) = Open();
        var changes = new[]
        {
            RdlChange.SetProperty(title.Element, "Top", "2in")!,
            RdlChange.SetProperty(title.Element, "Style/Color", "Red")!,
            RdlChange.SetProperty(title.Element, "Style/FontWeight", "Bold")!,
            RdlChange.SetText(title.TextRuns[0].ValueElement, "Total")!,
            RdlChange.SetProperty(title.Element, "Width", null)!,
        };
        string edited = document.ToText();

        foreach (RdlChange change in changes.Reverse()) change.Undo();
        Assert.Equal(Rdl, document.ToText());
        foreach (RdlChange change in changes) change.Redo();
        Assert.Equal(edited, document.ToText());
    }

    [Fact]
    public void An_element_holding_elements_has_no_text_to_set()
    {
        (_, RdlReportItem title) = Open();
        Assert.Throws<InvalidOperationException>(() => RdlChange.SetText(title.Element, "x"));
    }
    [Fact]
    public void An_item_added_is_indented_as_its_siblings_and_undone_to_the_text_read()
    {
        (RdlDocument document, RdlReportItem title) = Open();
        string read = document.ToText();
        XmlElement items = (XmlElement)title.Element.ParentNode!;
        XmlElement box = document.Xml.CreateElement("Rectangle", items.NamespaceURI);
        box.SetAttribute("Name", "Box");
        foreach (var (name, value) in new[] { ("Top", "1in"), ("Left", "0in") })
            box.AppendChild(document.Xml.CreateElement(name, items.NamespaceURI))!.InnerText = value;

        RdlChange change = RdlChange.AddElement(items, box);

        Assert.Contains(
            "          </Textbox>\n" +
            "          <Rectangle Name=\"Box\">\n" +
            "            <Top>1in</Top>\n" +
            "            <Left>0in</Left>\n" +
            "          </Rectangle>\n" +
            "        </ReportItems>", document.ToText());
        change.Undo();
        Assert.Equal(read, document.ToText());
        change.Redo();
        Assert.NotNull(document.FindItem("Box"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void An_element_inserted_beside_a_sibling_is_indented_as_it_and_undone_to_the_text_read(bool after)
    {
        (RdlDocument document, RdlReportItem title) = Open();
        string read = document.ToText();
        XmlElement left = (XmlElement)title.Element.SelectSingleNode("*[local-name()='Left']")!;
        XmlElement padding = document.Xml.CreateElement("Style", left.NamespaceURI);
        padding.AppendChild(document.Xml.CreateElement("PaddingTop", left.NamespaceURI))!.InnerText = "2pt";

        RdlChange change = RdlChange.InsertElement(left, padding, after);

        string inserted = "            <Style>\n              <PaddingTop>2pt</PaddingTop>\n            </Style>\n";
        Assert.Contains(after
            ? "            <Left>0.2in</Left>\n" + inserted + "            <Height>"
            : "            <Top>0.1in</Top>\n" + inserted + "            <Left>0.2in</Left>\n", document.ToText());
        change.Undo();
        Assert.Equal(read, document.ToText());
        change.Redo();
        Assert.Contains(inserted, document.ToText());
    }

    [Fact]
    public void An_element_inserted_in_rdl_on_one_line_stays_on_it()
    {
        RdlDocument document = RdlDocument.Parse(Rdl.Replace("\n", string.Empty).Replace("  ", string.Empty));
        XmlElement top = (XmlElement)document.FindItem("Title").Element.SelectSingleNode("*[local-name()='Top']")!;
        string read = document.ToText();

        RdlChange change = RdlChange.InsertElement(top, document.Xml.CreateElement("ZIndex", top.NamespaceURI), after: false);

        Assert.Contains("</Paragraphs><ZIndex /><Top>0.1in</Top>", document.ToText());
        change.Undo();
        Assert.Equal(read, document.ToText());
    }

    [Fact]
    public void An_item_removed_takes_its_line_and_comes_back_on_undo()
    {
        (RdlDocument document, RdlReportItem title) = Open();
        string read = document.ToText();

        RdlChange change = RdlChange.RemoveElement(title.Element);

        Assert.Null(document.FindItem("Title"));
        Assert.Contains("      <Body>\n        <ReportItems></ReportItems>\n", document.ToText());
        change.Undo();
        Assert.Equal(read, document.ToText());
    }


    [Fact]
    public void An_item_renamed_has_its_old_name_back_on_undo()
    {
        (RdlDocument document, RdlReportItem title) = Open();
        string read = document.ToText();

        RdlChange change = RdlChange.SetName(title.Element, "Heading");

        Assert.Equal("Heading", document.FindItem("Heading").Name);
        Assert.Contains("<Textbox Name=\"Heading\">", document.ToText());
        change.Undo();
        Assert.Equal(read, document.ToText());
        change.Redo();
        Assert.NotNull(document.FindItem("Heading"));
        Assert.Null(RdlChange.SetName(title.Element, "Heading"));                                   // nothing to change
        Assert.Throws<ArgumentException>(() => RdlChange.SetName(title.Element, string.Empty));
        Assert.Throws<InvalidOperationException>(() => RdlChange.SetName((XmlElement)title.Element.FirstChild!.NextSibling!, "X"));   // Paragraphs has no name
    }
}
