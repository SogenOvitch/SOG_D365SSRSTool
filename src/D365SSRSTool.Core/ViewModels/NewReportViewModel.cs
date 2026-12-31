using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using D365KnowledgeBase.Devbox;
using D365SSRSTool.Contracts;
using D365SSRSTool.Core.Catalog;
using D365SSRSTool.Core.Design;
using D365SSRSTool.Core.Preview;

namespace D365SSRSTool.Core.ViewModels;

/// <summary>
/// A report to create: the model it goes into (one that can be changed), its name, the page of its first design and,
/// when asked, its first dataset. The engine makes it (<see cref="CreateAsync"/>).
/// </summary>
public sealed partial class NewReportViewModel : ObservableObject
{
    private static readonly Regex NamePattern = new("^[A-Za-z][A-Za-z0-9_]*$", RegexOptions.CultureInvariant);

    private readonly Func<CreateReportRequest, IProgress<string>?, CancellationToken, Task<CreateReportResponse>> _create;
    private readonly IReadOnlyList<ReportEntry> _reports;

    /// <param name="models">The models it can go into (<see cref="ModelsOf"/>).</param>
    /// <param name="reports">The reports there are: a name is taken whatever the model.</param>
    /// <param name="dataSet">The dataset the dialog asks for.</param>
    /// <param name="create">The engine's creation.</param>
    /// <param name="model">The model proposed, when it is one of them.</param>
    public NewReportViewModel(IReadOnlyList<ModelDescriptor> models, IReadOnlyList<ReportEntry> reports, NewDataSetViewModel dataSet,
                              Func<CreateReportRequest, IProgress<string>?, CancellationToken, Task<CreateReportResponse>> create, string? model = null)
    {
        Models = models;
        _reports = reports;
        DataSet = dataSet;
        _create = create;
        Model = models.FirstOrDefault(m => string.Equals(m.Name, model, StringComparison.OrdinalIgnoreCase)) ?? models.FirstOrDefault();
        if (models.Count == 0) Outcome = "This packages folder has no model you can change (Customization: Allow).";
    }

    public IReadOnlyList<ModelDescriptor> Models { get; }

    [ObservableProperty]
    public partial ModelDescriptor? Model { get; set; }

    [ObservableProperty]
    public partial string Name { get; set; } = string.Empty;

    /// <summary>The name of its first design, as <c>ssrsReportStr(Report, Design)</c> takes it.</summary>
    [ObservableProperty]
    public partial string DesignName { get; set; } = "Report";

    [ObservableProperty]
    public partial NewDesignPage Page { get; set; } = NewDesignPage.All[0];

    /// <summary>It starts with a dataset (<see cref="DataSet"/>).</summary>
    [ObservableProperty]
    public partial bool HasDataSet { get; set; } = true;

    public NewDataSetViewModel DataSet { get; }

    /// <summary>Why it was not created, or the step it is at.</summary>
    [ObservableProperty]
    public partial string Outcome { get; private set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    public partial bool IsCreating { get; private set; }

    public bool IsIdle => !IsCreating;

    /// <summary>The report created; null until then.</summary>
    public ReportEntry? Created { get; private set; }

    /// <summary>What the engine warned of while creating <see cref="Created"/>; empty: nothing.</summary>
    public string Notice { get; private set; } = string.Empty;

    /// <summary>The models of a packages folder that can be changed, by name.</summary>
    public static IReadOnlyList<ModelDescriptor> ModelsOf(string packagesFolder) =>
        [.. ModelDescriptorReader.ReadCustomizable(packagesFolder).OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase)];

    /// <summary>Why it cannot be created; null when it can.</summary>
    public string? Problem()
    {
        string name = Name.Trim();
        if (Model is null) return "Choose the model it goes into.";
        if (!NamePattern.IsMatch(name)) return "Give the report a name: a letter first, then letters, digits or _.";
        if (_reports.FirstOrDefault(r => string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase)) is { } taken) return $"There is a report {taken.Name} already, in {taken.Model}.";
        if (!NamePattern.IsMatch(DesignName.Trim())) return "Give the design a name: a letter first, then letters, digits or _.";
        return HasDataSet ? DataSet.Problem() : null;
    }

    /// <summary>Creates the report; true when its file was written (<see cref="Created"/>), otherwise <see cref="Outcome"/> says why not.</summary>
    public async Task<bool> CreateAsync(CancellationToken cancellationToken = default)
    {
        if (IsCreating) return false;
        if (Problem() is { } problem)
        {
            Outcome = problem;
            return false;
        }
        ModelDescriptor model = Model!;
        var request = new CreateReportRequest
        {
            Report = Name.Trim(), ModelFolder = model.ModelFolder, Design = DesignName.Trim(), DesignText = NewDesignText.For(Page),
            DataSet = HasDataSet ? DataSet.ToDataSet() : null,
        };
        IsCreating = true;
        bool answered = false;
        try
        {
            CreateReportResponse response = await _create(request, new Progress<string>(step => { if (!answered) Outcome = step; }), cancellationToken);
            answered = true;
            Outcome = response.Succeeded ? string.Empty : response.Messages.FirstOrDefault() ?? "The engine gave no reason.";
            Notice = DesignViewModel.Warnings(response.Messages);
            if (response.Succeeded) Created = new ReportEntry(request.Report, model.Name, Path.GetFileName(model.PackageFolder), response.File);
            return response.Succeeded;
        }
        catch (EngineException ex)
        {
            answered = true;
            Outcome = ex.Message;
            return false;
        }
        finally
        {
            IsCreating = false;
        }
    }
}
