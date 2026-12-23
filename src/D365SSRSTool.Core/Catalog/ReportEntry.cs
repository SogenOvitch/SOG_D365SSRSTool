namespace D365SSRSTool.Core.Catalog;

/// <summary>One report element (<c>AxReport\&lt;Name&gt;.xml</c>) of a model, located by path only: nothing is read yet.</summary>
public sealed record ReportEntry(string Name, string Model, string Package, string FilePath)
{
    public override string ToString() => $"{Name} ({Model})";
}
