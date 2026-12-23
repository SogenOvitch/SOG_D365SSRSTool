namespace D365SSRSTool.Core.Preview;

/// <summary>Where the engine is: set by hand, beside the app as published, or built in the source tree.</summary>
public static class EngineLocator
{
    /// <summary>Names the engine exe, overriding the search.</summary>
    public const string Variable = "D365SSRSTOOL_ENGINE";

    public const string FileName = "D365SSRSTool.Engine.exe";

    /// <summary>
    /// The engine: <see cref="Variable"/> when set; <c>engine\</c> beside the app (<c>publish.ps1</c>); else, when the
    /// app runs from the source tree, the newest build of <c>src\D365SSRSTool.Engine</c>. Null when none is found.
    /// </summary>
    public static string? Find(string appFolder, Func<string, string?>? environment = null)
    {
        environment ??= Environment.GetEnvironmentVariable;
        if (environment(Variable) is { Length: > 0 } set) return File.Exists(set) ? set : null;

        string published = Path.Combine(appFolder, "engine", FileName);
        if (File.Exists(published)) return published;

        for (DirectoryInfo? folder = new(appFolder); folder is not null; folder = folder.Parent)
        {
            string bin = Path.Combine(folder.FullName, "src", "D365SSRSTool.Engine", "bin");
            if (!Directory.Exists(bin)) continue;
            return Directory.EnumerateFiles(bin, FileName, SearchOption.AllDirectories)
                            .OrderByDescending(File.GetLastWriteTimeUtc)
                            .FirstOrDefault();
        }
        return null;
    }

    /// <summary>What to tell the user when <see cref="Find"/> found nothing.</summary>
    public static string NotFoundMessage(string appFolder) =>
        $"No preview engine: build src\\D365SSRSTool.Engine, publish with publish.ps1 (engine\\ beside the app), or set {Variable} " +
        $"to {FileName}. Searched from {appFolder}.";
}
