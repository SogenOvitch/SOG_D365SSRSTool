using System.Reflection;
using System.Runtime.Loader;
using System.Text;
using D365KnowledgeBase.Devbox;
using Microsoft.VisualBasic;

namespace D365SSRSTool.Core.Design;

/// <summary>One entry of the expression reference: what to insert, its syntax and what it does.</summary>
public sealed record ExpressionItem(string Name, string Syntax, string Description, string Insert)
{
    public override string ToString() => Name;
}

/// <summary>A category of the reference, as the SSRS expression dialog lists them ("Common Functions" / "Text").</summary>
public sealed record ExpressionCategory(string Group, string Name, IReadOnlyList<ExpressionItem> Items)
{
    public string Title => Group.Length == 0 ? Name : Group + " / " + Name;
    public override string ToString() => Title;
}

/// <summary>
/// The constants, built-in fields, operators and common functions of the SSRS expression dialog, with their syntax and
/// description. The categories and their members follow the dialog (Visual Studio's RDLC designer builds them in code);
/// the descriptions are the dialog's own, read at run time from Visual Studio (<see cref="ReportDesignerHelpText"/>);
/// the syntax of a Visual Basic function comes from the Visual Basic runtime by reflection, the RDL functions'
/// (aggregates, Lookup...) and the constants' are written here.
/// </summary>
public static class ExpressionReference
{
    private const string Functions = "Functions";   // the dialog's "Common Functions", short enough for the list
    private const string Operators = "Operators";

    public static IReadOnlyList<ExpressionCategory> Build(Func<string, string?> describe)
    {
        string Describe(string key, string fallback = "") => describe(key) ?? fallback;

        var categories = new List<ExpressionCategory>
        {
            new("", "Constants", Constants.Select(c => new ExpressionItem(c.Name, c.Name + " As " + c.Type, c.Description, c.Name)).ToList()),
            new("", "Built-in Fields", BuiltInFields.Select(f => new ExpressionItem(f.Insert, f.Insert + " As " + f.Type, Describe(f.Key), f.Insert)).ToList()),
        };

        foreach (var (name, members) in OperatorGroups)
            categories.Add(new(Operators, name, members.Select(o =>
                new ExpressionItem(o.Symbol, "a " + o.Symbol + " b", Describe("Operator" + o.Key), " " + o.Symbol + " ")).ToList()));

        foreach (var (name, members, sources) in FunctionGroups)
            categories.Add(new(Functions, name, members.Split(' ').Select(f =>
                new ExpressionItem(f, Syntax(f, sources), Describe("FunctionsDescription_" + f), f + "(")).ToList()));

        return categories;
    }

    // ================= Syntax =================

    private static string Syntax(string name, Type[] sources)
    {
        if ((sources.Length == 0 ? Rdl : Keywords).TryGetValue(name, out string? written))
            return written;

        foreach (Type type in sources)
        {
            if (type.GetProperty(name, BindingFlags.Public | BindingFlags.Static) is { } property)
                return name + " As " + VbType(property.PropertyType);

            MethodInfo? best = type.GetMethods(BindingFlags.Public | BindingFlags.Static)
                .Where(m => m.Name == name && !m.IsGenericMethod && m.GetParameters().All(p => !p.ParameterType.IsPointer && !p.ParameterType.IsByRefLike))
                .OrderByDescending(m => m.GetParameters().Length * 10 + m.GetParameters().Count(p => Plain.Contains(p.ParameterType)))
                .FirstOrDefault();
            if (best is not null)
                return VbSignature(best);
        }
        return name + "(...)";
    }

    private static readonly HashSet<Type> Plain = [typeof(double), typeof(string), typeof(object), typeof(DateTime)];

    internal static string VbSignature(MethodInfo method)
    {
        var text = new StringBuilder(method.Name).Append('(');
        ParameterInfo[] parameters = method.GetParameters();
        for (int i = 0; i < parameters.Length; i++)
        {
            ParameterInfo p = parameters[i];
            if (i > 0) text.Append(", ");
            bool paramArray = p.IsDefined(typeof(ParamArrayAttribute));
            if (p.IsOptional) text.Append('[');
            if (paramArray) text.Append("ParamArray ");
            else if (p.ParameterType.IsByRef) text.Append("ByRef ");
            Type type = p.ParameterType.IsByRef ? p.ParameterType.GetElementType()! : p.ParameterType;
            text.Append(p.Name).Append(paramArray ? "()" : "").Append(" As ").Append(VbType(paramArray ? type.GetElementType()! : type));
            if (p.IsOptional && p.HasDefaultValue && p.DefaultValue is not null)
                text.Append(" = ").Append(p.DefaultValue is string s ? "\"" + s + "\"" : p.DefaultValue);
            if (p.IsOptional) text.Append(']');
        }
        return text.Append(')').Append(method.ReturnType == typeof(void) ? "" : " As " + VbType(method.ReturnType)).ToString();
    }

    private static string VbType(Type type) => type switch
    {
        _ when type.IsArray => VbType(type.GetElementType()!) + "()",
        _ when type == typeof(int) => "Integer",
        _ when type == typeof(long) => "Long",
        _ when type == typeof(short) => "Short",
        _ when type == typeof(float) => "Single",
        _ when type == typeof(DateTime) => "Date",
        _ when type == typeof(bool) => "Boolean",
        _ => type.Name,
    };

    // ================= The catalogue =================

    private static readonly (string Name, string Type, string Description)[] Constants =
    [
        ("vbCrLf", "String", "A carriage return and a line feed: a new line inside a text box. =\"Line 1\" & vbCrLf & \"Line 2\""),
        ("vbNewLine", "String", "The platform's new line, vbCrLf on Windows."),
        ("vbCr", "String", "A carriage return alone (Chr(13))."),
        ("vbLf", "String", "A line feed alone (Chr(10))."),
        ("vbTab", "String", "A tab character (Chr(9))."),
        ("vbBack", "String", "A backspace character (Chr(8))."),
        ("vbFormFeed", "String", "A form feed character (Chr(12))."),
        ("vbVerticalTab", "String", "A vertical tab character (Chr(11))."),
        ("vbNullChar", "String", "A character with the value 0."),
        ("vbNullString", "String", "A string with no value: not the same as \"\" for an external procedure, equal to it in a comparison."),
        ("Nothing", "Object", "No value: the value of a field that is null in the data. Test it with IsNothing(...) or Is Nothing."),
        ("True", "Boolean", "The Boolean value true."),
        ("False", "Boolean", "The Boolean value false."),
    ];

    private static readonly (string Insert, string Key, string Type)[] BuiltInFields =
    [
        ("Globals!ExecutionTime", "GlobalsExecutionTimeDescription", "Date"),
        ("Globals!OverallPageNumber", "GlobalsOverallPageNumberDescription", "Integer"),
        ("Globals!OverallTotalPages", "GlobalsOverallTotalPagesDescription", "Integer"),
        ("Globals!PageName", "GlobalsPageNameDescription", "String"),
        ("Globals!PageNumber", "GlobalsPageNumberDescription", "Integer"),
        ("Globals!RenderFormat.IsInteractive", "GlobalsRenderFormatIsInteractiveDescription", "Boolean"),
        ("Globals!RenderFormat.Name", "GlobalsRenderFormatNameDescription", "String"),
        ("Globals!ReportFolder", "GlobalsReportFolderDescription", "String"),
        ("Globals!ReportName", "GlobalsReportNameDescription", "String"),
        ("Globals!ReportServerUrl", "GlobalsReportServerUrlDescription", "String"),
        ("Globals!TotalPages", "GlobalsTotalPagesDescription", "Integer"),
        ("User!Language", "GlobalsLanguageIdDescription", "String"),
        ("User!UserID", "GlobalsUserIdDescription", "String"),
    ];

    private static readonly (string Name, (string Symbol, string Key)[] Members)[] OperatorGroups =
    [
        ("Arithmetic", [("^", "Power"), ("*", "Multiply"), ("/", "Divide"), ("\\", "IntegerDivide"), ("Mod", "Mod"), ("+", "Add"), ("-", "Subtract")]),
        ("Comparison", [("<", "LessThan"), ("<=", "LessThanOrEquals"), (">", "GreaterThan"), (">=", "GreaterThanOrEquals"), ("=", "EqualTo"), ("<>", "NotEqualTo"), ("Like", "Like"), ("Is", "Is")]),
        ("Concatenation", [("&", "Concat"), ("+", "ConcatPlus")]),
        ("Logical/Bitwise", [("And", "And"), ("Not", "Not"), ("Or", "Or"), ("Xor", "Xor"), ("AndAlso", "AndAlso"), ("OrElse", "OrElse")]),
        ("Bit Shift", [("<<", "ShiftLeft"), (">>", "ShiftRight")]),
    ];

    private static readonly Type[] Vb = [typeof(Strings), typeof(DateAndTime), typeof(Conversion), typeof(Information), typeof(Interaction), typeof(Financial), typeof(VBMath)];

    private static readonly (string Name, string Members, Type[] Sources)[] FunctionGroups =
    [
        ("Text", "Asc AscW Chr ChrW Filter Format FormatCurrency FormatDateTime FormatNumber FormatPercent GetChar InStr InStrRev Join LCase Left Len LSet LTrim Mid Replace Right RSet RTrim Space Split StrComp StrConv StrDup StrReverse Trim UCase", Vb),
        ("Date & Time", "CDate DateAdd DateDiff DatePart DateSerial DateString DateValue Day FormatDateTime Hour Minute Month MonthName Now Second TimeOfDay Timer TimeSerial TimeString TimeValue Today Weekday WeekdayName Year", Vb),
        ("Math", "Abs Acos Asin Atan Atan2 BigMul Ceiling Cos Cosh Exp Fix Floor Int Log Log10 Max Min Pow Rnd Round Sign Sin Sinh Sqrt Tan Tanh", [typeof(Math), .. Vb]),
        ("Inspection", "IsArray IsDate IsNothing IsNumeric", Vb),
        ("Program Flow", "Choose IIf Switch", Vb),
        ("Aggregate", "Aggregate Avg Count CountDistinct CountRows First Last Max Min StDev StDevP Sum Var VarP", []),
        ("Financial", "DDB FV IPmt IRR MIRR NPer NPV Pmt PPmt PV Rate SLN SYD", Vb),
        ("Conversion", "CBool CByte CChar CDate CDbl CDec CInt CLng CObj CShort CSng CStr Fix Hex Int Oct Str Val", Vb),
        ("Miscellaneous", "InScope Level Lookup LookupSet MultiLookup Previous RowNumber RunningValue", []),
    ];

    // The conversion keywords of Visual Basic: nothing to reflect.
    private static readonly Dictionary<string, string> Keywords = new(StringComparer.Ordinal)
    {
        ["CBool"] = "CBool(expression) As Boolean", ["CByte"] = "CByte(expression) As Byte", ["CChar"] = "CChar(expression) As Char",
        ["CDate"] = "CDate(expression) As Date", ["CDbl"] = "CDbl(expression) As Double", ["CDec"] = "CDec(expression) As Decimal",
        ["CInt"] = "CInt(expression) As Integer", ["CLng"] = "CLng(expression) As Long", ["CObj"] = "CObj(expression) As Object",
        ["CShort"] = "CShort(expression) As Short", ["CSng"] = "CSng(expression) As Single", ["CStr"] = "CStr(expression) As String",
    };

    // The functions of RDL itself (the groups with no source type). Max and Min here are the aggregates; the Math
    // group reflects System.Math's.
    private static readonly Dictionary<string, string> Rdl = new(StringComparer.Ordinal)
    {
        ["Aggregate"] = "Aggregate(Expression [, Scope])",
        ["Avg"] = "Avg(Expression [, Scope [, Recursive]])", ["Count"] = "Count(Expression [, Scope [, Recursive]])",
        ["CountDistinct"] = "CountDistinct(Expression [, Scope [, Recursive]])", ["CountRows"] = "CountRows([Scope [, Recursive]])",
        ["First"] = "First(Expression [, Scope])", ["Last"] = "Last(Expression [, Scope])",
        ["Max"] = "Max(Expression [, Scope [, Recursive]])", ["Min"] = "Min(Expression [, Scope [, Recursive]])",
        ["StDev"] = "StDev(Expression [, Scope [, Recursive]])", ["StDevP"] = "StDevP(Expression [, Scope [, Recursive]])",
        ["Sum"] = "Sum(Expression [, Scope [, Recursive]])", ["Var"] = "Var(Expression [, Scope [, Recursive]])",
        ["VarP"] = "VarP(Expression [, Scope [, Recursive]])",
        ["InScope"] = "InScope(Scope) As Boolean", ["Level"] = "Level([Scope]) As Integer",
        ["Lookup"] = "Lookup(SourceExpression, DestinationExpression, ResultExpression, \"Dataset\")",
        ["LookupSet"] = "LookupSet(SourceExpression, DestinationExpression, ResultExpression, \"Dataset\") As Object()",
        ["MultiLookup"] = "MultiLookup(SourceExpressions(), DestinationExpression, ResultExpression, \"Dataset\") As Object()",
        ["Previous"] = "Previous(Expression [, Scope])", ["RowNumber"] = "RowNumber(Scope) As Integer",
        ["RunningValue"] = "RunningValue(Expression, Function, Scope)",
    };
}

/// <summary>
/// The help texts of the SSRS expression dialog, from the RDLC designer of the Visual Studio the Finance and Operations
/// tools are installed in (<c>Common7\IDE\CommonExtensions\Microsoft\Rdlc\Microsoft.ReportDesigner.Controls.dll</c>,
/// resource <c>Microsoft.ReportDesigner.SR.resources</c>, English). Read once; empty when Visual Studio or the
/// designer is not there, and the reference then shows no descriptions.
/// </summary>
public static class ReportDesignerHelpText
{
    public const string ResourceName = "Microsoft.ReportDesigner.SR.resources";

    public static string? FindDesignerAssembly()
    {
        string? tools = DynamicsVSTools.Detect();
        string? ide = tools is null ? null : DynamicsVSTools.IdeFolder(tools);
        string? path = ide is null ? null : Path.Combine(ide, "CommonExtensions", "Microsoft", "Rdlc", "Microsoft.ReportDesigner.Controls.dll");
        return path is not null && File.Exists(path) ? path : null;
    }

    /// <summary>The texts by key, or an empty dictionary (with <paramref name="why"/>) when they cannot be read.</summary>
    public static IReadOnlyDictionary<string, string> Load(out string? why)
    {
        why = null;
        string? path = FindDesignerAssembly();
        if (path is null)
        {
            why = "Visual Studio's report designer was not found: the reference shows no descriptions.";
            return new Dictionary<string, string>();
        }

        // Loaded for its resources only, in a context of its own that is unloaded right after.
        var context = new AssemblyLoadContext("ReportDesignerHelpText", isCollectible: true);
        try
        {
            using Stream? stream = context.LoadFromAssemblyPath(path).GetManifestResourceStream(ResourceName);
            if (stream is null)
            {
                why = "Visual Studio's report designer has no " + ResourceName + ": the reference shows no descriptions.";
                return new Dictionary<string, string>();
            }
            var texts = new Dictionary<string, string>(StringComparer.Ordinal);
            using var reader = new System.Resources.ResourceReader(stream);
            var entries = reader.GetEnumerator();
            while (entries.MoveNext())
                if (entries.Key is string key && entries.Value is string value)
                    texts[key] = value;
            return texts;
        }
        catch (Exception ex) when (ex is IOException or BadImageFormatException or InvalidOperationException or UnauthorizedAccessException)
        {
            why = "Visual Studio's report designer could not be read (" + ex.Message + "): the reference shows no descriptions.";
            return new Dictionary<string, string>();
        }
        finally
        {
            context.Unload();
        }
    }
}
