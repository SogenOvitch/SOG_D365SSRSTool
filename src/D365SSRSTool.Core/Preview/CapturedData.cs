using System.Text.Json;
using D365SSRSTool.Contracts;

namespace D365SSRSTool.Core.Preview;

/// <summary>
/// What the X++ capture helper (class <c>SOG_ReportDataCapture</c>, model SOG_SSRS) writes: the tables one run of a report
/// data provider filled, row by row. A table is named after its dataset in the data provider (the
/// <c>SRSReportDataSetAttribute</c> name: the part after the class in a report dataset's <c>SELECT * FROM DP.Name</c>),
/// a column after the data field it feeds less that prefix (<c>InvoiceId</c>, <c>IsApplied:NAME(NoYes)</c>,
/// <c>IsApplied:LABEL(NoYes)</c>, <c>Dimension[1]</c>). Values are written as in a profile (<see cref="PreviewValues"/>).
/// <see cref="CaptureImport"/> turns it into a profile of the report it is imported for.
/// </summary>
public sealed class CapturedData
{
    /// <summary>The <see cref="Kind"/> that tells a capture from a profile.</summary>
    public const string CaptureKind = "D365SSRSTool.Capture";

    /// <summary>The file format this version reads; a newer one is refused.</summary>
    public const int CurrentFormat = 1;

    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

    public string Kind { get; set; } = CaptureKind;

    public int Format { get; set; } = CurrentFormat;

    /// <summary>The report data provider class (<c>SalesInvoiceDP</c>).</summary>
    public string DataProvider { get; set; } = string.Empty;

    /// <summary>The legal entity of the capture's session.</summary>
    public string? Company { get; set; }

    /// <summary>The language of the capture's session: the enum labels (<c>:LABEL(...)</c> columns) are in it.</summary>
    public string? Language { get; set; }

    /// <summary>When it was captured, <c>2026-12-31T08:30:00</c> (UTC).</summary>
    public string? CapturedAt { get; set; }

    /// <summary>The data contract's members as the run had them, when the helper ran the provider itself.</summary>
    public List<NameValue> Parameters { get; set; } = [];

    /// <summary>The provider's tables, by dataset name, columns by data field.</summary>
    public List<DataSetRows> DataSets { get; set; } = [];

    /// <summary>The capture in <paramref name="path"/>; null when the file holds JSON of another kind (a profile).</summary>
    /// <exception cref="InvalidDataException">Not JSON, or a capture from a newer version.</exception>
    /// <exception cref="IOException">The file cannot be read.</exception>
    public static CapturedData? TryRead(string path)
    {
        CapturedData? capture;
        try
        {
            using FileStream stream = File.OpenRead(path);
            using JsonDocument document = JsonDocument.Parse(stream);
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty(nameof(Kind), out JsonElement kind)
                || kind.ValueKind != JsonValueKind.String
                || kind.GetString() != CaptureKind)
                return null;
            capture = document.RootElement.Deserialize<CapturedData>(Json);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"{path} is not JSON: {ex.Message}", ex);
        }

        if (capture is null) return null;
        if (capture.Format > CurrentFormat)
            throw new InvalidDataException($"{path} was written by a newer capture helper (format {capture.Format}).");
        capture.Parameters ??= [];
        capture.DataSets ??= [];
        capture.DataSets.RemoveAll(d => d is null || string.IsNullOrEmpty(d.Name));
        return capture;
    }
}
