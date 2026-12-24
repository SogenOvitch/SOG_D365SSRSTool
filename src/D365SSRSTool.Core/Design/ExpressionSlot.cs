using System.Xml;
using D365KnowledgeBase.Reports;

namespace D365SSRSTool.Core.Design;

/// <summary>
/// Where a slot's value is written: a property path under an owner element (<c>Style/Color</c> under a text run),
/// or an element itself (an expression the catalog does not list, such as a group expression).
/// </summary>
public sealed record SlotTarget(XmlElement Owner, string Path, XmlElement? Element = null)
{
    /// <summary>The element holding the value now; null when the property is not set.</summary>
    public XmlElement? Current
    {
        get
        {
            if (Element is not null) return Element;
            XmlElement? element = Owner;
            foreach (string name in Path.Split('/')) element = RdlItems.Child(element, name);
            return element;
        }
    }
}

/// <summary>
/// One property of the selection that takes an expression (<c>RdlExpressionProperties</c> lists them), set or not: its targets (one per item selected, text run or paragraph), what they
/// hold, and the RDL default shown when none is set. A value starting with = is an expression, anything else a constant.
/// </summary>
public sealed record ExpressionSlot(string Group, string Name, IReadOnlyList<SlotTarget> Targets)
{
    /// <summary>The value when the property is not set (its RDL default), null when there is none worth showing.</summary>
    public string? Default { get; init; }

    /// <summary>A size when it is a constant (1pt, 0.25in): checked before it is written.</summary>
    public bool IsSize { get; init; }

    /// <summary>The constants it takes (<c>Left</c>, <c>Center</c>...); null: any.</summary>
    public IReadOnlyList<string>? Values { get; init; }

    /// <summary>Kept when emptied (a text run's Value): an empty value is written, not taken away.</summary>
    public bool KeepWhenEmpty { get; init; }

    /// <summary>Writes the value otherwise than on the targets (a group's expressions, one of a list): gives why it was refused, or null.</summary>
    public Func<string, string?>? Set { get; init; }

    /// <summary>What identifies the slot across selections: the next item's same slot is chosen.</summary>
    public string Key => Group + "/" + Name;

    private IEnumerable<string?> Texts => Targets.Select(t => t.Current?.InnerText);

    /// <summary>The targets hold different values.</summary>
    public bool IsMixed => Texts.Distinct().Count() > 1;

    /// <summary>At least one target has the property set.</summary>
    public bool IsSet => Texts.Any(t => t is not null);

    /// <summary>The value they all hold (empty when not set); null when mixed.</summary>
    public string? Text => IsMixed ? null : Texts.FirstOrDefault() ?? string.Empty;

    public bool IsExpression => Text is { } text && RdlExpression.IsExpression(text);

    /// <summary>What the list shows: the value, "(mixed)", or the default in brackets.</summary>
    public string Shown => IsMixed ? "(mixed)" : IsSet ? Text! : Default is null ? string.Empty : $"({Default})";
}
