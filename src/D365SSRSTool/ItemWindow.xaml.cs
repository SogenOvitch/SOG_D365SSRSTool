using System.Windows;
using D365SSRSTool.Core.ViewModels;

namespace D365SSRSTool;

/// <summary>What an item picked in Add shows (<see cref="ItemDraftViewModel"/>); Add puts it in, or says why not and stays open.</summary>
public partial class ItemWindow : Window
{
    private readonly ItemDraftViewModel _viewModel;

    public ItemWindow(ItemDraftViewModel viewModel)
    {
        InitializeComponent();
        DataContext = _viewModel = viewModel;
    }

    private void PickFile_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ItemInputChoice input } && PictureDialog.Ask(this) is { } path) input.Text = path;
    }

    private void Add_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel.Add()) DialogResult = true;
    }
}
