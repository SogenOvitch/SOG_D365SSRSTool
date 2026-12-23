using CommunityToolkit.Mvvm.ComponentModel;

namespace D365SSRSTool.Core.Preview;

/// <summary>A report parameter in the preview panel: the value it was rendered with, editable for the next render.</summary>
public sealed partial class PreviewParameterRow : ObservableObject
{
    public PreviewParameterRow(string name, string dataType, string? prompt, bool isHidden, string? value)
    {
        Name = name;
        DataType = dataType;
        Prompt = prompt;
        IsHidden = isHidden;
        Value = value ?? string.Empty;
    }

    public string Name { get; }

    /// <summary>The RDL type: <c>String</c>, <c>Boolean</c>, <c>DateTime</c>, <c>Integer</c>, <c>Float</c>.</summary>
    public string DataType { get; }

    public string? Prompt { get; }

    /// <summary>The prompt when there is one, else the name.</summary>
    public string Title => string.IsNullOrEmpty(Prompt) ? Name : Prompt;

    public bool IsHidden { get; }

    [ObservableProperty]
    public partial string Value { get; set; }

    /// <summary>Set by hand (edited here, or by the profile): sent with every render.</summary>
    [ObservableProperty]
    public partial bool IsPinned { get; set; }
}
