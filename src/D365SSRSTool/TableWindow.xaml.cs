using System.ComponentModel;
using System.Windows;
using System.Windows.Data;
using D365SSRSTool.Core.ViewModels;

namespace D365SSRSTool;

/// <summary>New table: the fields it shows, of the dataset dropped on the design or chosen (<see cref="TableDraftViewModel"/>); Add puts it in, or says why not and stays open.</summary>
public partial class TableWindow : Window
{
    private readonly TableDraftViewModel _viewModel;

    public TableWindow(TableDraftViewModel viewModel)
    {
        InitializeComponent();
        DataContext = _viewModel = viewModel;
        ICollectionView view = CollectionViewSource.GetDefaultView(viewModel.Fields);
        view.Filter = item => item is TableFieldChoice choice && viewModel.Shows(choice);
        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(TableDraftViewModel.Filter)) view.Refresh();
            if (e.PropertyName == nameof(TableDraftViewModel.DataSet)) _ = _viewModel.LoadHeaderTextsAsync();
        };
        Loaded += async (_, _) => await _viewModel.LoadHeaderTextsAsync();
    }

    private void Add_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel.Add()) DialogResult = true;
    }
}
