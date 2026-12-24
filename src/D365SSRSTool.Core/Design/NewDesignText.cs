using System.Globalization;
using D365KnowledgeBase.Reports;

namespace D365SSRSTool.Core.Design;

/// <summary>A page a new design can start with.</summary>
public sealed record NewDesignPage(string Name, double Width, double Height)
{
    /// <summary>A4 first, then US Letter, each upright and lying.</summary>
    public static IReadOnlyList<NewDesignPage> All { get; } =
        [new("A4", 21, 29.7), new("A4 landscape", 29.7, 21), new("Letter", 21.59, 27.94), new("Letter landscape", 27.94, 21.59)];

    public override string ToString() => Name;
}

/// <summary>
/// The RDL of an empty design, as Visual Studio's designer saves one (2016/01, one section), its body as wide as the page
/// allows. The <c>rd</c> namespace is needed even with nothing in it: Visual Studio refuses to read a report without it.
/// </summary>
public static class NewDesignText
{
    private const double MarginCentimeters = 1;

    public static string For(NewDesignPage page)
    {
        string width = Centimeters(page.Width - 2 * MarginCentimeters), margin = Centimeters(MarginCentimeters);
        return $"""
            <?xml version="1.0" encoding="utf-8"?>
            <Report xmlns="{RdlNamespaces.Rdl2016}" xmlns:rd="http://schemas.microsoft.com/SQLServer/reporting/reportdesigner">
              <AutoRefresh>0</AutoRefresh>
              <ReportSections>
                <ReportSection>
                  <Body>
                    <Height>5cm</Height>
                    <Style />
                  </Body>
                  <Width>{width}</Width>
                  <Page>
                    <PageHeight>{Centimeters(page.Height)}</PageHeight>
                    <PageWidth>{Centimeters(page.Width)}</PageWidth>
                    <LeftMargin>{margin}</LeftMargin>
                    <RightMargin>{margin}</RightMargin>
                    <TopMargin>{margin}</TopMargin>
                    <BottomMargin>{margin}</BottomMargin>
                    <Style />
                  </Page>
                </ReportSection>
              </ReportSections>
              <Language>=User!Language</Language>
              <ConsumeContainerWhitespace>true</ConsumeContainerWhitespace>
              <rd:ReportUnitType>Cm</rd:ReportUnitType>
              <rd:ReportID>{Guid.NewGuid()}</rd:ReportID>
            </Report>
            """.ReplaceLineEndings("\r\n");
    }

    private static string Centimeters(double value) => value.ToString("0.##", CultureInfo.InvariantCulture) + "cm";
}
