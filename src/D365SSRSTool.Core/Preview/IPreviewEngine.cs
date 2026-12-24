using D365SSRSTool.Contracts;

namespace D365SSRSTool.Core.Preview;

/// <summary>
/// What renders a preview, checks a design before it is saved and deploys a report: the engine process
/// (<see cref="EngineClient"/>), or a fake in tests.
/// </summary>
public interface IPreviewEngine : IDisposable
{
    /// <param name="request">The design and its data.</param>
    /// <param name="progress">Told each step of a long render: starting the engine, the metadata, the labels, rendering.</param>
    /// <param name="cancellationToken">Stops waiting.</param>
    /// <exception cref="EngineException">The engine could not start, stopped, or could not render this design.</exception>
    Task<PreviewResponse> PreviewAsync(PreviewRequest request, IProgress<string>? progress = null, CancellationToken cancellationToken = default);

    /// <summary>The schema errors of a design's RDL (the report definition schema of its version).</summary>
    /// <exception cref="EngineException">The engine could not start, stopped, or could not read the RDL.</exception>
    Task<ValidateResponse> ValidateAsync(string rdl, CancellationToken cancellationToken = default);

    /// <summary>
    /// Generates the report as saved (the build's report step) and deploys it to the local report server, each design
    /// replacing <c>/Dynamics/&lt;Report&gt;.&lt;Design&gt;</c>. A deployment that fails answers with its messages.
    /// </summary>
    /// <param name="progress">Told each step: starting the engine, generating, deploying.</param>
    /// <exception cref="EngineException">The engine could not start, stopped, or could not take the request.</exception>
    Task<DeployResponse> DeployAsync(DeployRequest request, IProgress<string>? progress = null, CancellationToken cancellationToken = default);

    /// <summary>The designer's dataset Restore: the changes first, then (with <c>Save</c>) written into the AxReport file.</summary>
    Task<RestoreResponse> RestoreAsync(RestoreRequest request, IProgress<string>? progress = null, CancellationToken cancellationToken = default);

    /// <summary>A report parameter's properties changed, written into the AxReport file with <c>Save</c>.</summary>
    Task<ParameterResponse> EditParameterAsync(ParameterRequest request, IProgress<string>? progress = null, CancellationToken cancellationToken = default);

    /// <summary>A new report made in a model, its file written.</summary>
    Task<CreateReportResponse> CreateReportAsync(CreateReportRequest request, IProgress<string>? progress = null, CancellationToken cancellationToken = default);

    /// <summary>What a new dataset can read, by part of its name.</summary>
    Task<SourcesResponse> FindSourcesAsync(SourcesRequest request, CancellationToken cancellationToken = default);
}
