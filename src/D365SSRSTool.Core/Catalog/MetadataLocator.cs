using System.Security.Cryptography;
using System.Text;
using D365KnowledgeBase.Devbox;

namespace D365SSRSTool.Core.Catalog;

/// <summary>Where the metadata comes from, as chosen by the user.</summary>
public enum MetadataSource
{
    /// <summary>The packages folder of a development box; a unified developer environment only when there is none.</summary>
    Automatic,

    /// <summary>One packages folder.</summary>
    DevelopmentBox,

    /// <summary>A unified developer environment (UDE): the developer's models and Microsoft's packages in two folders.</summary>
    Unified,
}

/// <summary>A choice of the Environment list.</summary>
public sealed record MetadataSourceChoice(MetadataSource Source, string Title);

/// <summary>
/// Finds the metadata of the machine. The folders of a unified environment are shown to the rest of the app as one
/// packages folder of links (<see cref="MergedPackagesFolder"/>): what reads one on a development box, Microsoft's label
/// and metadata code included, works the same.
/// </summary>
public sealed class MetadataLocator
{
    /// <summary>The PackagesLocalDirectory of a development box, or null.</summary>
    public Func<string?> DetectDevelopmentBox { get; init; } = PackagesLocalDirectory.Detect;

    /// <summary>The unified environment Visual Studio is configured for, or null.</summary>
    public Func<UnifiedEnvironment?> DetectUnified { get; init; } = UnifiedEnvironment.Detect;

    /// <summary>Holds the folders of links, one per set of folders merged.</summary>
    public string LinksFolder { get; init; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "D365SSRSTool", "links");

    /// <summary>
    /// The packages folder showing <paramref name="folders"/> as one, the first winning. Another set of folders (a new
    /// version of Microsoft's packages) gets another folder, so nothing read from the former is taken for it.
    /// </summary>
    public string Merge(IReadOnlyList<string> folders)
    {
        string key = string.Join("|", folders.Select(f => Path.GetFullPath(f).TrimEnd('\\').ToUpperInvariant()));
        string merged = Path.Combine(LinksFolder, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..12]);
        MergedPackagesFolder.Refresh(merged, folders);
        return merged;
    }
}
