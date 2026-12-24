using System.Xml;

namespace D365SSRSTool.Core.Design;

/// <summary>
/// One line of the properties panel: a group (General, Text, Style...), a name and the value as written. A row with an
/// <see cref="Owner"/> and a <see cref="Path"/> is editable: an edit sets that property of that element; so is one with a <see cref="Set"/>.
/// </summary>
public sealed record PropertyRow(string Group, string Name, string Value)
{
    /// <summary>The element the property belongs to (the item, a text run, a paragraph); null: read-only.</summary>
    public XmlElement? Owner { get; init; }

    /// <summary>The property under <see cref="Owner"/>: <c>Top</c>, <c>Value</c>, <c>Style/FontWeight</c>.</summary>
    public string? Path { get; init; }

    /// <summary>A size (<c>1.5in</c>, <c>2cm</c>, <c>10pt</c>): another text is refused.</summary>
    public bool IsSize { get; init; }

    /// <summary>A color (<c>SteelBlue</c>, <c>#1F4E79</c>): another text is refused, and the list shows each one.</summary>
    public bool IsColor { get; init; }

    /// <summary>An expression (<c>=...</c>) is accepted in place of a constant.</summary>
    public bool AllowsExpression { get; init; }

    /// <summary>An empty text removes the property (the default applies); otherwise it sets an empty value.</summary>
    public bool RemoveWhenEmpty { get; init; } = true;

    /// <summary>The values accepted, in any case (written as listed): <c>true</c>, <c>false</c>; null: any text. An expression too where <see cref="AllowsExpression"/>.</summary>
    public IReadOnlyList<string>? Choices { get; init; }

    /// <summary>The values proposed in the row's list (fields, textboxes), any other text being accepted; null: none.</summary>
    public IReadOnlyList<string>? Suggestions { get; init; }

    /// <summary>What the row's list offers: <see cref="Choices"/>, else <see cref="Suggestions"/>; null: a box without a list.</summary>
    public IReadOnlyList<string>? Options => Choices ?? Suggestions;

    public bool HasOptions => Options is not null;

    /// <summary>Sets the value otherwise than by <see cref="Owner"/> and <see cref="Path"/> (a group's properties): gives why it was refused, or null.</summary>
    public Func<string, string?>? Set { get; init; }

    /// <summary>An entry of a list (a group's sort, filter...): the row has a button that takes it away, as emptying it does.</summary>
    public bool CanRemove { get => _canRemove || Remove is not null; init => _canRemove = value; }

    private readonly bool _canRemove;

    /// <summary>What the button does when it is not what emptying the row does (a text, which can be empty): gives why it was refused, or null.</summary>
    public Func<string?>? Remove { get; init; }

    /// <summary>A whole number from 1 (columns): another text is refused.</summary>
    public bool IsCount { get; init; }

    /// <summary>Several items selected: the elements an edit sets the property of, <see cref="Owner"/> first; null: <see cref="Owner"/> alone.</summary>
    public IReadOnlyList<XmlElement>? Owners { get; init; }

    /// <summary>The elements an edit sets: <see cref="Owners"/>, else <see cref="Owner"/>.</summary>
    public IReadOnlyList<XmlElement> Targets => Owners ?? (Owner is null ? [] : [Owner]);

    public bool IsEditable => Set is not null || Owner is not null && Path is not null;
}
