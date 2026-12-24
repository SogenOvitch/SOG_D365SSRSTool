using System.Globalization;

namespace D365SSRSTool.Core.Design;

/// <summary>
/// A filter of a tablix or of one of its groups: rows (instances) are kept when <c>Expression Operator Values</c> holds
/// (<c>Equal</c>, <c>Like</c>, <c>In</c> several values, <c>Between</c> two, <c>TopN</c>...).
/// </summary>
public sealed record TablixGroupFilter(string Expression, string Operator, IReadOnlyList<TablixFilterValue> Values)
{
    public bool Equals(TablixGroupFilter? other) =>
        other is not null && Expression == other.Expression && Operator == other.Operator && Values.SequenceEqual(other.Values);

    public override int GetHashCode() => HashCode.Combine(Expression, Operator, Values.Count);
}

/// <summary>
/// What a filter compares with: an expression, or a constant, whose <paramref name="Type"/> says what it is (the RDL's
/// <c>DataType</c>; null: text). SSRS does not convert: a number compared with text stops the whole report.
/// </summary>
public sealed record TablixFilterValue(string Text, string? Type = null)
{
    /// <summary>What a constant can be, text first (written without a <c>DataType</c>).</summary>
    public static IReadOnlyList<string> Types { get; } = ["Text", "Integer", "Float", "Boolean", "DateTime"];

    public bool IsConstant => !Text.TrimStart().StartsWith('=');

    /// <summary><see cref="Type"/> as <see cref="Types"/> names it.</summary>
    public string TypeName => Type is null or "String" ? Types[0] : Type;

    /// <summary>Why the constant is not what its type says; null when it is, or for an expression.</summary>
    public string? Problem
    {
        get
        {
            CultureInfo rdl = CultureInfo.InvariantCulture;
            string? expected = !IsConstant ? null : Type switch
            {
                "Integer" when !long.TryParse(Text, NumberStyles.Integer, rdl, out _) => "a whole number",
                "Float" when !double.TryParse(Text, NumberStyles.Float, rdl, out _) => "a number",
                "Boolean" when !bool.TryParse(Text, out _) => "true or false",
                "DateTime" when !DateTime.TryParse(Text, rdl, DateTimeStyles.None, out _) => "a date (2026-12-31)",
                _ => null,
            };
            return expected is null ? null : $"\"{Text}\" is not {expected}: type one, or an expression (=...).";
        }
    }

    public static implicit operator TablixFilterValue(string text) => new(text);

    public override string ToString() => Text;
}
