using System.Text.RegularExpressions;
using System.Xml;
using D365KnowledgeBase.Reports;
using D365SSRSTool.Core.Preview;
using WpfKit.Status;

namespace D365SSRSTool.Core.ViewModels;

/// <summary>
/// The design shown copied under another name in the same report, to start a variant: written into the AxReport file at
/// once (as Restore), then shown. Edits not saved go into the copy, and the original stays as it was saved.
/// </summary>
public sealed partial class DesignViewModel
{
    private static readonly Regex DesignNamePattern = new("^[A-Za-z][A-Za-z0-9_]*$", RegexOptions.CultureInvariant);

    /// <summary>A design is shown, in a report that can be saved, and nothing is changing it.</summary>
    public bool CanDuplicateDesign => CanChangeReport && Document is not null && SaveBlocker is null;

    /// <summary>A free name for a copy of the design shown: <c>ReportCopy</c>, <c>ReportCopy2</c>...</summary>
    public string SuggestDesignName()
    {
        string name = (SelectedDesign?.Name ?? "Report") + "Copy";
        int n = 1;
        while (HasDesign(n == 1 ? name : name + n)) n++;
        return n == 1 ? name : name + n;
    }

    /// <summary>Why a new design cannot have this name; null when it can.</summary>
    public string? WhyNotDesignName(string name)
    {
        name = name.Trim();
        if (name.Length == 0) return "Give the copy a name.";
        if (!DesignNamePattern.IsMatch(name)) return $"\"{name}\" is not a design name: a letter first, then letters, digits or _.";
        return HasDesign(name) ? $"{Report?.Name} has a design {name} already." : null;
    }

    /// <summary>
    /// Writes a copy of the design shown (its edits not saved included) into the report as <paramref name="name"/>, right
    /// after the original, and shows it. Checked as a save is: the model, the file unchanged on disk, the RDL schema when
    /// there are edits, the file read back. Returns why it was refused, also in <see cref="Status"/>, or null.
    /// </summary>
    public async Task<string?> DuplicateDesignAsync(string name, CancellationToken cancellationToken = default)
    {
        SaveErrors.Clear();
        name = name.Trim();
        string? Refused(string reason)
        {
            Status = $"Not duplicated: {reason}";
            return reason;
        }

        if (Document is not { } document || Report is not { } report || SelectedDesign is not { } design || !CanChangeReport)
            return Refused("no design is shown, or the report is being written.");
        if (SaveBlocker is { } blocker) return Refused(blocker);
        if (WhyNotDesignName(name) is { } badName) return Refused(badName);

        bool edited = HasUnsavedChanges;
        string path = report.FilePath, rdl = edited ? document.ToText() : _openedText ?? document.ToText();
        using ActivityTracker.Activity activity = Activities.Begin($"Duplicating {report.Name} / {design.Name}...");
        IsChangingReport = true;
        try
        {
            if (FileStamp.Of(path) != _fileStamp)
                return Refused($"{path} changed on disk since it was read (saved in Visual Studio?). Reopen the report first.");
            if (edited && await SchemaBrokenAsync(rdl, cancellationToken) is { } broken) return Refused(broken);

            (_, string? problem) = await WriteCheckedAsync(path, name, rdl, () => AxReportDesignText.WriteDuplicate(path, design.Name, name, rdl), cancellationToken);
            if (problem is not null) return Refused(problem);
        }
        catch (Exception ex) when (ex is EngineException or IOException or UnauthorizedAccessException or XmlException or InvalidOperationException)
        {
            return Refused(ex.Message);
        }
        finally
        {
            IsChangingReport = false;
        }

        await OpenAsync(report);                               // the edits are in the copy: the original is read as saved
        SelectedDesign = Designs.FirstOrDefault(d => string.Equals(d.Name, name, StringComparison.OrdinalIgnoreCase)) ?? SelectedDesign;
        Status = $"Duplicated {design.Name} as {name} in {report.Name}" +
                 (edited ? $", with the edits not saved ({design.Name} is as it was saved)" : string.Empty) +
                 $". X++ prints it as ssrsReportStr({report.Name}, {name}).";
        return null;
    }

    private bool HasDesign(string name) =>
        _file?.Designs.Any(d => string.Equals(d.Name, name, StringComparison.OrdinalIgnoreCase)) == true;
}
