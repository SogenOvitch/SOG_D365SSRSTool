using CommunityToolkit.Mvvm.ComponentModel;

namespace D365SSRSTool.Core.ViewModels;

/// <summary>The dialog of Duplicate: the name of the copy, checked as it is typed (<see cref="DesignViewModel.DuplicateDesignAsync"/>).</summary>
public sealed partial class DuplicateDesignViewModel : ObservableObject
{
    private readonly DesignViewModel _design;

    public DuplicateDesignViewModel(DesignViewModel design)
    {
        _design = design;
        string shown = design.SelectedDesign?.Name ?? string.Empty, report = design.Report?.Name ?? string.Empty;
        What = $"A copy of the design {shown} of {report}, written into the report now." +
               (design.HasUnsavedChanges ? $" The edits not saved go into the copy: {shown} stays as it was saved." : string.Empty);
        Name = design.SuggestDesignName();
    }

    /// <summary>What is copied, and where the edits not saved go.</summary>
    public string What { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanDuplicate))]
    [NotifyPropertyChangedFor(nameof(Note))]
    [NotifyPropertyChangedFor(nameof(Problem))]
    public partial string Name { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanDuplicate))]
    public partial bool IsWriting { get; private set; }

    // Why the last try was refused; typing another name clears it.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Problem))]
    private partial string? Refusal { get; set; }

    partial void OnNameChanged(string value) => Refusal = null;

    /// <summary>Why it cannot be written: the name typed, or what stopped the last try; null when nothing does.</summary>
    public string? Problem => _design.WhyNotDesignName(Name) ?? Refusal;

    public bool CanDuplicate => !IsWriting && _design.WhyNotDesignName(Name) is null;

    /// <summary>How X++ prints the copy: the report's code picks its design by name.</summary>
    public string Note => _design.WhyNotDesignName(Name) is null
        ? $"In X++: ssrsReportStr({_design.Report?.Name}, {Name.Trim()}). Deploy sends it with the report's other designs."
        : string.Empty;

    /// <summary>Writes the copy. False when it was refused: <see cref="Problem"/> says why.</summary>
    public async Task<bool> DuplicateAsync()
    {
        if (!CanDuplicate) return false;
        IsWriting = true;
        try
        {
            Refusal = await _design.DuplicateDesignAsync(Name);
            return Refusal is null;
        }
        finally
        {
            IsWriting = false;
        }
    }
}
