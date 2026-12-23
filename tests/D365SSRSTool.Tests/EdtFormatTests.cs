using System.Globalization;
using D365KnowledgeBase.Reports;

namespace D365SSRSTool.Tests;

/// <summary>
/// The formats the report server writes for an EDT (D365KnowledgeBase.Reports' <see cref="EdtFormat"/>), checked
/// against the platform's format helpers as decompiled from Microsoft.Dynamics.AX.Framework.Services.Platform.Client
/// 7.0.7606.56. Add a case: an <see cref="EdtFormat"/> as the AOT would give it, the culture, the expected string.
/// </summary>
public sealed class EdtFormatTests
{
    /// <summary>en-US as Windows and .NET Framework (the report server) have it: ICU, under this test's .NET, gives 3 decimals.</summary>
    private static readonly CultureInfo EnUs = WithTwoDecimals("en-US");

    private static CultureInfo WithTwoDecimals(string name)
    {
        var culture = (CultureInfo)CultureInfo.GetCultureInfo(name).Clone();
        culture.NumberFormat.NumberDecimalDigits = 2;
        return culture;
    }

    private static EdtFormat Real(Action<EdtFormat>? set = null)
    {
        var format = new EdtFormat { Kind = EdtFormatKind.Real, Alignment = "Right" };
        set?.Invoke(format);
        return format;
    }

    [Fact]
    public void An_amount_gets_the_cultures_decimals_with_thousands_and_a_leading_minus()
    {
        Assert.Equal("#,#0.00;-#,#0.00;0.00", Real().FormatString(EnUs));
    }

    [Theory]
    [InlineData("ShowZero", "No", "#,#0.00;-#,#0.00;''")]                // CostAmount: zero left blank
    [InlineData("SignDisplay", "Parentheses", "#,#0.00;(#,#0.00);0.00")]
    [InlineData("SignDisplay", "Suffixed", "#,#0.00;#,#0.00-;0.00")]
    [InlineData("SignDisplay", "None", "#,#0.00;#,#0.00;0.00")]
    [InlineData("RotateSign", "Yes", "-#,#0.00;#,#0.00;0.00")]
    [InlineData("ThousandSeparator", "None", "#0.00;-#0.00;0.00")]
    public void Each_number_property_changes_its_part_of_the_pattern(string property, string value, string expected)
    {
        EdtFormat format = Real();
        typeof(EdtFormat).GetProperty(property)!.SetValue(format, value);
        Assert.Equal(expected, format.FormatString(EnUs));
    }

    [Fact]
    public void Decimals_come_from_the_edt_and_none_leave_no_fraction_nor_zero_section()
    {
        Assert.Equal("#,#0.000;-#,#0.000;0.000", Real(f => f.NoOfDecimals = 3).FormatString(EnUs));
        Assert.Equal("#,#;-#,#;", Real(f => f.NoOfDecimals = 0).FormatString(EnUs));
        Assert.Equal("#,#0.00;-#,#0.00;0.00", Real(f => f.NoOfDecimals = 17).FormatString(EnUs));   // above 16: the culture's
    }

    [Fact]
    public void Displaced_negatives_pad_positive_numbers_when_right_aligned_and_negative_ones_when_left_aligned()
    {
        Assert.Equal("#,#0.00  ;-#,#0.00;0.00", Real(f => f.DisplaceNegative = 2).FormatString(EnUs));
        Assert.Equal("#,#0.00;  -#,#0.00;0.00", Real(f => { f.DisplaceNegative = 2; f.Alignment = "Left"; }).FormatString(EnUs));
    }

    [Fact]
    public void An_integer_has_no_thousands_nor_decimals()
    {
        Assert.Equal("#;-#;0", new EdtFormat { Kind = EdtFormatKind.Integer, NoOfDecimals = 2 }.FormatString(EnUs));
        Assert.Equal("#;-#;''", new EdtFormat { Kind = EdtFormatKind.Integer, ShowZero = "No" }.FormatString(EnUs));
    }

    [Theory]
    [InlineData("en-US", "Auto", "Auto", "Auto", "Auto", "M/d/yyyy")]
    [InlineData("de-DE", "Auto", "Auto", "Auto", "Auto", "dd.MM.yyyy")]
    [InlineData("en-US", "Auto", "Auto", "Auto", "Digits2", "M/d/yy")]
    [InlineData("en-US", "YMD", "Auto", "Auto", "Auto", "yyyy/M/d")]
    [InlineData("en-US", "Auto", "Digits2", "Digits2", "Auto", "MM/dd/yyyy")]
    [InlineData("en-US", "DMY", "None", "Long", "Auto", "MMMM/yyyy")]
    [InlineData("de-DE", "Auto", "Auto", "Auto", "None", "dd.MM")]
    [InlineData("de-DE", "Auto", "Auto", "Auto", "Digits2", "dd.MM.yy")]
    public void A_date_is_the_cultures_short_date_with_the_edts_parts(string culture, string order, string day, string month, string year, string expected)
    {
        var format = new EdtFormat { Kind = EdtFormatKind.Date, DateFormat = order, DateDay = day, DateMonth = month, DateYear = year };
        Assert.Equal(expected, format.FormatString(WithTwoDecimals(culture)));
    }

    [Fact]
    public void A_date_and_time_adds_the_long_time_unless_hours_minutes_and_seconds_are_all_off()
    {
        var format = new EdtFormat { Kind = EdtFormatKind.UtcDateTime };
        Assert.Equal("M/d/yyyy " + EnUs.DateTimeFormat.LongTimePattern, format.FormatString(EnUs));

        format.TimeHours = format.TimeMinute = format.TimeSeconds = "No";
        Assert.Equal("M/d/yyyy", format.FormatString(EnUs));
    }

    [Fact]
    public void A_neutral_culture_is_made_specific()
    {
        Assert.Equal("dd.MM.yyyy", new EdtFormat { Kind = EdtFormatKind.Date }.FormatString(CultureInfo.GetCultureInfo("de")));
    }

    [Fact]
    public void Strings_and_enums_get_no_format_and_auto_alignment_no_text_align()
    {
        Assert.Null(new EdtFormat().FormatString(EnUs));
        Assert.Null(new EdtFormat().TextAlign);
        Assert.Equal("Right", Real().TextAlign);
        Assert.Equal("Center", new EdtFormat { Alignment = "center" }.TextAlign);
    }
}
