using D365KnowledgeBase.Reports;

namespace D365SSRSTool.Tests;

/// <summary>D365KnowledgeBase.Reports: the designs of an AxReport file, and a few more model parts the viewer reads.</summary>
public sealed class AxReportFileTests
{
    [Fact]
    public void Designs_are_read_with_their_kind_and_the_precision_designs_with_their_text()
    {
        string rdl = TestRdl.Report2016(string.Empty, TestRdl.Textbox("T", "a < b"));

        AxReportFile file = AxReportFile.Parse(TestRdl.AxReport("SalesInvoice", ("Report", rdl), ("Auto", null), ("Empty", "")));

        Assert.Equal("SalesInvoice", file.Name);
        Assert.Equal(new[] { "Report:True", "Auto:False", "Empty:True" }, file.Designs.Select(d => $"{d.Name}:{d.IsPrecisionDesign}"));
        Assert.Equal(rdl, file.Designs[0].Text);
        Assert.Null(file.Designs[1].Text);
        Assert.Equal(string.Empty, file.Designs[2].Text);
    }

    [Fact]
    public void Line_breaks_in_the_text_come_back_as_the_metadata_api_gives_them()
    {
        string rdl = TestRdl.Report2016(string.Empty, TestRdl.Textbox("T", "x")).Replace("<DataSets>", "\r\n<DataSets>");

        AxReportFile file = AxReportFile.Parse(TestRdl.AxReport("R", ("Report", rdl)));

        Assert.Equal(rdl.Replace("\r\n", "\n"), file.Designs[0].Text);
    }

    [Fact]
    public void A_file_on_disk_is_read_the_same_way()
    {
        using var folder = new FakePackagesFolder();
        string path = folder.WriteReport("Pkg", "Model", "R", TestRdl.AxReport("R", ("Report", "<Report />")));

        AxReportFile file = AxReportFile.Read(path);

        Assert.Equal(path, file.Path);
        Assert.Equal("<Report />", Assert.Single(file.Designs).Text);
    }

    [Fact]
    public void The_tablix_corner_is_read_row_by_row()
    {
        RdlTablix tablix = RdlDocument.Parse(TestRdl.Report2016(TestRdl.DataSet("Lines", "Id"), TestRdl.Tablix("Grid", "Lines", "a", "b")))
            .FindItem("Grid")!.AsTablix()!;

        RdlTablixCell corner = Assert.Single(Assert.Single(tablix.CornerRows));
        Assert.Equal("Corner", corner.Content!.Name);
    }

    [Fact]
    public void An_embedded_image_gives_its_bytes()
    {
        string report = TestRdl.Report2016(string.Empty, string.Empty)
            .Replace("</Report>", "<EmbeddedImages><EmbeddedImage Name=\"Logo\"><MIMEType>image/png</MIMEType><ImageData>AQID</ImageData></EmbeddedImage></EmbeddedImages></Report>");

        RdlEmbeddedImage image = RdlDocument.Parse(report).FindEmbeddedImage("logo")!;

        Assert.Equal("image/png", image.MimeType);
        Assert.Equal(new byte[] { 1, 2, 3 }, image.Data);
    }

    [Fact]
    public void The_report_elements_datasets_and_parameters_are_read_with_groups_flattened()
    {
        AxReportFile file = AxReportFile.Parse(TestRdl.AxReportWith("R",
            TestRdl.AxDataSet("Lines", "Id", "Amount:System.Double", "ItemName()") + TestRdl.AxDataSet("Totals", "Total:System.Decimal"),
            TestRdl.AxParameter("AX_PartitionKey", hidden: true) +
            TestRdl.AxParameterGroup("GroupOn", TestRdl.AxParameter("ByGroup", "System.Boolean"),
                                     TestRdl.AxParameterGroup("Inner", TestRdl.AxParameter("Deep", "System.Int32"))) +
            TestRdl.AxParameter("FromDate", "System.DateTime"),
            ("Report", "<Report />")));

        Assert.Equal(new[] { "Lines", "Totals" }, file.DataSets.Select(d => d.Name));
        AxReportDataSetEntry lines = file.DataSets[0];
        Assert.Equal(AxReportDataSetEntry.ReportDataProvider, lines.DataSourceType);
        Assert.Equal("SELECT * FROM Dp.LinesTmp", lines.Query);
        Assert.Equal(new[] { "Id:System.String:False", "Amount:System.Double:False", "ItemName:System.String:True" },
                     lines.Fields.Select(f => $"{f.Name}:{f.TypeName}:{f.IsCalculated}"));
        Assert.Null(lines.Fields[0].DataType);
        Assert.Equal("LinesTmp.1.Amount", lines.Fields[1].Alias);
        Assert.Equal(new[] { "AX_PartitionKey::System.String:True", "ByGroup:GroupOn:System.Boolean:False", "Deep:Inner:System.Int32:False",
                             "FromDate::System.DateTime:False" },
                     file.Parameters.Select(p => $"{p.Name}:{p.Group}:{p.TypeName}:{p.IsHidden}"));
        Assert.Equal("<Report />", Assert.Single(file.Designs).Text);
    }

    [Fact]
    public void A_parameters_properties_and_default_are_read_as_the_metadata_api_reads_them()
    {
        const string unbound = "<AxReportParameterBase xmlns=\"\" i:type=\"AxReportParameter\"><Name>ToDate</Name><DataType>System.DateTime</DataType>" +
                               "<MultiValue>true</MultiValue><Nullable>true</Nullable><PromptString>@SYS312576</PromptString><UserVisibility>Internal</UserVisibility>" +
                               "<DefaultValue xmlns=\"\" i:type=\"AxReportUnboundDefault\"><Name>UnboundDefault</Name><Value>=Today</Value></DefaultValue><Values /></AxReportParameterBase>";
        const string databound = "<AxReportParameterBase xmlns=\"\" i:type=\"AxReportParameter\"><Name>FromDate</Name>" +
                                 "<DefaultValue xmlns=\"\" i:type=\"AxReportDataboundDefault\"><Name>DataboundDefault</Name><DataSet>GetDefaultYear</DataSet>" +
                                 "<DefaultValue>StartDate</DefaultValue></DefaultValue><Values /></AxReportParameterBase>";

        AxReportFile file = AxReportFile.Parse(TestRdl.AxReportWith("R", string.Empty,
            unbound + databound + TestRdl.AxParameter("AX_PartitionKey", hidden: true), ("Report", "<Report />")));

        AxReportParameterEntry toDate = file.Parameters[0], fromDate = file.Parameters[1], partition = file.Parameters[2];
        Assert.Equal(("Internal", false, true, true, "=Today", (string?)null), (toDate.UserVisibility, toDate.AllowBlank, toDate.Nullable, toDate.MultiValue, toDate.DefaultValue, toDate.DefaultDataSet));
        Assert.Equal((AxReportParameterEntry.VisibleValue, false, false, (string?)null, "GetDefaultYear", "StartDate"),
                     (fromDate.UserVisibility, fromDate.AllowBlank, fromDate.MultiValue, fromDate.DefaultValue, fromDate.DefaultDataSet, fromDate.DefaultField));
        Assert.Equal(("Hidden", true, true, (string?)null, (string?)null), (partition.UserVisibility, partition.IsHidden, partition.AllowBlank, partition.DefaultValue, partition.DefaultDataSet));
        Assert.False(toDate.IsHidden);
    }
}
