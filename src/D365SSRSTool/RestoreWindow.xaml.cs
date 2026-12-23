using System.Windows;
using D365SSRSTool.Contracts;

namespace D365SSRSTool;

/// <summary>
/// The changes a dataset Restore makes, shown before anything is written. DialogResult true: write them (offered only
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
        Changes.ItemsSource = restore.Changes;
        Blocker.Text = restore.Changes.Count > 0 && saveBlocker is not null ? "Not written: " + saveBlocker : string.Empty;
        SaveButton.IsEnabled = restore.Changes.Count > 0 && saveBlocker is null;
        SaveButton.Visibility = restore.Changes.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Save_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
