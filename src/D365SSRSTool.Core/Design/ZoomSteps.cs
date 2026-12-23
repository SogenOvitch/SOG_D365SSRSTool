namespace D365SSRSTool.Core.Design;

/// <summary>The minus and plus buttons of a zoom: to the next multiple of 5 %, so 87 % goes to 90 % and 85 %.</summary>
public static class ZoomSteps
{
    /// <summary>5 %.</summary>
    public const double Step = 0.05;

    private const double Tolerance = 1e-6;   // 0.15 / 0.05 is 2.9999999999999996

    public static double In(double zoom, double maximum) =>
        Math.Min(maximum, Math.Round((Math.Floor(zoom / Step + Tolerance) + 1) * Step, 2));

    public static double Out(double zoom, double minimum) =>
        Math.Max(minimum, Math.Round((Math.Ceiling(zoom / Step - Tolerance) - 1) * Step, 2));
}
