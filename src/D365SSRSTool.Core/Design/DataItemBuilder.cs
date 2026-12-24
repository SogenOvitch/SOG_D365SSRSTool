using System.Globalization;
using System.Security;
using System.Xml;

namespace D365SSRSTool.Core.Design;

/// <summary>
/// A new item that reads data, or a subreport: its kind and name, the dataset it reads (null: a subreport), what was
/// asked for (<see cref="AddableKind.Inputs"/>, as RDL expressions), and the font of the report's text.
/// </summary>
public sealed record DataItemSpec(AddableKind Kind, string Name, string? DataSet, IReadOnlyDictionary<ItemInput, string> Inputs, TextLook Look)
{
    /// <summary>Its place in inches; null: it fills a tablix cell, which sizes it.</summary>
    public (double Top, double Left)? Place { get; init; }

    /// <summary>
    /// The tablix around it, whose rows share the axis of a data bar and the range of an indicator; null outside one, and
    /// in a 2008 design (both take RDL 2010).
    /// </summary>
    public string? Around { get; init; }

    /// <summary>The names its value and category are shown under (axis titles, legend): the fields' in words.</summary>
    public string ValueText { get; init; } = string.Empty;

    public string CategoryText { get; init; } = string.Empty;

    /// <summary>What a subreport is given: its parameters, each with the value passed.</summary>
    public IReadOnlyList<(string Name, string Value)> Parameters { get; init; } = [];

    /// <summary>What was asked, trimmed; empty when it was not given.</summary>
    public string this[ItemInput input] => Inputs.TryGetValue(input, out string? text) ? text.Trim() : string.Empty;
}

/// <summary>
/// New charts, data bars, sparklines, gauges, indicators and subreports as Visual Studio's designer creates them: its
/// default look (<c>Microsoft.ReportDesigner.Controls</c> 15.0: ChartReportItem's designer features, the 2016 radial gauge
/// theme, the icon sets it carries as RDL), with the data given already in place.
/// </summary>
public static class DataItemBuilder
{
    private const string DesignerNamespace = "http://schemas.microsoft.com/SQLServer/reporting/reportdesigner";
    private const string Grey = "#5c5c5c";

    private sealed record IndicatorSet(string Title, string IconsSet, params (string Name, string Icon, string Color)[] States);

    // The sets of three of Visual Studio's icon sets (a third of the range each), by the name of the resource.
    private const string Red = "#FFC0433A", Yellow = "#FFE8D62E", Green = "#FF79C75B";
    private static readonly IndicatorSet[] Sets =
    [
        new("Traffic lights", "ThreeUnrimmedTrafficLights", ("Red", "TrafficLightUnrimmed", Red), ("Yellow", "TrafficLightUnrimmed", Yellow), ("Green", "TrafficLightUnrimmed", Green)),
        new("Arrows", "ThreeColoredArrows", ("ArrowDown", "LightArrowDown", Red), ("ArrowSide", "LightArrowSide", Yellow), ("ArrowUp", "LightArrowUp", Green)),
        new("Triangles", "ThreeUpDownTriangles", ("TriangleDown", "TriangleDown", Red), ("TriangleDash", "TriangleDash", Yellow), ("TriangleUp", "TriangleUp", Green)),
        new("Flags", "ThreeFlags", ("RedFlag", "Flag", Red), ("YellowFlag", "Flag", Yellow), ("GreenFlag", "Flag", Green)),
        new("Signs", "ThreeSigns", ("ThreeSignsDiamond", "ThreeSignsDiamond", Red), ("ThreeSignsTriangle", "ThreeSignsTriangle", Yellow), ("ThreeSignsCircle", "ThreeSignsCircle", Green)),
        new("Symbols", "ThreeCircledSymbols", ("ThreeSymbolCross", "ThreeSymbolCross", Red), ("ThreeSymbolExclamation", "ThreeSymbolExclamation", Yellow), ("ThreeSymbolCheck", "ThreeSymbolCheck", Green)),
        new("Stars", "ThreeStars", ("StarQuartersNoneFilled", "StarQuartersNoneFilled", Yellow), ("StarQuartersTwoFilled", "StarQuartersTwoFilled", Yellow), ("StarQuartersAllFilled", "StarQuartersAllFilled", Yellow)),
    ];

    /// <summary>The icon sets of a new indicator, the default first.</summary>
    public static IReadOnlyList<string> IndicatorSets { get; } = [.. Sets.Select(s => s.Title)];

    /// <summary>The element of <paramref name="spec"/> (not a table, matrix or list: <see cref="TableBuilder"/>), in the namespace <paramref name="ns"/>.</summary>
    public static XmlElement Build(XmlDocument xml, string ns, DataItemSpec spec)
    {
        string text = spec.Kind.Name switch
        {
            "Chart" => Chart(spec),
            "Data bar" => DataBar(spec),
            "Sparkline" => Sparkline(spec),
            "Gauge" => Gauge(spec),
            "Indicator" => Indicator(spec),
            "Subreport" => Subreport(spec),
            _ => throw new ArgumentException($"{spec.Kind.Name} is not built here.", nameof(spec)),
        };
        // Read under a root that declares the namespaces, so that the item carries no declaration of its own.
        var fragment = new XmlDocument();
        fragment.LoadXml($"<Items xmlns=\"{ns}\" xmlns:rd=\"{DesignerNamespace}\">{text}</Items>");
        return (XmlElement)xml.ImportNode(fragment.DocumentElement!.FirstChild!, deep: true);
    }

    private static string Chart(DataItemSpec spec)
    {
        (string type, string subtype) = SeriesType(spec[ItemInput.Type]);
        bool round = type == "Shape";
        string series = spec[ItemInput.Series], title = spec[ItemInput.Title];
        return $"""
            <Chart Name="{spec.Name}">
              {Hierarchy("ChartCategoryHierarchy", spec.Name + "_CategoryGroup", spec[ItemInput.Category], spec.CategoryText)}
              {Hierarchy("ChartSeriesHierarchy", spec.Name + "_SeriesGroup", series, spec.ValueText)}
              {Series(spec, type, subtype)}
              <ChartAreas>
                <ChartArea Name="Default">
                  <ChartCategoryAxes>
                    {Axis(spec, "Primary", spec.CategoryText, gridLines: "False")}
                    {Axis(spec, "Secondary", spec.CategoryText, gridLines: "False")}
                  </ChartCategoryAxes>
                  <ChartValueAxes>
                    {Axis(spec, "Primary", spec.ValueText, gridLines: null)}
                    {Axis(spec, "Secondary", spec.ValueText, gridLines: null)}
                  </ChartValueAxes>
                  <Style><BackgroundColor>Transparent</BackgroundColor></Style>
                </ChartArea>
              </ChartAreas>
              <ChartLegends>
                <ChartLegend Name="Default">
                  <Style>{Font(spec, "9pt", Grey)}</Style>
                  <Position>{(round ? "RightTop" : "TopLeft")}</Position>
                </ChartLegend>
              </ChartLegends>
              {(title.Length == 0 ? string.Empty : $"""
              <ChartTitles>
                <ChartTitle Name="Default">
                  <Caption>{Text(title)}</Caption>
                  <Style>{Font(spec, "11pt", Grey)}<TextAlign>Left</TextAlign><VerticalAlign>Top</VerticalAlign></Style>
                  <Position>TopLeft</Position>
                </ChartTitle>
              </ChartTitles>
              """)}
              <Palette>Pacific</Palette>
              <ChartNoDataMessage Name="NoDataMessage">
                <Caption>No Data Available</Caption>
                <Style><TextAlign>General</TextAlign><VerticalAlign>Top</VerticalAlign></Style>
              </ChartNoDataMessage>
              {Frame(spec, "None", "LightGrey")}
            </Chart>
            """;
    }

    // A chart with nothing but its bars or line: no category for a data bar, one for a sparkline.
    private static string Sparkline(DataItemSpec spec) => SmallChart(spec, "Sparkline", spec[ItemInput.Category], "Pacific", "None", minimum: string.Empty);

    // A bar per row, all on one scale: from 0, up to the largest of the tablix around it.
    private static string DataBar(DataItemSpec spec)
    {
        string scope = spec.Around is { } around ? $"<rd:SyncScope>{Text(around)}</rd:SyncScope>" : string.Empty;
        return SmallChart(spec, "DataBar", string.Empty, "BrightPastel", "Solid", $"<Minimum>0</Minimum>{SyncedMaximum(spec)}{scope}");
    }

    // The largest value of the tablix's rows, as Visual Studio writes a synchronized axis: an aggregate of the value's
    // aggregate over the tablix. Without a tablix the chart picks its own.
    private static string SyncedMaximum(DataItemSpec spec) =>
        spec.Around is { } around && spec[ItemInput.Value] is ['=', .. var value]
            ? $"<Maximum>{Text($"=Max({value}, \"{around}\")")}</Maximum>"
            : string.Empty;

    private static string SmallChart(DataItemSpec spec, string mode, string category, string palette, string border, string minimum)
    {
        (string type, string subtype) = SeriesType(spec[ItemInput.Type]);
        string hidden = "<Visible>False</Visible><Style />";
        string noLines = "<ChartMajorGridLines><Enabled>False</Enabled><Style /></ChartMajorGridLines><ChartMinorGridLines><Enabled>False</Enabled><Style /></ChartMinorGridLines>";
        return $"""
            <Chart Name="{spec.Name}">
              {Hierarchy("ChartCategoryHierarchy", spec.Name + "_CategoryGroup", category, spec.CategoryText)}
              {Hierarchy("ChartSeriesHierarchy", spec.Name + "_SeriesGroup", string.Empty, spec.ValueText)}
              {Series(spec, type, subtype)}
              <ChartAreas>
                <ChartArea Name="Default">
                  <ChartCategoryAxes>
                    <ChartAxis Name="Primary">{hidden}{noLines}<Margin>False</Margin></ChartAxis>
                    <ChartAxis Name="Secondary">{hidden}{noLines}<Margin>False</Margin><Location>Opposite</Location></ChartAxis>
                  </ChartCategoryAxes>
                  <ChartValueAxes>
                    <ChartAxis Name="Primary">{hidden}{noLines}<Margin>False</Margin>{minimum}</ChartAxis>
                    <ChartAxis Name="Secondary">{hidden}{noLines}<Margin>False</Margin><Location>Opposite</Location></ChartAxis>
                  </ChartValueAxes>
                  <Style><BackgroundColor>Transparent</BackgroundColor></Style>
                </ChartArea>
              </ChartAreas>
              <Palette>{palette}</Palette>
              <rd:DesignerMode>{mode}</rd:DesignerMode>
              {Frame(spec, border, "LightGrey")}
            </Chart>
            """;
    }

    // One member: grouped by an expression and labelled by it, or a single one under a caption.
    private static string Hierarchy(string name, string group, string expression, string caption) =>
        expression.Length == 0
            ? $"<{name}><ChartMembers><ChartMember><Label>{Text(caption)}</Label></ChartMember></ChartMembers></{name}>"
            : $"""
              <{name}><ChartMembers><ChartMember>
                <Group Name="{group}"><GroupExpressions><GroupExpression>{Text(expression)}</GroupExpression></GroupExpressions></Group>
                <Label>{Text(expression)}</Label>
              </ChartMember></ChartMembers></{name}>
              """;

    // The legend's name for a single series is LegendText: Visual Studio puts plain English over its member's Label on
    // every save. A round chart's legend names its categories, a small chart has none, a series group names its own.
    private static string LegendName(DataItemSpec spec) =>
        spec.Kind.Name != "Chart" || spec[ItemInput.Series].Length > 0 || spec.ValueText.Length == 0 || SeriesType(spec[ItemInput.Type]).Type == "Shape"
            ? string.Empty
            : $"<ChartItemInLegend><LegendText>{Text(spec.ValueText)}</LegendText></ChartItemInLegend>";

    private static string Series(DataItemSpec spec, string type, string subtype) =>
        $"""
        <ChartData><ChartSeriesCollection><ChartSeries Name="Series1">
          <ChartDataPoints><ChartDataPoint>
            <ChartDataPointValues><Y>{Text(spec[ItemInput.Value])}</Y></ChartDataPointValues>
            <ChartDataLabel><Style /></ChartDataLabel>
            <Style />
            <ChartMarker><Style /></ChartMarker>
            <DataElementOutput>Output</DataElementOutput>
          </ChartDataPoint></ChartDataPoints>
          <Type>{type}</Type>
          <Subtype>{subtype}</Subtype>
          <Style />
          <ChartEmptyPoints><Style /><ChartMarker><Style /></ChartMarker><ChartDataLabel><Style /></ChartDataLabel></ChartEmptyPoints>
          {LegendName(spec)}
          <ValueAxisName>Primary</ValueAxisName>
          <CategoryAxisName>Primary</CategoryAxisName>
          <ChartSmartLabel><CalloutLineColor>Black</CalloutLineColor><MinMovingDistance>0pt</MinMovingDistance></ChartSmartLabel>
        </ChartSeries></ChartSeriesCollection></ChartData>
        """;

    private static string Axis(DataItemSpec spec, string name, string caption, string? gridLines) =>
        $"""
        <ChartAxis Name="{name}">
          <Style><Border><Style>None</Style></Border>{Font(spec, "9pt", Grey)}</Style>
          <ChartAxisTitle><Caption>{Text(caption)}</Caption><Style>{Font(spec, "9pt", Grey)}</Style></ChartAxisTitle>
          <ChartMajorGridLines>{(gridLines is null ? string.Empty : $"<Enabled>{gridLines}</Enabled>")}<Style><Border><Color>Gainsboro</Color></Border></Style></ChartMajorGridLines>
          <ChartMinorGridLines><Style><Border><Color>Gainsboro</Color><Style>Dotted</Style></Border></Style></ChartMinorGridLines>
          <ChartMinorTickMarks><Length>0.5</Length></ChartMinorTickMarks>
          <CrossAt>NaN</CrossAt>
          {(name == "Secondary" ? "<Location>Opposite</Location>" : string.Empty)}
          <Minimum>NaN</Minimum>
          <Maximum>NaN</Maximum>
        </ChartAxis>
        """;

    private static (string Type, string Subtype) SeriesType(string choice) => choice switch
    {
        "Stacked column" => ("Column", "Stacked"),
        "Stacked bar" => ("Bar", "Stacked"),
        "Pie" or "Doughnut" => ("Shape", choice),
        "" => ("Column", "Plain"),
        _ => (choice, "Plain"),
    };

    // A radial gauge in the 2016 look: a grey ring, the value a bar along it and a figure in the middle.
    private static string Gauge(DataItemSpec spec)
    {
        string minimum = Or(spec[ItemInput.Minimum], "0"), maximum = Or(spec[ItemInput.Maximum], "100");
        string interval = double.TryParse(minimum, NumberStyles.Float, CultureInfo.InvariantCulture, out double from)
                          && double.TryParse(maximum, NumberStyles.Float, CultureInfo.InvariantCulture, out double to) && to > from
            ? $"<Interval>{((to - from) / 2).ToString(CultureInfo.InvariantCulture)}</Interval>" : string.Empty;
        return $"""
            <GaugePanel Name="{spec.Name}">
              <RadialGauges>
                <RadialGauge Name="RadialGauge1">
                  <PivotX>50</PivotX>
                  <PivotY>50</PivotY>
                  <GaugeScales>
                    <RadialScale Name="RadialScale1">
                      <Radius>37</Radius>
                      <StartAngle>20</StartAngle>
                      <SweepAngle>320</SweepAngle>
                      <GaugePointers>
                        <RadialPointer Name="RadialPointer1">
                          <Type>Bar</Type>
                          <GaugeInputValue><Value>{Text(spec[ItemInput.Value])}</Value><Multiplier>1</Multiplier></GaugeInputValue>
                          <Placement>Cross</Placement>
                          <Width>30</Width>
                          <Style>
                            <Border><Style>None</Style></Border>
                            <BackgroundColor>#01b8aa</BackgroundColor>
                            <BackgroundGradientType>None</BackgroundGradientType>
                            <BackgroundHatchType>None</BackgroundHatchType>
                            <ShadowOffset>0pt</ShadowOffset>
                          </Style>
                        </RadialPointer>
                      </GaugePointers>
                      {interval}
                      <MaximumValue><Value>{Text(maximum)}</Value><Multiplier>1</Multiplier></MaximumValue>
                      <MinimumValue><Value>{Text(minimum)}</Value><Multiplier>1</Multiplier></MinimumValue>
                      <GaugeMajorTickMarks><Hidden>true</Hidden></GaugeMajorTickMarks>
                      <GaugeMinorTickMarks><Hidden>true</Hidden></GaugeMinorTickMarks>
                      <ScaleLabels><Placement>Outside</Placement><RotateLabels>false</RotateLabels><Style>{Font(spec, "9pt", Grey)}</Style></ScaleLabels>
                      <Width>30</Width>
                      <Style>
                        <Border><Style>None</Style></Border>
                        <BackgroundColor>LightGrey</BackgroundColor>
                        <BackgroundGradientType>None</BackgroundGradientType>
                        <BackgroundHatchType>None</BackgroundHatchType>
                        <ShadowOffset>0pt</ShadowOffset>
                      </Style>
                    </RadialScale>
                  </GaugeScales>
                  <BackFrame><FrameStyle>None</FrameStyle><Style /></BackFrame>
                  <Height>100</Height>
                  <Width>100</Width>
                  <AspectRatio>1</AspectRatio>
                </RadialGauge>
              </RadialGauges>
              <GaugeLabels>
                <GaugeLabel Name="GaugeLabel1">
                  <Text>{Text(spec[ItemInput.Value])}</Text>
                  <Style>{Font(spec, "14pt", "#333333")}<TextAlign>Center</TextAlign><VerticalAlign>Middle</VerticalAlign></Style>
                  <Top>30</Top>
                  <Left>30</Left>
                  <Height>40</Height>
                  <Width>40</Width>
                  <ParentItem>RadialGauges.RadialGauge1</ParentItem>
                </GaugeLabel>
              </GaugeLabels>
              <AutoLayout>true</AutoLayout>
              {Frame(spec, "None", null)}
            </GaugePanel>
            """;
    }

    // An icon for the third of the range the value is in: from the minimum to the maximum, those of the tablix around it when not given.
    private static string Indicator(DataItemSpec spec)
    {
        IndicatorSet set = Sets.FirstOrDefault(s => s.Title == spec[ItemInput.Type]) ?? Sets[0];
        int[] edges = [0, 33, 66, 100];
        string states = string.Concat(set.States.Select((state, i) => $"""
            <IndicatorState Name="{state.Name}">
              <StartValue><Value>{edges[i]}</Value><Multiplier>1</Multiplier></StartValue>
              <EndValue><Value>{edges[i + 1]}</Value><Multiplier>1</Multiplier></EndValue>
              <Color>{state.Color}</Color>
              <ScaleFactor>1</ScaleFactor>
              <IndicatorStyle>{state.Icon}</IndicatorStyle>
            </IndicatorState>
            """));
        string Bound(string name, string value) => $"<{name}><Value>{Text(Or(value, "NaN"))}</Value><Multiplier>1</Multiplier></{name}>";
        // No Style: Visual Studio's conversion of a 2010 design outlines the icon of every indicator that has one.
        return $"""
            <GaugePanel Name="{spec.Name}">
              <StateIndicators>
                <StateIndicator Name="StateIndicator1">
                  <GaugeInputValue><Value>{Text(spec[ItemInput.Value])}</Value><Multiplier>1</Multiplier></GaugeInputValue>
                  <TransformationType>Percentage</TransformationType>
                  {(spec.Around is { } around ? $"<TransformationScope>{Text(around)}</TransformationScope>" : string.Empty)}
                  {Bound("MinimumValue", spec[ItemInput.Minimum])}
                  {Bound("MaximumValue", spec[ItemInput.Maximum])}
                  <IndicatorStates>{states}</IndicatorStates>
                  <Angle>0</Angle>
                  <rd:IconsSet>{set.IconsSet}</rd:IconsSet>
                  <Top>4</Top>
                  <Left>4</Left>
                  <Height>92</Height>
                  <Width>92</Width>
                </StateIndicator>
              </StateIndicators>
              <AutoLayout>true</AutoLayout>
              {Frame(spec, "None", "LightGrey")}
            </GaugePanel>
            """;
    }

    private static string Subreport(DataItemSpec spec)
    {
        string parameters = string.Concat(spec.Parameters.Select(p => $"<Parameter Name=\"{p.Name}\"><Value>{Text(p.Value)}</Value></Parameter>"));
        return $"""
            <Subreport Name="{spec.Name}">
              <ReportName>{Text($"{spec[ItemInput.Report]}.{spec[ItemInput.Design]}")}</ReportName>
              {(parameters.Length == 0 ? string.Empty : $"<Parameters>{parameters}</Parameters>")}
              {Placed(spec)}
              <Style><Border><Style>None</Style></Border></Style>
            </Subreport>
            """;
    }

    // The dataset, the place and the outline of a chart or gauge panel.
    private static string Frame(DataItemSpec spec, string border, string? borderColor) =>
        $"""
        <DataSetName>{Text(spec.DataSet ?? string.Empty)}</DataSetName>
        {Placed(spec)}
        <Style><Border>{(borderColor is null ? string.Empty : $"<Color>{borderColor}</Color>")}<Style>{border}</Style></Border><BackgroundColor>White</BackgroundColor></Style>
        """;

    private static string Placed(DataItemSpec spec) => spec.Place is not { } place
        ? string.Empty
        : $"<Top>{SizeText.Format(place.Top, "in")}</Top><Left>{SizeText.Format(place.Left, "in")}</Left>"
          + $"<Height>{SizeText.Format(spec.Kind.Height, "in")}</Height><Width>{SizeText.Format(spec.Kind.Width, "in")}</Width>";

    private static string Font(DataItemSpec spec, string size, string color) =>
        (spec.Look.FontFamily is { } family ? $"<FontFamily>{Text(family)}</FontFamily>" : string.Empty) + $"<FontSize>{size}</FontSize><Color>{color}</Color>";

    private static string Or(string text, string other) => text.Length == 0 ? other : text;

    private static string Text(string value) => SecurityElement.Escape(value);
}
