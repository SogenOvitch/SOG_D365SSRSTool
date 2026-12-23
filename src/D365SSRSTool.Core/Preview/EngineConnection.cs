using System.Collections.Concurrent;
using System.Runtime.Serialization;
using D365SSRSTool.Contracts;

namespace D365SSRSTool.Core.Preview;

/// <summary>
/// The engine's protocol (<see cref="EngineProtocol"/>) over its standard input and output: waits for its ready
/// message, sends requests and matches each answer to its request by id. Any reader and writer will do, so tests
/// run it over pipes.
/// </summary>
public sealed class EngineConnection
{
    private readonly TextWriter _input;
    private readonly TextReader _output;
    private readonly Func<string> _diagnostics;
    private readonly ConcurrentDictionary<int, TaskCompletionSource<EngineResponse>> _pending = new();
    private readonly ConcurrentDictionary<int, IProgress<string>> _progress = new();
    private readonly TaskCompletionSource<string> _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly SemaphoreSlim _writing = new(1, 1);
    private int _lastId;
    private volatile EngineException? _closed;

    /// <param name="input">The engine's standard input.</param>
    /// <param name="output">The engine's standard output.</param>
    /// <param name="diagnostics">What to add to the message when the engine stops (the end of its standard error).</param>
    public EngineConnection(TextWriter input, TextReader output, Func<string>? diagnostics = null)
    {
        _input = input;
        _output = output;
        _diagnostics = diagnostics ?? (() => string.Empty);
        Reading = Task.Run(ReadAsync);
    }

    /// <summary>Completes with the ready message once the engine has started; faults if it stops before.</summary>
    public Task<string> Ready => _ready.Task;

    /// <summary>Reads the answers until the engine's output ends.</summary>
    public Task Reading { get; }

    public bool IsClosed => _closed is not null;

    /// <param name="request">The request; its id is set here.</param>
    /// <param name="progress">Told each step the engine reports for this request before its answer.</param>
    /// <param name="cancellationToken">Stops waiting for the answer (the engine still finishes the request).</param>
    /// <exception cref="EngineException">The engine has stopped, or stops before answering.</exception>
    public async Task<EngineResponse> SendAsync(EngineRequest request, IProgress<string>? progress = null, CancellationToken cancellationToken = default)
    {
        if (_closed is { } closed) throw closed;

        request.Id = Interlocked.Increment(ref _lastId);
        var answer = new TaskCompletionSource<EngineResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[request.Id] = answer;
        if (progress is not null) _progress[request.Id] = progress;
        if (_closed is { } closedMeanwhile) answer.TrySetException(closedMeanwhile);

        await _writing.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await _input.WriteLineAsync(EngineProtocol.ToLine(request)).ConfigureAwait(false);
            await _input.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            _pending.TryRemove(request.Id, out _);
            _progress.TryRemove(request.Id, out _);
            throw new EngineException("The engine is not running: " + ex.Message + Diagnostics(), ex);
        }
        finally
        {
            _writing.Release();
        }

        try
        {
            using (cancellationToken.Register(() => answer.TrySetCanceled(cancellationToken)))
                return await answer.Task.ConfigureAwait(false);
        }
        finally
        {
            _progress.TryRemove(request.Id, out _);
        }
    }

    private async Task ReadAsync()
    {
        try
        {
            string? line;
            while ((line = await _output.ReadLineAsync().ConfigureAwait(false)) is not null)
            {
                if (line.Length == 0) continue;
                EngineResponse response;
                try
                {
                    response = EngineProtocol.FromLine<EngineResponse>(line);
                }
                catch (SerializationException)
                {
                    continue;                        // not a message: nothing waits for it
                }

                if (response.Kind == EngineResponse.ReadyKind)
                    _ready.TrySetResult(response.Message ?? string.Empty);
                else if (response.Kind == EngineResponse.ProgressKind)
                {
                    if (_progress.TryGetValue(response.Id, out IProgress<string>? progress)) progress.Report(response.Message ?? string.Empty);
                }
                else if (_pending.TryRemove(response.Id, out TaskCompletionSource<EngineResponse>? answer))
                {
                    _progress.TryRemove(response.Id, out _);
                    answer.TrySetResult(response);
                }
            }
            Close(new EngineException("The engine stopped." + Diagnostics()));
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            Close(new EngineException("The engine stopped: " + ex.Message + Diagnostics(), ex));
        }
    }

    private void Close(EngineException error)
    {
        _closed = error;
        _ready.TrySetException(error);
        _progress.Clear();
        foreach (int id in _pending.Keys)
        {
            if (_pending.TryRemove(id, out TaskCompletionSource<EngineResponse>? answer)) answer.TrySetException(error);
        }
    }

    private string Diagnostics()
    {
        string text = _diagnostics().Trim();
        return text.Length == 0 ? string.Empty : Environment.NewLine + text;
    }
}
