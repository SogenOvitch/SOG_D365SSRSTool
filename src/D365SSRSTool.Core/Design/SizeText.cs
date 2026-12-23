using System.Globalization;

namespace D365SSRSTool.Core.Design;

/// <summary>Sizes written back into RDL.</summary>
internal static class SizeText
{
    /// <summary>A size in inches written in a unit of RDL (inches when none): up to five decimals, as Visual Studio writes them.</summary>
    public static string Format(double inches, string? unit)
    {
        double perInch = (unit ?? "in").ToLowerInvariant() switch { "cm" => 2.54, "mm" => 25.4, "pt" => 72, "pc" => 6, _ => 1 };
        string written = string.IsNullOrEmpty(unit) ? "in" : unit;
        return Math.Round(inches * perInch, 5).ToString("0.#####", CultureInfo.InvariantCulture) + written;
    }
}
