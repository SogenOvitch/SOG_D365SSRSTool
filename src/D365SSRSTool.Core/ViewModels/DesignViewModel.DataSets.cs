using System.Text.RegularExpressions;
using System.Xml;
using D365KnowledgeBase.Reports;
using D365SSRSTool.Contracts;
using D365SSRSTool.Core.Design;

namespace D365SSRSTool.Core.ViewModels;

/// <summary>
/// Datasets and report parameters added to the report shown, or taken away: computed and written by the engine as a
/// Restore or a parameter change is. One the report still uses is not taken away.
/// </summary>
public sealed partial class DesignViewModel
{
    /// <summary>Lists what a dataset can read, by the engine; null: nothing is proposed.</summary>
    public Func<SourcesRequest, CancellationToken, Task<SourcesResponse>>? FindDataSetSources { get; set; }

    /// <summary>The dialog's model for a dataset to add to the report shown.</summary>
    public NewDataSetViewModel CreateNewDataSet() =>
        new(FindDataSetSources, name => _file?.DataSets.Any(d => Same(d.Name, name)) == true);

    /// <summary>The dataset added and restored, nothing written: <see cref="SaveRestoreAsync"/> writes it. As <see cref="ComputeRestoreAsync"/>.</summary>
    public Task<RestoreResponse?> ComputeAddDataSetAsync(NewDataSet dataSet, CancellationToken cancellationToken = default) =>
        ComputeAsync(new RestoreRequest { Add = dataSet, DataSets = [dataSet.Name] }, cancellationToken);

    /// <summary>The dataset taken away, nothing written: <see cref="SaveRestoreAsync"/> writes it. Null when it is used (see <see cref="Status"/>).</summary>
    public async Task<RestoreResponse?> ComputeRemoveDataSetAsync(string dataSet, CancellationToken cancellationToken = default)
    {
        if (WhyDataSetStays(dataSet) is not { } reason) return await ComputeAsync(new RestoreRequest { Remove = dataSet, DataSets = [dataSet] }, cancellationToken);
        Status = $"Not removed: {reason}";
        return null;
    }

    /// <summary>What still uses the dataset, in any design of the report or a parameter's default; null: nothing.</summary>
    public string? WhyDataSetStays(string dataSet)
    {
        if (_file is not { } file) return "no report is shown.";
        if (DesignUsing(xml => DataUses.UsesDataSet(xml, dataSet, file.DataSets.Count == 1)) is { } design) return $"the design {design} uses the dataset {dataSet}.";
        return file.Parameters.FirstOrDefault(p => p.DefaultDataSet is { } from && Same(from, dataSet)) is { } parameter
            ? $"the default of the parameter {parameter.Name} is read from the dataset {dataSet}." : null;
    }

    /// <summary>The dialog's model for a parameter to add to the report shown.</summary>
    public ReportParameterViewModel CreateNewParameter() => ReportParameterViewModel.New(SaveBlocker);

    /// <summary>Why a new parameter cannot have this name; null when it can.</summary>
    public string? WhyNotParameterName(string name)
    {
        name = name.Trim();
        if (!Regex.IsMatch(name, "^[A-Za-z_][A-Za-z0-9_]*$")) return "Give the parameter a name: a letter first, then letters, digits or _.";
        return _file?.Parameters.Any(p => Same(p.Name, name)) == true ? $"The report has a parameter {name} already." : null;
    }

    /// <summary>What still uses the parameter: an expression of any design, another parameter's default, a dataset (known to the engine); null: nothing seen here.</summary>
    public string? WhyParameterStays(string parameter)
    {
        if (_file is not { } file) return "no report is shown.";
        if (DesignUsing(xml => DataUses.UsesParameter(xml, parameter)) is { } design) return $"the design {design} uses the parameter {parameter}.";
        return file.Parameters.FirstOrDefault(p => !Same(p.Name, parameter) && DataUses.NamesParameter(p.DefaultValue, parameter)) is { } other
            ? $"the default of the parameter {other.Name} reads the parameter {parameter}." : null;
    }

    /// <summary>Takes a report parameter away, in the file at once; refused while something uses it. As <see cref="SaveParameterAsync"/>.</summary>
    public async Task<bool> RemoveParameterAsync(string parameter, CancellationToken cancellationToken = default)
    {
        if (WhyParameterStays(parameter) is not { } reason)
            return await SaveParameterAsync(new ParameterRequest { Parameter = parameter, Action = ParameterRequest.Remove }, cancellationToken);
        Status = $"Not removed: {reason}";
        return false;
    }

    // The first design for which that is true: the one shown as edited, the others as saved. One that cannot be read counts.
    private string? DesignUsing(Func<XmlDocument, bool> uses)
    {
        foreach (AxReportDesignEntry design in _file?.Designs ?? [])
        {
            if (Document is { } shown && design.Name == SelectedDesign?.Name)
            {
                if (uses(shown.Xml)) return design.Name;
                continue;
            }
            if (string.IsNullOrWhiteSpace(design.Text)) continue;
            try
            {
                var xml = new XmlDocument();
                xml.LoadXml(design.Text);
                if (uses(xml)) return design.Name;
            }
            catch (XmlException)
            {
                return design.Name;
            }
        }
        return null;
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
