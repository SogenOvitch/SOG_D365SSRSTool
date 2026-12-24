using System.Text.RegularExpressions;
using System.Xml;
using D365KnowledgeBase.Reports;

namespace D365SSRSTool.Core.Design;

/// <summary>
/// Whether a design uses a dataset or a report parameter, whatever the place: what tells if one can be taken away. The
/// design's own copies of the datasets and parameters are left out: the build drops them.
/// </summary>
public static class DataUses
{
    private static readonly string[] Copies = ["DataSets", "DataSources", "ReportParameters", "ReportParametersLayout", "EmbeddedImages"];

    /// <summary>A data region, a parameter's list or an expression reads the dataset; the only one: any field does.</summary>
    public static bool UsesDataSet(XmlDocument design, string dataSet, bool isOnlyOne) => Texts(design).Any(t =>
        t.Element == "DataSetName" ? Same(t.Text, dataSet)
        : RdlExpression.IsExpression(t.Text) && (t.Text.Contains($"\"{dataSet}\"", StringComparison.OrdinalIgnoreCase)
                                                 || isOnlyOne && t.Text.Contains("Fields!", StringComparison.OrdinalIgnoreCase)));

    /// <summary>An expression reads the parameter: <c>Parameters!Name</c> or <c>Parameters("Name")</c>.</summary>
    public static bool UsesParameter(XmlDocument design, string parameter) => Texts(design).Any(t => NamesParameter(t.Text, parameter));

    /// <summary>The expression reads the parameter.</summary>
    public static bool NamesParameter(string? text, string parameter) =>
        RdlExpression.IsExpression(text) && Regex.IsMatch(text!, $@"\bParameters\s*(!|\(\s*"")\s*{Regex.Escape(parameter)}\b", RegexOptions.IgnoreCase);

    private static IEnumerable<(string Element, string Text)> Texts(XmlDocument design)
    {
        if (design.DocumentElement is not { } report) yield break;
        var elements = new Stack<XmlElement>([report]);
        while (elements.TryPop(out XmlElement? element))
        {
            bool leaf = true;
            foreach (XmlElement child in element.ChildNodes.OfType<XmlElement>())
            {
                leaf = false;
                if (element != report || !Copies.Contains(child.LocalName)) elements.Push(child);
            }
            if (leaf && element.InnerText.Trim() is { Length: > 0 } text) yield return (element.LocalName, text);
        }
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
