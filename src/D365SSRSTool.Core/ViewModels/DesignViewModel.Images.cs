using System.IO;
using System.Xml;
using D365KnowledgeBase.Reports;
using D365SSRSTool.Core.Design;

namespace D365SSRSTool.Core.ViewModels;

/// <summary>
/// Editing: images. An image shows one embedded in the report (<c>Embedded</c>, from a file), a field that holds one
/// (<c>Database</c>: the company logo of D365's documents) or the one at an address (<c>External</c>).
/// </summary>
/// <remarks>
/// The report element has its own list of embedded images, shared by its designs: the build writes it into each design
/// and drops what the design's RDL holds. A new one goes into the RDL (undone with its edit), then into that list at Save.
/// </remarks>
public sealed partial class DesignViewModel
{
    private const string Embedded = "Embedded", Database = "Database", External = "External";

    // What Microsoft's reports give a field that holds a picture.
    private const string DefaultMimeType = "image/bmp";

    /// <summary>Where an image comes from, as RDL names it.</summary>
    public static IReadOnlyList<string> ImageSources { get; } = [Embedded, Database, External];

    private static readonly IReadOnlyList<string> Sizings = ["FitProportional", "Fit", "AutoSize", "Clip"];

    // The report's elements an EmbeddedImages comes before, in the order Visual Studio writes them; and any rd:* one.
    private static readonly HashSet<string> AfterImages =
        ["Language", "CodeModules", "Classes", "Variables", "DeferVariableEvaluation", "ConsumeContainerWhitespace", "DataTransform", "DataSchema", "DataElementName", "DataElementStyle"];

    /// <summary>What a new image can show from <paramref name="source"/>, and what it starts as.</summary>
    public (IReadOnlyList<string> Choices, string Default) ImageChoices(ItemDraft draft, string source)
    {
        IReadOnlyList<string> choices = Pictures(source, ScopeDataSet(draft.Target.Place.Scope));
        return (choices, source == Embedded || source == Database && HoldsPictures ? choices.FirstOrDefault() ?? string.Empty : string.Empty);
    }

    /// <summary>The bytes of an embedded image: the report's, which the build prints, else the design's (not saved yet). Null when neither has it.</summary>
    public byte[]? EmbeddedPicture(string name) =>
        EmbeddedPictures().FirstOrDefault(i => i.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).Data?.Invoke();

    private IEnumerable<(string Name, Func<byte[]?> Data)> EmbeddedPictures() =>
        (_file?.EmbeddedImages.Select(i => (i.Name, (Func<byte[]?>)(() => i.Data))) ?? [])
        .Concat(Document?.EmbeddedImages.Select(i => (i.Name, (Func<byte[]?>)(() => i.Data))) ?? [])
        .DistinctBy(i => i.Name, StringComparer.OrdinalIgnoreCase);

    private bool HoldsPictures => Data.Where(d => d.IsDataSet).SelectMany(d => d.Children).Any(IsPicture);

    private static bool IsPicture(DataNode field) => field.Detail == "Byte[]";

    // The images embedded; the fields, those that hold one first; nothing for an address.
    private IReadOnlyList<string> Pictures(string source, string? dataSet) => source switch
    {
        Embedded => [.. EmbeddedPictures().Select(i => i.Name)],
        Database => [.. Data.Where(d => d.IsDataSet).OrderBy(d => IsScope(d, dataSet) ? 0 : 1)
                            .SelectMany(d => d.Children.Select(f => (Field: f, Text: "=" + FieldText(d, f, dataSet))))
                            .OrderBy(f => IsPicture(f.Field) ? 0 : 1).Select(f => f.Text)],
        _ => [],
    };

    private static bool IsScope(DataNode dataSet, string? scope) => dataSet.Name.Equals(scope, StringComparison.OrdinalIgnoreCase);

    // A field as an expression reads it: bare on its own dataset, its first value from elsewhere.
    private static string FieldText(DataNode dataSet, DataNode field, string? scope) =>
        IsScope(dataSet, scope) ? $"Fields!{field.Name}.Value" : $"First(Fields!{field.Name}.Value, \"{dataSet.Name}\")";

    // What was typed for an image as RDL holds it, and the file to embed when it names one. Returns why not, or null.
    private string? ResolveImage(string source, string typed, string? dataSet, out string value, out ImageFile? file)
    {
        (value, file) = (typed.Trim().Trim('"'), null);
        if (typed.TrimStart().StartsWith('=')) value = typed.Trim();
        string text = value;
        if (text.Length == 0)
            return source switch
            {
                Embedded => "Image: choose a file, or an image already in the report.",
                Database => "Image: choose the field that holds it.",
                _ => "Image: give its address (https://...).",
            };
        if (text.StartsWith('=')) return null;
        switch (source)
        {
            case Embedded:
                if (EmbeddedPictures().FirstOrDefault(i => i.Name.Equals(text, StringComparison.OrdinalIgnoreCase)) is { Name: { } known })
                {
                    value = known;
                    return null;
                }
                return File.Exists(text) ? ImageFile.TryRead(text, out file) : $"Image: \"{text}\" is neither an image of this report nor a file.";
            case Database:
                if (Data.Where(d => d.IsDataSet).OrderBy(d => IsScope(d, dataSet) ? 0 : 1)
                        .SelectMany(d => d.Children.Select(f => (DataSet: d, Field: f)))
                        .FirstOrDefault(f => f.Field.Name.Equals(text, StringComparison.OrdinalIgnoreCase)) is not { Field: { } field } found)
                    return $"Image: \"{text}\" is neither a field nor an expression (=...).";
                value = "=" + FieldText(found.DataSet, field, dataSet);
                return null;
            default:
                return Path.IsPathFullyQualified(text) && !text.StartsWith(@"\\", StringComparison.Ordinal)
                    ? $"Image: {text} is on this PC, where the report server cannot read it: choose the source {Embedded}."
                    : null;
        }
    }

    // The change that embeds a picture, and the name it has in the report; no change when the report holds the same one already.
    private (string Name, RdlChange? Change) Embed(RdlDocument document, ImageFile file, HashSet<string> used)
    {
        if (EmbeddedPictures().FirstOrDefault(i => i.Data() is { } data && data.AsSpan().SequenceEqual(file.Data)) is { Name: { } same }) return (same, null);
        used.UnionWith(EmbeddedPictures().Select(i => i.Name));                     // another design's of that name shows something else
        string name = UniqueName(used, file.Name, plainFirst: true), ns = document.Root.NamespaceURI;
        XmlElement image = document.Xml.CreateElement("EmbeddedImage", ns);
        image.SetAttribute("Name", name);
        RdlItems.Add(document.Xml, ns, image, "MIMEType", file.MimeType);
        RdlItems.Add(document.Xml, ns, image, "ImageData", Convert.ToBase64String(file.Data));
        if (RdlItems.Child(document.Root, "EmbeddedImages") is { } images) return (name, RdlChange.AddElement(images, image));

        images = document.Xml.CreateElement("EmbeddedImages", ns);
        images.AppendChild(image);
        XmlElement? next = document.Root.ChildNodes.OfType<XmlElement>().FirstOrDefault(e => e.NamespaceURI != ns || AfterImages.Contains(e.LocalName));
        return (name, next is null ? RdlChange.AddElement(document.Root, images) : RdlChange.InsertElement(next, images, after: false));
    }

    // A new image as its dialog was answered.
    private string? AddImage(RdlDocument document, ItemDraft draft, string name, HashSet<string> used, IReadOnlyDictionary<ItemInput, string> inputs)
    {
        AddTarget target = draft.Target;
        string source = inputs.GetValueOrDefault(ItemInput.Source, Embedded), sizing = inputs.GetValueOrDefault(ItemInput.Sizing, Sizings[0]);
        if (!ImageSources.Contains(source)) return Refuse($"Source: {string.Join(", ", ImageSources)}.");
        if (!Sizings.Contains(sizing)) return Refuse($"Sizing: {string.Join(", ", Sizings)}.");
        string? type = source == Database ? inputs.GetValueOrDefault(ItemInput.MimeType, DefaultMimeType) : null;
        if (type is not null && !ImageFile.MimeTypes.Contains(type)) return Refuse($"MIME type: {string.Join(", ", ImageFile.MimeTypes)}.");
        if (ResolveImage(source, inputs.GetValueOrDefault(ItemInput.Picture, string.Empty), ScopeDataSet(target.Place.Scope), out string value, out ImageFile? file) is { } wrong)
            return Refuse(wrong);

        var embedding = new List<RdlChange>();
        if (file is not null)
        {
            (value, RdlChange? change) = Embed(document, file, used);
            if (change is not null) embedding.Add(change);
        }
        XmlElement element = RdlItems.Image(document.Xml, target.Place.Container.NamespaceURI, name, (source, value, type, sizing),
                                            target.Replaced is null ? (Format(target.Place.Top, "in"), Format(target.Place.Left, "in")) : null);
        string grown = AddMade(document, target, element, embedding);
        Status = $"Added Image {name} to {target.Place.Where}{InPlaceOf(target)}: {Shows(file, value, embedding.Count > 0)}.{grown}";
        return null;
    }

    private static string Shows(ImageFile? file, string value, bool isNew) =>
        file is null ? value : isNew ? $"{file.Size} embedded as {value}" : $"{value}, the same picture, already in the report";

    /// <summary>Shows the picture of a file in the image selected, embedded in the report. Returns why it was refused, or null.</summary>
    public string? SetImageFile(string path)
    {
        if (SelectedItem is not { Kind: "Image" } image) return Refuse("Select an image first.");
        return SetImage(image, Embedded, path);
    }

    /// <summary>One image is selected: a file can be put in it.</summary>
    public bool CanSetImageFile => SelectedItem is { Kind: "Image" } && _selection.Count == 1;

    private IEnumerable<PropertyRow> ImageRows(RdlReportItem image)
    {
        string source = image.Property("Source") ?? External;
        yield return new PropertyRow("Image", "Source", source) { Choices = ImageSources, RemoveWhenEmpty = false, Set = to => SetImageSource(image, to) };
        yield return new PropertyRow("Image", "Value", image.Property("Value") ?? "")
            { AllowsExpression = true, RemoveWhenEmpty = false, Suggestions = Pictures(source, ScopeDataSet(image)), Set = value => SetImage(image, source, value) };
        if (source == Database)
            yield return new PropertyRow("Image", "MIMEType", image.Property("MIMEType") ?? "")
                { Owner = image.Element, Path = "MIMEType", AllowsExpression = true, RemoveWhenEmpty = false, Suggestions = ImageFile.MimeTypes };
        yield return new PropertyRow("Image", "Sizing", image.Property("Sizing") ?? "") { Owner = image.Element, Path = "Sizing", Choices = Sizings };
    }

    // Another source: what the image showed means nothing there, so its value is to be chosen again.
    private string? SetImageSource(RdlReportItem image, string source)
    {
        if (Document is null) return null;
        List<RdlChange> changes = SourceChanges(image, source);
        if (changes.Count == 0) return null;
        Do(new DesignEdit($"Source of {image.Name}", changes));
        Status = $"Source of {image.Name}: {source}. Now choose its Value: " + source switch
        {
            Embedded => "an image of the report, or the path of a file.",
            Database => "the field that holds it.",
            _ => "its address.",
        };
        return null;
    }

    private static List<RdlChange> SourceChanges(RdlReportItem image, string source)
    {
        var changes = new List<RdlChange>();
        if (RdlChange.SetProperty(image.Element, "Source", source) is { } change) changes.Add(change);
        XmlElement? type = RdlItems.Child(image.Element, "MIMEType");
        if (source != Database && type is not null) changes.Add(RdlChange.RemoveElement(type));
        if (source == Database && type is null)
        {
            type = image.Element.OwnerDocument.CreateElement("MIMEType", image.Element.NamespaceURI);
            type.InnerText = DefaultMimeType;
            changes.Add(RdlItems.Child(image.Element, "Value") is { } value ? RdlChange.InsertElement(value, type, after: true) : RdlChange.AddElement(image.Element, type));
        }
        return changes;
    }

    private string? SetImage(RdlReportItem image, string source, string typed)
    {
        if (Document is not { } document) return null;
        if (ResolveImage(source, typed, ScopeDataSet(image), out string value, out ImageFile? file) is { } wrong) return Refuse(wrong);
        var changes = new List<RdlChange>();
        bool isNew = false;
        if (file is not null)
        {
            (value, RdlChange? embedded) = Embed(document, file, UsedNames(document));
            if (isNew = embedded is not null) changes.Add(embedded!);
        }
        changes.AddRange(SourceChanges(image, source));
        if (RdlChange.SetProperty(image.Element, "Value", value) is { } change) changes.Add(change);
        if (changes.Count == 0) return null;
        Do(new DesignEdit($"Image of {image.Name}", changes));
        Status = $"Image of {image.Name}: {Shows(file, value, isNew)}.";
        return null;
    }
}
