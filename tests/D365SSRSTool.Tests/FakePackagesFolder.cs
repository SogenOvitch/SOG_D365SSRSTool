namespace D365SSRSTool.Tests;

/// <summary>
/// A throw-away PackagesLocalDirectory on disk: packages with a <c>Descriptor</c> file per model and empty element
/// files. Add models and reports, then point the code under test at <see cref="Root"/>.
/// </summary>
public sealed class FakePackagesFolder : IDisposable
{
    public FakePackagesFolder()
    {
        Root = Path.Combine(Path.GetTempPath(), "D365SSRSTool.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Root);
    }

    public string Root { get; }

    /// <summary>Adds a model to a package (creating both as needed) with the given report element files.</summary>
    public FakePackagesFolder AddModel(string package, string model, params string[] reports) => AddModel(package, model, true, reports);

    /// <summary>As <see cref="AddModel(string, string, string[])"/>; a model not <paramref name="customizable"/> is Microsoft's, as ApplicationSuite.</summary>
    public FakePackagesFolder AddModel(string package, string model, bool customizable, params string[] reports)
    {
        string packageFolder = Path.Combine(Root, package);
        Directory.CreateDirectory(Path.Combine(packageFolder, "Descriptor"));
        File.WriteAllText(Path.Combine(packageFolder, "Descriptor", model + ".xml"),
            $"<AxModelInfo><Name>{model}</Name><ModelModule>{package}</ModelModule><Customization>{(customizable ? "Allow" : "DoNotAllow")}</Customization></AxModelInfo>");

        string reportFolder = Path.Combine(packageFolder, model, "AxReport");
        Directory.CreateDirectory(reportFolder);
        foreach (string report in reports)
            File.WriteAllText(Path.Combine(reportFolder, report + ".xml"), $"<AxReport><Name>{report}</Name></AxReport>");
        return this;
    }

    /// <summary>Writes a report's element file with the given content (an AxReport with its designs); returns its path.</summary>
    public string WriteReport(string package, string model, string report, string xml)
    {
        string path = Path.Combine(Root, package, model, "AxReport", report + ".xml");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, xml);
        return path;
    }

    /// <summary>
    /// Writes a table of a model (named <c>Table.Suffix</c>: an extension of Table) with fields given as
    /// <c>Name:Real:ExtendedDataType</c>, the extended data type optional.
    /// </summary>
    public void WriteTable(string package, string model, string table, params string[] fields)
    {
        string kind = table.Contains('.') ? "AxTableExtension" : "AxTable";
        string folder = Path.Combine(Root, package, model, kind);
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, table + ".xml"),
            $"<{kind} xmlns:i=\"http://www.w3.org/2001/XMLSchema-instance\"><Name>{table}</Name><Fields>" +
            string.Concat(fields.Select(f => f.Split(':')).Select(f => $"<AxTableField xmlns=\"\" i:type=\"AxTableField{f[1]}\"><Name>{f[0]}</Name>" +
                (f.Length > 2 ? $"<ExtendedDataType>{f[2]}</ExtendedDataType>" : string.Empty) + "</AxTableField>")) +
            $"</Fields></{kind}>");
    }

    /// <summary>
    /// Writes a label file of a model: its <c>AxLabelFile</c> descriptor named <paramref name="descriptorName"/>
    /// (<c>&lt;LabelFileId&gt;_&lt;language&gt;</c> usually) and its content file of <c>Id=Text</c> lines. A null
    /// <paramref name="language"/> leaves the <c>Language</c> element out, as Visual Studio does for en-US.
    /// </summary>
    public void WriteLabelFile(string package, string model, string descriptorName, string labelFileId, string? language, params string[] lines)
    {
        string folder = Path.Combine(Root, package, model, "AxLabelFile");
        string contentName = $"{labelFileId}.{language ?? "en-US"}.label.txt";
        string languageElement = language is null ? "" : $"<Language>{language}</Language>";
        Directory.CreateDirectory(Path.Combine(folder, "LabelResources", language ?? "en-US"));
        File.WriteAllText(Path.Combine(folder, descriptorName + ".xml"),
            $"<AxLabelFile><Name>{descriptorName}</Name><LabelContentFileName>{contentName}</LabelContentFileName>" +
            $"<LabelFileId>{labelFileId}</LabelFileId>{languageElement}</AxLabelFile>");
        File.WriteAllLines(Path.Combine(folder, "LabelResources", language ?? "en-US", contentName), lines);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Root, recursive: true);
        }
        catch (IOException)
        {
            // A temp folder left behind is harmless.
        }
    }
}
