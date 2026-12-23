using D365KnowledgeBase.Labels;

namespace D365SSRSTool.Tests;

/// <summary>
/// D365KnowledgeBase.Labels <see cref="LabelResolver.OnDemand"/> (used by the design pane and the engine): the texts of
/// <see cref="LabelResolver.Scan"/>, found from the references resolved instead of every descriptor read first.
/// </summary>
public sealed class LabelResolverOnDemandTests : IDisposable
{
    private readonly FakePackagesFolder _folder = new();

    public LabelResolverOnDemandTests()
    {
        _folder.AddModel("ApplicationPlatform", "ApplicationPlatform").AddModel("Retail", "Retail").AddModel("Custom", "Custom");
        _folder.WriteLabelFile("ApplicationPlatform", "ApplicationPlatform", "SYS_en-US", "SYS", "en-Us", "@SYS7149=Customer account");
        _folder.WriteLabelFile("ApplicationPlatform", "ApplicationPlatform", "SYS_de", "SYS", "de", "@SYS7149=Debitorenkonto");
        _folder.WriteLabelFile("Retail", "Retail", "Russia_Retail_en-US", "RussiaRetail", null, "Store=Store (RU)");
        _folder.WriteLabelFile("Custom", "Custom", "Netting.ar.label", "Netting", "ar", "Total=إجمالي");
        _folder.WriteLabelFile("Custom", "Custom", "Netting_en-US", "Netting", null, "Total=Total");
    }

    public void Dispose() => _folder.Dispose();

    [Theory]
    [InlineData("en-US", "@SYS7149", "Customer account")]   // descriptor language spelled en-Us
    [InlineData("de", "@SYS7149", "Debitorenkonto")]
    [InlineData("en-US", "@RussiaRetail:Store", "Store (RU)")]  // descriptor not named after its id, no Language element
    [InlineData("ar", "@Netting:Total", "إجمالي")]              // named <Id>.<language>.label
    [InlineData("en-US", "@Netting:Total", "Total")]
    public void Gives_the_texts_of_a_full_scan(string language, string reference, string text)
    {
        Assert.Equal(text, LabelResolver.OnDemand(_folder.Root, language).Resolve(reference));
        Assert.Equal(text, LabelResolver.Scan(_folder.Root, language).Resolve(reference));
    }

    [Fact]
    public void Reads_only_the_label_files_of_the_references_resolved()
    {
        LabelResolver labels = LabelResolver.OnDemand(_folder.Root);
        Assert.Empty(labels.ContentFiles);

        Assert.Equal("Customer account", labels.Resolve("@SYS7149"));

        Assert.Equal("SYS", Assert.Single(labels.ContentFiles).Key);
    }

    [Fact]
    public void A_label_file_no_model_has_is_unknown_and_its_labels_unresolved()
    {
        LabelResolver labels = LabelResolver.OnDemand(_folder.Root, "de");

        Assert.False(labels.HasLabelFile("RussiaRetail"));             // en-US only
        Assert.False(labels.TryResolve("@Missing:Label", out _));
        Assert.False(labels.TryResolve("@Missing:Label", out _));      // asked twice: the miss is remembered
        Assert.True(labels.HasLabelFile("sys"));                       // ids without case
    }

    [Fact]
    public void The_first_model_with_the_label_file_wins_as_in_a_scan()
    {
        _folder.AddModel("ZOverride", "ZOverride");
        _folder.WriteLabelFile("ZOverride", "ZOverride", "SYS_en-US", "SYS", null, "@SYS7149=Overridden");

        string? scanned = LabelResolver.Scan(_folder.Root).ContentFiles["SYS"];
        LabelResolver labels = LabelResolver.OnDemand(_folder.Root);
        labels.Resolve("@SYS7149");

        Assert.Equal(scanned, labels.ContentFiles["SYS"]);
    }

    /// <summary>On the devbox: the same content file as a scan for SYS, a report's label files and the oddly named ones.</summary>
    [CorpusFact]
    public void Finds_the_content_files_a_scan_finds_on_the_devbox()
    {
        string folder = CorpusFactAttribute.Folder!;
        LabelResolver scanned = LabelResolver.Scan(folder);
        LabelResolver labels = LabelResolver.OnDemand(folder);

        foreach (string id in new[] { "SYS", "AccountsReceivable", "SalesInvoice", "RussiaRetail", "CustVendNetting", "NoSuchLabelFile" })
            Assert.Equal(scanned.ContentFiles.GetValueOrDefault(id), labels.HasLabelFile(id) ? labels.ContentFiles[id] : null);
    }
}
