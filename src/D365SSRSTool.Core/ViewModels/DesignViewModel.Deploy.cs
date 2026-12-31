using CommunityToolkit.Mvvm.ComponentModel;
using D365SSRSTool.Contracts;
using D365SSRSTool.Core.Catalog;
using D365SSRSTool.Core.Preview;
using WpfKit.Status;

namespace D365SSRSTool.Core.ViewModels;

/// <summary>
/// Deploying the report shown to the local report server, as Visual Studio's build does: every design generated from
/// the report as saved, then sent to the server (the engine's deploy). Edits not saved are saved first.
/// </summary>
public sealed partial class DesignViewModel
{
    private const string NotSaved = "Not saved: ";

    /// <summary>Deploys a report as saved (the engine's); null: Deploy does nothing.</summary>
    public Func<DeployRequest, IProgress<string>?, CancellationToken, Task<DeployResponse>>? DeployReport { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanDeploy))]
    public partial bool IsDeploying { get; private set; }

    /// <summary>The machine can have a report server: false on a unified developer environment, where Deploy is hidden.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanDeploy))]
    public partial bool HasReportServer { get; set; } = true;

    /// <summary>A report is shown, there is a server to send it to, and no save or deployment is running.</summary>
    public bool CanDeploy => HasReportServer && Report is not null && !IsDeploying && !IsSaving;

    partial void OnReportChanged(ReportEntry? value)
    {
        OnPropertyChanged(nameof(CanDeploy));
        OnPropertyChanged(nameof(CanChangeReport));
    }

    partial void OnIsSavingChanged(bool value)
    {
        OnPropertyChanged(nameof(CanDeploy));
        OnPropertyChanged(nameof(CanChangeReport));
        OnPropertyChanged(nameof(CanDuplicateDesign));
    }

    /// <summary>What Deploy asks before it replaces the report's designs on the server; null when no report is shown.</summary>
    public string? DeployQuestion()
    {
        if (Report is not { } report) return null;
        List<string> designs = _file?.Designs.Select(d => d.Name).ToList() ?? [];
        string which = designs.Count switch
        {
            0 => "Each design",
            1 => $"Its design {designs[0]}",
            _ => $"Each of its {designs.Count} designs ({string.Join(", ", designs)})",
        };
        string question = $"Deploy {report.Name} to the local report server?\n\n" +
                          $"{which} replaces the one deployed as /Dynamics/{report.Name}.<design>: from then on, D365 on this " +
                          "machine prints this version.";
        if (HasUnsavedChanges)
        {
            question += SaveBlocker is null
                ? $"\n\nThe edits of {SelectedDesign?.Name} are saved into the AxReport file first (Deploy sends the report as saved)."
                : "\n\nThe edits are not deployed: this report cannot be saved where it is, so the version saved is deployed.";
        }
        return question;
    }

    /// <summary>
    /// Saves the edits of the design shown when they can be saved (refused when the save is), then deploys the report
    /// as saved. The outcome is in <see cref="Status"/>; returns the engine's answer, null when nothing was deployed
    /// (no report, the save refused, the engine failing).
    /// </summary>
    public async Task<DeployResponse?> DeployAsync(CancellationToken cancellationToken = default)
    {
        if (Report is not { } report || DeployReport is not { } deploy || IsDeploying) return null;

        if (HasUnsavedChanges && SaveBlocker is null && !await SaveAsync(cancellationToken))
        {
            string reason = Status.StartsWith(NotSaved, StringComparison.Ordinal) ? Status[NotSaved.Length..] : Status;
            Status = $"Not deployed: the edits could not be saved: {reason}";
            return null;
        }

        using ActivityTracker.Activity activity = Activities.Begin($"Deploying {report.Name}...");
        IsDeploying = true;
        bool answered = false;
        // The engine's steps, posted to the UI: one that arrives after the answer must not replace its status.
        var progress = new Progress<string>(step =>
        {
            if (answered) return;
            Status = $"Deploying {report.Name}: {step}";
            activity.Text = Status;
        });
        try
        {
            DeployResponse response = await deploy(new DeployRequest { Report = report.Name, ReportFile = report.FilePath }, progress, cancellationToken);
            answered = true;
            Status = response.Succeeded
                ? $"Deployed {report.Name} ({string.Join(", ", response.Designs)}) to {response.Server} in {response.Milliseconds / 1000.0:0.#} s."
                : $"Not deployed: {Reason(response)}";
            return response;
        }
        catch (EngineException ex)
        {
            Status = $"Not deployed: {ex.Message}";
            return null;
        }
        finally
        {
            answered = true;
            IsDeploying = false;
        }
    }

    /// <summary>The first message of a failed deployment (errors come first), without its severity.</summary>
    private static string Reason(DeployResponse response)
    {
        string? first = response.Messages.FirstOrDefault();
        if (string.IsNullOrEmpty(first)) return "the deployment failed without a message.";
        const string error = "Error: ";
        return first.StartsWith(error, StringComparison.OrdinalIgnoreCase) ? first[error.Length..] : first;
    }
}
