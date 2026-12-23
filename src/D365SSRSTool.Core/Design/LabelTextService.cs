using System.Collections.Concurrent;
using D365KnowledgeBase.Labels;

namespace D365SSRSTool.Core.Design;

/// <summary>
/// Label text for the design surface: one resolver per packages folder and language, kept. It finds and reads a label
/// file when a reference to it is first resolved (<see cref="LabelResolver.OnDemand"/>): SYS and the few others a
/// report names, not the 57,000 descriptors <see cref="LabelResolver.Scan"/> reads (30 s from a cold disk).
/// </summary>
public sealed class LabelTextService
{
    private readonly Func<string, string, Func<string, string?>> _build;
    private readonly ConcurrentDictionary<(string Folder, string Language), Task<Func<string, string?>>> _resolvers = new();

    public LabelTextService() : this(OnDemand)
    {
    }

    /// <summary>For tests: how a folder and a language become a label lookup (label id in, text or null out).</summary>
    public LabelTextService(Func<string, string, Func<string, string?>> build)
    {
        _build = build;
    }

    /// <summary>
    /// The label lookup for a folder and language, built in the background the first time. A lookup reads the label
    /// file of its label the first time: off the UI thread (<see cref="ReadAsync"/>).
    /// </summary>
    public Task<Func<string, string?>> GetAsync(string packagesFolder, string language)
    {
        var key = (packagesFolder.ToUpperInvariant(), language.ToUpperInvariant());
        return _resolvers.GetOrAdd(key, _ => Task.Run(() => _build(packagesFolder, language)));
    }

    private readonly ConcurrentDictionary<(string Folder, string Language), Task<IReadOnlyDictionary<string, string>>> _labelFiles = new();

    /// <summary>
    /// Every label file of a language, content file by label file id, for the label finder: a full
    /// <see cref="LabelResolver.Scan"/> (about a second warm, its descriptors read in parallel), made once per folder
    /// and language and kept. A scan that failed is dropped, so the next call tries again.
    /// </summary>
    public Task<IReadOnlyDictionary<string, string>> LabelFilesAsync(string packagesFolder, string language)
    {
        var key = (packagesFolder.ToUpperInvariant(), language.ToUpperInvariant());
        Task<IReadOnlyDictionary<string, string>> scan = _labelFiles.GetOrAdd(key, _ => Task.Run(() => LabelResolver.Scan(packagesFolder, language).ContentFiles));
        _ = scan.ContinueWith(failed => _labelFiles.TryRemove(new KeyValuePair<(string, string), Task<IReadOnlyDictionary<string, string>>>(key, failed)),
                              CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
        return scan;
    }

    /// <summary>The texts of <paramref name="labelIds"/> (null: no such label), looked up in the background.</summary>
    public async Task<IReadOnlyDictionary<string, string?>> ReadAsync(
        string packagesFolder, string language, IReadOnlyCollection<string> labelIds)
    {
        Func<string, string?> lookup = await GetAsync(packagesFolder, language);
        return await Task.Run(() =>
        {
            var texts = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            foreach (string id in labelIds) texts[id] = lookup(id);
            return texts;
        });
    }

    private static Func<string, string?> OnDemand(string packagesFolder, string language)
    {
        LabelResolver resolver = LabelResolver.OnDemand(packagesFolder, language);
        return id => resolver.TryResolve(id, out string text) ? text : null;
    }
}
