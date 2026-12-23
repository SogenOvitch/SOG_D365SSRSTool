using D365SSRSTool.Core.Design;

namespace D365SSRSTool.Tests;

/// <summary>The minus and plus buttons beside the zoom sliders.</summary>
public sealed class ZoomStepsTests
{
    [Theory]
    [InlineData(1.0, 1.05)]
    [InlineData(0.87, 0.90)]                  // a slider value goes to the next multiple of 5 %
    [InlineData(0.15, 0.20)]                  // 0.15 / 0.05 is not exactly 3
    [InlineData(3.98, 4.0)]                   // never past the maximum
    [InlineData(4.0, 4.0)]
    public void Plus_goes_to_the_next_multiple_of_5_percent(double zoom, double expected) =>
        Assert.Equal(expected, ZoomSteps.In(zoom, maximum: 4), 6);

    [Theory]
    [InlineData(1.0, 0.95)]
    [InlineData(0.87, 0.85)]
    [InlineData(0.35, 0.30)]
    [InlineData(0.27, 0.25)]                  // never under the minimum
    [InlineData(0.25, 0.25)]
    public void Minus_goes_to_the_previous_multiple_of_5_percent(double zoom, double expected) =>
        Assert.Equal(expected, ZoomSteps.Out(zoom, minimum: 0.25), 6);
}
