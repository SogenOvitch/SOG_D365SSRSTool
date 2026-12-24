using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using D365SSRSTool.Contracts;
using D365SSRSTool.Core.Catalog;
using D365SSRSTool.Core.Design;
using D365SSRSTool.Core.Preview;
using D365SSRSTool.Core.ViewModels;
using WpfKit.Settings;

namespace D365SSRSTool;

public partial class App : Application
{
    private MainViewModel? _main;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var settings = JsonSettingsStore<AppSettings>.ForApp(AppSettings.AppName, AppSettings.OverrideVariable);
        var main = _main = new MainViewModel(new ExplorerViewModel());
        main.Design.InstalledFonts = [.. System.Windows.Media.Fonts.SystemFontFamilies.Select(f => f.Source).Order(StringComparer.OrdinalIgnoreCase)];

        var window = new MainWindow(main, settings);
        MainWindow = window;

        // --capture <file.png>: render the window once the reports are listed, save it, quit. For checking the UI
        // without a screen. With --open <report> [--design <name>] [--select <item>[,<item>...]] (the first alone, the others
        // Ctrl+clicked) [--select-area <x>,<y>,<width>,<height>] (a band, inches on the design) [--copy or --cut]
        // [--paste beside or <x>,<y>]... (the selection copied, pasted beside it or at a point) [--move <dx>,<dy>]
        // [--add-band PageHeader|PageFooter] [--remove-band PageHeader|PageFooter] [--part Page|PageHeader|Body|PageFooter]
        // [--size-part <part>,<dw>,<dh>]
        // [--arrange AlignLefts|AlignCenters|...|SameSize|SpaceAcross|SpaceDown|BringToFront|SendToBack]... (the selection arranged)
        // [--data <field or parameter>]
        // [--find <outline search>] [--find-data <report data search>] [--edit <property>[#<nth of that name>]=<value>] [--remove]
        // [--tablix Row|Column,Before|After[,Outside] or Row|Column,Delete] [--save]
        // [--edit-expression [--reference <search>] [--reference-category <title>]] (the expression editor's list searched, or one
        // of its categories shown; either opens the editor),
        // [--restore <dataset> or * [--write-restore]] (the dataset Restore computed, its changes saved as <name>-restore.png;
        // written instead with --write-restore),
        // [--parameter <name> [--parameter-set <property>=<value>]... [--write-parameter]] (the parameter dialog, saved as
        // <name>-parameter.png; written instead with --write-parameter),
        // [--merge-cells] [--split-cells] (the cells selected), [--add-text Text|Paragraph|Html=<value>]... (a piece added to the
        // textbox selected) [--split-text <start>,<length>] (part of its text made a piece of its own),
        // [--add-dataset DataProvider|Query|Enum,<source>[,<name>] [--show-new]] [--remove-dataset <name>] (what it changes, as
        // --restore, written with --write-restore; --show-new: the dialog that asks for it, saved as <name>-new.png),
        // [--add-parameter <name>[,<data type>]] (as --parameter) [--remove-parameter <name>] (written at once),
        // [--new-report <name>[,<model>] [--new-dataset DataProvider|Query|Enum,<source>[,<name>]] [--write-report]] (its dialog,
        // saved as <name>-new.png; created and opened instead with --write-report; before --open),
        // [--duplicate-design <name> [--write-duplicate]] (the dialog of a copy of the design shown, saved as
        // <name>-duplicate.png; written into the report instead with --write-duplicate),
        // [--drop <field or parameter>@<item or x,y>]... [--drop-hover <field, parameter or dataset>@<item or x,y>] (dropped from
        // the report data, or the drop target only shown),
        // [--add <kind>]... (one that asks what it shows is added with what its dialog starts with, but for
        // [--item-set <Name, DataSet or an ItemInput>=<value>]...; [--show-item]: its dialog saved as <name>-item.png instead,
        // as when it is refused; Table: as --drop-table),
        // [--drop-table <dataset>@<item or x,y> [--table-fields <field>,<field>...] [--table-name <name>] [--table-dataset <name>]
        // [--add-table]] (the dialog of a dataset dropped as a table, those ticked, saved as <name>-table.png; added with --add-table),
        // [--select-line <tablix>,Row|Column,<from>[,<to>]] (rows or columns of a tablix themselves, from 0, as a click on their bar),
        // [--group Row|Column,Parent|Before|After[,Header][,Footer] [--group-by <expression>] [--group-name <name>]] (a group at
        // the cell selected: added with --group-by, else its dialog saved as <name>-group.png), [--ungroup Row|Column[,Rows]],
        // [--select-group <group>] (a tablix group, as its node in the outline: --edit, --slot, --tablix, --group,
        // --total and --ungroup then act on it), [--total [Column,]Before|After] (a total row, or column, beside the group),
        // the report is opened and those selected first (--edit sets a property of the item selected as the properties panel
        // does; --edit-expression opens the expression editor; --save saves them, as Save does: point the packages folder at
        // a scratch copy); with --preview [--profile <name>] too, the preview is shown and
        // rendered first with random data, or with that data profile (--no-data: shown with no data chosen). Settings are
        // read and saved as usual: point D365SSRSTOOL_SETTINGS at a scratch file to leave yours alone, and
        // D365SSRSTOOL_PROFILES at a scratch folder for the profiles.
        string? capture = Argument(e.Args, "--capture");
        if (capture is not null)
        {
            window.Loaded += async (_, _) =>
            {
                await window.LoadTask;
                await OpenForCaptureAsync(main, window, e.Args);
                await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);   // let the design render
                window.SaveSnapshot(capture);
                if (Argument(e.Args, "--find-label") is { } label)
                    await CaptureLabelFinderAsync(main, window, label, Path.ChangeExtension(capture, null) + "-finder.png");
                if (_restoreToShow is { } restored)
                    await CaptureRestoreAsync(main, window, restored, Path.ChangeExtension(capture, null) + "-restore.png");
                if (_parameterToShow is { } parameter)
                    await CaptureParameterAsync(main, window, parameter, Path.ChangeExtension(capture, null) + "-parameter.png");
                if (_groupToShow is { } group)
                    await CaptureGroupAsync(main, window, group, Path.ChangeExtension(capture, null) + "-group.png");
                if (_itemToShow is { } item)
                    await CaptureItemAsync(window, item, Path.ChangeExtension(capture, null) + "-item.png");
                if (_tableToShow is { } tableToShow)
                    await CaptureTableAsync(window, tableToShow, Path.ChangeExtension(capture, null) + "-table.png");
                if (_duplicateToShow is { } duplicate)
                    await CaptureDuplicateAsync(window, duplicate, Path.ChangeExtension(capture, null) + "-duplicate.png");
                if (_newToShow is { } created)
                    await CaptureNewAsync(window, created, Path.ChangeExtension(capture, null) + "-new.png");
                window.CloseWithoutAsking();                     // edits not saved (no --save) are dropped
                Shutdown();
            };
        }

        window.Show();
    }

    // --find-label <text>: the label finder too, searched for <text>, saved beside the capture as <name>-finder.png.
    private async Task CaptureLabelFinderAsync(MainViewModel main, MainWindow window, string text, string path)
    {
        LabelFinderViewModel viewModel = main.Design.CreateLabelFinder(text);
        var finder = new LabelFinderWindow(viewModel) { Owner = window, WindowStartupLocation = WindowStartupLocation.Manual, Left = window.Left + 80, Top = window.Top + 80 };
        finder.Show();
        await viewModel.FindAsync();
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        D365SSRSTool.MainWindow.SaveSnapshot(finder, path);
        finder.Close();
    }

    // The restore computed by --restore without --write-restore: its changes dialog is saved beside the capture.
    private RestoreResponse? _restoreToShow;

    // The parameter of --parameter without --write-parameter: its dialog is saved beside the capture.
    private ReportParameterViewModel? _parameterToShow;

    // What --add asked for, answered with --item-set and added; with --show-item, or refused, its dialog is saved instead.
    private ItemDraftViewModel? _itemToShow;

    private void AddForCapture(DesignViewModel design, ItemDraft draft, string[] args)
    {
        var dialog = new ItemDraftViewModel(design, draft);
        foreach (string assignment in Arguments(args, "--item-set"))
        {
            int equals = assignment.IndexOf('=');
            if (equals <= 0) continue;
            string input = assignment[..equals].Trim(), value = assignment[(equals + 1)..];
            if (input.Equals("Name", StringComparison.OrdinalIgnoreCase)) dialog.Name = value;
            else if (input.Equals("DataSet", StringComparison.OrdinalIgnoreCase)) dialog.DataSet = value;
            else if (dialog.Inputs.FirstOrDefault(i => i.Input.ToString().Equals(input, StringComparison.OrdinalIgnoreCase)) is { } set) set.Text = value;
        }
        if (args.Contains("--show-item", StringComparer.OrdinalIgnoreCase) || !dialog.Add()) _itemToShow = dialog;
    }

    private void AddForCapture(DesignViewModel design, TableDraft draft, string[] args)
    {
        var dialog = new TableDraftViewModel(design, draft);
        if (Argument(args, "--table-dataset") is { } dataSet) dialog.DataSet = dataSet;
        if (Argument(args, "--table-name") is { } name) dialog.Name = name;
        if (Argument(args, "--table-fields") is { } fields) dialog.Tick(fields.Split(','));
        if (!args.Contains("--add-table", StringComparer.OrdinalIgnoreCase) || !dialog.Add()) _tableToShow = dialog;
    }

    private async Task CaptureItemAsync(MainWindow window, ItemDraftViewModel item, string path)
    {
        var dialog = new ItemWindow(item)
        {
            Owner = window, WindowStartupLocation = WindowStartupLocation.Manual, Left = window.Left + 80, Top = window.Top + 80,
        };
        dialog.Show();
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        D365SSRSTool.MainWindow.SaveSnapshot(dialog, path);
        dialog.Close();
    }

    // The table of --drop-table, or --add Table, without --add-table (or refused): its dialog, as set, is saved beside the capture.
    private TableDraftViewModel? _tableToShow;

    private async Task CaptureTableAsync(MainWindow window, TableDraftViewModel table, string path)
    {
        var dialog = new TableWindow(table)
        {
            Owner = window, WindowStartupLocation = WindowStartupLocation.Manual, Left = window.Left + 80, Top = window.Top + 80,
        };
        dialog.Show();
        await table.LoadHeaderTextsAsync();
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        D365SSRSTool.MainWindow.SaveSnapshot(dialog, path);
        dialog.Close();
    }

    // The copy of --duplicate-design without --write-duplicate: its dialog, named, is saved beside the capture.
    private DuplicateDesignViewModel? _duplicateToShow;

    private async Task CaptureDuplicateAsync(MainWindow window, DuplicateDesignViewModel duplicate, string path)
    {
        var dialog = new DuplicateDesignWindow(duplicate)
        {
            Owner = window, WindowStartupLocation = WindowStartupLocation.Manual, Left = window.Left + 80, Top = window.Top + 80,
        };
        dialog.Show();
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        D365SSRSTool.MainWindow.SaveSnapshot(dialog, path);
        dialog.Close();
    }

    // The group of --group without --group-by: its dialog, filled, is saved beside the capture.
    private (TablixGroupDraft Draft, bool Header, bool Footer, string? Name)? _groupToShow;

    private async Task CaptureGroupAsync(MainViewModel main, MainWindow window, (TablixGroupDraft Draft, bool Header, bool Footer, string? Name) group, string path)
    {
        var dialog = new GroupWindow(main.Design, group.Draft)
        {
            Owner = window, WindowStartupLocation = WindowStartupLocation.Manual, Left = window.Left + 80, Top = window.Top + 80,
        };
        dialog.Fill(null, group.Name, group.Header, group.Footer);
        dialog.Show();
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        D365SSRSTool.MainWindow.SaveSnapshot(dialog, path);
        dialog.Close();
    }

    // --parameter <name> [--parameter-set <property>=<value>]...: the parameter dialog too, those set (PromptString,
    // UserVisibility, AllowBlank, Nullable, MultiValue, DefaultValue: empty for none), saved as <name>-parameter.png.
    private async Task CaptureParameterAsync(MainViewModel main, MainWindow window, ReportParameterViewModel parameter, string path)
    {
        var dialog = new ParameterWindow(main.Design, parameter)
        {
            Owner = window, WindowStartupLocation = WindowStartupLocation.Manual, Left = window.Left + 80, Top = window.Top + 80,
        };
        dialog.Show();
        await dialog.ShowLabelTextAsync();
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        D365SSRSTool.MainWindow.SaveSnapshot(dialog, path);
        dialog.Close();
    }

    private static void SetParameterProperty(ReportParameterViewModel parameter, string assignment)
    {
        int equals = assignment.IndexOf('=');
        if (equals <= 0) return;
        string value = assignment[(equals + 1)..];
        switch (assignment[..equals].Trim().ToLowerInvariant())
        {
            case "promptstring": parameter.PromptString = value; break;
            case "uservisibility": parameter.UserVisibility = value; break;
            case "allowblank": parameter.AllowBlank = bool.Parse(value); break;
            case "nullable": parameter.Nullable = bool.Parse(value); break;
            case "multivalue": parameter.MultiValue = bool.Parse(value); break;
            case "defaultvalue":
                parameter.DefaultKind = value.Length == 0 ? ParameterDefaultKind.None : ParameterDefaultKind.Value;
                parameter.DefaultValue = value;
                break;
        }
    }

    // --restore without --write-restore: the changes dialog too, saved beside the capture as <name>-restore.png.
    private async Task CaptureRestoreAsync(MainViewModel main, MainWindow window, RestoreResponse restore, string path)
    {
        var dialog = new RestoreWindow(main.Design.Report!.Name, restore, main.Design.SaveBlocker)
        {
            Owner = window, WindowStartupLocation = WindowStartupLocation.Manual, Left = window.Left + 80, Top = window.Top + 80,
        };
        dialog.Show();
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        D365SSRSTool.MainWindow.SaveSnapshot(dialog, path);
        dialog.Close();
    }

    // --drop <field or parameter>@<item or x,y> (repeatable): dropped as from the report data, at the centre of the item
    // named or at x,y inches on the design; a field may be named <dataset>!<field>. --drop-hover: the same, only shown.
    private static (DataNode Node, double X, double Y)? DropArgument(DesignViewModel design, string text)
    {
        int at = text.LastIndexOf('@');
        if (at <= 0) return null;
        string name = text[..at], where = text[(at + 1)..];
        string? dataSet = null;
        if (name.IndexOf('!') is var bang and > 0) (dataSet, name) = (name[..bang], name[(bang + 1)..]);
        DataNode? node = design.Data.SelectMany(n => n.Children).FirstOrDefault(n =>
            n.Name.Equals(name, StringComparison.OrdinalIgnoreCase) && (dataSet is null || string.Equals(n.DataSet ?? "Parameters", dataSet, StringComparison.OrdinalIgnoreCase)))
            ?? (dataSet is null ? design.Data.FirstOrDefault(n => n.IsDataSet && n.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) : null);
        if (node is null) return null;
        string[] xy = where.Split(',');
        if (xy.Length == 2 && double.TryParse(xy[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double x)
            && double.TryParse(xy[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double y))
            return (node, x, y);
        if (design.Document?.FindItem(where) is { } item && design.Layout?.Find(item) is { } box)
            return (node, box.Rect.Normalized.X + box.Rect.Normalized.Width / 2, box.Rect.Normalized.Y + box.Rect.Normalized.Height / 2);
        return null;
    }

    private async Task OpenForCaptureAsync(MainViewModel main, MainWindow window, string[] args)
    {
        await NewReportForCaptureAsync(main, args);
        if (Argument(args, "--open") is not { } name) return;

        main.Explorer.SearchText = name;
        ReportEntry? report = main.Explorer.Reports.FirstOrDefault(r => r.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (report is null) return;
        main.Explorer.SelectedReport = report;
        await main.OpenTask;

        DesignViewModel design = main.Design;
        if (Argument(args, "--design") is { } designName)
            design.SelectedDesign = design.Designs.FirstOrDefault(d => d.Name.Equals(designName, StringComparison.OrdinalIgnoreCase)) ?? design.SelectedDesign;
        if (Argument(args, "--select") is { } selection)
        {
            // a,b,c: the first alone, the others Ctrl+clicked.
            string[] names = selection.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < names.Length; i++)
                if (design.Document?.FindItem(names[i]) is { } found) design.Select(found, i == 0 ? ItemSelection.Only : ItemSelection.Toggle);
        }
        if (Argument(args, "--select-area") is { } area && Numbers(area) is [var areaX, var areaY, var areaWidth, var areaHeight])
            design.SelectArea(new LayoutRect(areaX, areaY, areaWidth, areaHeight));
        // Copy or cut the selection, then paste it: beside it (Ctrl+V) or at x,y (the design's menu). The clipboard is left alone.
        string? copied = args.Contains("--cut", StringComparer.OrdinalIgnoreCase) ? design.CutSelection()
            : args.Contains("--copy", StringComparer.OrdinalIgnoreCase) ? design.CopySelection() : null;
        foreach (string paste in Arguments(args, "--paste"))
        {
            if (Numbers(paste) is [var pasteX, var pasteY]) design.Paste(copied, pasteX, pasteY);
            else design.Paste(copied);
        }
        if (Argument(args, "--move") is { } move && Numbers(move) is [var moveX, var moveY])
            design.Place(design.SelectedItems, moveX, moveY);
        foreach (string arrange in Arguments(args, "--arrange"))
            if (Enum.TryParse(arrange, true, out Arrangement how)) design.Arrange(how);
        // A tablix's body cells selected (<tablix>,<row0>,<column0>,<row1>,<column1>), a row or column sized
        // (<tablix>,row|column,<index>,<inches>), as its bars do.
        if (Argument(args, "--select-cells") is { } cells && cells.Split(',') is [var cellsTablix, .. var corners]
            && design.Document?.FindItem(cellsTablix) is { } selectTablix && corners.Select(int.Parse).ToArray() is [var r0, var c0, var r1, var c1])
            design.SelectCells(selectTablix, r0, c0, r1, c1);
        // A tablix's rows or columns themselves, as a click on their bars does: <tablix>,Row|Column,<from>[,<to>] (from 0).
        if (Argument(args, "--select-line") is { } line && line.Split(',') is [var lineTablix, var lineAxis, .. var ends] && ends.Length > 0
            && design.Document?.FindItem(lineTablix) is { } ofTablix && Enum.TryParse(lineAxis, true, out TablixAxis lineOn))
            design.SelectLines(ofTablix, lineOn, int.Parse(ends[0]), int.Parse(ends[^1]));
        if (Argument(args, "--size-band") is { } sizeBand && sizeBand.Split(',') is [var bandTablix, var bandAxis, var bandIndex, var bandDelta]
            && design.Document?.FindItem(bandTablix) is { } sizeTablix && Enum.TryParse(bandAxis, true, out TablixAxis axis)
            && Numbers(bandDelta) is [var bandInches])
            design.SizeTablixBand(sizeTablix, axis, int.Parse(bandIndex), bandInches);
        // The page setup and the bands: a page header or footer added or removed, a part selected (--edit then sets its
        // properties), a band sized by <part>,<dw>,<dh> in inches.
        if (Argument(args, "--add-band") is { } addBand && Enum.TryParse(addBand, true, out DesignPart added)) design.AddBand(added);
        if (Argument(args, "--remove-band") is { } removeBand && Enum.TryParse(removeBand, true, out DesignPart removed)) design.RemoveBand(removed);
        if (Argument(args, "--part") is { } partName && Enum.TryParse(partName, true, out DesignPart part)) design.SelectedPart = part;
        if (Argument(args, "--select-group") is { } groupSelected) design.SelectGroup(groupSelected);
        if (Argument(args, "--size-part") is { } sizePart && sizePart.Split(',', 2) is [var sizedName, var deltas]
            && Enum.TryParse(sizedName, true, out DesignPart sized) && Numbers(deltas) is [var deltaWidth, var deltaHeight])
            design.SizePart(sized, deltaWidth, deltaHeight);
        if (Argument(args, "--data") is { } data)
            design.SelectedData = design.Data.SelectMany(n => n.Children).FirstOrDefault(n => n.Name.Equals(data, StringComparison.OrdinalIgnoreCase));
        ChangeTextForCapture(design, args);
        // The bottom pane: a slot chosen by its key (Font/FontSize, Border/TopBorder Color) and its value applied to the selection.
        foreach (string slot in Arguments(args, "--slot"))
            if (slot.IndexOf('=') is > 0 and var equals && design.ExpressionSlots.FirstOrDefault(s => s.Key == slot[..equals]) is { } chosen)
            {
                design.SelectedSlot = chosen;
                design.ExpressionDraft = slot[(equals + 1)..];
                design.ApplyExpressionDraft();
            }
        foreach (string edit in Arguments(args, "--edit"))
        {
            int equals = edit.IndexOf('=');
            if (equals <= 0) continue;
            string[] named = edit[..equals].Split('#');
            int nth = named.Length > 1 && int.TryParse(named[1], out int n) ? n : 1;
            if (design.Properties.Where(p => p.Name.Trim().Equals(named[0], StringComparison.OrdinalIgnoreCase)).ElementAtOrDefault(nth - 1) is { } row)
                design.EditProperty(row, edit[(equals + 1)..]);
        }
        window.AsksWhatToAdd = false;
        design.ItemRequested += (_, draft) => AddForCapture(design, draft, args);
        design.TableRequested += (_, draft) => AddForCapture(design, draft, args);
        foreach (string kind in Arguments(args, "--add")) design.AddItem(kind);
        if (Argument(args, "--add") is not null) window.ShowAdded();
        if (args.Contains("--remove", StringComparer.OrdinalIgnoreCase)) design.RemoveSelected();
        foreach (string command in Arguments(args, "--tablix")) D365SSRSTool.MainWindow.RunTablixCommand(design, command);
        if (Argument(args, "--group") is { } groupCommand && D365SSRSTool.MainWindow.ParseGroupCommand(groupCommand) is { } groupKind
            && design.NewGroupDraft(groupKind.Axis, groupKind.Placement) is { } draft)
        {
            bool header = groupCommand.Contains(",Header", StringComparison.OrdinalIgnoreCase), footer = groupCommand.Contains(",Footer", StringComparison.OrdinalIgnoreCase);
            if (Argument(args, "--group-by") is { } groupBy)
                design.AddTablixGroup(new TablixGroupSpec(groupKind.Axis, groupKind.Placement, Argument(args, "--group-name") ?? draft.Name, groupBy, header, footer));
            else _groupToShow = (draft, header, footer, Argument(args, "--group-name"));
        }
        if (Argument(args, "--total") is { } total)
            await design.AddTablixTotalAsync(total.StartsWith("Column", StringComparison.OrdinalIgnoreCase) ? TablixAxis.Column : TablixAxis.Row,
                                             before: total.EndsWith("Before", StringComparison.OrdinalIgnoreCase));
        if (Argument(args, "--ungroup") is { } ungroup)
            design.DeleteTablixGroup(ungroup.StartsWith("Column", StringComparison.OrdinalIgnoreCase) ? TablixAxis.Column : TablixAxis.Row,
                                     withRows: ungroup.Contains(",Rows", StringComparison.OrdinalIgnoreCase) || ungroup.Contains(",Columns", StringComparison.OrdinalIgnoreCase));

        foreach (string drop in Arguments(args, "--drop"))
            if (DropArgument(design, drop) is { } dropped) design.DropData(dropped.Node, dropped.X, dropped.Y);
        if (Argument(args, "--drop-hover") is { } hover && DropArgument(design, hover) is { } hovered)
            window.ShowDropTarget(design.DropTarget(hovered.Node, hovered.X, hovered.Y));
        if (Argument(args, "--drop-table") is { } table && DropArgument(design, table) is { Node.IsDataSet: true } tableAt)
            design.DropData(tableAt.Node, tableAt.X, tableAt.Y);                // asked for its fields (AddForCapture), or refused in the status bar
        if (args.Contains("--edit-expression", StringComparer.OrdinalIgnoreCase) || Argument(args, "--reference") is not null || Argument(args, "--reference-category") is not null)
        {
            await window.ShowExpressionEditorAsync();
            if (Argument(args, "--reference") is { } search) design.Reference.Search = search;
            if (Argument(args, "--reference-category") is { } title) design.Reference.SelectedCategory = design.Reference.Categories.FirstOrDefault(c => c.Title == title);
        }
        if (args.Contains("--save", StringComparer.OrdinalIgnoreCase)) await design.SaveAsync();
        if (Argument(args, "--restore") is { } restore && await design.ComputeRestoreAsync(restore == "*" ? null : restore) is { Succeeded: true } computed)
        {
            if (args.Contains("--write-restore", StringComparer.OrdinalIgnoreCase)) await design.SaveRestoreAsync(computed);
            else _restoreToShow = computed;
        }
        if (Argument(args, "--parameter") is { } parameterName && design.ParameterProperties(parameterName) is { } parameter)
        {
            foreach (string assignment in Arguments(args, "--parameter-set")) SetParameterProperty(parameter, assignment);
            if (args.Contains("--write-parameter", StringComparer.OrdinalIgnoreCase)) await design.SaveParameterAsync(parameter.ToRequest());
            else _parameterToShow = parameter;
        }
        await ChangeDataForCaptureAsync(design, args);
        if (Argument(args, "--duplicate-design") is { } copyName)
        {
            if (args.Contains("--write-duplicate", StringComparer.OrdinalIgnoreCase)) await design.DuplicateDesignAsync(copyName);
            else _duplicateToShow = new DuplicateDesignViewModel(design) { Name = copyName };
        }
        if (design.ShowLabelText) await design.RefreshLabelsAsync();
        if (Argument(args, "--find") is { } find)
        {
            design.OutlineSearch.Text = find;
            design.OutlineSearch.NextCommand.Execute(null);
        }
        if (Argument(args, "--find-data") is { } findData)
        {
            window.ShowDataTab();
            design.DataSearch.Text = findData;
            design.DataSearch.NextCommand.Execute(null);
        }
        PreviewProfileViewModel profiles = main.Preview.Data;
        if (Argument(args, "--profile") is { } profile)
            profiles.SelectedChoice = profiles.Choices.FirstOrDefault(c => c.Title == profile) ?? profiles.SelectedChoice;
        else if (args.Contains("--preview", StringComparer.OrdinalIgnoreCase) && !args.Contains("--no-data", StringComparer.OrdinalIgnoreCase))
            profiles.SelectedChoice = profiles.Choices[0];       // random data, as the user would choose it
        if (args.Contains("--preview", StringComparer.OrdinalIgnoreCase))
        {
            main.Preview.IsVisible = true;           // showing it renders; when it was shown already, opening the report did
            await main.Preview.LastRefresh;
        }
    }

    /// <summary>Stops the engine process with the app.</summary>
    protected override void OnExit(ExitEventArgs e)
    {
        _main?.Dispose();
        base.OnExit(e);
    }

    /// <summary>Every value of a switch given more than once.</summary>
    // "1.5,2": the numbers of a switch, invariant culture; empty when one is not a number.
    private static double[] Numbers(string text)
    {
        string[] parts = text.Split(',');
        var numbers = new double[parts.Length];
        for (int i = 0; i < parts.Length; i++)
            if (!double.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out numbers[i])) return [];
        return numbers;
    }

    private static IEnumerable<string> Arguments(string[] args, string name)
    {
        for (int i = 0; i + 1 < args.Length; i++)
            if (args[i].Equals(name, StringComparison.OrdinalIgnoreCase)) yield return args[i + 1];
    }

    private static string? Argument(string[] args, string name)
    {
        int index = Array.FindIndex(args, a => a.Equals(name, StringComparison.OrdinalIgnoreCase));
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }
}
