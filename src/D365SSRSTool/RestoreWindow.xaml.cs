using System.Windows;
using D365SSRSTool.Contracts;

namespace D365SSRSTool;

/// <summary>
/// The changes a dataset Restore makes, or a dataset added or removed, shown before anything is written. DialogResult true: write them (offered only
/// when there is something to write and the report can be saved where it is).
/// </summary>
public partial class RestoreWindow : Window
{
    public RestoreWindow(string report, RestoreResponse restore, string? saveBlocker)
    {
        InitializeComponent();
        string which = restore.DataSets.Count == 1 ? $"the dataset {restore.DataSets[0]}" : $"{restore.DataSets.Count} datasets ({string.Join(", ", restore.DataSets)})";
        Heading.Text = restore.Changes.Count == 0
            ? $"Restoring {which} of {report} changes nothing."
            : $"Restoring {which} of {report}: {Core.ViewModels.DesignViewModel.Summary(restore.Changes)}.";
        if (restore.Changes.FirstOrDefault(c => c.Area == RestoreChange.DataSetArea) is { } dataSet)
        {
            bool added = dataSet.Change == RestoreChange.Added;
            Title = added ? "Add a dataset" : "Remove a dataset";
            Heading.Text = $"{(added ? "Adding" : "Removing")} {which} {(added ? "to" : "from")} {report}: {Core.ViewModels.DesignViewModel.Summary(restore.Changes)}.";
            Explanation.Text = added
                ? "Its fields and parameters are those the data provider class, query or enum has now. Only the report's datasets and parameters are written; the designs stay as they are."
                : "No design uses it. The report parameters only it was bound to go with it, unless an expression reads them; those of the framework (AX_...) stay.";
        }
        Notice.Text = Core.ViewModels.DesignViewModel.Warnings(restore.Messages);
        Notice.Visibility = Notice.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        Changes.ItemsSource = restore.Changes;
        Blocker.Text = restore.Changes.Count > 0 && saveBlocker is not null ? "Not written: " + saveBlocker : string.Empty;
        SaveButton.IsEnabled = restore.Changes.Count > 0 && saveBlocker is null;
        SaveButton.Visibility = restore.Changes.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Save_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
