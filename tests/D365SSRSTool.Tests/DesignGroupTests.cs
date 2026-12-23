using D365KnowledgeBase.Reports;
using D365SSRSTool.Contracts;
using D365SSRSTool.Core.Catalog;
using D365SSRSTool.Core.Design;
using D365SSRSTool.Core.ViewModels;

namespace D365SSRSTool.Tests;

/// <summary>Groups from the design: a group added at the selected cell and deleted, with what the dialog starts from and the scope check.</summary>
public sealed partial class DesignGroupTests : IDisposable
{
    private readonly FakePackagesFolder _folder = new();

    // The D365-style table Lines (header row, details of two rows) and a textbox summing over the details group.
    private static readonly string Rdl = TestRdl.Report2016(
        TestRdl.DataSet("Lines", "Id", "Name", "Amount", "Notes") + TestRdl.DataSet("Other", "Code"),
        TestRdl.LinesTable() + TestRdl.Textbox("Total", "=Sum(Fields!Amount.Value, \"Details\")", "2in", "0in", "1in", "0.25in"));

    public void Dispose() => _folder.Dispose();

    private async Task<DesignViewModel> OpenAsync(string? rdl = null)
    {
        _folder.AddModel("Pkg", "Model", customizable: true);
        return await OpenFileAsync(_folder.WriteReport("Pkg", "Model", "Invoice", TestRdl.AxReport("Invoice", ("Report", rdl ?? Rdl))));
    }

    private async Task<DesignViewModel> OpenFileAsync(string path)
    {
        var design = new DesignViewModel(new LabelTextService((_, _) => _ => null))
        {
            PackagesFolder = _folder.Root,
            ValidateRdl = (_, _) => Task.FromResult(new ValidateResponse { Schema = RdlNamespaces.Rdl2016 }),
        };
        await design.OpenAsync(new ReportEntry("Invoice", "Model", "Pkg", path));
        return design;
    }

    [Fact]
    public async Task The_dialog_starts_from_a_free_name_and_the_fields_of_the_tablix_dataset()
    {
        DesignViewModel design = await OpenAsync();
        design.SelectedItem = design.Document!.FindItem("D2");

        TablixGroupDraft draft = design.NewGroupDraft(TablixAxis.Row, GroupPlacement.Parent)!;

        Assert.Equal(("Lines", "the group Details", "Lines_Group1"), (draft.Tablix, draft.Around, draft.Name));
        Assert.Equal(["=Fields!Id.Value", "=Fields!Name.Value", "=Fields!Amount.Value", "=Fields!Notes.Value"], draft.Expressions);
        design.SelectedItem = design.Document.FindItem("Total");
        Assert.Null(design.NewGroupDraft(TablixAxis.Row, GroupPlacement.Parent));
    }

    [Fact]
    public async Task A_group_added_selects_its_header_cell_and_is_one_undo_step()
    {
        DesignViewModel design = await OpenAsync();
        design.SelectedItem = design.Document!.FindItem("D2");

        Assert.Null(design.AddTablixGroup(new TablixGroupSpec(TablixAxis.Row, GroupPlacement.Parent, "ByName", "=Fields!Name.Value", Header: true)));

        Assert.Equal("Textbox2", design.SelectedItem?.Name);                    // the header row's cell under D2
        Assert.Equal("Added the group ByName to Lines, around the group Details, grouped by =Fields!Name.Value; new textboxes Textbox1, Textbox2, Textbox3.", design.Status);
        Assert.True(design.HasUnsavedChanges);
        Assert.Equal(["(static)", "ByName", "ByName / Details", "ByName / Details"], design.Layout!.Tablixes.Single().Rows.Select(r => r.Groups));

        design.Undo();
        Assert.Equal(["(static)", "Details", "Details"], design.Layout!.Tablixes.Single().Rows.Select(r => r.Groups));
    }

    [Fact]
    public async Task A_group_an_expression_uses_as_its_scope_is_not_deleted()
    {
        DesignViewModel design = await OpenAsync();
        design.SelectedItem = design.Document!.FindItem("D1");

        Assert.Equal("Total uses the group Details as a scope (Value: =Sum(Fields!Amount.Value, \"Details\")): change that expression first.",
                     design.DeleteTablixGroup(TablixAxis.Row, withRows: false));
        Assert.False(design.HasUnsavedChanges);

        design.Document.FindItem("Total")!.TextRuns[0].ValueElement!.InnerText = "=Sum(Fields!Amount.Value)";
        Assert.Null(design.DeleteTablixGroup(TablixAxis.Row, withRows: true));
        Assert.Equal("Deleted the group Details of Lines with its rows.", design.Status);
        Assert.Equal("Lines", design.SelectedItem?.Name);
        Assert.Equal(["(static)"], design.Layout!.Tablixes.Single().Rows.Select(r => r.Groups));
    }
}
