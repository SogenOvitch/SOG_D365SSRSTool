using System.Windows;
using D365SSRSTool.Core.Design;
using D365SSRSTool.Core.ViewModels;

namespace D365SSRSTool;

/// <summary>
/// Add group: the expression and name of a new tablix group, from the draft of the selected cell
/// (<see cref="DesignViewModel.NewGroupDraft"/>); Add puts it into the design, or says why not and stays open.
/// </summary>
public partial class GroupWindow : Window
{
    private readonly DesignViewModel _design;
    private readonly TablixGroupDraft _draft;

    public GroupWindow(DesignViewModel design, TablixGroupDraft draft)
    {
        InitializeComponent();
        _design = design;
        _draft = draft;
        bool row = draft.Axis == TablixAxis.Row;
        string kind = row ? "row" : "column", lines = row ? "rows" : "columns";
        Where.Text = draft.Placement switch
        {
            GroupPlacement.Parent => $"A {kind} group of {draft.Tablix} around {draft.Around}: its {lines} are repeated for each value.",
            GroupPlacement.Before => $"A {kind} group of {draft.Tablix} {(row ? "above" : "left of")} {draft.Around}, with one new {kind}.",
            _ => $"A {kind} group of {draft.Tablix} {(row ? "below" : "right of")} {draft.Around}, with one new {kind}.",
        };
        ExpressionBox.ItemsSource = draft.Expressions;
        ExpressionBox.Text = draft.Expressions.FirstOrDefault() ?? string.Empty;
        NameBox.Text = draft.Name;
        HeaderBox.Content = row ? "Add a group header row (it shows the group's value)" : "Add a group header column";
        FooterBox.Content = row ? "Add a group footer row" : "Add a group footer column";
        ParentOptions.Visibility = draft.Placement == GroupPlacement.Parent ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Sets what the dialog would send (the <c>--group-by</c> and <c>--group-name</c> capture switches).</summary>
    public void Fill(string? expression, string? name, bool header, bool footer)
    {
        if (expression is not null) ExpressionBox.Text = expression;
        if (name is not null) NameBox.Text = name;
        HeaderBox.IsChecked = header;
        FooterBox.IsChecked = footer;
    }

    /// <summary>Adds the group as set; false, with the reason shown, when refused.</summary>
    public bool Add()
    {
        var spec = new TablixGroupSpec(_draft.Axis, _draft.Placement, NameBox.Text, ExpressionBox.Text,
                                       HeaderBox.IsChecked == true, FooterBox.IsChecked == true);
        string? refusal = _design.AddTablixGroup(spec);
        Outcome.Text = refusal ?? string.Empty;
        return refusal is null;
    }

    private void Add_Click(object sender, RoutedEventArgs e)
    {
        if (Add()) DialogResult = true;
    }
}
