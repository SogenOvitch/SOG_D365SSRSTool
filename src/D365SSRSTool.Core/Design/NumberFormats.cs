using System.Text.RegularExpressions;
using D365KnowledgeBase.Devbox;
using D365KnowledgeBase.Metadata;

namespace D365SSRSTool.Core.Design;

/// <summary>
/// The format D365 gives a report field by its extended data type, as an expression. The server formats a textbox that
/// shows a field alone (by the table and field its alias names); anything computed from it, a total, needs the format
/// written, as Microsoft's own reports do.
/// </summary>
public static class NumberFormats
{
    /// <summary>The report parameter the expression reads; every D365 report has it.</summary>
    public const string CultureParameter = "AX_RenderingCulture";

    // Table.1.Field, an array element Table.1.Field[2]; not a method (Table.1.name()) nor an enum's name (Table.1.Field:value2Symbol(Field)).
    private static readonly Regex AliasPattern = new(@"^(\w+)\.(?:\d+\.)?(\w+)(?:\[\d+\])?$", RegexOptions.CultureInvariant);

    private static readonly HashSet<string> NumericFields = new(StringComparer.Ordinal) { "AxTableFieldReal", "AxTableFieldInt", "AxTableFieldInt64" };

    /// <summary><c>GetExtendedDataTypeFormat("AmountMST", ...)</c>, the format of an extended data type in the culture rendered.</summary>
    public static string Of(string extendedDataType) =>
        $"=Microsoft.Dynamics.Framework.Reports.BuiltInMethods.GetExtendedDataTypeFormat(\"{extendedDataType}\", Parameters!{CultureParameter}.Value)";

    /// <summary>
    /// The formats of number fields, by alias (<c>FreeTextInvoiceTmp.1.Qty</c>); left out: those that are no number field of
    /// a table, or one without an extended data type. The tables are found and read again at each call (about a second the
    /// first time, then a tenth), so what Visual Studio changed meanwhile counts. In the background.
    /// </summary>
    public static Task<IReadOnlyDictionary<string, string>> ReadAsync(string packagesFolder, IReadOnlyCollection<string> aliases) =>
        Task.Run<IReadOnlyDictionary<string, string>>(() =>
        {
            var formats = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (aliases.Count == 0 || string.IsNullOrEmpty(packagesFolder)) return formats;

            var tables = new EntityLoader(MetadataElementIndex.Build(packagesFolder, AxElementTypes.Table, AxElementTypes.TableExtension));
            foreach (string alias in aliases)
                if (AliasPattern.Match(alias) is { Success: true } match
                    && tables.FindTableField(match.Groups[1].Value, match.Groups[2].Value) is { ExtendedDataType.Length: > 0 } field
                    && NumericFields.Contains(field.FieldType))
                    formats[alias] = Of(field.ExtendedDataType);
            return formats;
        });
}
