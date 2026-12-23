using D365SSRSTool.Core.Design;
using D365SSRSTool.Core.ViewModels;

namespace D365SSRSTool.Tests;

/// <summary>The reference beside the expression editor: the SSRS dialog's categories, syntax and help texts.</summary>
public sealed class ExpressionReferenceTests
{
    private static readonly IReadOnlyList<ExpressionCategory> Reference = ExpressionReference.Build(_ => null);

    private static ExpressionItem Item(string category, string name) =>
        Reference.Single(c => c.Name == category).Items.Single(i => i.Name == name);

    [Fact]
    public void Has_the_categories_of_the_SSRS_dialog()
    {
        Assert.Equal(
            ["Constants", "Built-in Fields", "Operators / Arithmetic", "Operators / Comparison", "Operators / Concatenation",
             "Operators / Logical/Bitwise", "Operators / Bit Shift", "Functions / Text", "Functions / Date & Time",
             "Functions / Math", "Functions / Inspection", "Functions / Program Flow", "Functions / Aggregate",
             "Functions / Financial", "Functions / Conversion", "Functions / Miscellaneous"],
            Reference.Select(c => c.Title));
        Assert.All(Reference, c => Assert.NotEmpty(c.Items));
    }

    [Theory]
    [InlineData("Text", "Left", "Left(str As String, Length As Integer) As String")]
    [InlineData("Text", "Mid", "Mid(str As String, Start As Integer, Length As Integer) As String")]   // the overload with the most parameters
    [InlineData("Text", "InStr", "InStr(Start As Integer, String1 As String, String2 As String, [Compare As CompareMethod = Binary]) As Integer")]
    [InlineData("Date & Time", "Today", "Today As Date")]
    [InlineData("Math", "Round", "Round(value As Double, digits As Integer, mode As MidpointRounding) As Double")]
    [InlineData("Math", "Max", "Max(val1 As Double, val2 As Double) As Double")]                      // System.Math's
    [InlineData("Aggregate", "Max", "Max(Expression [, Scope [, Recursive]])")]                        // RDL's
    [InlineData("Program Flow", "Switch", "Switch(ParamArray VarExpr() As Object) As Object")]
    [InlineData("Conversion", "CStr", "CStr(expression) As String")]
    [InlineData("Miscellaneous", "Lookup", "Lookup(SourceExpression, DestinationExpression, ResultExpression, \"Dataset\")")]
    public void Gives_the_syntax(string category, string name, string syntax) =>
        Assert.Equal(syntax, Item(category, name).Syntax);

    [Fact]
    public void Every_function_has_a_syntax() =>
        Assert.DoesNotContain(Reference.SelectMany(c => c.Items), i => i.Syntax.EndsWith("(...)"));

    [Theory]
    [InlineData("Constants", "vbCrLf", "vbCrLf")]
    [InlineData("Built-in Fields", "Globals!PageNumber", "Globals!PageNumber")]
    [InlineData("Concatenation", "&", " & ")]
    [InlineData("Text", "Left", "Left(")]
    public void Inserts(string category, string name, string insert) =>
        Assert.Equal(insert, Item(category, name).Insert);

    [Fact]
    public async Task Search_looks_through_every_category_names_first()
    {
        var reference = new ExpressionReferenceViewModel(() => Reference);
        await reference.LoadAsync();
        Assert.Equal("Functions / Text", reference.SelectedCategory?.Title);

        reference.Search = "crlf";
        Assert.Equal(["vbCrLf", "vbNewLine"], reference.Items.Select(i => i.Name));   // by name first, then by description

        reference.Search = "max";
        Assert.Equal(["Max(Expression [, Scope [, Recursive]])", "Max(val1 As Double, val2 As Double) As Double"],
            reference.Items.Where(i => i.Name == "Max").Select(i => i.Syntax).Order());

        reference.Search = "";
        Assert.Same(reference.SelectedCategory!.Items, reference.Items);
    }

    [DesignerFact]
    public void Reads_the_help_texts_of_Visual_Studio()
    {
        IReadOnlyDictionary<string, string> texts = ReportDesignerHelpText.Load(out string? why);
        Assert.Null(why);
        var reference = ExpressionReference.Build(key => texts.TryGetValue(key, out string? text) ? text : null);

        Assert.StartsWith("Returns a string containing a specified number of characters from the left", reference.Single(c => c.Name == "Text").Items.Single(i => i.Name == "Left").Description);
        Assert.StartsWith("The current page number", reference.Single(c => c.Name == "Built-in Fields").Items.Single(i => i.Name == "Globals!PageNumber").Description);
        Assert.All(reference.Where(c => c.Name != "Constants").SelectMany(c => c.Items), i => Assert.False(string.IsNullOrEmpty(i.Description), i.Name));
    }

    /// <summary>Runs only where Visual Studio's RDLC designer is installed.</summary>
    private sealed class DesignerFactAttribute : FactAttribute
    {
        public DesignerFactAttribute()
        {
            if (ReportDesignerHelpText.FindDesignerAssembly() is null)
                Skip = "Visual Studio's report designer is not installed here.";
        }
    }
}
