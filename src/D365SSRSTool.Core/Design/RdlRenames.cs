using System.Text;
using System.Xml;
using D365KnowledgeBase.Reports;

namespace D365SSRSTool.Core.Design;

/// <summary>
/// Report items and groups renamed inside RDL: in expressions (<c>ReportItems!Name</c>, and a scope given as a string,
/// <c>Sum(Fields!Qty.Value, "Name")</c>) and in the elements holding a name as their text (<c>ToggleItem</c>,
/// <c>RepeatWith</c>, an interactive sort's <c>SortExpressionScope</c> and <c>SortTarget</c>). Names in any case.
/// </summary>
public static class RdlRenames
{
    private static readonly HashSet<string> NameElements = new(StringComparer.Ordinal) { "ToggleItem", "RepeatWith", "SortExpressionScope", "SortTarget" };

    /// <summary>The expression with the names of <paramref name="names"/> (old to new) renamed; the same text when it names none.</summary>
    public static string InExpression(string expression, IReadOnlyDictionary<string, string> names)
    {
        IReadOnlyList<RdlToken> tokens = RdlExpression.Tokenize(expression);
        var text = new StringBuilder(expression);
        for (int i = tokens.Count - 1; i >= 0; i--)                 // from the end: the offsets before stay right
        {
            RdlToken token = tokens[i];
            string? renamed = null;
            if (token.Kind == RdlTokenKind.String && token.Text.Length >= 2
                && names.TryGetValue(token.Text[1..^1].Replace("\"\"", "\"", StringComparison.Ordinal), out string? scope))
                renamed = "\"" + scope.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
            else if (token.Kind == RdlTokenKind.Identifier && Before(tokens, i) is int bang and >= 0 && tokens[bang].Kind == RdlTokenKind.Bang
                     && Before(tokens, bang) is int collection and >= 0 && tokens[collection].Text.Equals("ReportItems", StringComparison.OrdinalIgnoreCase)
                     && names.TryGetValue(token.Text, out string? item))
                renamed = item;
            if (renamed is not null) text.Remove(token.Start, token.Length).Insert(token.Start, renamed);
        }
        return text.ToString();
    }

    /// <summary>Renames the names of <paramref name="names"/> in the expressions and name elements under <paramref name="root"/>, itself included.</summary>
    public static void Under(XmlElement root, IReadOnlyDictionary<string, string> names)
    {
        foreach (XmlElement element in root.SelectNodes("descendant-or-self::*")!.Cast<XmlElement>())
        {
            if (element.ChildNodes.OfType<XmlElement>().Any()) continue;
            string text = element.InnerText;
            if (NameElements.Contains(element.LocalName))
            {
                if (names.TryGetValue(text.Trim(), out string? name)) element.InnerText = name;
            }
            else if (RdlExpression.IsExpression(text) && InExpression(text, names) is var renamed && renamed != text)
            {
                element.InnerText = renamed;
            }
        }
    }

    // The token before i that is not whitespace; -1 when none.
    private static int Before(IReadOnlyList<RdlToken> tokens, int i)
    {
        for (int j = i - 1; j >= 0; j--)
            if (tokens[j].Kind != RdlTokenKind.Whitespace) return j;
        return -1;
    }
}
