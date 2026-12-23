using System.Windows;
using System.Windows.Input;
using D365SSRSTool.Core.ViewModels;

namespace D365SSRSTool;

/// <summary>Find labels, as Visual Studio's label lookup: OK gives the label id picked.</summary>
public partial class LabelFinderWindow : Window
{
    private readonly LabelFinderViewModel _viewModel;

    public LabelFinderWindow(LabelFinderViewModel viewModel)
    {
        InitializeComponent();
        DataContext = _viewModel = viewModel;
        Loaded += (_, _) =>
        {
            SearchBox.SelectAll();
            if (!string.IsNullOrWhiteSpace(viewModel.Text))
                viewModel.FindCommand.Execute(null);
        };
    }

    /// <summary>The reference of the label picked (<c>@File:Id</c>), once the window closed with OK.</summary>
    public string? Picked { get; private set; }

    private void SearchBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            _viewModel.FindCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.Key == Key.Down && _viewModel.Results.Count > 0)
        {
            ResultsGrid.Focus();
            e.Handled = true;
        }
    }

    private void ResultsGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (_viewModel.SelectedResult is not null) Accept();
    }

    private void ResultsGrid_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && _viewModel.SelectedResult is not null)
        {
            Accept();
            e.Handled = true;
        }
    }

    private void Ok_Click(object sender, RoutedEventArgs e) => Accept();

    private void Accept()
    {
        Picked = _viewModel.SelectedResult?.Reference;
        DialogResult = Picked is not null;
    }
}
