using System.Windows;
using D365SSRSTool.Core.ViewModels;

namespace D365SSRSTool;

/// <summary>Asks for a dataset to add (<see cref="NewDataSetViewModel"/>). DialogResult true: it can be read; its fields are shown next.</summary>
public partial class NewDataSetWindow : Window
{
    private readonly NewDataSetViewModel _dataSet;

    public NewDataSetWindow(NewDataSetViewModel dataSet)
    {
        InitializeComponent();
        DataContext = _dataSet = dataSet;
        Loaded += (_, _) => Panel.FocusSource();
    }

    private void Next_Click(object sender, RoutedEventArgs e)
    {
        Outcome.Text = _dataSet.Problem() ?? string.Empty;
        if (Outcome.Text.Length == 0) DialogResult = true;
    }
}
