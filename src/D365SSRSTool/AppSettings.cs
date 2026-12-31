using System.Text.Json.Serialization;
using D365SSRSTool.Core.Catalog;
using WpfKit.Windows;

namespace D365SSRSTool;

/// <summary>
/// User settings, in <c>%APPDATA%\D365SSRSTool\settings.json</c> (<c>D365SSRSTOOL_SETTINGS</c> names another file).
/// A new setting is a new property with its default; files written before it simply lack it.
/// </summary>
public sealed class AppSettings
{
    public const string AppName = "D365SSRSTool";
    public const string OverrideVariable = "D365SSRSTOOL_SETTINGS";

    public WindowPlacement Window { get; set; } = new();

    /// <summary>Width of the explorer column, in DIPs.</summary>
    public double ExplorerWidth { get; set; } = 340;

    /// <summary>The PackagesLocalDirectory last opened; empty: detect it.</summary>
    public string PackagesFolder { get; set; } = string.Empty;

    /// <summary>Where the metadata comes from; Automatic: a development box, else a unified environment.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public MetadataSource Environment { get; set; }

    /// <summary>Unified environment: the folder of the developer's models; empty: as Visual Studio is configured.</summary>
    public string OwnModelsFolder { get; set; } = string.Empty;

    /// <summary>Unified environment: the reference folders, separated by ';'; empty: as Visual Studio is configured.</summary>
    public string ReferenceFolders { get; set; } = string.Empty;

    /// <summary>The model filter last used; empty: every model.</summary>
    public string SelectedModel { get; set; } = string.Empty;

    /// <summary>The report list's share of the left column's height, under the search fields; the outline and report data tabs take the rest.</summary>
    public double ReportListShare { get; set; } = 0.15;

    /// <summary>The properties' share of the bottom row's width; the expressions take the rest.</summary>
    public double PropertiesShare { get; set; } = 0.2;

    /// <summary>Height of the expression panel, in DIPs.</summary>
    public double ExpressionPanelHeight { get; set; } = 150;

    /// <summary>Width of the list of expression properties, left of the expression, in DIPs.</summary>
    public double ExpressionListWidth { get; set; } = 260;

    /// <summary>Width of the reference (its lists and explanation) beside the expression being edited, in DIPs.</summary>
    public double ReferenceWidth { get; set; } = 575;

    public bool ShowLabelText { get; set; }

    public bool ShowExpressions { get; set; }

    /// <summary>The language label text is shown in.</summary>
    public string LabelLanguage { get; set; } = "en-US";

    /// <summary>The design zoom; 1 = 100 %.</summary>
    public double Zoom { get; set; } = 1;

    /// <summary>The preview panel is shown beside the design.</summary>
    public bool ShowPreview { get; set; }

    /// <summary>The preview's share of the width it splits with the design.</summary>
    public double PreviewShare { get; set; } = 0.5;

    /// <summary>The preview zoom; 1 = 100 % (real size).</summary>
    public double PreviewZoom { get; set; } = 0.75;

    /// <summary>Random rows per dataset in the preview.</summary>
    public int PreviewRows { get; set; } = 3;

    /// <summary>The preview panel's Parameters, Datasets and Notes sections are open.</summary>
    public bool PreviewShowParameters { get; set; }

    public bool PreviewShowData { get; set; }

    public bool PreviewShowNotes { get; set; }

    /// <summary>The Outline and Report data search bars show only the matches (their "Filter" box).</summary>
    public bool OutlineSearchFilter { get; set; } = true;

    public bool DataSearchFilter { get; set; } = true;
}
