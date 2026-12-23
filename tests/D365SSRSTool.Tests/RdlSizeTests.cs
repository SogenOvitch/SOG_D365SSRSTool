using D365KnowledgeBase.Reports;

namespace D365SSRSTool.Tests;

/// <summary>D365KnowledgeBase.Reports: RDL sizes, in every unit RDL takes.</summary>
public sealed class RdlSizeTests
{
    [Theory]
    [InlineData("1in", 1)]
    [InlineData("2.54cm", 1)]
    [InlineData("25.4mm", 1)]
    [InlineData("72pt", 1)]
    [InlineData("6pc", 1)]
    [InlineData("0.25in", 0.25)]
    [InlineData("-0.5in", -0.5)]
    [InlineData(" 3IN ", 3)]
    public void Every_unit_converts_to_inches(string text, double inches)
    {
        RdlSize size = RdlSize.Parse(text);

        Assert.Equal(inches, size.Inches, 6);
        Assert.Equal(inches * 72, size.Points, 4);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("1.5")]
    [InlineData("1,5in")]
    [InlineData("1.5 in")]
    [InlineData("1.5px")]
    [InlineData("=Code.Width")]
    public void What_is_not_a_plain_size_is_refused(string? text)
    {
        Assert.False(RdlSize.TryParse(text!, out _));
    }

    [Fact]
    public void A_size_keeps_the_text_it_was_written_as()
    {
        Assert.Equal("2.5400cm", RdlSize.Parse("2.5400cm").ToString());
        Assert.Equal("cm", RdlSize.Parse("2.5400cm").Unit);
    }

    [Fact]
    public void Sizes_in_different_units_are_equal_when_they_measure_the_same()
    {
        Assert.Equal(RdlSize.Parse("1in"), RdlSize.Parse("2.54cm"));
        Assert.NotEqual(RdlSize.Parse("1in"), RdlSize.Parse("1cm"));
    }

    [Theory]
    [InlineData(2.4270833333, "2.42708in")]
    [InlineData(1, "1in")]
    [InlineData(0.1, "0.1in")]
    [InlineData(0, "0in")]
    public void FromInches_writes_as_the_report_designer_does(double inches, string text)
    {
        Assert.Equal(text, RdlSize.FromInches(inches).Text);
    }
}
