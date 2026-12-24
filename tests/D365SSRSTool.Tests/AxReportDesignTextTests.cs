using System.Text;
using D365KnowledgeBase.Reports;

namespace D365SSRSTool.Tests;

/// <summary>D365KnowledgeBase.Reports <see cref="AxReportDesignText"/>: a design's RDL written back into the AxReport file, nothing else touched.</summary>
public sealed class AxReportDesignTextTests : IDisposable
{
    private readonly FakePackagesFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    // As Visual Studio writes it: tabs, the RDL escaped with &lt; &gt; &amp;, quotes as they are.
    private static string File(string lineBreak, string reportText, string otherText) =>
        "<?xml version=\"1.0\" encoding=\"utf-8\"?>\r\n<AxReport xmlns:i=\"http://www.w3.org/2001/XMLSchema-instance\" xmlns=\"Microsoft.Dynamics.AX.Metadata.V2\">\r\n" +
        "\t<Name>Invoice</Name>\r\n\t<Designs>\r\n" +
        "\t\t<AxReportDesign xmlns=\"\"\r\n\t\t\ti:type=\"AxReportAutoDesign\">\r\n\t\t\t<Name>Auto</Name>\r\n\t\t\t<Caption>@SYS1</Caption>\r\n\t\t</AxReportDesign>\r\n" +
        "\t\t<AxReportDesign xmlns=\"\"\r\n\t\t\ti:type=\"AxReportPrecisionDesign\">\r\n\t\t\t<Name>Report</Name>\r\n" +
        $"\t\t\t<Text>{reportText.Replace("\n", lineBreak)}</Text>\r\n\t\t</AxReportDesign>\r\n" +
        "\t\t<AxReportDesign xmlns=\"\"\r\n\t\t\ti:type=\"AxReportPrecisionDesign\">\r\n\t\t\t<Name>ReportCopy</Name>\r\n" +
        $"\t\t\t<Text>{otherText.Replace("\n", lineBreak)}</Text>\r\n\t\t</AxReportDesign>\r\n" +
        "\t</Designs>\r\n</AxReport>";

    private const string Stored = "&lt;?xml version=\"1.0\" encoding=\"utf-8\"?&gt;\n&lt;Report&gt;\n  &lt;Value&gt;=\"a\" &amp;amp; \"b\"&lt;/Value&gt;\n&lt;/Report&gt;";
    private const string Rdl = "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<Report>\n  <Value>=\"a\" &amp; \"b\"</Value>\n</Report>";
    private const string Other = "&lt;Report&gt;other&lt;/Report&gt;";

    [Theory]
    [InlineData("\n")]          // saved by Visual Studio
    [InlineData("\r\n")]        // as Microsoft ships it
    public void The_RDL_read_and_written_back_unchanged_gives_the_same_file(string lineBreak)
    {
        string file = File(lineBreak, Stored, Other);
        string rdl = AxReportFile.Parse(file).Designs.Single(d => d.Name == "Report").Text;

        Assert.Equal(Rdl, rdl);
        Assert.Equal(file, AxReportDesignText.Replace(file, "Report", rdl));
    }

    [Fact]
    public void Only_the_text_of_that_design_changes()
    {
        string file = File("\r\n", Stored, Other);
        string edited = Rdl.Replace("=\"a\"", "=Fields!Name.Value");

        string written = AxReportDesignText.Replace(file, "report", edited);

        Assert.Equal(File("\r\n", Stored.Replace("=\"a\"", "=Fields!Name.Value"), Other), written);
        AxReportFile read = AxReportFile.Parse(written);
        Assert.Equal(edited, read.Designs.Single(d => d.Name == "Report").Text);
        Assert.Equal("<Report>other</Report>", read.Designs.Single(d => d.Name == "ReportCopy").Text);
    }

    [Fact]
    public void Carriage_returns_are_written_as_references_so_the_RDL_reads_back_the_same()
    {
        string written = AxReportDesignText.Replace(File("\n", Stored, Other), "Report", "<Report>\r\n  a\rb\n</Report>");

        Assert.Contains("<Text>&lt;Report&gt;&#xD;\n  a&#xD;b\n&lt;/Report&gt;</Text>", written);
        Assert.Equal("<Report>\r\n  a\rb\n</Report>", AxReportFile.Parse(written).Designs.Single(d => d.Name == "Report").Text);
    }

    [Fact]
    public void A_design_the_file_does_not_have_is_refused()
    {
        string file = File("\n", Stored, Other);
        Assert.Throws<InvalidOperationException>(() => AxReportDesignText.Replace(file, "Missing", Rdl));
        Assert.Throws<InvalidOperationException>(() => AxReportDesignText.Replace(file, "Auto", Rdl));      // an auto design: no Text
    }

    /// <summary>The file's text without the element of a design, nor the line break and indentation before it.</summary>
    internal static string Without(string file, string design)
    {
        System.Text.RegularExpressions.Match element = System.Text.RegularExpressions.Regex.Matches(file, @"\s*<AxReportDesign\b(?s:.*?)</AxReportDesign>")
            .Single(m => m.Value.Contains($"<Name>{design}</Name>", StringComparison.Ordinal));
        return file.Remove(element.Index, element.Length);
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void A_design_duplicated_is_its_element_again_under_the_new_name(string lineBreak)
    {
        string file = File(lineBreak, Stored, Other);

        string written = AxReportDesignText.Duplicate(file, "report", "Variant");

        Assert.Equal(["Auto", "Report", "Variant", "ReportCopy"], AxReportFile.Parse(written).Designs.Select(d => d.Name));
        Assert.Equal(Rdl, AxReportFile.Parse(written).Designs[2].Text);
        Assert.Equal(file, Without(written, "Variant"));
        Assert.Contains("</AxReportDesign>\r\n\t\t<AxReportDesign xmlns=\"\"\r\n\t\t\ti:type=\"AxReportPrecisionDesign\">\r\n\t\t\t<Name>Variant</Name>\r\n", written);

        string edited = AxReportDesignText.Duplicate(file, "ReportCopy", "Variant", Rdl);     // the last design, with other RDL
        Assert.Equal(["Auto", "Report", "ReportCopy", "Variant"], AxReportFile.Parse(edited).Designs.Select(d => d.Name));
        Assert.Equal([Rdl, "<Report>other</Report>", Rdl], AxReportFile.Parse(edited).Designs.Skip(1).Select(d => d.Text));
        Assert.Equal(file, Without(edited, "Variant"));
    }

    [Theory]
    [InlineData("Missing", "Variant")]
    [InlineData("Report", "reportcopy")]         // taken, in another case
    [InlineData("Report", "A<B")]
    [InlineData("Report", "")]
    public void A_design_that_cannot_be_duplicated_is_refused(string design, string name) =>
        Assert.Throws<InvalidOperationException>(() => AxReportDesignText.Duplicate(File("\n", Stored, Other), design, name));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Writing_keeps_the_encoding_and_its_byte_order_mark(bool bom)
    {
        _folder.AddModel("Pkg", "Model");
        string path = _folder.WriteReport("Pkg", "Model", "Invoice", string.Empty);
        System.IO.File.WriteAllText(path, File("\n", Stored, Other) + "<!-- é -->", new UTF8Encoding(bom));

        AxReportDesignText.Write(path, "Report", Rdl.Replace("=\"a\"", "=\"é\""));

        byte[] bytes = System.IO.File.ReadAllBytes(path);
        Assert.Equal(bom, bytes.Take(3).SequenceEqual(new byte[] { 0xEF, 0xBB, 0xBF }));
        Assert.Equal("<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<Report>\n  <Value>=\"é\" &amp; \"b\"</Value>\n</Report>",
                     AxReportFile.Read(path).Designs.Single(d => d.Name == "Report").Text);
        Assert.False(System.IO.File.Exists(path + ".saving"));

        AxReportDesignText.WriteDuplicate(path, "Report", "Variant");
        Assert.Equal(new UTF8Encoding().GetString(bytes), Without(new UTF8Encoding().GetString(System.IO.File.ReadAllBytes(path)), "Variant"));   // the mark is read as text here
    }

    /// <summary>On the devbox: each precision design of a sample of reports, written back unchanged, gives the file it was read from.</summary>
    [CorpusFact]
    public void Shipped_and_saved_reports_written_back_unchanged_are_the_same_bytes()
    {
        string root = CorpusFactAttribute.Folder!;
        var paths = Directory.EnumerateDirectories(root)
            .SelectMany(package => Directory.EnumerateDirectories(package))
            .Select(model => Path.Combine(model, "AxReport"))
            .Where(Directory.Exists)
            .SelectMany(folder => Directory.EnumerateFiles(folder, "*.xml"))
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var random = new Random(7);
        List<string> sample = paths.OrderBy(_ => random.Next()).Take(25)
            .Concat(paths.Where(p => p.Contains("SalesInvoice.xml", StringComparison.OrdinalIgnoreCase)))
            .Distinct().ToList();

        int designs = 0;
        foreach (string path in sample)
        {
            byte[] bytes = System.IO.File.ReadAllBytes(path);
            bool bom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
            string file = new UTF8Encoding(bom).GetString(bytes, bom ? 3 : 0, bytes.Length - (bom ? 3 : 0));
            foreach (AxReportDesignEntry design in AxReportFile.Parse(file).Designs.Where(d => d.IsPrecisionDesign && d.Text is not null))
            {
                Assert.True(file == AxReportDesignText.Replace(file, design.Name, design.Text), $"{path} {design.Name}");
                string copied = AxReportDesignText.Duplicate(file, design.Name, "ZzCopy", design.Text);
                Assert.True(file == Without(copied, "ZzCopy") && AxReportFile.Parse(copied).Designs.Single(d => d.Name == "ZzCopy").Text == design.Text, $"{path} {design.Name} duplicated");
                designs++;
            }
        }
        Assert.True(designs > 25, $"{designs} designs in {sample.Count} reports");
    }

    private static IReadOnlyList<RdlEmbeddedImage> Images(params (string Name, string Data)[] images) =>
        RdlDocument.Parse("<Report xmlns=\"http://schemas.microsoft.com/sqlserver/reporting/2016/01/reportdefinition\"><EmbeddedImages>" +
            string.Concat(images.Select(i => $"<EmbeddedImage Name=\"{i.Name}\"><MIMEType>image/png</MIMEType><ImageData>{i.Data}</ImageData></EmbeddedImage>")) +
            "</EmbeddedImages></Report>").EmbeddedImages;

    // As the metadata API writes one.
    private static string Stored1(string name, string data) =>
        "\r\n\t\t<AxReportEmbeddedImage xmlns=\"\">\r\n\t\t\t<Name xmlns=\"Microsoft.Dynamics.AX.Metadata.V2\">" + name +
        "</Name>\r\n\t\t\t<Base64Data xmlns=\"Microsoft.Dynamics.AX.Metadata.V2\">" + data +
        "</Base64Data>\r\n\t\t\t<MimeType xmlns=\"Microsoft.Dynamics.AX.Metadata.V2\">image/png</MimeType>\r\n\t\t</AxReportEmbeddedImage>";

    [Theory]
    [InlineData("")]                                  // no element at all
    [InlineData("\r\n\t<EmbeddedImages />")]          // as a new report has it
    public void The_first_pictures_go_after_the_designs(string none)
    {
        string plain = File("\n", Stored, Other);
        string expected = plain.Replace("\t</Designs>", "\t</Designs>\r\n\t<EmbeddedImages>" + Stored1("logo", "AAEC") + Stored1("seal", "AwQF") + "\r\n\t</EmbeddedImages>");

        string written = AxReportDesignText.AddImages(plain.Replace("\t</Designs>", "\t</Designs>" + none), Images(("logo", "AAEC"), ("seal", "AwQF")));

        Assert.Equal(expected, written);
        AxReportEmbeddedImageEntry logo = AxReportFile.Parse(written).EmbeddedImages[0];
        Assert.Equal(("logo", "image/png"), (logo.Name, logo.MimeType));
        Assert.Equal([0, 1, 2], logo.Data);
    }

    [Fact]
    public void Only_the_pictures_the_report_has_not_are_added()
    {
        string file = AxReportDesignText.AddImages(File("\n", Stored, Other), Images(("logo", "AAEC")));
        Assert.Same(file, AxReportDesignText.AddImages(file, Images(("LOGO", "AwQF"))));           // the report's own stays
        Assert.Equal(file.Replace("\r\n\t</EmbeddedImages>", Stored1("seal", "AwQF") + "\r\n\t</EmbeddedImages>"),
                     AxReportDesignText.AddImages(file, Images(("Logo", "BgcI"), ("seal", "AwQF"))));
    }
}
