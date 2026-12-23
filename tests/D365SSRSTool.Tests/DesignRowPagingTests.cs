using System.Xml;
using D365KnowledgeBase.Reports;
using D365SSRSTool.Contracts;
using D365SSRSTool.Core.Catalog;
using D365SSRSTool.Core.Design;
using D365SSRSTool.Core.ViewModels;

namespace D365SSRSTool.Tests;

/// <summary>
/// KeepWithGroup and RepeatOnNewPage of tablix rows selected as themselves. The rows between two groups are written
/// here as SSRS wants them (<c>N</c>one, <c>B</c>efore, <c>A</c>fter; <c>r</c>: repeats; <c>G</c>: a details group):
/// what LocalReport takes and refuses was rendered case by case when this was written.
/// </summary>
public sealed class DesignRowPagingTests : IDisposable
{
    private readonly FakePackagesFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    private static string Member(string row) => row switch
    {
        "G" => "<TablixMember><Group Name=\"Details{0}\" /></TablixMember>",
        _ => "<TablixMember>" + (row[0] == 'A' ? "<KeepWithGroup>After</KeepWithGroup>" : row[0] == 'B' ? "<KeepWithGroup>Before</KeepWithGroup>" : "")
             + (row.EndsWith('r') ? "<RepeatOnNewPage>true</RepeatOnNewPage>" : "") + "<KeepTogether>true</KeepTogether></TablixMember>",
    };

    // A tablix T of one column, a body row for each word of the rows, or with the row members given.
    private static string Rdl(string rows, string? members = null)
    {
        string[] each = rows.Split(' ');
        return TestRdl.Report2016(TestRdl.DataSet("Lines", "Id"),
            "<Tablix Name=\"T\"><TablixBody><TablixColumns><TablixColumn><Width>1in</Width></TablixColumn></TablixColumns><TablixRows>"
            + string.Concat(each.Select((_, i) => $"<TablixRow><Height>0.25in</Height><TablixCells>{TestRdl.Cell(TestRdl.Box("R" + (i + 1), "x"))}</TablixCells></TablixRow>"))
            + "</TablixRows></TablixBody><TablixColumnHierarchy><TablixMembers><TablixMember /></TablixMembers></TablixColumnHierarchy><TablixRowHierarchy><TablixMembers>"
            + (members ?? string.Concat(each.Select((r, i) => Member(r).Replace("{0}", i.ToString()))))
            + "</TablixMembers></TablixRowHierarchy><DataSetName>Lines</DataSetName><Top>0in</Top><Left>0in</Left><Height>1in</Height><Width>1in</Width></Tablix>", "");
    }

    private async Task<DesignViewModel> OpenAsync(string rdl)
    {
        _folder.AddModel("Pkg", "Model", customizable: true);
        string path = _folder.WriteReport("Pkg", "Model", "Invoice", TestRdl.AxReport("Invoice", ("Report", rdl)));
        var design = new DesignViewModel(new LabelTextService((_, _) => _ => null))
        {
            PackagesFolder = _folder.Root,
            ValidateRdl = (_, _) => Task.FromResult(new ValidateResponse { Schema = RdlNamespaces.Rdl2016 }),
        };
        await design.OpenAsync(new ReportEntry("Invoice", "Model", "Pkg", path));
        return design;
    }

    private static RdlReportItem Tablix(DesignViewModel design) => design.Document!.FindItem("T")!;

    private static void Select(DesignViewModel design, params int[] rows)
    {
        design.SelectedLines = null;
        foreach (int row in rows) design.SelectLines(Tablix(design), TablixAxis.Row, row - 1, row - 1, toggle: true);
    }

    private static PropertyRow Property(DesignViewModel design, string name) => design.Properties.Single(p => p.Name == name);

    private static string? Edit(DesignViewModel design, string name, string text) => design.EditProperty(Property(design, name), text);

    // The rows as the tests write them.
    private static string Rows(DesignViewModel design) => string.Join(" ", TablixLines.Leaves(Tablix(design), TablixAxis.Row).Select(m =>
        !m.IsStatic ? "G" : (m.KeepWithGroup is { } keep ? keep[..1] : "N") + (m.Element.OuterXml.Contains("<RepeatOnNewPage>true", StringComparison.Ordinal) ? "r" : "")));

    [Theory]
    [InlineData("N G", 1, "After", "A G", "")]
    [InlineData("N N G", 1, "After", "A A G", " Row 2 too")]                      // no row between it and the group is left out
    [InlineData("N N G", 2, "After", "N A G", "")]
    [InlineData("A A A G", 2, "None", "N N A G", " Row 1 too")]
    [InlineData("G N N N", 3, "Before", "G B B N", " Row 2 too")]
    [InlineData("G B B B", 2, "None", "G N N N", " Rows 3, 4 too")]
    [InlineData("G N N N G", 3, "After", "G N A A G", " Row 4 too")]
    [InlineData("G B A G", 3, "Before", "G B B G", "")]
    [InlineData("G B A G", 2, "After", "G A A G", "")]
    public async Task A_row_is_kept_with_its_group_and_those_between_follow(string rows, int row, string value, string expected, string others)
    {
        DesignViewModel design = await OpenAsync(Rdl(rows));
        string before = design.CurrentDesignText()!;
        Select(design, row);
        Assert.Null(Edit(design, "KeepWithGroup", value.ToLowerInvariant()));       // whatever its case
        Assert.Equal(expected, Rows(design));
        Assert.Equal(value, Property(design, "KeepWithGroup").Value);
        Assert.StartsWith($"KeepWithGroup of row {row} of T: {value}.{others}", design.Status, StringComparison.Ordinal);
        Assert.Equal(others.Length > 0, design.Status.Contains(" too: ", StringComparison.Ordinal));
        Assert.Equal([row - 1], design.SelectedLines!.Indexes);
        design.Undo();                                                          // one step
        Assert.Equal(before, design.CurrentDesignText());
    }

    [Theory]
    [InlineData("A A G", 1, "true", "Ar Ar G", " Row 2 too")]
    [InlineData("Ar Ar G", 2, "false", "A A G", " Row 1 too")]
    [InlineData("A G B A G", 3, "true", "A G Br Ar G", " Row 4 too")]              // the rows above the first group are not between the two
    [InlineData("A G B", 3, "true", "A G Br", "")]
    public async Task Rows_between_the_same_groups_repeat_together(string rows, int row, string value, string expected, string others)
    {
        DesignViewModel design = await OpenAsync(Rdl(rows));
        Select(design, row);
        Assert.Null(Edit(design, "RepeatOnNewPage", value));
        Assert.Equal(expected, Rows(design));
        Assert.StartsWith($"RepeatOnNewPage of row {row} of T: {value}.{others}", design.Status, StringComparison.Ordinal);
        Assert.DoesNotContain("repeats only", design.Status, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_row_repeated_but_not_kept_says_what_it_lacks_and_new_elements_go_in_visual_studios_order()
    {
        DesignViewModel design = await OpenAsync(Rdl("N G"));
        Select(design, 1);
        Assert.Equal(("None", "false"), (Property(design, "KeepWithGroup").Value, Property(design, "RepeatOnNewPage").Value));
        Assert.Equal(["None", "Before", "After"], Property(design, "KeepWithGroup").Options!);
        Assert.Null(Edit(design, "RepeatOnNewPage", "true"));
        Assert.EndsWith("A row repeats only when kept with its group: set KeepWithGroup to After (a header) or Before (a footer).", design.Status, StringComparison.Ordinal);
        Assert.Null(Edit(design, "KeepWithGroup", "After"));
        Assert.Equal("KeepWithGroup of row 1 of T: After.", design.Status);
        Assert.Equal(["KeepWithGroup", "RepeatOnNewPage", "KeepTogether"],
                     TablixLines.Leaves(Tablix(design), TablixAxis.Row)[0].Element.ChildNodes.OfType<XmlElement>().Select(e => e.LocalName));

        // Emptied: the default, not written.
        Assert.Null(Edit(design, "KeepWithGroup", ""));
        Assert.Null(Edit(design, "RepeatOnNewPage", ""));
        Assert.Equal("N G", Rows(design));
        Assert.Equal("KeepWithGroup: None or Before or After.", Edit(design, "KeepWithGroup", "Always"));
    }

    [Fact]
    public async Task Several_rows_are_set_together()
    {
        DesignViewModel design = await OpenAsync(Rdl("N A G N N"));
        Select(design, 1, 2);
        Assert.Equal(DesignViewModel.Mixed, Property(design, "KeepWithGroup").Value);
        Assert.Null(Edit(design, "KeepWithGroup", "After"));
        Assert.Equal("KeepWithGroup of rows 1, 2 of T: After.", design.Status);
        Select(design, 1, 5);                                                   // two runs, each its own rows
        Assert.Null(Edit(design, "RepeatOnNewPage", "true"));
        Assert.Equal("Ar Ar G Nr Nr", Rows(design));

        // One of them cannot: none is changed.
        string before = design.CurrentDesignText()!;
        Assert.Equal("Row 5 of T has no group below it: After keeps a row with that group.", Edit(design, "KeepWithGroup", "After"));
        Assert.Equal(before, design.CurrentDesignText());
    }

    [Fact]
    public async Task Where_it_means_nothing_or_does_not_publish_it_is_refused()
    {
        DesignViewModel design = await OpenAsync(Rdl("N G N"));
        Select(design, 1);
        Assert.Equal("Row 1 of T has no group above it: Before keeps a row with that group.", Edit(design, "KeepWithGroup", "Before"));
        Select(design, 2);
        Assert.Equal("Row 2 of T is the row of the group Details1 itself: only the header and footer rows of a group are kept with it or repeated.",
                     Edit(design, "RepeatOnNewPage", "true"));
        design.SelectLines(Tablix(design), TablixAxis.Column, 0, 0);
        Assert.DoesNotContain(design.Properties, p => p.Name is "KeepWithGroup" or "RepeatOnNewPage");
        Assert.False(design.History.CanUndo);

        // Two rows of a details group: no group beside them.
        design = await OpenAsync(Rdl("N N", "<TablixMember><Group Name=\"D\" /><TablixMembers><TablixMember /><TablixMember /></TablixMembers></TablixMember>"));
        Select(design, 1);
        Assert.StartsWith("Row 1 of T has no group beside it", Edit(design, "KeepWithGroup", "After"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Rows_under_a_fixed_member_are_set_on_the_member_beside_the_group()
    {
        // Rows 1 and 2 share a static member (a header cell over both); on the rows themselves SSRS ignores the two.
        DesignViewModel design = await OpenAsync(Rdl("N N G",
            "<TablixMember><TablixMembers><TablixMember /><TablixMember /></TablixMembers></TablixMember><TablixMember><Group Name=\"D\" /></TablixMember>"));
        Select(design, 1);
        Assert.Null(Edit(design, "KeepWithGroup", "After"));
        Assert.StartsWith("KeepWithGroup of row 1 of T: After. Row 2 too: ", design.Status, StringComparison.Ordinal);
        XmlElement outer = TablixLines.Leaves(Tablix(design), TablixAxis.Row)[0].Parent!.Element;
        Assert.Equal(["TablixMembers", "KeepWithGroup"], outer.ChildNodes.OfType<XmlElement>().Select(e => e.LocalName));
        Select(design, 2);
        Assert.Equal("After", Property(design, "KeepWithGroup").Value);

        // A fixed member around a group, between a row and the group below: nothing is kept across it, but it repeats as
        // its neighbours do (rendered: refused otherwise).
        design = await OpenAsync(Rdl("N G G",
            "<TablixMember /><TablixMember><TablixMembers><TablixMember><Group Name=\"Inner\" /></TablixMember></TablixMembers></TablixMember><TablixMember><Group Name=\"D\" /></TablixMember>"));
        Select(design, 1);
        string before = design.CurrentDesignText()!;
        Assert.Equal("The group Inner of T, inside a fixed row of its own, stands between: no row is kept across it.", Edit(design, "KeepWithGroup", "After"));
        Assert.Equal(before, design.CurrentDesignText());
        Assert.Null(Edit(design, "RepeatOnNewPage", "true"));
        Assert.StartsWith("RepeatOnNewPage of row 1 of T: true. Row 2 too: ", design.Status, StringComparison.Ordinal);
    }
}
