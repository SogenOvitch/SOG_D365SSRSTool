using D365SSRSTool.Contracts;
using D365SSRSTool.Core.Preview;

namespace D365SSRSTool.Tests;

/// <summary>Data profiles on disk, and the text format of their values (shared with the engine).</summary>
public sealed class PreviewProfileStoreTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "D365SSRSTool.Tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private static PreviewProfile Profile(string report, string name) => new()
    {
        Report = report,
        Name = name,
        Rows = 2,
        Parameters = [new NameValue("FromDate", "2026-06-30")],
        DataSets = [new DataSetRows("Lines") { Columns = ["Id", "Amount"], Rows = [["C-0001", "12.5"], ["C-0002", null!]] }],
    };

    [Fact]
    public void Profiles_are_kept_per_report_under_names_windows_accepts()
    {
        var store = new PreviewProfileStore(_root);
        store.Save(Profile("Invoice", "Two lines: Q4/2026"));
        store.Save(Profile("Invoice", "a first one"));
        store.Save(Profile("Statement", "Other"));

        Assert.Equal(["a first one", "Two lines: Q4/2026"], store.List("Invoice").Select(p => p.Name));
        Assert.True(File.Exists(Path.Combine(_root, "Invoice", "Two lines_ Q4_2026.json")));
        Assert.True(store.Exists("Invoice", "TWO LINES: Q4/2026"));

        PreviewProfile read = store.List("Invoice")[1];
        Assert.Equal(("FromDate", "2026-06-30"), (read.Parameters[0].Name, read.Parameters[0].Value));
        Assert.Null(read.DataSets[0].Rows[1][1]);

        store.Delete("Invoice", "a first one");
        Assert.Single(store.List("Invoice"));
        Assert.Empty(store.List("Nothing"));
    }

    [Fact]
    public void A_file_that_is_not_a_profile_is_left_out_and_said()
    {
        var store = new PreviewProfileStore(_root);
        store.Save(Profile("Invoice", "Good"));
        File.WriteAllText(Path.Combine(_root, "Invoice", "Broken.json"), "{ not json");
        File.WriteAllText(Path.Combine(_root, "Invoice", "Newer.json"), """{ "Format": 99, "Report": "Invoice", "Name": "Newer" }""");

        var problems = new List<string>();
        Assert.Equal(["Good"], store.List("Invoice", problems).Select(p => p.Name));
        Assert.Equal(2, problems.Count);
        Assert.Contains(problems, p => p.Contains("newer version"));
    }

    [Fact]
    public void An_import_keeps_both_when_the_name_is_taken()
    {
        var store = new PreviewProfileStore(_root);
        store.Save(Profile("Invoice", "Mine"));
        string file = Path.Combine(_root, "export.json");
        PreviewProfileStore.WriteFile(Profile("Invoice", "Mine"), file);

        Assert.Equal("Mine (2)", store.Import(file).Name);
        Assert.Equal("Mine (3)", store.Import(file).Name);

        File.WriteAllText(file, """{ "Name": "No report" }""");
        Assert.Throws<InvalidDataException>(() => store.Import(file));
    }

    [Theory]
    [InlineData("System.Double", "1234.5", "1234.5")]
    [InlineData("System.Double", "-0.25", "-0.25")]
    [InlineData("System.Int64", "42", "42")]
    [InlineData("System.Boolean", "1", "true")]
    [InlineData("System.Boolean", "False", "false")]
    [InlineData("System.DateTime", "2026-12-31", "2026-12-31")]
    [InlineData("System.DateTime", "2026-12-31T08:30", "2026-12-31T08:30:00")]
    [InlineData("System.String", "  kept as typed ", "  kept as typed ")]
    [InlineData("System.Object", "any", "any")]
    [InlineData(null, "", "")]
    public void Values_read_and_write_back_in_the_invariant_format(string? typeName, string text, string written)
    {
        Assert.True(PreviewValues.TryParse(text, PreviewValues.ClrType(typeName), out object value));
        Assert.Equal(written, PreviewValues.Format(value));
    }

    [Theory]
    [InlineData("System.Double", "12,5")]
    [InlineData("System.Int32", "1.5")]
    [InlineData("System.DateTime", "31/12/2026")]
    [InlineData("System.Boolean", "maybe")]
    [InlineData("System.Byte[]", "not base64!")]
    public void A_value_of_the_wrong_kind_is_refused(string typeName, string text)
    {
        Type type = PreviewValues.ClrType(typeName);
        Assert.False(PreviewValues.TryParse(text, type, out _));
        Assert.NotEqual("text", PreviewValues.Expected(type));
    }

    [Fact]
    public void An_empty_cell_is_no_value_except_in_text()
    {
        Assert.True(PreviewValues.TryParse(" ", typeof(double), out object number));
        Assert.Equal(DBNull.Value, number);
        Assert.Null(PreviewValues.Format(number));
        Assert.True(PreviewValues.TryParse("", typeof(string), out object text));
        Assert.Equal("", text);
    }
}
