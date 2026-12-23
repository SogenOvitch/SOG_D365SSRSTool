using D365KnowledgeBase.Labels;

namespace D365SSRSTool.Tests;

/// <summary>D365KnowledgeBase.Labels <see cref="LabelSearch"/>, behind the label finder: Find labels' rules over the files of a scan.</summary>
public sealed class LabelSearchTests : IDisposable
{
    private readonly FakePackagesFolder _folder = new();

    public LabelSearchTests()
    {
        _folder.AddModel("ApplicationPlatform", "ApplicationPlatform").AddModel("Custom", "Custom");
        _folder.WriteLabelFile("ApplicationPlatform", "ApplicationPlatform", "SYS_en-US", "SYS", null,
            "@SYS7149=Customer account", "@SYS71490=Customer accounts", "@SYS100=Total amount");
        _folder.WriteLabelFile("ApplicationPlatform", "ApplicationPlatform", "SYS_de", "SYS", "de", "@SYS7149=Debitorenkonto");
        _folder.WriteLabelFile("Custom", "Custom", "SOG_en-US", "SOG", null,
            "Total=Total", " ;Sum of the lines", "TotalDue=Total due", "Subtotal=Subtotal (Price)");
    }

    public void Dispose() => _folder.Dispose();

    private IReadOnlyList<LabelSearchHit> Find(string text, LabelSearchMatch match = LabelSearchMatch.Anywhere) =>
        LabelSearch.Search(LabelResolver.Scan(_folder.Root).ContentFiles, text, match);

    [Fact]
    public void Text_search_gives_the_shortest_texts_first_with_their_reference_and_description()
    {
        var hits = Find("total");

        Assert.Equal(["Total", "Total due", "Total amount", "Subtotal (Price)"], hits.Select(h => h.Text));
        Assert.Equal("@SOG:Total", hits[0].Reference);
        Assert.Equal("Sum of the lines", hits[0].Description);
        Assert.Equal("@SYS100", hits[2].Reference);   // a legacy id is its own reference
    }

    [Theory]
    [InlineData(LabelSearchMatch.Word, new[] { "Total", "Total due", "Total amount" })]  // not "Subtotal"
    [InlineData(LabelSearchMatch.Exact, new[] { "Total" })]
    public void Word_and_exact_matches(LabelSearchMatch match, string[] texts) =>
        Assert.Equal(texts, Find("TOTAL", match).Select(h => h.Text));

    [Fact]
    public void The_text_is_taken_literally() =>
        Assert.Equal("Subtotal (Price)", Assert.Single(Find("(price)")).Text);

    [Fact]
    public void An_id_searches_only_its_label_file_and_a_full_id_gives_that_label_alone()
    {
        Assert.Equal(["@SOG:Subtotal", "@SOG:Total", "@SOG:TotalDue"], Find("@SOG:tot").Select(h => h.Reference));
        Assert.Equal("@SOG:Total", Assert.Single(Find("@SOG:Total")).Reference);
        Assert.Equal("Customer account", Assert.Single(Find("@SYS7149")).Text);   // not @SYS71490
        Assert.Equal(["@SYS7149", "@SYS71490"], Find("@SYS714").Select(h => h.Reference));
    }

    [Fact]
    public void Searches_only_the_language_scanned() =>
        Assert.Equal("Debitorenkonto", Assert.Single(LabelSearch.Search(LabelResolver.Scan(_folder.Root, "de").ContentFiles, "konto")).Text);

    // As the add-ins' LabelSearchEngine: its own list of label files, here of two languages.
    private sealed class Engine(string root) : LabelSearch
    {
        public List<string?> Asked { get; } = [];

        protected override IEnumerable<LabelSearchFile> LabelFiles(string language)
        {
            Asked.Add(language);
            return new[] { "en-US", "de" }.Where(l => language is null || l == language)
                .SelectMany(l => LabelResolver.Scan(root, l).ContentFiles.Select(f => new LabelSearchFile(f.Key, l, f.Value)))
                .Append(new LabelSearchFile("Gone", "de", Path.Combine(root, "nowhere.label.txt")));
        }
    }

    [Fact]
    public void A_subclass_says_where_the_label_files_are_in_one_language_or_all()
    {
        var engine = new Engine(_folder.Root);
        Assert.Equal([("SYS", "de", "Debitorenkonto"), ("SYS", "en-US", "Customer account")], engine.Find("@SYS7149").Select(h => (h.LabelFileId, h.Language, h.Text)));
        Assert.Equal("Debitorenkonto", Assert.Single(engine.Find("konto", language: "de")).Text);
        Assert.Throws<InvalidOperationException>(() => engine.Find(" "));
        Assert.Equal([null, "de"], engine.Asked);                       // not asked for an empty text
        Assert.Null(Find("total")[0].Language);                         // given files, no language
    }

    [Fact]
    public void The_labels_are_read_as_the_label_file_reader_reads_them()
    {
        string[] lines = ["; not a label", "Spaced  = text ", "   ;  Its note  ", "@SYS12=  legacy", "#Hash note", " Indented=x", "", "NoText=", "1Digit=x", "=x", "A.B=x", "Equal=a=b", "Last=;x"];
        _folder.WriteLabelFile("Custom", "Custom", "ODD_en-US", "ODD", null, lines);
        string path = LabelResolver.Scan(_folder.Root).ContentFiles["ODD"];
        static string Row(string id, string text, string note) => $"{id}|{text}|{note}";
        Assert.Equal(LabelResourceFile.Read(path).Entries.Select(e => Row(e.Id, e.Text, e.Description)), new Reader().Read(path).Select(e => Row(e.Id, e.Text, e.Description)));
        Assert.Equal(["Spaced", "@SYS12", "Indented", "Equal", "Last"], new Reader().Read(path).Select(e => e.Id));
    }

    private sealed class Reader : LabelSearch
    {
        protected override IEnumerable<LabelSearchFile> LabelFiles(string language) => [];
        public IEnumerable<LabelEntry> Read(string path) => ReadLabels(new LabelSearchFile("ODD", "en-US", path));
    }

    [Fact]
    public void An_empty_text_is_refused() =>
        Assert.Throws<InvalidOperationException>(() => Find("  "));

    [Fact]
    public async Task The_finder_searches_the_language_picked_and_says_why_when_nothing_is_found()
    {
        var finder = new D365SSRSTool.Core.ViewModels.LabelFinderViewModel(
            language => Task.FromResult(LabelResolver.Scan(_folder.Root, language).ContentFiles), "en-US", "account");
        await finder.FindAsync();
        Assert.Equal(["@SYS7149", "@SYS71490"], finder.Results.Select(h => h.Reference));
        Assert.Equal("@SYS7149", finder.SelectedResult?.Reference);
        Assert.StartsWith("2 labels in ", finder.Status);

        finder.Language = "de";
        await finder.FindAsync();
        Assert.Empty(finder.Results);
        Assert.Equal("No de label matches.", finder.Status);

        finder.Text = "";
        await finder.FindAsync();
        Assert.StartsWith("Enter a text", finder.Status);
    }
}
