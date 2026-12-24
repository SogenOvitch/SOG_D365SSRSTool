using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using D365SSRSTool.Core.ViewModels;

namespace D365SSRSTool.Controls;

/// <summary>What a new dataset reads: the list under the box follows what is typed in it, once the typing pauses.</summary>
public partial class DataSetPanel : UserControl
{
    private readonly DispatcherTimer _pause = new() { Interval = TimeSpan.FromMilliseconds(350) };

    public DataSetPanel()
    {
        InitializeComponent();
        _pause.Tick += (_, _) =>
        {
            _pause.Stop();
            _ = (DataContext as NewDataSetViewModel)?.SearchAsync();
        };
        Unloaded += (_, _) => _pause.Stop();
    }

    /// <summary>The box a dialog starts in.</summary>
    public void FocusSource() => SourceBox.Focus();

    private void SourceBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        _pause.Stop();
        if (SourceList.SelectedItem as string != SourceBox.Text) _pause.Start();
    }

    // Down goes into the list, as in a drop-down.
    private void SourceBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Down || SourceList.Items.Count == 0) return;
        SourceList.SelectedIndex = 0;
        (SourceList.ItemContainerGenerator.ContainerFromIndex(0) as ListBoxItem)?.Focus();
        e.Handled = true;
    }

    private void SourceList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (SourceList.SelectedItem is string source && DataContext is NewDataSetViewModel dataSet) dataSet.Source = source;
    }
}
