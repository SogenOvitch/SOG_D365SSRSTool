using System.Windows;
using D365SSRSTool.Core.ViewModels;

namespace D365SSRSTool;

/// <summary>Duplicate design: the name of the copy (<see cref="DuplicateDesignViewModel"/>); Duplicate writes it, or says why not and stays open.</summary>
public partial class DuplicateDesignWindow : Window
{
    private readonly DuplicateDesignViewModel _viewModel;

    public DuplicateDesignWindow(DuplicateDesignViewModel viewModel)
    {
        InitializeComponent();
        DataContext = _viewModel = viewModel;
        Loaded += (_, _) => NameBox.SelectAll();
    }

    private async void Duplicate_Click(object sender, RoutedEventArgs e)
    {
        if (await _viewModel.DuplicateAsync()) DialogResult = true;
    }
}
