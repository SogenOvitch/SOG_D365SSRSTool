using D365SSRSTool.Contracts;
using D365SSRSTool.Core.Design;

namespace D365SSRSTool.Core.ViewModels;

/// <summary>
/// A report parameter's properties (prompt, visibility, blank and null, multiple values, default) changed from the
/// report data, as Visual Studio's Properties window changes them, or a parameter added or removed: written into the AxReport file by the engine, through
/// the metadata API (only the report's parameters may differ), then the report is read again.
/// </summary>
public sealed partial class DesignViewModel
{
    /// <summary>The engine's parameter change; null: parameters are not changed.</summary>
    public Func<ParameterRequest, IProgress<string>?, CancellationToken, Task<ParameterResponse>>? EditReportParameter { get; set; }

    /// <summary>The properties of the report parameter named, as the AxReport file holds them; null when it has none such.</summary>
    public ReportParameterViewModel? ParameterProperties(string name) =>
        _file?.Parameters.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) is { } read
            ? new ReportParameterViewModel(read, SaveBlocker)
            : null;

    /// <summary>
    /// Writes <paramref name="change"/> (<see cref="ReportParameterViewModel.ToRequest"/>) into the AxReport file, edits
    /// not saved saved first; then reads the report again, the parameter selected. Refused when the report cannot be
    /// saved where it is. True when the engine did it (or found nothing to change); the outcome is in <see cref="Status"/>.
    /// </summary>
    public async Task<bool> SaveParameterAsync(ParameterRequest change, CancellationToken cancellationToken = default)
    {
        if (Report is not { } report || EditReportParameter is not { } edit || IsChangingReport) return false;
        (string doing, string done, string failed) = change.Action switch
        {
            ParameterRequest.Add => ("Adding", "Added", "Not added"),
            ParameterRequest.Remove => ("Removing", "Removed", "Not removed"),
            _ => ("Changing", "Changed", "Not changed"),
        };
        if (SaveBlocker is { } blocker)
        {
            Status = $"{failed}: {blocker}";
            return false;
        }
        if (HasUnsavedChanges && !await SaveAsync(cancellationToken))
        {
            string reason = Status.StartsWith(NotSaved, StringComparison.Ordinal) ? Status[NotSaved.Length..] : Status;
            Status = $"{failed}: the edits could not be saved: {reason}";
            return false;
        }

        change.Report = report.Name;
        change.ReportFile = report.FilePath;
        change.Save = true;
        ParameterResponse? response = await RunEngineAsync($"{doing} the parameter {change.Parameter} of {report.Name}", failed,
                                                           progress => edit(change, progress, cancellationToken));
        if (response is null) return false;
        if (!response.Succeeded)
        {
            Status = $"{failed}: {FirstError(response.Messages)}";
            return false;
        }
        if (!response.Saved)
        {
            Status = $"{change.Parameter} already has these values: nothing was written.";
            return true;
        }

        await ReloadAsync(report);
        if (_parameterNodes.TryGetValue(change.Parameter, out DataNode? node))
        {
            if (node.Parent is { } folder) folder.IsExpanded = true;
            node.IsSelected = true;
            SelectedData = node;
        }
        string details = string.Join("; ", response.Changes.Select(c => c.Details).Where(d => !string.IsNullOrEmpty(d)));
        Status = $"{done} the parameter {change.Parameter} of {report.Name} ({details}), written into {Path.GetFileName(report.FilePath)}.";
        return true;
    }
}
