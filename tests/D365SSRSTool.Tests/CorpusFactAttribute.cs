namespace D365SSRSTool.Tests;

/// <summary>
/// A test that reads the real reports of a devbox: skipped unless <c>D365SSRSTOOL_CORPUS</c> names a
/// PackagesLocalDirectory, since it takes a while and needs F&amp;O installed.
/// </summary>
/// <example><c>$env:D365SSRSTOOL_CORPUS = 'C:\AOSService\PackagesLocalDirectory'; dotnet test --filter Corpus</c></example>
public sealed class CorpusFactAttribute : FactAttribute
{
    public const string Variable = "D365SSRSTOOL_CORPUS";

    public CorpusFactAttribute()
    {
        string? folder = Folder;
        if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
            Skip = $"Set {Variable} to a PackagesLocalDirectory to run the corpus tests.";
    }

    public static string? Folder => Environment.GetEnvironmentVariable(Variable);
}
