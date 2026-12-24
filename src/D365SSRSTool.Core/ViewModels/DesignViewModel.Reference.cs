using System.IO;
using System.Xml;
using D365KnowledgeBase.Devbox;
using D365SSRSTool.Core.Catalog;
using D365SSRSTool.Core.Design;

namespace D365SSRSTool.Core.ViewModels;

/// <summary>
/// What the reference beside the expression editor lists of the report itself, as the SSRS dialog does: its parameters,
/// the fields of the dataset in scope, every dataset (a field of another one takes an aggregate naming it), its
/// variables; then the links to D365's forms.
/// </summary>
public sealed partial class DesignViewModel
{
    private string? _referenceDataSet;                                      // the dataset in scope, whose fields are read bare
    private (string Path, IReadOnlyList<ExpressionItem> Items)? _drillThrough;

    // The expression edited reads that dataset: the reference follows.
    private void ScopeReference(string? dataSet)
    {
        _referenceDataSet = dataSet;
        Reference.ReportChanged();
    }

    private IReadOnlyList<ExpressionCategory> ReportCategories()
    {
        var categories = new List<ExpressionCategory>();
        void Add(string group, string name, IEnumerable<ExpressionItem> items)
        {
            List<ExpressionItem> list = [.. items];
            if (list.Count > 0) categories.Add(new ExpressionCategory(group, name, list));
        }

        Add("", "Parameters", _parameterNodes.Values.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .Select(p => new ExpressionItem(p.Name, $"Parameters!{p.Name}.Value" + As(p), "A parameter of the report.", $"Parameters!{p.Name}.Value")));
        List<DataNode> dataSets = [.. Data.Where(n => n.IsDataSet)];
        if (dataSets.FirstOrDefault(d => d.Name.Equals(_referenceDataSet, StringComparison.OrdinalIgnoreCase)) is { } scope)
            Add("", $"Fields ({scope.Name})", scope.Children
                .Select(f => new ExpressionItem(f.Name, $"Fields!{f.Name}.Value" + As(f), $"The value in the current row of {scope.Name}.", $"Fields!{f.Name}.Value")));
        foreach (DataNode dataSet in dataSets) Add("Datasets", dataSet.Name, dataSet.Children.SelectMany(f => OfDataSet(dataSet, f)));
        Add("", "Variables", Variables());
        return categories;
    }

    private static string As(DataNode node) => node.Detail is { Length: > 0 } type ? $" As {type}" : string.Empty;

    // A field of a dataset, read from anywhere: its total when it is a number, and its first value.
    private static IEnumerable<ExpressionItem> OfDataSet(DataNode dataSet, DataNode field)
    {
        ExpressionItem Read(string function, string says)
        {
            string text = $"{function}(Fields!{field.Name}.Value, \"{dataSet.Name}\")";
            return new ExpressionItem($"{function}({field.Name})", text + As(field), $"{says} of {dataSet.Name}, whatever dataset the item is on.", text);
        }
        if (IsNumeric(field)) yield return Read("Sum", "The total over all the rows");
        yield return Read("First", "The value in the first row");
    }

    private IEnumerable<ExpressionItem> Variables() =>
        Document is not { } document ? [] : document.Xml.SelectNodes("//*[local-name()='Variables']/*[local-name()='Variable'][@Name]")!.Cast<XmlElement>()
            .Select(v => (Name: v.GetAttribute("Name"), Group: v.ParentNode?.ParentNode is XmlElement { LocalName: "Group" } group ? group.GetAttribute("Name") : null))
            .DistinctBy(v => v.Name).OrderBy(v => v.Name, StringComparer.OrdinalIgnoreCase)
            .Select(v => new ExpressionItem(v.Name, $"Variables!{v.Name}.Value", v.Group is null ? "A variable of the report." : $"A variable of the group {v.Group}: known inside it only.", $"Variables!{v.Name}.Value"));

    // The links to D365's forms, those of ApplicationSuite with a word when the report's package does not reference it.
    private ExpressionCategory LinkCategory()
    {
        string path = DrillThroughFunctions.AssemblyPath(PackagesFolder ?? string.Empty);
        if (_drillThrough?.Path != path) _drillThrough = (path, DrillThroughFunctions.Read(path));
        IReadOnlyList<ExpressionItem> items = _drillThrough.Value.Items;
        if (items.Count > 0 && Report is { } report && !Reaches(report, DrillThroughFunctions.Module))
            items = [.. items.Select(i => i with { Description = $"Not for this report: the model {report.Model} does not reference {DrillThroughFunctions.Module}, and the build would not find the function. {i.Description}" })];
        return new ExpressionCategory("Functions", "Links to D365", [DrillThroughFunctions.AnyMenuItem, .. items]);
    }

    private static bool Reaches(ReportEntry report, string module) =>
        report.Package.Equals(module, StringComparison.OrdinalIgnoreCase)
        || DescriptorOf(report) is not { } model || model.ModuleReferences.Contains(module, StringComparer.OrdinalIgnoreCase);

    private static ModelDescriptor? DescriptorOf(ReportEntry report) =>
        Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(report.FilePath))) is { } packageFolder
            ? ModelDescriptorReader.TryRead(ModelStoreLayout.DescriptorFile(packageFolder, report.Model))
            : null;
}
