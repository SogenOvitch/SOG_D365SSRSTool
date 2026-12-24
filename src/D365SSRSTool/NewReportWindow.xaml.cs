using System.ComponentModel;
using System.Windows;
using D365SSRSTool.Core.ViewModels;

namespace D365SSRSTool;

/// <summary>Asks for a report to create (<see cref="NewReportViewModel"/>) and creates it. DialogResult true: its file is written.</summary>
public partial class NewReportWindow : Window
{
    private readonly NewReportViewModel _report;

    public NewReportWindow(NewReportViewModel report)
    {
        InitializeComponent();
        DataContext = _report = report;
    }

    private async void Create_Click(object sender, RoutedEventArgs e)
    {
        if (await _report.CreateAsync()) DialogResult = true;
    }

    // Not while the engine writes it.
    protected override void OnClosing(CancelEventArgs e)
    {
        e.Cancel = _report.IsCreating;
        base.OnClosing(e);
    }
}
