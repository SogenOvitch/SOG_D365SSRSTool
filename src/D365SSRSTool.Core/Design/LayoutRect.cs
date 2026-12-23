namespace D365SSRSTool.Core.Design;

/// <summary>A rectangle in inches from the top-left of the design. A line keeps its signed width and height.</summary>
public readonly record struct LayoutRect(double X, double Y, double Width, double Height)
{
    public double Right => X + Width;

    public double Bottom => Y + Height;

    /// <summary>The same area with a positive width and height (for a line drawn up or left).</summary>
    public LayoutRect Normalized => new(Math.Min(X, Right), Math.Min(Y, Bottom), Math.Abs(Width), Math.Abs(Height));

    public bool Contains(double x, double y)
    {
        LayoutRect r = Normalized;
        return x >= r.X && x <= r.Right && y >= r.Y && y <= r.Bottom;
    }

    // Not the generated one: it prints Normalized, itself a LayoutRect with a Normalized, without end.
    public override string ToString() => FormattableString.Invariant($"({X}, {Y}) {Width} x {Height}");
}
