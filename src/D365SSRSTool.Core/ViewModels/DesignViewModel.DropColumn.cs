using D365KnowledgeBase.Reports;
using D365SSRSTool.Core.Design;

namespace D365SSRSTool.Core.ViewModels;

/// <summary>
/// A field dropped at the left or right edge of a tablix body cell: a new column there (as Insert column does), its
/// cell in the grouped row showing the field and the static row above it the field's caption, one undo step.
/// </summary>
public sealed partial class DesignViewModel
{
    private const double ColumnEdge = 0.08;      // inches inside a body cell's left or right edge where a field adds a column

    // The new column: the tablix, the body column it goes beside, the rows its value and header go in, where it is shown.
    private sealed record ColumnDrop(RdlReportItem Tablix, int Column, bool After, int ValueRow, int? HeaderRow,
                                     LayoutRect Strip, string Expression, string Header);

    // A field at a body cell's edge (the cell's own item under the pointer): which column, which side, which rows.
    private ColumnDrop? ColumnAt(DataNode node, double x, double y)
    {
        if (node.Kind != DataNodeKind.Field || node.DataSet is null || Layout is not { } layout) return null;
        if (layout.HitTest(x, y, 0) is not { InCell: true } hit || CellOf(hit.Item) is not { } cell
            || layout.TablixAround(hit.Item) is not { } tablix || tablix.Tablix.Element != cell.Tablix.Element)
            return null;

        LayoutRect r = hit.Rect;
        double reach = Math.Min(ColumnEdge, r.Width / 4);
        bool after;
        if (x - r.X <= reach) after = false;
        else if (r.Right - x <= reach) after = true;
        else return null;

        // The column whose edge it is (a cell spanning columns: its first or its last).
        double edge = after ? r.Right : r.X;
        int column = -1;
        for (int c = 0; c < tablix.Columns.Count; c++)
        {
            TablixBand band = tablix.Columns[c];
            if (Math.Abs((after ? band.Start + band.Size : band.Start) - edge) < 1e-6) column = c;
        }
        if (column < 0) return null;

        // The value goes in the grouped row dropped on, else the first grouped row; its header in the static row above it.
        bool Grouped(int row) => row < tablix.Rows.Count && tablix.Rows[row].Groups != "(static)";
        int valueRow = Grouped(cell.Row) ? cell.Row : Enumerable.Range(0, tablix.Rows.Count).FirstOrDefault(Grouped, cell.Row);
        int? headerRow = valueRow > 0 && Grouped(valueRow) && !Grouped(valueRow - 1) ? valueRow - 1 : null;

        string expression = Expression(node, field: true, ScopeDataSet(cell.Tablix));
        var strip = new LayoutRect(edge - 0.03, tablix.Rect.Y, 0.06, tablix.Rect.Height);
        return new ColumnDrop(cell.Tablix, column, after, valueRow, headerRow, strip, expression, HeaderValue(node));
    }

    private static string Describe(ColumnDrop drop) =>
        $"New column {(drop.After ? "right" : "left")} of column {drop.Column + 1} in {drop.Tablix.Name}: {drop.Expression}"
        + (drop.HeaderRow is null ? string.Empty : $"; header: {drop.Header}");

    // The column inserted, then its value and header set: one undo step; refused as Insert column is.
    private string? DropColumn(DataNode node, ColumnDrop drop)
    {
        RdlDocument document = Document!;
        try
        {
            var editor = new TablixEditor(document, drop.Tablix);
            var changes = editor.Insert(TablixAxis.Column, drop.Column, drop.After, outsideGroup: false, out int at).ToList();
            string name = drop.Tablix.Name;
            void Set(int row, string value)
            {
                if (CellItem(name, row, at) is { Kind: "Textbox" } textbox && textbox.TextRuns.Count == 1
                    && RdlChange.SetProperty(textbox.TextRuns[0].Element, "Value", value) is { } change)
                    changes.Add(change);
            }
            Set(drop.ValueRow, drop.Expression);
            if (drop.HeaderRow is { } headerRow) Set(headerRow, drop.Header);

            string grown = Grow(changes, [drop.Tablix.Element]);
            Do(new DesignEdit($"{node.Name} dropped as column {at + 1} of {name}", changes));
            SelectedItem = CellItem(name, drop.ValueRow, at);
            Status = $"Added column {at + 1} to {name}: {drop.Expression}" + (drop.HeaderRow is null ? "." : $", headed {drop.Header}.") + grown;
            return null;
        }
        catch (TablixEditException ex)
        {
            return Refuse(ex.Message);
        }
    }
}
