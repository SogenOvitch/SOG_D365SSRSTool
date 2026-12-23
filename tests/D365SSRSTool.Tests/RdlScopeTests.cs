using D365KnowledgeBase.Reports;

namespace D365SSRSTool.Tests;

/// <summary>D365KnowledgeBase.Reports: which dataset a reference reads, through aggregate scopes and data regions.</summary>
public sealed class RdlScopeTests
{
    private static string? Scope(string expression, int index = 0) => RdlExpression.References(expression)[index].Scope;

    [Theory]
    [InlineData("=Sum(Fields!Amount.Value, \"Totals\")", "Totals")]
    [InlineData("=sum(Fields!Amount.Value,\"Totals\")", "Totals")]
    [InlineData("=First(Fields!Name.Value, \"Say \"\"hi\"\"\")", "Say \"hi\"")]
    [InlineData("=RunningValue(Fields!Amount.Value, Sum, \"Lines\")", "Lines")]
    [InlineData("=Sum(Fields!Amount.Value)", null)]
    [InlineData("=Format(Fields!Amount.Value, \"N2\")", null)]
    [InlineData("=Fields!Amount.Value", null)]
    [InlineData("=Sum(Fields!Amount.Value, Parameters!Scope.Value)", null)]
    public void An_aggregate_with_a_string_last_argument_scopes_its_references(string expression, string? scope)
    {
        Assert.Equal(scope, Scope(expression));
    }

    [Fact]
    public void The_innermost_aggregate_with_a_scope_wins()
    {
        IReadOnlyList<RdlReference> references =
            RdlExpression.References("=Sum(Fields!A.Value * First(Fields!B.Value, \"Rates\"), \"Lines\") + Fields!C.Value");

        Assert.Equal(new[] { "A:Lines", "B:Rates", "C:" }, references.Select(r => $"{r.Name}:{r.Scope}"));
    }

    [Fact]
    public void A_nested_aggregate_without_a_scope_takes_the_outer_one()
    {
        Assert.Equal("Lines", Scope("=Max(Sum(Fields!A.Value), \"Lines\")"));
    }

    [Fact]
    public void Lookup_scopes_its_destination_and_result_but_not_its_source()
    {
        IReadOnlyList<RdlReference> references =
            RdlExpression.References("=Lookup(Fields!ItemId.Value, Fields!Id.Value, Fields!Name.Value, \"Items\")");

        Assert.Equal(new[] { "ItemId:", "Id:Items", "Name:Items" }, references.Select(r => $"{r.Name}:{r.Scope}"));
    }

    private static readonly string Report = TestRdl.Report2016(
        TestRdl.DataSet("Lines", "Id", "Amount") + TestRdl.DataSet("Totals", "Total"),
        TestRdl.Tablix("Grid", "Lines", "=Fields!Amount.Value", "=Sum(Fields!Total.Value, \"Totals\")") +
        TestRdl.Textbox("Outside", "=First(Fields!Total.Value, \"Grid\")", "2in", "0in", "2in", "0.25in"));

    [Theory]
    [InlineData("Totals", "Totals")]
    [InlineData("totals", "Totals")]
    [InlineData("Grid", "Lines")]
    [InlineData("A", "Lines")]
    [InlineData("Lines", "Lines")]
    [InlineData("Nothing", null)]
    public void A_scope_name_resolves_to_a_dataset_through_regions_and_groups(string scope, string? dataSet)
    {
        Assert.Equal(dataSet, RdlDocument.Parse(Report).DataSetOfScope(scope));
    }

    [Fact]
    public void Each_reference_reads_the_dataset_of_its_scope_or_of_its_data_region()
    {
        RdlDocument document = RdlDocument.Parse(Report);
        RdlExpressionUse b = document.Expressions().Single(u => u.Owner?.Name == "B");
        RdlExpressionUse a = document.Expressions().Single(u => u.Owner?.Name == "A");
        RdlExpressionUse outside = document.Expressions().Single(u => u.Owner?.Name == "Outside");

        Assert.Equal("Totals", b.DataSetFor(b.References[0]));
        Assert.Equal("Lines", a.DataSetFor(a.References[0]));
        Assert.Equal("Lines", outside.DataSetFor(outside.References[0]));
        Assert.Null(outside.DataSetName);
    }

    [Fact]
    public void A_calculated_field_reads_its_own_dataset()
    {
        string report = TestRdl.Report2016(
            "<DataSet Name=\"Lines\"><Fields><Field Name=\"Net\"><Value>=Fields!Gross.Value - Fields!Tax.Value</Value></Field></Fields></DataSet>",
            string.Empty);

        RdlExpressionUse use = Assert.Single(RdlDocument.Parse(report).Expressions());

        Assert.Null(use.Owner);
        Assert.Equal("Lines", use.DataSetName);
    }
}
