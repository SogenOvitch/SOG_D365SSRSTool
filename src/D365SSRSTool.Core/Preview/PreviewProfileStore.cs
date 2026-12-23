using System.Text.Json;

namespace D365SSRSTool.Core.Preview;

/// <summary>
/// Data profiles on disk: one JSON file per profile in <c>&lt;root&gt;\&lt;report&gt;\</c>, by default under
/// <c>%LOCALAPPDATA%\D365SSRSTool\profiles</c> (per user, per machine). Export and import read and write the same file.
/// </summary>
public sealed class PreviewProfileStore
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public PreviewProfileStore(string root)
    {
        Root = root;
    }

    /// <summary>Names another root, to keep a test run away from the user's profiles.</summary>
    public const string Variable = "D365SSRSTOOL_PROFILES";

    /// <summary><c>%LOCALAPPDATA%\D365SSRSTool\profiles</c>, or the folder <see cref="Variable"/> names.</summary>
    public static string DefaultRoot =>
        Environment.GetEnvironmentVariable(Variable) is { Length: > 0 } root
            ? root
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "D365SSRSTool", "profiles");

    public string Root { get; }

    /// <summary>The report's profiles by name; a file that cannot be read is left out and described in <paramref name="problems"/>.</summary>
    public IReadOnlyList<PreviewProfile> List(string report, ICollection<string>? problems = null)
    {
        string folder = Folder(report);
        if (!Directory.Exists(folder)) return [];

        var profiles = new List<PreviewProfile>();
        foreach (string path in Directory.EnumerateFiles(folder, "*.json"))
        {
            try
            {
                PreviewProfile profile = ReadFile(path);
                if (profile.Name.Length == 0) profile.Name = Path.GetFileNameWithoutExtension(path);
                profile.Report = report;
                profiles.Add(profile);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                problems?.Add(ex.Message);
            }
        }
        return profiles.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>Whether the report has a profile of that name (names compare without case).</summary>
    public bool Exists(string report, string name) => File.Exists(PathOf(report, name));

    /// <summary>Writes the profile, replacing the one of the same name.</summary>
    /// <exception cref="ArgumentException">No report or no name.</exception>
    public void Save(PreviewProfile profile)
    {
        profile.Name = profile.Name.Trim();
        if (profile.Report.Length == 0) throw new ArgumentException("A profile needs its report.", nameof(profile));
        if (profile.Name.Length == 0) throw new ArgumentException("A profile needs a name.", nameof(profile));

        Directory.CreateDirectory(Folder(profile.Report));
        WriteFile(profile, PathOf(profile.Report, profile.Name));
    }

    public void Delete(string report, string name)
    {
        string path = PathOf(report, name);
        if (File.Exists(path)) File.Delete(path);
    }

    /// <summary>Saves a profile read from <paramref name="path"/> under its report, renamed "Name (2)" if the name is taken.</summary>
    /// <exception cref="InvalidDataException">Not a profile, or one from a newer version.</exception>
    public PreviewProfile Import(string path)
    {
        PreviewProfile profile = ReadFile(path);
        if (profile.Name.Length == 0) profile.Name = Path.GetFileNameWithoutExtension(path);
        SaveAsNew(profile);
        return profile;
    }

    /// <summary>Saves the profile without replacing one: renamed "Name (2)", "Name (3)"... while the name is taken.</summary>
    /// <exception cref="ArgumentException">No report or no name.</exception>
    public void SaveAsNew(PreviewProfile profile)
    {
        string name = profile.Name.Trim();
        profile.Name = name;
        for (int n = 2; Exists(profile.Report, profile.Name); n++) profile.Name = $"{name} ({n})";
        Save(profile);
    }

    /// <exception cref="InvalidDataException">Not a profile, or one from a newer version.</exception>
    /// <exception cref="IOException">The file cannot be read.</exception>
    public static PreviewProfile ReadFile(string path)
    {
        PreviewProfile? profile;
        try
        {
            using FileStream stream = File.OpenRead(path);
            profile = JsonSerializer.Deserialize<PreviewProfile>(stream, Json);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"{path} is not a data profile: {ex.Message}", ex);
        }

        if (profile is null || string.IsNullOrWhiteSpace(profile.Report))
            throw new InvalidDataException($"{path} is not a data profile: it names no report.");
        if (profile.Format > PreviewProfile.CurrentFormat)
            throw new InvalidDataException($"{path} was written by a newer version (format {profile.Format}).");

        profile.Name = (profile.Name ?? string.Empty).Trim();
        profile.Parameters ??= [];
        profile.DataSets ??= [];
        profile.DataSets.RemoveAll(d => d is null || string.IsNullOrEmpty(d.Name));
        return profile;
    }

    /// <summary>Writes the profile to <paramref name="path"/> whole or not at all.</summary>
    public static void WriteFile(PreviewProfile profile, string path)
    {
        string temporary = path + ".tmp";
        using (FileStream stream = File.Create(temporary))
            JsonSerializer.Serialize(stream, profile, Json);
        File.Move(temporary, path, overwrite: true);
    }

    private string Folder(string report) => Path.Combine(Root, FileName(report));

    private string PathOf(string report, string name) => Path.Combine(Folder(report), FileName(name.Trim()) + ".json");

    /// <summary>A name as a file name: characters Windows refuses become <c>_</c>.</summary>
    private static string FileName(string name)
    {
        char[] invalid = Path.GetInvalidFileNameChars();
        return new string(name.Select(c => Array.IndexOf(invalid, c) >= 0 ? '_' : c).ToArray());
    }
}
