using D365KnowledgeBase.Reports;

namespace D365SSRSTool.Tests;

/// <summary>D365KnowledgeBase.Reports: tokens, references, labels and display of report expressions.</summary>
public sealed class RdlExpressionTests
{
    private static string Kinds(string value) =>
        string.Join(" ", RdlExpression.Tokenize(value).Where(t => t.Kind != RdlTokenKind.Whitespace).Select(t => t.Kind));

    [Theory]
    [InlineData("=1", true)]
    [InlineData("= Fields!A.Value", true)]
    [InlineData("Total", false)]
    [InlineData(" =1", false)]
    [InlineData("", false)]
    public void An_expression_starts_with_an_equals_sign(string value, bool expected)
    {
        Assert.Equal(expected, RdlExpression.IsExpression(value));
    }

    [Fact]
    public void Tokens_cover_the_value_after_the_equals_sign_without_gaps()
    {
        const string value = "=IIf(Fields!Qty.Value >= 10, \"Many \"\"items\"\"\", Format(#1/31/2026#, \"d\")) ' note";

        IReadOnlyList<RdlToken> tokens = RdlExpression.Tokenize(value);

        Assert.Equal(value.Substring(1), string.Concat(tokens.Select(t => t.Text)));
        int expectedStart = 1;
        foreach (RdlToken token in tokens)
        {
            Assert.Equal(expectedStart, token.Start);
            expectedStart += token.Length;
        }
        Assert.Contains(tokens, t => t.Kind == RdlTokenKind.String && t.Text == "\"Many \"\"items\"\"\"");
        Assert.Contains(tokens, t => t.Kind == RdlTokenKind.Date && t.Text == "#1/31/2026#");
        Assert.Contains(tokens, t => t.Kind == RdlTokenKind.Operator && t.Text == ">=");
        Assert.Equal(RdlTokenKind.Comment, tokens[^1].Kind);
    }

    [Theory]
    [InlineData("=Fields!Name.Value", "Identifier Bang Identifier Dot Identifier")]
    [InlineData("=Labels!@SYS7149", "Identifier Bang LabelId")]
    [InlineData("=Labels!@MyLabels:CustomerName", "Identifier Bang LabelId")]
    [InlineData("=1.5E-3 + &HFF - 2D", "Number Operator Number Operator Number")]
    [InlineData("=a <> b", "Identifier Operator Identifier")]
    public void Tokens_have_the_kind_of_what_they_are(string value, string kinds)
    {
        Assert.Equal(kinds, Kinds(value));
    }

    [Fact]
    public void References_name_the_collection_the_member_and_the_property()
    {
        const string value = "=Sum(Fields!Amount.Value, \"Totals\") + Parameters!Company.Label & ReportItems!Textbox1.Value & Globals!PageNumber";

        IReadOnlyList<RdlReference> references = RdlExpression.References(value);

        Assert.Equal(new[] { "Fields!Amount.Value", "Parameters!Company.Label", "ReportItems!Textbox1.Value", "Globals!PageNumber" },
                     references.Select(r => r.ToString()));
        RdlReference field = references[0];
        Assert.Equal("Fields!Amount.Value", value.Substring(field.Start, field.Length));
        Assert.Null(references[3].Property);
    }

    [Fact]
    public void References_are_found_whatever_the_case_and_with_bracketed_names()
    {
        IReadOnlyList<RdlReference> references = RdlExpression.References("=fields![Unit price].value * FIELDS!Qty.Value");

        Assert.Equal(new[] { "Fields!Unit price.value", "Fields!Qty.Value" }, references.Select(r => r.ToString()));
    }

    [Fact]
    public void Text_inside_strings_and_comments_is_no_reference()
    {
        Assert.Empty(RdlExpression.References("=\"Fields!A.Value\" ' Fields!B.Value"));
    }

    [Fact]
    public void A_label_reference_is_named_by_its_id()
    {
        RdlReference label = Assert.Single(RdlExpression.References("=Labels!@SYS7149 & \": \""));

        Assert.Equal("Labels", label.Collection);
        Assert.Equal("@SYS7149", label.Name);
    }

    [Theory]
    [InlineData("=Labels!@SYS7149", "@SYS7149")]
    [InlineData("= Labels!@SYS7149 ", "@SYS7149")]
    [InlineData("=Labels!@MyLabels:CustomerName", "@MyLabels:CustomerName")]
    [InlineData("=\"Labels!@SYS7149\"", "@SYS7149")]
    public void A_label_only_expression_gives_its_label_id(string value, string labelId)
    {
        Assert.True(RdlExpression.TryGetLabelOnly(value, out string? id));
        Assert.Equal(labelId, id);
    }

    [Theory]
    [InlineData("Labels!@SYS7149")]
    [InlineData("=Labels!@SYS7149 & \":\"")]
    [InlineData("=Labels!SYS7149")]
    [InlineData("=Fields!A.Value")]
    public void Anything_more_than_one_label_is_not_label_only(string value)
    {
        Assert.False(RdlExpression.TryGetLabelOnly(value, out _));
    }

    private static string? Resolve(string id) => id == "@SYS7149" ? "Customer \"account\"" : null;

    [Theory]
    [InlineData("Total", false, "Total")]
    [InlineData("=Fields!A.Value", false, RdlExpression.Placeholder)]
    [InlineData("=Fields!A.Value", true, "=Fields!A.Value")]
    [InlineData("=Labels!@SYS7149", false, "Customer \"account\"")]
    [InlineData("=Labels!@SYS9", false, "@SYS9")]
    [InlineData("=Labels!@SYS7149 & Fields!A.Value", false, RdlExpression.Placeholder)]
    [InlineData("=Labels!@SYS7149 & Fields!A.Value", true, "=\"Customer \"\"account\"\"\" & Fields!A.Value")]
    [InlineData("=Labels!@SYS9 & Fields!A.Value", true, "=Labels!@SYS9 & Fields!A.Value")]
    public void Display_shows_labels_as_text_and_expressions_as_asked(string value, bool showExpressions, string shown)
    {
        Assert.Equal(shown, RdlExpression.DisplayText(value, showExpressions, Resolve));
    }

    [Fact]
    public void Without_a_label_resolver_labels_are_expressions_like_any_other()
    {
        Assert.Equal(RdlExpression.Placeholder, RdlExpression.DisplayText("=Labels!@SYS7149", false, null));
        Assert.Equal("=Labels!@SYS7149", RdlExpression.DisplayText("=Labels!@SYS7149", true, null));
    }
}
