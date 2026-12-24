using System.Xml;
using D365KnowledgeBase.Reports;
using D365SSRSTool.Contracts;
using D365SSRSTool.Core.Catalog;
using D365SSRSTool.Core.Design;
using D365SSRSTool.Core.ViewModels;

namespace D365SSRSTool.Tests;

/// <summary>Images: added from a file, a field or an address, and changed from one to another.</summary>
public sealed class DesignImageTests : IDisposable
{
    // A picture of one pixel.
    private static readonly byte[] Png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==");

    private readonly FakePackagesFolder _folder = new();

    private static readonly string Rdl = TestRdl.Report2016(
        TestRdl.DataSet("Lines", "Name", "Amount") +
        "<DataSet Name=\"Header\"><Query><DataSourceName>Src</DataSourceName><CommandText /></Query><Fields>" +
        "<Field Name=\"Company\"><DataField>Company</DataField><rd:TypeName>System.String</rd:TypeName></Field>" +
        "<Field Name=\"Logo\"><DataField>Logo</DataField><rd:TypeName>System.Byte[]</rd:TypeName></Field></Fields></DataSet>",
        TestRdl.LinesTable() + TestRdl.Textbox("Free", "Free", "2in", "0in", "1in", "0.25in"));

    public void Dispose() => _folder.Dispose();

    private async Task<DesignViewModel> OpenAsync(string select)
    {
        _folder.AddModel("Pkg", "Model", customizable: true);
        string path = _folder.WriteReport("Pkg", "Model", "Invoice", TestRdl.AxReport("Invoice", ("Report", Rdl)));
        var design = new DesignViewModel(new LabelTextService((_, _) => _ => null))
        {
            PackagesFolder = _folder.Root,
            ValidateRdl = (_, _) => Task.FromResult(new ValidateResponse { Schema = RdlNamespaces.Rdl2016 }),
        };
        await design.OpenAsync(new ReportEntry("Invoice", "Model", "Pkg", path));
        design.SelectedItem = design.Document!.FindItem(select);
        return design;
    }

    private string File(string name, byte[]? data = null)
    {
        string path = Path.Combine(_folder.Root, name);
        System.IO.File.WriteAllBytes(path, data ?? Png);
        return path;
    }

    /// <summary>The dialog of a new image, answered; not added yet.</summary>
    internal static ItemDraftViewModel Ask(DesignViewModel design, string? source = null, string? picture = null)
    {
        ItemDraft? asked = null;
        void Requested(object? sender, ItemDraft draft) => asked = draft;
        design.ItemRequested += Requested;
        Assert.Null(design.AddItem("Image"));
        design.ItemRequested -= Requested;
        var dialog = new ItemDraftViewModel(design, asked!);
        if (source is not null) Input(dialog, ItemInput.Source).Text = source;
        if (picture is not null) Input(dialog, ItemInput.Picture).Text = picture;
        return dialog;
    }

    private static ItemInputChoice Input(ItemDraftViewModel dialog, ItemInput input) => dialog.Inputs.Single(i => i.Input == input);

    private static PropertyRow Row(DesignViewModel design, string name) => design.Properties.Single(p => p.Group == "Image" && p.Name == name);

    private static string Shown(DesignViewModel design) =>
        string.Join(' ', design.SelectedItem!.Element.ChildNodes.OfType<XmlElement>().TakeWhile(e => e.LocalName != "Top" && e.LocalName != "Style").Select(e => $"{e.LocalName}={e.InnerText}"));

    [Fact]
    public async Task A_file_is_embedded_once_and_undone_with_its_image()
    {
        DesignViewModel design = await OpenAsync("Free");
        string before = design.Document!.ToText();
        ItemDraftViewModel dialog = Ask(design);
        Assert.False(dialog.ReadsData);
        Assert.True(Input(dialog, ItemInput.Picture).TakesFile);
        Assert.False(Input(dialog, ItemInput.MimeType).IsAsked);
        Assert.False(dialog.Add());
        Assert.Equal("Image: choose a file, or an image already in the report.", dialog.Outcome);

        Input(dialog, ItemInput.Picture).Text = File("2 our-logo.png");
        Assert.True(dialog.Add(), dialog.Outcome);
        Assert.Equal("Source=Embedded Value=Image_2_our_logo Sizing=FitProportional", Shown(design));
        RdlEmbeddedImage embedded = Assert.Single(design.Document.EmbeddedImages);
        Assert.Equal(("Image_2_our_logo", "image/png"), (embedded.Name, embedded.MimeType));
        Assert.Equal(Png, embedded.Data);
        Assert.Equal("Added Image Image1 to Body: 1 KB embedded as Image_2_our_logo.", design.Status);

        // The same bytes under another name: the one there is used.
        Assert.True(Ask(design, picture: File("copy.png")).Add());
        Assert.Single(design.Document.EmbeddedImages);
        Assert.Equal("Image_2_our_logo", design.SelectedItem!.Property("Value"));

        design.Undo();
        design.Undo();
        Assert.Equal(before, design.Document.ToText());
    }

    [Fact]
    public async Task The_images_element_goes_where_Visual_Studio_writes_it()
    {
        DesignViewModel design = await OpenAsync("Free");
        Assert.True(Ask(design, picture: File("logo.png")).Add());
        XmlElement images = design.Document!.EmbeddedImages[0].Element.ParentNode as XmlElement ?? throw new InvalidOperationException();
        string[] order = [.. images.ParentNode!.ChildNodes.OfType<XmlElement>().Select(e => e.LocalName)];
        int at = Array.IndexOf(order, "EmbeddedImages");
        Assert.True(at > Array.IndexOf(order, "ReportSections"));
        Assert.DoesNotContain(order[..at], n => n is "Language" or "ReportUnitType" or "ReportID");
    }

    [Fact]
    public async Task A_field_is_read_as_its_place_needs()
    {
        DesignViewModel design = await OpenAsync("Free");
        ItemDraftViewModel dialog = Ask(design, "Database");
        Assert.True(Input(dialog, ItemInput.MimeType).IsAsked);
        Assert.False(Input(dialog, ItemInput.Picture).TakesFile);
        Assert.Equal("=First(Fields!Logo.Value, \"Header\")", Input(dialog, ItemInput.Picture).Text);         // the one that holds a picture
        Assert.True(dialog.Add());
        Assert.Equal("Source=Database Value==First(Fields!Logo.Value, \"Header\") MIMEType=image/bmp Sizing=FitProportional", Shown(design));

        // In a cell of the table on Lines: its own fields bare, by name too.
        design = await OpenAsync("D1");
        dialog = Ask(design, "Database", "name");
        Assert.True(dialog.Add(), dialog.Outcome);
        Assert.StartsWith("Source=Database Value==Fields!Name.Value MIMEType", Shown(design), StringComparison.Ordinal);
        Assert.Null(design.SelectedItem!.Property("Top"));

        dialog = Ask(await OpenAsync("Free"), "Database", "Nope");
        Assert.False(dialog.Add());
        Assert.Equal("Image: \"Nope\" is neither a field nor an expression (=...).", dialog.Outcome);
    }

    [Fact]
    public async Task An_address_is_kept_and_a_file_of_this_pc_is_not_one()
    {
        DesignViewModel design = await OpenAsync("Free");
        ItemDraftViewModel dialog = Ask(design, "External", @"C:\logo.png");
        Assert.False(dialog.Add());
        Assert.Contains("where the report server cannot read it", dialog.Outcome);
        Input(dialog, ItemInput.Picture).Text = "https://example.com/logo.png";
        Assert.True(dialog.Add());
        Assert.Equal("Source=External Value=https://example.com/logo.png Sizing=FitProportional", Shown(design));
        Assert.Empty(design.Document!.EmbeddedImages);
    }

    [Fact]
    public async Task The_bytes_say_what_a_picture_is()
    {
        DesignViewModel design = await OpenAsync("Free");
        Assert.True(Ask(design, picture: File("photo.png", [0xFF, 0xD8, 0xFF, 0xE0, 0, 0])).Add());
        Assert.Equal("image/jpeg", design.Document!.EmbeddedImages[0].MimeType);

        ItemDraftViewModel dialog = Ask(design, picture: File("drawing.svg", "<svg/>"u8.ToArray()));
        Assert.False(dialog.Add());
        Assert.Equal("drawing.svg is not a picture SSRS shows: PNG, JPEG, GIF or BMP.", dialog.Outcome);
        Assert.Contains("neither an image of this report nor a file", Refused("missing.png"));

        string? Refused(string picture)
        {
            ItemDraftViewModel asked = Ask(design, picture: picture);
            Assert.False(asked.Add());
            return asked.Outcome;
        }
    }

    [Fact]
    public async Task An_image_goes_from_one_source_to_another()
    {
        DesignViewModel design = await OpenAsync("Free");
        Assert.True(Ask(design, "External", "https://example.com/logo.png").Add());
        string external = design.Document!.ToText();

        Assert.Null(design.EditProperty(Row(design, "Source"), "database"));
        Assert.StartsWith("Source=Database Value=https://example.com/logo.png MIMEType=image/bmp", Shown(design), StringComparison.Ordinal);
        Assert.Equal("Source of Image1: Database. Now choose its Value: the field that holds it.", design.Status);
        Assert.Equal("=First(Fields!Logo.Value, \"Header\")", Row(design, "Value").Suggestions![0]);
        Assert.Null(design.EditProperty(Row(design, "MIMEType"), "image/png"));
        design.Undo();
        design.Undo();
        Assert.Equal(external, design.Document.ToText());

        // A file from the menu, or its path as the value.
        Assert.True(design.CanSetImageFile);
        Assert.Null(design.SetImageFile(File("logo.png")));
        Assert.Equal("Source=Embedded Value=logo Sizing=FitProportional", Shown(design));
        Assert.Equal("Image of Image1: 1 KB embedded as logo.", design.Status);
        Assert.Null(design.EditProperty(Row(design, "Value"), File("photo.jpg", [0xFF, 0xD8, 0xFF, 0xE0])));
        Assert.Equal(["logo", "photo"], Row(design, "Value").Suggestions);
        Assert.Equal("photo", Row(design, "Value").Value);
        Assert.NotNull(design.EditProperty(Row(design, "Value"), "other"));
        Assert.NotNull(design.EditProperty(Row(design, "Sizing"), "Stretch"));
        Assert.Null(design.EditProperty(Row(design, "Sizing"), "clip"));
        Assert.Equal("Clip", design.SelectedItem!.Property("Sizing"));
        Assert.DoesNotContain(design.Properties, p => p.Name == "MIMEType");
    }

    [Fact]
    public async Task Saved_a_picture_goes_to_the_report_too_where_the_build_reads_it()
    {
        DesignViewModel design = await OpenAsync("Free");
        Assert.True(Ask(design, picture: File("logo.png")).Add());
        Assert.True(await design.SaveAsync(), design.Status);
        AxReportFile saved = AxReportFile.Read(design.Report!.FilePath);
        AxReportEmbeddedImageEntry image = Assert.Single(saved.EmbeddedImages);
        Assert.Equal(("logo", "image/png"), (image.Name, image.MimeType));
        Assert.Equal(Png, image.Data);

        // Saved again without a new one, the file changes in the design only.
        string images = Section(design);
        Assert.Null(design.EditProperty(Row(design, "Sizing"), "Fit"));
        Assert.True(await design.SaveAsync(), design.Status);
        Assert.Equal(images, Section(design));

        static string Section(DesignViewModel design)
        {
            string text = System.IO.File.ReadAllText(design.Report!.FilePath);
            return text[text.LastIndexOf("</Designs>", StringComparison.Ordinal)..];
        }
    }

    [Fact]
    public async Task Another_design_s_pictures_can_be_chosen_and_their_names_are_taken()
    {
        DesignViewModel design = await OpenAsync("Free");
        Assert.True(Ask(design, picture: File("logo.png")).Add());
        Assert.Null(await design.DuplicateDesignAsync("Copy"));                            // not saved: in the copy, and in the report
        Assert.Equal("logo", Assert.Single(AxReportFile.Read(design.Report!.FilePath).EmbeddedImages).Name);

        design.SelectedDesign = design.Designs.Single(d => d.Name == "Report");             // whose RDL has none
        Assert.Empty(design.Document!.EmbeddedImages);
        design.SelectedItem = design.Document.FindItem("Free");
        ItemDraftViewModel dialog = Ask(design);
        Assert.Equal(["logo"], Input(dialog, ItemInput.Picture).Choices);
        Assert.Equal("logo", Input(dialog, ItemInput.Picture).Text);
        Assert.True(dialog.Add());
        Assert.Equal(Png, design.EmbeddedPicture("Logo"));
        Assert.Empty(design.Document.EmbeddedImages);

        // Another picture in a file of that name takes another one.
        Assert.Null(design.SetImageFile(File("logo.png", [0xFF, 0xD8, 0xFF, 0xE0])));
        Assert.Equal("logo1", design.SelectedItem!.Property("Value"));
        Assert.True(await design.SaveAsync(), design.Status);
        Assert.Equal(["logo", "logo1"], AxReportFile.Read(design.Report.FilePath).EmbeddedImages.Select(i => i.Name));
    }
}
