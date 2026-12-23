using D365KnowledgeBase.Reports;
using D365SSRSTool.Contracts;
using D365SSRSTool.Core.Preview;

namespace D365SSRSTool.Tests;

/// <summary>A capture of the X++ helper turned into a data profile of a report.</summary>
public sealed class CaptureImportTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "D365SSRSTool.Tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    /// <summary>Lines (Dp.LinesTmp: Id, Amount, IsApplied as NoYes name and label, Total calculated), Totals (Dp.TotalsTmp), a query dataset.</summary>
    private static AxReportFile Invoice() => AxReportFile.Parse(TestRdl.AxReportWith("Invoice",
        TestRdl.AxDataSet("Lines", "Id", "Amount:System.Double", "IsAppliedName", "IsAppliedLabel", "Total()")
               .Replace("LinesTmp.1.IsAppliedName", "LinesTmp.1.IsApplied:NAME(NoYes)")
               .Replace("LinesTmp.1.IsAppliedLabel", "LinesTmp.1.IsApplied:LABEL(NoYes)") +
        TestRdl.AxDataSet("Totals", "Total:System.Decimal") +
        TestRdl.AxDataSet("Customers", "AccountNum").Replace("<DataSourceType>ReportDataProvider</DataSourceType>", "<DataSourceType>Query</DataSourceType>"),
        TestRdl.AxParameter("Lines_CountryRegionISOCode") + TestRdl.AxParameter("CreatedTransactionId", "System.Int64") + TestRdl.AxParameter("Other"),
        ("Report", "<Report />")));

    private static CapturedData Capture(params DataSetRows[] tables) => new()
    {
        DataProvider = "DP",
        Company = "USMF",
        CapturedAt = "2026-12-31T08:30:15",
        DataSets = [.. tables],
    };

    [Fact]
    public void Each_field_takes_the_column_its_alias_names_in_the_table_of_its_query()
    {
        CapturedData capture = Capture(new DataSetRows("LinesTmp")
        {
            Columns = ["IsApplied:LABEL(NoYes)", "Amount", "IsApplied", "Id", "IsApplied:NAME(NoYes)"],
            Rows = [["Yes", "12.5", "1", "C-1", "Yes"], ["No", "-3", "0", "C-2"]],
        });
        var notes = new List<string>();

        PreviewProfile profile = CaptureImport.ToProfile(capture, "Invoice", Invoice(), 4, notes);

        DataSetRows lines = Assert.Single(profile.DataSets);
        Assert.Equal("Lines", lines.Name);
        Assert.Equal(["Id", "Amount", "IsAppliedName", "IsAppliedLabel"], lines.Columns);   // Total is calculated: the report computes it
        Assert.Equal(["C-1", "12.5", "Yes", "Yes"], lines.Rows[0]);
        Assert.Equal(["C-2", "-3", null, "No"], lines.Rows[1]);                            // a short row: no value
        Assert.Equal(("Invoice", "Capture USMF 2026-12-31 08.30", 4), (profile.Report, profile.Name, profile.Rows));
        Assert.Equal(["Totals: the capture has no TotalsTmp, it stays random."], notes);    // the query dataset is not the provider's
    }

    [Fact]
    public void Names_match_whatever_their_case_as_reports_spell_system_fields_their_own_way()
    {
        // SalesInvoice binds SalesInvoiceTmp.1.createdTransactionId; DictField.name() may give CreatedTransactionId.
        CapturedData capture = Capture(new DataSetRows("linestmp") { Columns = ["ID", "isapplied:name(noyes)"], Rows = [["C-1", "Yes"]] });
        capture.DataProvider = "dp";

        PreviewProfile profile = CaptureImport.ToProfile(capture, "Invoice", Invoice(), 3, []);

        DataSetRows lines = Assert.Single(profile.DataSets);
        Assert.Equal(["Id", "IsAppliedName"], lines.Columns);
        Assert.Equal(["C-1", "Yes"], lines.Rows[0]);
    }

    [Fact]
    public void Fields_the_capture_lacks_are_left_out_and_tables_no_dataset_reads_are_noted()
    {
        CapturedData capture = Capture(
            new DataSetRows("LinesTmp") { Columns = ["Id"], Rows = [["C-1"]] },
            new DataSetRows("TotalsTmp") { Columns = ["Total"], Rows = [["9"]] },
            new DataSetRows("TaxTmp") { Columns = ["Code"], Rows = [] });
        var notes = new List<string>();

        PreviewProfile profile = CaptureImport.ToProfile(capture, "Invoice", Invoice(), 3, notes);

        Assert.Equal(["Lines:Id", "Totals:Total"], profile.DataSets.Select(d => $"{d.Name}:{string.Join(",", d.Columns)}"));
        Assert.Equal(["Lines: 3 field(s) not in the capture, left empty: Amount, IsAppliedName, IsAppliedLabel.",
                      "DP.TaxTmp is not read by Invoice: left out."], notes);
    }

    [Fact]
    public void A_date_and_time_never_set_is_no_value_though_the_first_helper_wrote_its_time_alone()
    {
        AxReportFile file = AxReportFile.Parse(TestRdl.AxReportWith("Invoice",
            TestRdl.AxDataSet("Lines", "Id", "Created:System.DateTime"), string.Empty, ("Report", "<Report />")));
        CapturedData capture = Capture(new DataSetRows("LinesTmp")
        {
            Columns = ["Id", "Created"],
            Rows = [["C-1", "T00:00:00"], ["C-2", "2026-12-22T00:00:00"]],
        });

        PreviewProfile profile = CaptureImport.ToProfile(capture, "Invoice", file, 3, []);

        Assert.Equal([["C-1", null!], ["C-2", "2026-12-22T00:00:00"]], Assert.Single(profile.DataSets).Rows);
    }

    [Fact]
    public void Another_providers_capture_gives_nothing()
    {
        CapturedData capture = Capture(new DataSetRows("LinesTmp") { Columns = ["Id"], Rows = [["C-1"]] });
        capture.DataProvider = "OtherDP";
        var notes = new List<string>();

        PreviewProfile profile = CaptureImport.ToProfile(capture, "Invoice", Invoice(), 3, notes);

        Assert.Empty(profile.DataSets);
        Assert.Equal(["OtherDP.LinesTmp is not read by Invoice: left out."], notes);
    }

    [Fact]
    public void Contract_members_set_the_parameters_named_after_a_given_dataset_or_after_them()
    {
        CapturedData capture = Capture(new DataSetRows("LinesTmp") { Columns = ["Id"], Rows = [] });
        capture.Parameters = [new NameValue("countryRegionISOCode", "DE"), new NameValue("CreatedTransactionId", "5637144576"),
                              new NameValue("Unknown", "x")];

        PreviewProfile profile = CaptureImport.ToProfile(capture, "Invoice", Invoice(), 3, []);

        Assert.Equal(["Lines_CountryRegionISOCode=DE", "CreatedTransactionId=5637144576"], profile.Parameters.Select(p => $"{p.Name}={p.Value}"));
        Assert.Empty(Assert.Single(profile.DataSets).Rows);                                 // a table captured empty stays empty
    }

    [Theory]
    [InlineData("USMF", "2026-12-31T08:30:15", "Capture USMF 2026-12-31 08.30")]
    [InlineData(null, "2026-12-31T08:30:15", "Capture 2026-12-31 08.30")]
    [InlineData("USMF", null, "Capture USMF")]
    public void A_capture_is_named_after_its_company_and_time(string? company, string? at, string expected) =>
        Assert.Equal(expected, CaptureImport.NameOf(new CapturedData { Company = company, CapturedAt = at }));

    [Fact]
    public void A_capture_file_is_told_from_a_profile_by_its_kind()
    {
        Directory.CreateDirectory(_root);
        string capture = Path.Combine(_root, "capture.json");
        File.WriteAllText(capture, """
            { "Kind": "D365SSRSTool.Capture", "Format": 1, "DataProvider": "SalesInvoiceDP", "Company": "USMF",
              "DataSets": [ { "Name": "SalesInvoiceTmp", "Columns": [ "InvoiceId" ], "Rows": [ [ "CIV-1" ], [ null ] ] }, { "Name": "" } ] }
            """);
        string profile = Path.Combine(_root, "profile.json");
        File.WriteAllText(profile, """{ "Format": 1, "Report": "SalesInvoice", "Name": "Mine" }""");
        string newer = Path.Combine(_root, "newer.json");
        File.WriteAllText(newer, """{ "Kind": "D365SSRSTool.Capture", "Format": 2 }""");

        CapturedData read = CapturedData.TryRead(capture)!;

        Assert.Equal(("SalesInvoiceDP", "USMF"), (read.DataProvider, read.Company));
        DataSetRows table = Assert.Single(read.DataSets);
        Assert.Equal([["CIV-1"], [null!]], table.Rows);
        Assert.Empty(read.Parameters);
        Assert.Null(CapturedData.TryRead(profile));
        Assert.Throws<InvalidDataException>(() => CapturedData.TryRead(newer));
    }
}
