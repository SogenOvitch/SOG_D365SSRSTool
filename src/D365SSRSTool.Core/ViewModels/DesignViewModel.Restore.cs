using CommunityToolkit.Mvvm.ComponentModel;
using D365SSRSTool.Contracts;
using D365SSRSTool.Core.Catalog;
using D365SSRSTool.Core.Preview;
using WpfKit.Status;

namespace D365SSRSTool.Core.ViewModels;

/// <summary>
/// The designer's dataset Restore on the report shown: fields, dataset parameters and the report parameters bound to
/// them, as the data provider class, query or enum has them now. The changes are computed and shown first; written into
/// the AxReport file only when confirmed, then the report is read again. Edits not saved are saved first (the restore
/// reads the file).
/// </summary>
public sealed partial class DesignViewModel
{
    /// <summary>The engine's restore; null: Restore does nothing.</summary>
    public Func<RestoreRequest, IProgress<string>?, CancellationToken, Task<RestoreResponse>>? RestoreDataSets { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanChangeReport))]
    [NotifyPropertyChangedFor(nameof(CanDuplicateDesign))]
    public partial bool IsChangingReport { get; private set; }

    /// <summary>A report is shown, and no save, deployment or restore is running.</summary>
    public bool CanChangeReport => Report is not null && !IsChangingReport && !IsSaving && !IsDeploying;

    partial void OnIsDeployingChanged(bool value)
    {
        OnPropertyChanged(nameof(CanChangeReport));
        OnPropertyChanged(nameof(CanDuplicateDesign));
    }

    /// <summary>The dataset of the report data row selected (the dataset, or one of its fields); null otherwise.</summary>
    public string? SelectedDataSetName => SelectedData?.DataSet;

    /// <summary>
    /// Computes the Restore of one dataset (null: every dataset), writing nothing; the engine keeps it for
    /// <see cref="SaveRestoreAsync"/>. Returns its answer (also when it failed: see <see cref="Status"/>), null when
    /// nothing ran (no report, the save of the edits refused, the engine failing).
    /// </summary>
    public Task<RestoreResponse?> ComputeRestoreAsync(string? dataSet, CancellationToken cancellationToken = default) =>
        ComputeAsync(new RestoreRequest { DataSets = dataSet is null ? null : [dataSet] }, cancellationToken);

    // A restore, or a dataset added or removed (DesignViewModel.DataSets.cs): the first of the engine's two steps.
    private async Task<RestoreResponse?> ComputeAsync(RestoreRequest request, CancellationToken cancellationToken)
    {
        if (Report is not { } report || RestoreDataSets is not { } restore || IsChangingReport) return null;
        RestoreWords words = WordsOf(request);

        if (HasUnsavedChanges && SaveBlocker is null && !await SaveAsync(cancellationToken))
        {
            string reason = Status.StartsWith(NotSaved, StringComparison.Ordinal) ? Status[NotSaved.Length..] : Status;
            Status = $"{words.Failed}: the edits could not be saved: {reason}";
            return null;
        }

        request.Report = report.Name;
        request.ReportFile = report.FilePath;
        RestoreResponse? response = await RunEngineAsync($"{words.Doing} {(request.DataSets is [var one] ? one : "the datasets")} of {report.Name}", words.Failed,
                                                         progress => restore(request, progress, cancellationToken));
        if (response is null) return null;
        _computed = (response, request);
        Status = !response.Succeeded ? $"{words.Failed}: {FirstError(response.Messages)}"
               : response.Changes.Count == 0 ? $"{words.Noun} changes nothing in {Describe(response.DataSets)} of {report.Name}."
               : $"{words.Noun} of {Describe(response.DataSets)} of {report.Name}: {Summary(response.Changes)}, not written yet.";
        return response;
    }

    // The answer shown, and what it was asked with: written by the same request.
    private (RestoreResponse Response, RestoreRequest Request)? _computed;

    private sealed record RestoreWords(string Noun, string Doing, string Done, string Failed);

    private static RestoreWords WordsOf(RestoreRequest? request) =>
        request?.Add is not null ? new("Addition", "Adding", "Added", "Not added")
        : request?.Remove is not null ? new("Removal", "Removing", "Removed", "Not removed")
        : new("Restore", "Restoring", "Restored", "Not restored");

    /// <summary>
    /// Writes the Restore computed last (<paramref name="computed"/>) into the AxReport file, then reads the report again,
    /// keeping the design shown. Refused when the report cannot be saved where it is. True when the file was written.
    /// </summary>
    public async Task<bool> SaveRestoreAsync(RestoreResponse computed, CancellationToken cancellationToken = default)
    {
        if (Report is not { } report || RestoreDataSets is not { } restore || IsChangingReport) return false;
        RestoreRequest? asked = _computed is { } last && last.Response == computed ? last.Request : null;
        RestoreWords words = WordsOf(asked);
        if (SaveBlocker is { } blocker)
        {
            Status = $"{words.Failed}: {blocker}";
            return false;
        }

        var request = new RestoreRequest { Report = report.Name, ReportFile = report.FilePath, DataSets = computed.DataSets, Add = asked?.Add, Remove = asked?.Remove, Save = true };
        RestoreResponse? response = await RunEngineAsync($"Writing {Describe(computed.DataSets)} of {report.Name}", words.Failed,
                                                         progress => restore(request, progress, cancellationToken));
        if (response is null) return false;
        if (!response.Succeeded)
        {
            Status = $"{words.Failed}: {FirstError(response.Messages)}";
            return false;
        }
        if (!response.Saved)
        {
            Status = $"{words.Noun} changes nothing in {Describe(response.DataSets)} of {report.Name}: nothing was written.";
            return false;
        }

        await ReloadAsync(report);
        Status = $"{words.Done} {Describe(response.DataSets)} of {report.Name}: {Summary(response.Changes)}, written into {Path.GetFileName(report.FilePath)}.";
        return true;
    }

    /// <summary>The report read again after the engine wrote it (the report data as written), the design shown kept.</summary>
    private async Task ReloadAsync(ReportEntry report)
    {
        string? design = SelectedDesign?.Name;
        await OpenAsync(report);
        if (Designs.FirstOrDefault(d => string.Equals(d.Name, design, StringComparison.OrdinalIgnoreCase)) is { } same) SelectedDesign = same;
    }

    /// <summary>
    /// One request to the engine that changes the report file (a restore, a parameter change), its steps in the status
    /// bar; null when the engine failed (<paramref name="failed"/>: the start of the status then).
    /// </summary>
    private async Task<T?> RunEngineAsync<T>(string what, string failed, Func<IProgress<string>, Task<T>> call) where T : class
    {
        using ActivityTracker.Activity activity = Activities.Begin(what + "...");
        IsChangingReport = true;
        bool answered = false;
        // The engine's steps, posted to the UI: one that arrives after the answer must not replace its status.
        var progress = new Progress<string>(step =>
        {
            if (answered) return;
            Status = $"{what}: {step}";
            activity.Text = Status;
        });
        try
        {
            T response = await call(progress);
            answered = true;
            return response;
        }
        catch (EngineException ex)
        {
            Status = $"{failed}: {ex.Message}";
            return null;
        }
        finally
        {
            answered = true;
            IsChangingReport = false;
        }
    }

    /// <summary>"3 fields added, 1 report parameter added": the changes counted by kind.</summary>
    public static string Summary(IEnumerable<RestoreChange> changes) =>
        string.Join(", ", changes.GroupBy(c => (c.Area, c.Change))
                                 .OrderBy(g => Order(g.Key.Area)).ThenBy(g => g.Key.Change, StringComparer.Ordinal)
                                 .Select(g => $"{g.Count()} {g.Key.Area.ToLowerInvariant()}{(g.Count() == 1 ? "" : "s")} {g.Key.Change.ToLowerInvariant()}"));

    private static int Order(string area) => area switch
    {
        RestoreChange.DataSetArea => 0,
        RestoreChange.FieldArea => 1,
        RestoreChange.DataSetParameterArea => 2,
        _ => 3,
    };

    /// <summary>What the engine warns of in a request that succeeded, without the severity; empty: nothing.</summary>
    public static string Warnings(IEnumerable<string> messages)
    {
        const string warning = "Warning: ";
        return string.Join(" ", messages.Where(m => m.StartsWith(warning, StringComparison.OrdinalIgnoreCase)).Select(m => m[warning.Length..]));
    }

    private static string Describe(IReadOnlyList<string> dataSets) =>
        dataSets.Count == 1 ? $"the dataset {dataSets[0]}" : $"{dataSets.Count} datasets";

    /// <summary>The first message of a failed request (errors come first), without its severity.</summary>
    private static string FirstError(IEnumerable<string> messages)
    {
        string? first = messages.FirstOrDefault();
        if (string.IsNullOrEmpty(first)) return "the engine gave no reason.";
        const string error = "Error: ";
        return first.StartsWith(error, StringComparison.OrdinalIgnoreCase) ? first[error.Length..] : first;
    }
}
