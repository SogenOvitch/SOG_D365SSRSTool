using System.Globalization;

namespace D365SSRSTool.Core.Design;

/// <summary>Sizes written back into RDL.</summary>
internal static class SizeText
{
    /// <summary>
    /// A size in inches written in a unit of RDL (inches when none): up to five decimals, as Visual Studio writes them;
    /// <paramref name="up"/>: never less than the size given, for what has to hold it.
    /// </summary>
    public static string Format(double inches, string? unit, bool up = false)
    {
        double perInch = (unit ?? "in").ToLowerInvariant() switch { "cm" => 2.54, "mm" => 25.4, "pt" => 72, "pc" => 6, _ => 1 };
        string written = string.IsNullOrEmpty(unit) ? "in" : unit;
        double value = up ? Math.Ceiling(inches * perInch * 1e5 - 1e-4) / 1e5 : Math.Round(inches * perInch, 5);
        return value.ToString("0.#####", CultureInfo.InvariantCulture) + written;
    }
}
