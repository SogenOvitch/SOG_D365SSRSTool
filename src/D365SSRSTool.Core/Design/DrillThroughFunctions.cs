using System.Reflection;
using System.Runtime.Loader;

namespace D365SSRSTool.Core.Design;

/// <summary>
/// The functions Microsoft's reports use as the Hyperlink of a value to open it in D365: one per kind of record
/// (<c>DrillThroughProvider</c>, read from the assembly in the packages folder), and one for any menu item
/// (<c>BuiltInMethods.GenerateDrillThroughLink</c>). The report build knows the first ones in ApplicationSuite and in the
/// packages that reference it only: that assembly is the one business logic it looks into.
/// </summary>
public static class DrillThroughFunctions
{
    public const string Module = "ApplicationSuite";

    private const string AssemblyName = "Microsoft.Dynamics.ApplicationSuite.Reporting.BusinessLogic", ClassName = "DrillThroughProvider";
    private const string Context = "Parameters!AX_ReportContext.Value", User = "Parameters!AX_UserContext.Value";

    /// <summary>Opens any display menu item on a record: what a form of one's own takes.</summary>
    public static ExpressionItem AnyMenuItem { get; } = new(
        "Any menu item",
        "GenerateDrillThroughLink(context As String, axUser As String, menuItemName As String, menuItemType As String, tableName As String, ParamArray drillArgs() As Object) As String",
        "A link that opens a D365 menu item on one record: put it in the Hyperlink of a textbox. Replace MenuItem, Table and Field, " +
        "then add the value to find and close the bracket; several fields: \"Field1\", value1, \"Field2\", value2.",
        $"Microsoft.Dynamics.Framework.Reports.BuiltInMethods.GenerateDrillThroughLink({Context}, {User}, \"MenuItem\", \"Display\", \"Table\", \"Field\", ");

    public static string AssemblyPath(string packagesFolder) => Path.Combine(packagesFolder, Module, "bin", AssemblyName + ".dll");

    /// <summary>The functions of the assembly by name; none when it is not there or cannot be read.</summary>
    public static IReadOnlyList<ExpressionItem> Read(string assemblyPath)
    {
        if (!File.Exists(assemblyPath)) return [];
        // Read for its signatures only, from a copy in memory (the file stays free), in a context that is unloaded after.
        var context = new AssemblyLoadContext(nameof(DrillThroughFunctions), isCollectible: true);
        try
        {
            using var bytes = new MemoryStream(File.ReadAllBytes(assemblyPath));
            Type? provider = context.LoadFromStream(bytes).GetType($"{AssemblyName}.{ClassName}");
            return provider is null ? [] : Of(provider);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or BadImageFormatException or TypeLoadException)
        {
            return [];
        }
        finally
        {
            context.Unload();
        }
    }

    /// <summary>The functions of a class: its public static methods that return a link and take the report context first.</summary>
    public static IReadOnlyList<ExpressionItem> Of(Type provider) =>
        [.. provider.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
                    .Where(m => m.ReturnType == typeof(string) && m.GetParameters() is [var first, _, ..] && first.Name!.TrimStart('_').EndsWith("context", StringComparison.OrdinalIgnoreCase))
                    .OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase)
                    .Select(Item)];

    private static ExpressionItem Item(MethodInfo method)
    {
        string values = string.Join(", then ", method.GetParameters().Skip(1).Select(p => p.Name!.TrimStart('_')));
        return new ExpressionItem(method.Name, ExpressionReference.VbSignature(method),
                                  $"A link that opens the record in D365: put it in the Hyperlink of a textbox. The report's context is filled in; add {values}, and close the bracket.",
                                  $"{ClassName}.{method.Name}({Context}, ");
    }
}
