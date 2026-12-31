using System.IO;
using System.Windows;
using System.Windows.Threading;
using D365SSRSTool.Contracts;
using D365SSRSTool.Core.ViewModels;

namespace D365SSRSTool;

/// <summary>
/// The capture switches of what is added to a report, or created: <c>--merge-cells</c>, <c>--split-cells</c>,
/// <c>--add-text</c>, <c>--split-text</c>, <c>--add-dataset</c>, <c>--remove-dataset</c>, <c>--add-parameter</c>,
/// <c>--remove-parameter</c> and <c>--new-report</c> (described with the others in <c>App.xaml.cs</c>).
/// </summary>
public partial class App
{
    // The dialog of --new-report or --add-dataset without its --write: saved beside the capture.
    private Window? _newToShow;

    private static void ChangeTextForCapture(DesignViewModel design, string[] args)
    {
        if (args.Contains("--merge-cells", StringComparer.OrdinalIgnoreCase)) design.MergeCells();
        if (args.Contains("--split-cells", StringComparer.OrdinalIgnoreCase)) design.SplitCells();
        foreach (string piece in Arguments(args, "--add-text"))
            if (piece.IndexOf('=') is > 0 and var equals)
                design.AddText(piece[(equals + 1)..], newParagraph: piece.StartsWith("Paragraph", StringComparison.OrdinalIgnoreCase), html: piece.StartsWith("Html", StringComparison.OrdinalIgnoreCase));
        if (Argument(args, "--split-text") is { } split && Numbers(split) is [var start, var length])
        {
            design.SelectedSlot ??= design.ExpressionSlots.FirstOrDefault(s => s.Name.StartsWith("Value", StringComparison.Ordinal));
            design.SplitText((int)start, (int)length);
        }
    }

    // <kind>,<source>[,<name>]: DataProvider, Query or Enum.
    private static async Task FillAsync(NewDataSetViewModel dataSet, string text)
    {
        string[] parts = text.Split(',');
        dataSet.Kind = DataSetKind.All.FirstOrDefault(k => k.SourceType.Contains(parts[0], StringComparison.OrdinalIgnoreCase)) ?? dataSet.Kind;
        if (parts.Length > 1) dataSet.Source = parts[1];
        if (parts.Length > 2) dataSet.Name = parts[2];
        await dataSet.SearchAsync();
    }

    private async Task ChangeDataForCaptureAsync(DesignViewModel design, string[] args)
    {
        bool write = args.Contains("--write-restore", StringComparer.OrdinalIgnoreCase);
        async Task ShowOrWriteAsync(RestoreResponse? computed)
        {
            if (computed is not { Succeeded: true }) return;
            if (write) await design.SaveRestoreAsync(computed);
            else _restoreToShow = computed;
        }

        foreach (string added in Arguments(args, "--add-dataset"))
        {
            NewDataSetViewModel dataSet = design.CreateNewDataSet();
            await FillAsync(dataSet, added);
            if (dataSet.Problem() is not null || args.Contains("--show-new", StringComparer.OrdinalIgnoreCase)) _newToShow = new NewDataSetWindow(dataSet);
            else await ShowOrWriteAsync(await design.ComputeAddDataSetAsync(dataSet.ToDataSet()));
        }
        foreach (string removed in Arguments(args, "--remove-dataset")) await ShowOrWriteAsync(await design.ComputeRemoveDataSetAsync(removed));

        if (Argument(args, "--add-parameter") is { } name)
        {
            // <name>[,<data type>]
            ReportParameterViewModel parameter = design.CreateNewParameter();
            string[] parts = name.Split(',');
            parameter.Name = parts[0];
            if (parts.Length > 1) parameter.DataType = parts[1];
            foreach (string assignment in Arguments(args, "--parameter-set")) SetParameterProperty(parameter, assignment);
            if (args.Contains("--write-parameter", StringComparer.OrdinalIgnoreCase)) await design.SaveParameterAsync(parameter.ToRequest());
            else _parameterToShow = parameter;
        }
        if (Argument(args, "--remove-parameter") is { } unwanted) await design.RemoveParameterAsync(unwanted);
    }

    // --new-report <name>[,<model>] [--new-dataset <kind>,<source>[,<name>]] [--write-report]
    private async Task NewReportForCaptureAsync(MainViewModel main, string[] args)
    {
        if (Argument(args, "--new-report") is not { } name) return;
        NewReportViewModel report = await main.CreateNewReportAsync();
        string[] parts = name.Split(',');
        report.Name = parts[0];
        if (parts.Length > 1) report.Model = report.Models.FirstOrDefault(m => m.Name.Equals(parts[1], StringComparison.OrdinalIgnoreCase)) ?? report.Model;
        if (Argument(args, "--new-dataset") is { } dataSet) await FillAsync(report.DataSet, dataSet);
        else report.HasDataSet = false;
        if (args.Contains("--write-report", StringComparer.OrdinalIgnoreCase) && await report.CreateAsync()) await main.ShowCreatedAsync(report.Created!, report.Notice);
        else _newToShow = new NewReportWindow(report);
    }

    private async Task CaptureNewAsync(MainWindow window, Window dialog, string path)
    {
        dialog.Owner = window;
        dialog.WindowStartupLocation = WindowStartupLocation.Manual;
        (dialog.Left, dialog.Top) = (window.Left + 80, window.Top + 80);
        dialog.Show();
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        D365SSRSTool.MainWindow.SaveSnapshot(dialog, path);
        dialog.Close();
    }
}
