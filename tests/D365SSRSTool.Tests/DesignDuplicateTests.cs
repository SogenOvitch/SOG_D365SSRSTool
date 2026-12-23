using D365KnowledgeBase.Reports;
using D365SSRSTool.Contracts;
using D365SSRSTool.Core.Catalog;
using D365SSRSTool.Core.Design;
using D365SSRSTool.Core.ViewModels;

namespace D365SSRSTool.Tests;

/// <summary>Duplicate: the design shown copied under another name in the same report, the original as it was saved.</summary>
public sealed class DesignDuplicateTests : IDisposable
{
    private readonly FakePackagesFolder _folder = new();
    private readonly List<string> _validated = [];
    private string? _schemaError;

    private static readonly string Rdl = TestRdl.Report2016(TestRdl.DataSet("Lines", "Id"), TestRdl.Textbox("Title", "Title", "3in", "0in", "2in", "0.3in"));
    private static readonly string Moved = Rdl.Replace("<Top>3in<", "<Top>1.5in<");
    private static readonly string OtherRdl = TestRdl.Report2016(TestRdl.DataSet("Lines", "Id"), TestRdl.Textbox("Other", "Other", "0in", "0in", "1in", "0.25in"));

    public void Dispose() => _folder.Dispose();

    private async Task<(DesignViewModel Design, string Path)> OpenAsync(bool customizable = true)
    {
        _folder.AddModel("Pkg", "Model", customizable);
        string path = _folder.WriteReport("Pkg", "Model", "Invoice", TestRdl.AxReport("Invoice", ("Report", Rdl), ("ReportCopy", OtherRdl)));
        var design = new DesignViewModel(new LabelTextService((_, _) => _ => null))
        {
            PackagesFolder = _folder.Root,
            ValidateRdl = (rdl, _) =>
            {
                _validated.Add(rdl);
                var response = new ValidateResponse { Schema = RdlNamespaces.Rdl2016 };
                if (_schemaError is not null && rdl.Contains("1.5in", StringComparison.Ordinal)) response.Errors.Add(_schemaError);
                return Task.FromResult(response);
            },
        };
        await design.OpenAsync(new ReportEntry("Invoice", "Model", "Pkg", path));
        return (design, path);
    }

    private static void MoveTitle(DesignViewModel design)
    {
        design.SelectedItem = design.Document!.FindItem("Title");
        Assert.Null(design.EditProperty(design.Properties.First(p => p.Name.Trim() == "Top"), "1.5in"));
    }

    [Fact]
    public async Task The_copy_is_written_after_the_original_and_shown()
    {
        (DesignViewModel design, string path) = await OpenAsync();
        string before = File.ReadAllText(path);
        Assert.True(design.CanDuplicateDesign);
        Assert.Equal("ReportCopy2", design.SuggestDesignName());            // ReportCopy is taken

        Assert.Null(await design.DuplicateDesignAsync(" Statement "));

        AxReportFile written = AxReportFile.Read(path);
        Assert.Equal(["Report", "Statement", "ReportCopy"], written.Designs.Select(d => d.Name));
        Assert.Equal([Rdl, Rdl, OtherRdl], written.Designs.Select(d => d.Text));
        Assert.Equal(before, AxReportDesignTextTests.Without(File.ReadAllText(path), "Statement"));
        Assert.Equal("Statement", design.SelectedDesign?.Name);
        Assert.Equal(["Report", "Statement", "ReportCopy"], design.Designs.Select(d => d.Name));
        Assert.False(design.HasUnsavedChanges);
        Assert.Equal("Duplicated Report as Statement in Invoice. X++ prints it as ssrsReportStr(Invoice, Statement).", design.Status);
        Assert.Empty(_validated);                                          // nothing edited, nothing to check

        MoveTitle(design);                                                 // the copy is then edited and saved on its own
        Assert.True(await design.SaveAsync(), design.Status);
        Assert.Equal([Rdl, Moved, OtherRdl], AxReportFile.Read(path).Designs.Select(d => d.Text));
    }

    [Fact]
    public async Task Edits_not_saved_go_into_the_copy_and_the_original_stays_as_saved()
    {
        (DesignViewModel design, string path) = await OpenAsync();
        design.ConfirmDiscard = _ => throw new InvalidOperationException("Nothing is lost: nothing to ask.");
        MoveTitle(design);

        Assert.Null(await design.DuplicateDesignAsync("Statement"));

        Assert.Equal([Rdl, Moved, OtherRdl], AxReportFile.Read(path).Designs.Select(d => d.Text));
        Assert.False(design.HasUnsavedChanges);
        Assert.Equal("1.5in", design.Document!.FindItem("Title")!.Top);
        Assert.Contains("with the edits not saved (Report is as it was saved)", design.Status);
        design.SelectedDesign = design.Designs[0];
        Assert.Equal("3in", design.Document!.FindItem("Title")!.Top);
    }

    [Fact]
    public async Task A_design_saved_then_duplicated_gives_a_copy_of_what_was_saved()
    {
        (DesignViewModel design, string path) = await OpenAsync();
        MoveTitle(design);
        Assert.True(await design.SaveAsync(), design.Status);

        Assert.Null(await design.DuplicateDesignAsync("Statement"));

        string saved = Moved;
        Assert.Equal([saved, saved, OtherRdl], AxReportFile.Read(path).Designs.Select(d => d.Text));
    }

    [Theory]
    [InlineData("", "Give the copy a name.")]
    [InlineData("reportcopy", "Invoice has a design reportcopy already.")]
    [InlineData("My design", "\"My design\" is not a design name: a letter first, then letters, digits or _.")]
    [InlineData("1st", "\"1st\" is not a design name: a letter first, then letters, digits or _.")]
    public async Task A_name_the_report_cannot_have_is_refused(string name, string reason)
    {
        (DesignViewModel design, string path) = await OpenAsync();
        byte[] before = File.ReadAllBytes(path);

        Assert.Equal(reason, await design.DuplicateDesignAsync(name));

        Assert.Equal($"Not duplicated: {reason}", design.Status);
        Assert.Equal(before, File.ReadAllBytes(path));
    }

    [Fact]
    public async Task Nothing_is_written_when_a_save_would_be_refused()
    {
        (DesignViewModel design, string path) = await OpenAsync();
        _schemaError = "(line 2, 1) The element 'Textbox' has invalid child element 'Top'.";
        MoveTitle(design);
        byte[] before = File.ReadAllBytes(path);
        Assert.Contains("break the RDL schema", await design.DuplicateDesignAsync("Statement"));
        Assert.Equal(_schemaError, Assert.Single(design.SaveErrors));
        Assert.True(design.HasUnsavedChanges);                             // the edits are still there
        Assert.Equal(before, File.ReadAllBytes(path));

        _schemaError = null;
        File.AppendAllText(path, "<!-- saved in Visual Studio -->");
        Assert.Contains("changed on disk since it was read", await design.DuplicateDesignAsync("Statement"));
        Assert.Equal(["Report", "ReportCopy"], AxReportFile.Read(path).Designs.Select(d => d.Name));
    }

    [Fact]
    public async Task A_report_of_a_model_that_is_not_customizable_is_not_changed()
    {
        (DesignViewModel design, string path) = await OpenAsync(customizable: false);
        byte[] before = File.ReadAllBytes(path);
        Assert.False(design.CanDuplicateDesign);
        Assert.Contains("not a model you can change", await design.DuplicateDesignAsync("Statement"));
        Assert.Equal(before, File.ReadAllBytes(path));
    }

    [Fact]
    public async Task The_dialog_checks_the_name_as_it_is_typed()
    {
        (DesignViewModel design, string path) = await OpenAsync();
        MoveTitle(design);
        var dialog = new DuplicateDesignViewModel(design);
        Assert.Equal("ReportCopy2", dialog.Name);
        Assert.Contains("Report stays as it was saved", dialog.What);
        Assert.StartsWith("In X++: ssrsReportStr(Invoice, ReportCopy2).", dialog.Note);

        dialog.Name = "ReportCopy";
        Assert.False(dialog.CanDuplicate);
        Assert.Equal("Invoice has a design ReportCopy already.", dialog.Problem);
        Assert.False(await dialog.DuplicateAsync());

        dialog.Name = "Statement";
        Assert.Null(dialog.Problem);
        Assert.True(await dialog.DuplicateAsync());
        Assert.Equal(["Report", "Statement", "ReportCopy"], AxReportFile.Read(path).Designs.Select(d => d.Name));
    }
}
