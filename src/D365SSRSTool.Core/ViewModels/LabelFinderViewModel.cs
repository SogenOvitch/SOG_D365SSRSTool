using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using D365KnowledgeBase.Labels;

namespace D365SSRSTool.Core.ViewModels;

/// <summary>
/// The label finder of the expression editor, Visual Studio's Find labels without Visual Studio: a text (or a label id,
/// <c>@File:Id</c>) searched anywhere, as a whole word or as the whole label, in the label files of one language
/// (D365KnowledgeBase.Labels, <see cref="LabelSearch"/>). The label files of a language come from <c>labelFilesOf</c>: the design
/// pane's <see cref="Design.LabelTextService.LabelFilesAsync"/>, listed once per packages folder and language for the session.
/// </summary>
public sealed partial class LabelFinderViewModel : ObservableObject
{
    private readonly Func<string, Task<IReadOnlyDictionary<string, string>>> _labelFilesOf;
    private CancellationTokenSource? _search;

    public LabelFinderViewModel(Func<string, Task<IReadOnlyDictionary<string, string>>> labelFilesOf, string language, string? text = null)
    {
        _labelFilesOf = labelFilesOf;
        Language = language;
        Text = text ?? "";
    }

    public IReadOnlyList<LabelLanguage> Languages => LabelLanguages.Common;
    public IReadOnlyList<LabelSearchMatch> Matches { get; } = Enum.GetValues<LabelSearchMatch>();

    [ObservableProperty] public partial string Text { get; set; }
    [ObservableProperty] public partial string Language { get; set; }
    [ObservableProperty] public partial LabelSearchMatch Match { get; set; } = LabelSearchMatch.Anywhere;
    [ObservableProperty] public partial IReadOnlyList<LabelSearchHit> Results { get; private set; } = [];
    [ObservableProperty] public partial LabelSearchHit? SelectedResult { get; set; }
    [ObservableProperty] public partial bool IsSearching { get; private set; }
    [ObservableProperty] public partial string Status { get; private set; } = "Enter a text, or a label id such as @SYS7149, then Find.";

    [RelayCommand]
    public async Task FindAsync()
    {
        _search?.Cancel();
        using var search = _search = new CancellationTokenSource();
        string text = Text, language = Language;
        LabelSearchMatch match = Match;
        IsSearching = true;
        Status = "Searching the " + language + " labels...";
        try
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            IReadOnlyDictionary<string, string> files = await _labelFilesOf(language);
            IReadOnlyList<LabelSearchHit> hits = await Task.Run(() => LabelSearch.Search(files, text, match, search.Token), search.Token);
            if (search.IsCancellationRequested) return;
            Results = hits;
            SelectedResult = hits.FirstOrDefault();
            Status = hits.Count == 0
                ? "No " + language + " label matches."
                : hits.Count.ToString("N0") + " label" + (hits.Count == 1 ? "" : "s") + " in " + watch.Elapsed.TotalSeconds.ToString("0.0") + " s.";
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            if (search.IsCancellationRequested) return;
            Results = [];
            Status = ex.Message;
        }
        finally
        {
            if (ReferenceEquals(_search, search))
            {
                IsSearching = false;
                _search = null;
            }
        }
    }
}
