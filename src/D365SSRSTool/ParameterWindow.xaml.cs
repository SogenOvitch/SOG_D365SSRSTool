using System.ComponentModel;
using System.Windows;
using D365SSRSTool.Core.ViewModels;

namespace D365SSRSTool;

/// <summary>
/// A report parameter's properties, or those of a new one: changed here, written into the AxReport file by Write (the design view model's
/// <see cref="DesignViewModel.SaveParameterAsync"/>), which closes the dialog once done.
/// </summary>
public partial class ParameterWindow : Window
{
    private readonly DesignViewModel _design;
    private readonly ReportParameterViewModel _parameter;
    private int _labelRequest;

    public ParameterWindow(DesignViewModel design, ReportParameterViewModel parameter)
    {
        InitializeComponent();
        _design = design;
        _parameter = parameter;
        DataContext = parameter;
        GroupRun.Text = parameter.Group is null ? string.Empty : $"   in the group {parameter.Group}";
        DataSetDefault.Content = parameter.DataSetDefault is { } field ? $"From the dataset: {field}" : string.Empty;
        DataSetDefault.Visibility = parameter.HasDataSetDefault ? Visibility.Visible : Visibility.Collapsed;
        Outcome.Text = parameter.SaveBlocker is { } blocker ? "Not written: " + blocker : string.Empty;
        if (parameter.IsNew)
        {
            Title = "Add a parameter";
            NameText.Visibility = TypeText.Visibility = Visibility.Collapsed;
            NameBox.Visibility = TypeBox.Visibility = Visibility.Visible;
            System.Windows.Input.FocusManager.SetFocusedElement(this, NameBox);
        }
        parameter.PropertyChanged += Parameter_PropertyChanged;
        _ = ShowLabelTextAsync();
    }

    /// <summary>Writes the parameter (the <c>--parameter</c> capture switch too); true when written or nothing to write.</summary>
    public async Task<bool> WriteAsync()
    {
        if (_parameter.IsNew && _design.WhyNotParameterName(_parameter.Name) is { } badName)
        {
            Outcome.Text = badName;
            return false;
        }
        WriteButton.IsEnabled = false;
        Outcome.Text = string.Empty;
        bool done = await _design.SaveParameterAsync(_parameter.ToRequest());
        if (!done)
        {
            Outcome.Text = _design.Status;
            WriteButton.IsEnabled = _parameter.CanWrite;
        }
        return done;
    }

    private async void Write_Click(object sender, RoutedEventArgs e)
    {
        if (await WriteAsync()) DialogResult = true;
    }

    private void FindLabel_Click(object sender, RoutedEventArgs e)
    {
        var finder = new LabelFinderWindow(_design.CreateLabelFinder(_parameter.PromptString.Trim())) { Owner = this };
        if (finder.ShowDialog() != true || finder.Picked is null) return;
        _parameter.PromptString = finder.Picked;
        PromptBox.Focus();
        PromptBox.CaretIndex = PromptBox.Text.Length;
    }

    private void Parameter_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ReportParameterViewModel.PromptString)) _ = ShowLabelTextAsync();
    }

    /// <summary>The text of the prompt's label, in the language the design shows; nothing for a text that is no label.</summary>
    public async Task ShowLabelTextAsync()
    {
        int request = ++_labelRequest;
        string prompt = _parameter.PromptString.Trim();
        string? text = prompt.StartsWith('@') ? await _design.LabelTextAsync(prompt) : null;
        if (request != _labelRequest) return;                  // typed on meanwhile
        LabelText.Text = prompt.StartsWith('@')
            ? text is null ? "Not found in the label files." : $"\u201C{text}\u201D"
            : string.Empty;
    }
}
