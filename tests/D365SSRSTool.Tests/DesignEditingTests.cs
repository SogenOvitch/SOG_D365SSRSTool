using D365KnowledgeBase.Reports;
using D365SSRSTool.Contracts;
using D365SSRSTool.Core.Catalog;
using D365SSRSTool.Core.Design;
using D365SSRSTool.Core.ViewModels;

namespace D365SSRSTool.Tests;

/// <summary>Editing the design shown: properties and expressions, undo and redo, and saving into the AxReport file.</summary>
public sealed class DesignEditingTests : IDisposable
{
    private readonly FakePackagesFolder _folder = new();
    private readonly List<string> _validated = [];

    private static readonly string Rdl = TestRdl.Report2016(
        TestRdl.DataSet("Lines", "Id", "Amount", "Unused"),
        TestRdl.Tablix("Grid", "Lines", "=Fields!Amount.Value", "=Labels!@SYS7149") +
        TestRdl.Textbox("Title", "=Labels!@SYS7149", "3in", "0in", "2in", "0.3in"));

    private static readonly string OtherRdl = TestRdl.Report2016(TestRdl.DataSet("Lines", "Id"), TestRdl.Textbox("Other", "Other", "0in", "0in", "1in", "0.25in"));

    public void Dispose() => _folder.Dispose();

    /// <summary>The schema check: no error, unless the RDL holds one of <see cref="SchemaErrors"/>'s keys.</summary>
    private Dictionary<string, string> SchemaErrors { get; } = [];

    private async Task<(DesignViewModel Design, ReportEntry Report)> OpenAsync(bool customizable = true)
    {
        _folder.AddModel("Pkg", "Model", customizable);
        string path = _folder.WriteReport("Pkg", "Model", "Invoice", TestRdl.AxReport("Invoice", ("Report", Rdl), ("ReportCopy", OtherRdl)));
        var report = new ReportEntry("Invoice", "Model", "Pkg", path);
        var design = new DesignViewModel(new LabelTextService((_, _) => id => id == "@SYS7149" ? "Customer" : null))
        {
            PackagesFolder = _folder.Root,
            ValidateRdl = (rdl, _) =>
            {
                _validated.Add(rdl);
                var response = new ValidateResponse { Schema = RdlNamespaces.Rdl2016 };
                foreach (KeyValuePair<string, string> error in SchemaErrors)
                    if (rdl.Contains(error.Key, StringComparison.Ordinal)) response.Errors.Add($"(line {_validated.Count}, 1) {error.Value}");
                return Task.FromResult(response);
            },
        };
        await design.OpenAsync(report);
        return (design, report);
    }

    private static PropertyRow Row(DesignViewModel design, string name) => design.Properties.First(p => p.Name.Trim() == name);

    private static string StoredText(ReportEntry report, string design) =>
        AxReportFile.Read(report.FilePath).Designs.Single(d => d.Name == design).Text;

    [Fact]
    public async Task A_position_edited_moves_the_box_and_undo_brings_back_the_text_read()
    {
        (DesignViewModel design, _) = await OpenAsync();
        string read = design.Document!.ToText();
        design.SelectedItem = design.Document.FindItem("Title");
        double top = design.Layout!.Find(design.SelectedItem!)!.Rect.Y;

        Assert.Null(design.EditProperty(Row(design, "Top"), "1.5in"));

        Assert.Equal(top - 1.5, design.Layout!.Find(design.SelectedItem!)!.Rect.Y, 3);   // 3in before
        Assert.Equal("1.5in", Row(design, "Top").Value);                       // the panel shows the item as it is now
        Assert.True(design.HasUnsavedChanges);
        Assert.Equal("Top of Title", design.History.UndoTitle);

        design.Undo();
        Assert.Equal(read, design.Document.ToText());
        Assert.False(design.HasUnsavedChanges);
        design.Redo();
        Assert.Equal("1.5in", design.SelectedItem!.Top);
    }

    [Theory]
    [InlineData("Top", "tall", "is not a size")]
    [InlineData("Width", "-1in", "cannot be negative")]
    public async Task A_size_that_is_not_one_is_refused_and_nothing_recorded(string property, string text, string reason)
    {
        (DesignViewModel design, _) = await OpenAsync();
        design.SelectedItem = design.Document!.FindItem("Title");

        Assert.Contains(reason, design.EditProperty(Row(design, property), text));
        Assert.False(design.History.CanUndo);
    }

    [Fact]
    public async Task A_style_property_missing_is_created_and_an_empty_text_removes_it()
    {
        (DesignViewModel design, _) = await OpenAsync();
        string read = design.Document!.ToText();
        design.SelectedItem = design.Document!.FindItem("Title");

        design.EditProperty(Row(design, "FontWeight"), "Bold");
        Assert.Equal("Bold", design.SelectedItem!.TextRuns[0].Style.FontWeight);

        design.EditProperty(Row(design, "FontWeight"), "");
        Assert.Null(design.SelectedItem.TextRuns[0].Style.Raw("FontWeight"));
        Assert.Equal(read, design.Document.ToText());                              // removed as it was not written
        design.Undo();
        Assert.Equal("Bold", Row(design, "FontWeight").Value);
    }

    [Fact]
    public async Task An_expression_edited_updates_where_each_field_is_used()
    {
        (DesignViewModel design, _) = await OpenAsync();
        DataNode Field(string name) => design.Data[0].Children.Single(f => f.Name == name);
        Assert.Equal("Unused (unused)", Field("Unused").Title);

        design.SelectedItem = design.Document!.FindItem("A");
        design.SelectedExpression = design.SelectedExpressions.Single(u => u.Property.EndsWith("Value", StringComparison.Ordinal));
        Assert.Equal("=Fields!Amount.Value", design.ExpressionDraft);
        Assert.Contains("Fields!Unused.Value", design.InsertableFields);

        design.ExpressionDraft = "=Fields!Unused.Value";
        Assert.True(design.IsDraftChanged);
        Assert.Null(design.ApplyExpressionDraft());

        Assert.Equal("Unused (1)", Field("Unused").Title);
        Assert.Equal("Amount (unused)", Field("Amount").Title);
        Assert.Equal("=Fields!Unused.Value", design.SelectedExpression!.Text);       // the same property, chosen again
        Assert.False(design.IsDraftChanged);
    }

    [Fact]
    public async Task Saving_writes_that_design_only_and_the_file_reads_back_the_same()
    {
        (DesignViewModel design, ReportEntry report) = await OpenAsync();
        design.SelectedItem = design.Document!.FindItem("Title");
        design.EditProperty(Row(design, "Top"), "1.25in");

        Assert.True(await design.SaveAsync(), design.Status);

        Assert.Equal(design.Document.ToText(), StoredText(report, "Report"));
        Assert.Equal(OtherRdl, StoredText(report, "ReportCopy"));
        Assert.False(design.HasUnsavedChanges);
        Assert.Equal(2, _validated.Count);                                           // the design as read, then as saved
        Assert.StartsWith("Saved Invoice / Report in", design.Status);

        design.SelectedDesign = design.Designs[1];
        design.SelectedDesign = design.Designs[0];                                   // shown again: as saved, not as first read
        Assert.Equal("1.25in", design.Document!.FindItem("Title")!.Top);
    }

    [Fact]
    public async Task Undoing_past_the_save_is_an_edit_to_save_again()
    {
        (DesignViewModel design, _) = await OpenAsync();
        design.SelectedItem = design.Document!.FindItem("Title");
        design.EditProperty(Row(design, "Top"), "1.25in");
        await design.SaveAsync();

        design.Undo();
        Assert.True(design.HasUnsavedChanges);
        design.Redo();
        Assert.False(design.HasUnsavedChanges);
    }

    [Fact]
    public async Task A_file_changed_on_disk_since_it_was_read_is_not_overwritten()
    {
        (DesignViewModel design, ReportEntry report) = await OpenAsync();
        design.SelectedItem = design.Document!.FindItem("Title");
        design.EditProperty(Row(design, "Top"), "1.25in");
        File.AppendAllText(report.FilePath, "\r\n");                               // saved by Visual Studio meanwhile

        Assert.False(await design.SaveAsync());

        Assert.Contains("changed on disk since it was read", design.Status);
        Assert.Contains("<Top>3in</Top>", StoredText(report, "Report"));
        Assert.True(design.HasUnsavedChanges);
    }

    [Fact]
    public async Task A_report_of_a_model_that_is_not_customizable_is_not_saved()
    {
        (DesignViewModel design, ReportEntry report) = await OpenAsync(customizable: false);
        string before = File.ReadAllText(report.FilePath);
        Assert.Contains("not a model you can change", design.SaveBlocker);

        design.SelectedItem = design.Document!.FindItem("Title");
        design.EditProperty(Row(design, "Top"), "1.25in");
        Assert.False(await design.SaveAsync());

        Assert.StartsWith("Not saved: Model is not a model you can change", design.Status);
        Assert.Equal(before, File.ReadAllText(report.FilePath));
    }

    [Fact]
    public async Task Only_schema_errors_the_edits_bring_stop_a_save()
    {
        (DesignViewModel design, ReportEntry report) = await OpenAsync();
        SchemaErrors["<Report"] = "An error the design had already.";
        SchemaErrors["<Top>9in</Top>"] = "The element 'Textbox' has invalid child element 'Top'.";
        design.SelectedItem = design.Document!.FindItem("Title");

        design.EditProperty(Row(design, "Top"), "9in");
        Assert.False(await design.SaveAsync());
        Assert.Equal("(line 2, 1) The element 'Textbox' has invalid child element 'Top'.", Assert.Single(design.SaveErrors));
        Assert.Contains("break the RDL schema", design.Status);
        Assert.DoesNotContain("9in", StoredText(report, "Report"));

        design.EditProperty(Row(design, "Top"), "2in");
        Assert.True(await design.SaveAsync(), design.Status);
        Assert.Empty(design.SaveErrors);
    }

    [Fact]
    public async Task Another_design_chosen_with_edits_not_saved_asks_and_keeps_them_when_told_so()
    {
        (DesignViewModel design, _) = await OpenAsync();
        string? asked = null;
        design.ConfirmDiscard = question => { asked = question; return false; };
        design.SelectedItem = design.Document!.FindItem("Title");
        design.EditProperty(Row(design, "Top"), "1.25in");
        var told = new List<string?>();
        design.PropertyChanged += (_, e) => told.Add(e.PropertyName);

        design.SelectedDesign = design.Designs[1];

        Assert.Equal("The edits of Invoice / Report are not saved. Discard them?", asked);
        Assert.DoesNotContain(nameof(design.SelectedDesign), told);          // nothing changed: the preview has nothing to render again
        Assert.Equal("Report", design.SelectedDesign!.Name);
        Assert.Equal("1.25in", design.Document.FindItem("Title")!.Top);

        design.ConfirmDiscard = _ => true;
        design.SelectedDesign = design.Designs[1];
        Assert.Equal("ReportCopy", design.SelectedDesign!.Name);
        Assert.False(design.HasUnsavedChanges);
    }
    // ================= Moving and resizing on the surface =================

    [Fact]
    public async Task A_drag_moves_the_item_snapped_in_its_own_unit_as_one_undo_step()
    {
        (DesignViewModel design, _) = await OpenAsync();
        string read = design.Document!.ToText();
        RdlReportItem title = design.Document.FindItem("Title")!;

        Assert.Null(design.Place(title, left: 0.51, top: -1.02));   // snapped to 1/32 in

        Assert.Equal("0.5in", title.Left);
        Assert.Equal("1.96875in", title.Top);                       // 3 - 1.02 = 1.98 → 63/32
        Assert.Equal("Position of Title", design.History.UndoTitle);
        design.Undo();
        Assert.Equal(read, design.Document.ToText());
    }

    [Fact]
    public async Task Resizing_from_the_left_moves_the_origin_and_never_goes_below_the_minimum()
    {
        (DesignViewModel design, _) = await OpenAsync();
        RdlReportItem title = design.Document!.FindItem("Title")!;

        Assert.Null(design.Place(title, left: 0.25, top: 0, width: -0.25, height: -1));

        Assert.Equal("0.25in", title.Left);
        Assert.Equal("1.75in", title.Width);
        Assert.Equal("0.0625in", title.Height);                    // 0.3 - 1 → the minimum, 1/16 in
        Assert.Equal("Size of Title", design.History.UndoTitle);
    }

    [Fact]
    public async Task A_size_in_centimetres_stays_in_centimetres()
    {
        (DesignViewModel design, _) = await OpenAsync();
        RdlReportItem title = design.Document!.FindItem("Title")!;
        Assert.Null(design.EditProperty(Row(Select(design, title), "Width"), "5cm"));

        Assert.Null(design.Place(title, 0, 0, width: 1));          // 5cm + 1in = 7.54cm → 2.96875in on the grid

        Assert.Equal("7.54062cm", title.Width);                    // 7.540625, rounded to five decimals
    }

    [Fact]
    public async Task A_cell_item_cannot_be_dragged_and_nothing_moved_is_no_edit()
    {
        (DesignViewModel design, _) = await OpenAsync();
        RdlReportItem cell = design.Layout!.Boxes.First(b => b.InCell).Item;

        Assert.Contains("fills its tablix cell", design.Place(cell, 1, 1));
        Assert.Null(design.Place(design.Document!.FindItem("Title")!, 0, 0));
        Assert.False(design.History.CanUndo);
    }

    [Fact]
    public async Task Moving_past_the_band_grows_it_in_the_same_undo_step()
    {
        (DesignViewModel design, _) = await OpenAsync();
        RdlReportItem title = design.Document!.FindItem("Title")!;
        double bodyBottom = design.Layout!.Bands.Max(b => b.Rect.Bottom);

        Assert.Null(design.Place(title, 0, bodyBottom));

        Assert.StartsWith($"Position of Title: \"{design.Document.FindItem("Title")!.Top}\". Body is now ", design.Status, StringComparison.Ordinal);
        Assert.EndsWith(" high to hold it.", design.Status, StringComparison.Ordinal);
        Assert.Equal(design.Layout!.Find(design.Document.FindItem("Title")!)!.Rect.Bottom, design.Layout.Bands.Max(b => b.Rect.Bottom), 5);
        design.Undo();
        Assert.Equal((bodyBottom, false), (design.Layout!.Bands.Max(b => b.Rect.Bottom), design.HasUnsavedChanges));
    }

    // ================= Items added and removed =================

    [Fact]
    public async Task An_item_added_with_nothing_selected_goes_to_the_body_and_undo_takes_it_away()
    {
        (DesignViewModel design, _) = await OpenAsync();
        string read = design.Document!.ToText();
        int before = design.Document.AllItems().Count();

        Assert.Null(design.AddItem("Textbox"));

        RdlReportItem added = Assert.IsType<RdlReportItem>(design.SelectedItem);
        Assert.StartsWith("Textbox", added.Name);
        Assert.Equal(1, design.Document.Xml.SelectNodes($"//@Name[.='{added.Name}']")!.Count);   // a name nobody uses
        Assert.Equal(("0in", "0in", "1in", "0.25in"), (added.Top, added.Left, added.Width, added.Height));
        Assert.Equal(before + 1, design.Document.AllItems().Count());
        Assert.NotNull(design.Layout!.Find(added));                        // drawn
        Assert.Equal($"{added.Name} added", design.History.UndoTitle);

        design.Undo();
        Assert.Equal(read, design.Document.ToText());
    }

    [Fact]
    public async Task An_item_added_with_an_item_selected_goes_just_below_it()
    {
        (DesignViewModel design, _) = await OpenAsync();
        design.SelectedItem = design.Document!.FindItem("Title");   // Top 3in, Height 0.3in

        Assert.Null(design.AddItem("Line"));

        Assert.Equal("Line1", design.SelectedItem!.Name);
        Assert.Equal("3.34375in", design.SelectedItem.Top);         // below 3.3in, a grid step apart
        Assert.Equal("0in", design.SelectedItem.Left);
    }

    [Fact]
    public async Task An_item_added_into_an_empty_rectangle_brings_its_ReportItems_and_takes_it_back_on_undo()
    {
        (DesignViewModel design, _) = await OpenAsync();
        Assert.Null(design.AddItem("Rectangle"));
        string withRectangle = design.Document!.ToText();

        Assert.Null(design.AddItem("Textbox"));                      // the rectangle is selected: into it

        RdlReportItem added = design.SelectedItem!;
        Assert.Equal("Rectangle1", added.Parent?.Name);
        design.Undo();
        Assert.Equal(withRectangle, design.Document.ToText());
    }

    [Fact]
    public async Task Removing_an_item_read_by_an_expression_is_refused_else_it_goes_and_comes_back_on_undo()
    {
        (DesignViewModel design, _) = await OpenAsync();
        string read = design.Document!.ToText();
        design.AddItem("Textbox");
        Assert.Null(design.EditProperty(Row(design, "Paragraph 1"), "=ReportItems!Title.Value"));

        design.SelectedItem = design.Document.FindItem("Title");
        Assert.Contains("is read by Textbox", design.RemoveSelected());

        design.Undo();                                              // the expression
        design.Undo();                                              // the textbox
        Assert.Equal(read, design.Document.ToText());
        design.SelectedItem = design.Document.FindItem("Title");
        Assert.Null(design.RemoveSelected());
        Assert.Null(design.Document.FindItem("Title"));
        Assert.Null(design.SelectedItem);
        design.Undo();
        Assert.Equal(read, design.Document.ToText());
    }

    [Fact]
    public async Task A_cell_item_is_never_removed()
    {
        (DesignViewModel design, _) = await OpenAsync();
        design.SelectedItem = design.Layout!.Boxes.First(b => b.InCell).Item;

        Assert.Contains("fills a tablix cell", design.RemoveSelected());
        Assert.Contains("fills a tablix cell", design.AddItem("Textbox"));
        Assert.False(design.History.CanUndo);
    }

    private static DesignViewModel Select(DesignViewModel design, RdlReportItem item)
    {
        design.SelectedItem = item;
        return design;
    }

    [Fact]
    public async Task A_row_inserted_in_the_group_is_one_undo_step_and_its_new_cell_is_selected()
    {
        (DesignViewModel design, _) = await OpenAsync();
        string read = design.Document!.ToText();
        design.SelectedItem = design.Document.FindItem("A");
        Assert.Equal(("Grid", 1, 0), (design.SelectedCell?.Tablix.Name, design.SelectedCell?.Row, design.SelectedCell?.Column));
        Assert.Equal("Lines", design.SelectedCellGroup(TablixAxis.Row));

        Assert.Null(design.InsertTablixRow(below: true));

        Assert.Equal("Textbox1", design.SelectedItem?.Name);                       // the new cell under A
        Assert.Equal(("Grid", 2, 0), (design.SelectedCell?.Tablix.Name, design.SelectedCell?.Row, design.SelectedCell?.Column));
        Assert.Equal("Row 3 inserted in Grid", design.History.UndoTitle);
        Assert.StartsWith("Inserted row 3 in Grid: 2 new textboxes (Textbox1, Textbox2).", design.Status);
        Assert.True(design.HasUnsavedChanges);
        Assert.Equal(3, design.Layout!.TablixAround(design.SelectedItem!)!.Rows.Count);

        design.Undo();
        Assert.Equal(read, design.Document.ToText());
        Assert.False(design.HasUnsavedChanges);
    }

    [Fact]
    public async Task A_column_deleted_narrows_the_merged_title_and_selects_the_tablix()
    {
        (DesignViewModel design, _) = await OpenAsync();
        design.SelectedItem = design.Document!.FindItem("B");

        Assert.Null(design.DeleteTablixColumn());

        Assert.Equal("Grid", design.SelectedItem?.Name);
        Assert.Null(design.Document.FindItem("B"));
        Assert.Equal(1, design.Document.FindItem("Head").Parent!.AsTablix()!.Rows[0][0].ColSpan);
        Assert.Equal("Deleted column 2 of Grid.", design.Status);
    }

    [Fact]
    public async Task Tablix_commands_need_a_body_cell()
    {
        (DesignViewModel design, _) = await OpenAsync();
        design.SelectedItem = design.Document!.FindItem("Title");
        Assert.Null(design.SelectedCell);
        Assert.StartsWith("Select a cell of a tablix first", design.InsertTablixColumn(right: true));

        design.SelectedItem = design.Document.FindItem("RowHead");                // a header cell
        Assert.Null(design.SelectedCell);
        Assert.NotNull(design.DeleteTablixRow());
        Assert.False(design.History.CanUndo);
    }
}

/// <summary>Real reports, copied into a scratch package folder: edited, saved, undone and saved again, the file comes back byte for byte.</summary>
public sealed class DesignEditingCorpusTests : IDisposable
{
    private readonly FakePackagesFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [CorpusFact]
    public async Task A_real_report_saved_then_undone_and_saved_again_is_the_file_it_was()
    {
        // One of plain line ends, one that stores carriage returns as &#xD; plus CRLF.
        foreach ((string package, string model, string report) in new[]
                 {
                     ("ApplicationSuite", "Foundation", "SalesInvoice"),
                     ("ApplicationSuite", "Foundation", "LedgerMatrixReportWithDim_CN"),
                 })
        {
            string source = Path.Combine(CorpusFactAttribute.Folder!, package, model, "AxReport", report + ".xml");
            if (!File.Exists(source)) continue;
            byte[] original = await File.ReadAllBytesAsync(source);
            _folder.AddModel(package, model);
            string path = Path.Combine(_folder.Root, package, model, "AxReport", report + ".xml");
            await File.WriteAllBytesAsync(path, original);

            var design = new DesignViewModel(new LabelTextService((_, _) => _ => null)) { PackagesFolder = _folder.Root };
            await design.OpenAsync(new ReportEntry(report, model, package, path));
            Assert.True(design.Document is not null, $"{report}: {design.Message}");
            Assert.Null(design.SaveBlocker);

            // A box placed on its own, moved; the first text run's value changed.
            design.SelectedItem = design.Layout!.Boxes.First(b => !b.InCell && b.Item.Top is not null).Item;
            Assert.Null(design.EditProperty(design.Properties.First(p => p.Name == "Top"), "0.123in"));
            if (design.Document!.AllItems().FirstOrDefault(i => i.TextRuns.Count > 0) is { } textbox)
            {
                design.SelectedItem = textbox;
                Assert.Null(design.EditProperty(design.Properties.First(p => p.Name.StartsWith("Paragraph", StringComparison.Ordinal)), "=\"Edited\" & \"<&>\""));
            }
            string edited = design.Document.ToText();

            Assert.True(await design.SaveAsync(), $"{report}: {design.Status}");
            Assert.Equal(edited, AxReportFile.Read(path).Designs.Single(d => d.Name == design.SelectedDesign!.Name).Text);

            while (design.History.CanUndo) design.Undo();
            Assert.True(await design.SaveAsync(), $"{report}: {design.Status}");
            byte[] saved = await File.ReadAllBytesAsync(path);
            Assert.True(original.AsSpan().SequenceEqual(saved), $"{report}: not the same bytes once undone");
        }
    }
}

/// <summary>Another report chosen in the explorer while the design shown has edits not saved.</summary>
public sealed class MainViewModelEditingTests : IDisposable
{
    private readonly FakePackagesFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public async Task The_edits_are_kept_with_their_report_unless_the_user_lets_them_go()
    {
        _folder.AddModel("Pkg", "Model");
        string rdl = TestRdl.Report2016(TestRdl.DataSet("Lines", "Id"), TestRdl.Textbox("Title", "Title", "1in", "0in", "2in", "0.25in"));
        _folder.WriteReport("Pkg", "Model", "Invoice", TestRdl.AxReport("Invoice", ("Report", rdl)));
        _folder.WriteReport("Pkg", "Model", "Packing", TestRdl.AxReport("Packing", ("Report", rdl)));
        var explorer = new ExplorerViewModel { PackagesFolder = _folder.Root };
        await explorer.LoadAsync();
        var design = new DesignViewModel(new LabelTextService((_, _) => _ => null));
        using var main = new MainViewModel(explorer, design);
        ReportEntry invoice = explorer.Reports.Single(r => r.Name == "Invoice"), packing = explorer.Reports.Single(r => r.Name == "Packing");

        explorer.SelectedReport = invoice;
        await main.OpenTask;
        design.SelectedItem = design.Document!.FindItem("Title");
        design.EditProperty(design.Properties.First(p => p.Name == "Top"), "2in");
        int asked = 0;
        design.ConfirmDiscard = _ => ++asked > 1;                                  // kept the first time, let go the second

        explorer.SelectedReport = packing;
        await main.OpenTask;
        Assert.Same(invoice, design.Report);
        Assert.Same(invoice, explorer.SelectedReport);                             // the list back on the report shown
        Assert.True(design.HasUnsavedChanges);

        explorer.SelectedReport = null;                                            // a search that hides it: no question
        Assert.Equal(1, asked);
        Assert.Same(invoice, design.Report);

        explorer.SelectedReport = packing;
        await main.OpenTask;
        Assert.Equal(2, asked);
        Assert.Same(packing, design.Report);
        Assert.False(design.HasUnsavedChanges);
    }
}
