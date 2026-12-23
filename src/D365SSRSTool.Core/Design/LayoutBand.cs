using D365KnowledgeBase.Reports;

namespace D365SSRSTool.Core.Design;

/// <summary>A band of the design: page header, body or page footer, as wide as the body.</summary>
public sealed record LayoutBand(RdlArea Area, LayoutRect Rect)
{
    public string Title => Area switch
    {
        RdlArea.PageHeader => "Page header",
        RdlArea.PageFooter => "Page footer",
        _ => "Body",
    };
}
