using System.ComponentModel;
using System.Diagnostics;
using D365SSRSTool.Contracts;

namespace D365SSRSTool.Core.Preview;

/// <summary>
/// The engine process (<c>D365SSRSTool.Engine.exe serve</c>), started at the first preview and kept for the next
/// ones; started again if it stopped. One per packages folder.
/// </summary>
public sealed class EngineClient : IPreviewEngine
{
    /// <summary>The first start loads the F&amp;O assemblies; the first preview then loads the metadata and labels.</summary>
    public static readonly TimeSpan StartTimeout = TimeSpan.FromMinutes(2);

    private const int LogLines = 200;

    private readonly string _enginePath;
    private readonly string _packagesFolder;
    private readonly object _gate = new();
    private readonly Queue<string> _log = new();
    private Process? _process;
    private EngineConnection? _connection;

    public EngineClient(string enginePath, string packagesFolder)
    {
        _enginePath = enginePath;
        _packagesFolder = packagesFolder;
    }

    /// <summary>The engine's standard error, last lines: its own messages and the F&amp;O libraries'.</summary>
    public string Log
    {
        get
        {
            lock (_log) return string.Join(Environment.NewLine, _log);
        }
    }

    public async Task<PreviewResponse> PreviewAsync(PreviewRequest request, IProgress<string>? progress = null, CancellationToken cancellationToken = default)
    {
        EngineConnection connection = await ReadyAsync(progress, cancellationToken).ConfigureAwait(false);
        EngineResponse response = await connection
            .SendAsync(new EngineRequest { Command = EngineRequest.PreviewCommand, Preview = request }, progress, cancellationToken)
            .ConfigureAwait(false);
        if (response.Kind == EngineResponse.ErrorKind) throw new EngineException(response.Message ?? "The engine could not render the preview.");
        return response.Preview ?? throw new EngineException("The engine answered without a preview.");
    }

    public async Task<ValidateResponse> ValidateAsync(string rdl, CancellationToken cancellationToken = default)
    {
        EngineConnection connection = await ReadyAsync(null, cancellationToken).ConfigureAwait(false);
        EngineResponse response = await connection
            .SendAsync(new EngineRequest { Command = EngineRequest.ValidateCommand, Validate = new ValidateRequest { Rdl = rdl } }, null, cancellationToken)
            .ConfigureAwait(false);
        if (response.Kind == EngineResponse.ErrorKind) throw new EngineException(response.Message ?? "The engine could not check the design.");
        return response.Validation ?? throw new EngineException("The engine answered without a check.");
    }

    public async Task<DeployResponse> DeployAsync(DeployRequest request, IProgress<string>? progress = null, CancellationToken cancellationToken = default)
    {
        EngineConnection connection = await ReadyAsync(progress, cancellationToken).ConfigureAwait(false);
        EngineResponse response = await connection
            .SendAsync(new EngineRequest { Command = EngineRequest.DeployCommand, Deploy = request }, progress, cancellationToken)
            .ConfigureAwait(false);
        if (response.Kind == EngineResponse.ErrorKind) throw new EngineException(response.Message ?? "The engine could not deploy the report.");
        return response.Deployment ?? throw new EngineException("The engine answered without a deployment.");
    }

    public async Task<RestoreResponse> RestoreAsync(RestoreRequest request, IProgress<string>? progress = null, CancellationToken cancellationToken = default)
    {
        EngineConnection connection = await ReadyAsync(progress, cancellationToken).ConfigureAwait(false);
        EngineResponse response = await connection
            .SendAsync(new EngineRequest { Command = EngineRequest.RestoreCommand, Restore = request }, progress, cancellationToken)
            .ConfigureAwait(false);
        if (response.Kind == EngineResponse.ErrorKind) throw new EngineException(response.Message ?? "The engine could not restore the datasets.");
        return response.Restoration ?? throw new EngineException("The engine answered without a restore.");
    }

    public async Task<ParameterResponse> EditParameterAsync(ParameterRequest request, IProgress<string>? progress = null, CancellationToken cancellationToken = default)
    {
        EngineConnection connection = await ReadyAsync(progress, cancellationToken).ConfigureAwait(false);
        EngineResponse response = await connection
            .SendAsync(new EngineRequest { Command = EngineRequest.ParameterCommand, Parameter = request }, progress, cancellationToken)
            .ConfigureAwait(false);
        if (response.Kind == EngineResponse.ErrorKind) throw new EngineException(response.Message ?? "The engine could not change the parameter.");
        return response.ParameterEdit ?? throw new EngineException("The engine answered without a parameter change.");
    }

    public async Task<CreateReportResponse> CreateReportAsync(CreateReportRequest request, IProgress<string>? progress = null, CancellationToken cancellationToken = default)
    {
        EngineConnection connection = await ReadyAsync(progress, cancellationToken).ConfigureAwait(false);
        EngineResponse response = await connection
            .SendAsync(new EngineRequest { Command = EngineRequest.CreateCommand, Create = request }, progress, cancellationToken)
            .ConfigureAwait(false);
        if (response.Kind == EngineResponse.ErrorKind) throw new EngineException(response.Message ?? "The engine could not create the report.");
        return response.Creation ?? throw new EngineException("The engine answered without a report.");
    }

    public async Task<SourcesResponse> FindSourcesAsync(SourcesRequest request, CancellationToken cancellationToken = default)
    {
        EngineConnection connection = await ReadyAsync(null, cancellationToken).ConfigureAwait(false);
        EngineResponse response = await connection
            .SendAsync(new EngineRequest { Command = EngineRequest.SourcesCommand, Sources = request }, null, cancellationToken)
            .ConfigureAwait(false);
        if (response.Kind == EngineResponse.ErrorKind) throw new EngineException(response.Message ?? "The engine could not list what a dataset can read.");
        return response.Sources ?? throw new EngineException("The engine answered without a list.");
    }

    private async Task<EngineConnection> ReadyAsync(IProgress<string>? progress, CancellationToken cancellationToken)
    {
        EngineConnection connection = Connection();
        if (!connection.Ready.IsCompleted) progress?.Report("Starting the engine (it loads the F&O assemblies)...");
        try
        {
            await connection.Ready.WaitAsync(StartTimeout, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            throw new EngineException($"The engine did not start within {StartTimeout.TotalSeconds:N0} s.{Tail()}");
        }
        return connection;
    }

    private EngineConnection Connection()
    {
        lock (_gate)
        {
            if (_connection is { IsClosed: false } && _process is { HasExited: false }) return _connection;
            Stop();

            var info = new ProcessStartInfo(_enginePath)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardInputEncoding = EngineProtocol.Encoding,
                StandardOutputEncoding = EngineProtocol.Encoding,
                WorkingDirectory = Path.GetDirectoryName(_enginePath) ?? string.Empty,
            };
            info.ArgumentList.Add(EngineProtocol.ServeCommand);
            info.ArgumentList.Add("--packages");
            info.ArgumentList.Add(_packagesFolder);

            var process = new Process { StartInfo = info };
            process.ErrorDataReceived += (_, e) =>
            {
                if (e.Data is null) return;
                lock (_log)
                {
                    _log.Enqueue(e.Data);
                    while (_log.Count > LogLines) _log.Dequeue();
                }
            };
            try
            {
                process.Start();
            }
            catch (Win32Exception ex)
            {
                process.Dispose();
                throw new EngineException($"Could not start the engine {_enginePath}: {ex.Message}", ex);
            }
            process.BeginErrorReadLine();

            _process = process;
            _connection = new EngineConnection(process.StandardInput, process.StandardOutput, Tail);
            return _connection;
        }
    }

    /// <summary>The last lines of the engine's standard error, for a failure message.</summary>
    private string Tail()
    {
        lock (_log) return string.Join(Environment.NewLine, _log.Skip(Math.Max(0, _log.Count - 8)));
    }

    private void Stop()
    {
        Process? process = _process;
        _process = null;
        _connection = null;
        if (process is null) return;

        try
        {
            if (!process.HasExited)
            {
                // Asked first, so that it deletes its temporary files; a render in progress is not waited for long.
                process.StandardInput.WriteLine(EngineProtocol.ToLine(new EngineRequest { Command = EngineRequest.QuitCommand }));
                process.StandardInput.Close();
                if (!process.WaitForExit(3000)) process.Kill(entireProcessTree: true);
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or Win32Exception)
        {
            // Already gone.
        }
        finally
        {
            process.Dispose();
        }
    }

    public void Dispose()
    {
        lock (_gate) Stop();
    }
}
