# D365SSRSTool

A desktop designer for the **SSRS reports of Dynamics 365 Finance & Operations**: open a report, change its design,
see the result rendered beside it in seconds, and deploy it. Without opening Visual Studio, and without printing from
D365 to find out whether a column is wide enough.

It works directly on the report files of your packages folder (`AxReport` XML). What it saves is what Visual Studio
would open, and only what you changed is different in source control.

---

## Demo

**Design on the left, live preview on the right.** The preview renders the design as it is being edited, here with a
data profile: rows typed once, kept, and reused at each render.

![A sales confirmation: its design beside the preview rendered with sample data](screenshots/preview-with-data.png)

**No data at hand? Random data does.** Every field gets a value of its type, so any report can be previewed right away,
barcodes and page breaks included.

![A bill of lading: its design beside the preview rendered with random data](screenshots/design-and-preview.png)

**The data is yours to edit.** Give the rows of a dataset in a grid, set the parameters, or import what a real report
run used.

![The rows of a dataset edited above the rendered page](screenshots/data-profile.png)

**See where a field is used.** Select a field or a parameter: everything that reads it turns green on the design. The
list counts the uses of each one, and shows those that nothing uses.

![A field selected in the report data, with the cells that use it highlighted in green](screenshots/field-usage.png)

**Expressions with help beside them.** Fields, parameters and labels to insert, the values of every dataset, and the whole
SSRS function reference with a search.

![The expression editor with the function reference](screenshots/expression-editor.png)

**Tables edited as tables.** Select a row, a column, a range of cells or a group, and change it from the properties
panel.

![A row of a table selected, with its properties](screenshots/tablix-row.png)

**Text formatted word by word, or written in HTML.** A customer's name in bold inside a sentence, a list and a link typed as
HTML with the tags listed beside it, and merged cells over the columns of the table.

![A letter with formatted text, HTML and merged table headers, beside its preview](screenshots/formatted-text.png)

**New reports, without opening Visual Studio.** Choose the model and the first dataset, and start designing. A dataset added
later shows what it brings before anything is written.

| Create a report | Add a dataset |
|---|---|
| ![The New report dialog, searching the data provider classes](screenshots/new-report.png) | ![The fields and parameters a new dataset brings](screenshots/add-dataset.png) |

**Labels, groups and tables in a few clicks.**

| Find a label | Add a group | Turn a dataset into a table |
|---|---|---|
| ![Label search](screenshots/find-labels.png) | ![Add a group](screenshots/add-group.png) | ![Dataset as a table](screenshots/dataset-as-table.png) |

---

## Table of contents

- [Features](#features)
- [Requirements](#requirements)
- [Installation](#installation)
  - [1. Download the tool](#1-download-the-tool)
  - [2. First start](#2-first-start)
  - [3. Optional: the SOG_SSRS model](#3-optional-the-sog_ssrs-model)
  - [Update or uninstall](#update-or-uninstall)
  - [Build from the source](#build-from-the-source)
- [Using the tool](#using-the-tool)
  - [Find a report](#find-a-report)
  - [Unified developer environment](#unified-developer-environment)
  - [Create a report](#create-a-report)
  - [Edit the design](#edit-the-design)
  - [Text, paragraphs and HTML](#text-paragraphs-and-html)
  - [Tables, groups and totals](#tables-groups-and-totals)
  - [Expressions and labels](#expressions-and-labels)
  - [Preview](#preview)
  - [Preview with real data](#preview-with-real-data)
  - [Datasets and parameters](#datasets-and-parameters)
  - [Save](#save)
  - [Deploy](#deploy)
  - [Keyboard and mouse](#keyboard-and-mouse)
- [Files and settings](#files-and-settings)
- [How it works](#how-it-works)
- [Limitations](#limitations)
- [Troubleshooting](#troubleshooting)
- [Third-party components](#third-party-components)
- [License](#license)

---

## Features

- **Report explorer**: every report of the packages folder, filtered by model and by name, and **New report** to create one.
- **Design editor**: move, size, align, copy and paste items, with snap lines and full undo/redo. Page setup, page header
  and footer included.
- **Everything the toolbox has except the map**: textbox, line, rectangle, image, table, matrix, list, chart, data bar,
  sparkline, gauge, indicator and subreport.
- **Drag and drop from the report data**: a field onto a cell, a field as a new column, a whole dataset as a table.
- **Tables**: insert and delete rows and columns, merge and split cells, row and column groups, totals, sorting and filters,
  repeated header rows.
- **Formatted text**: several paragraphs in a textbox, a word in bold or in another colour, and HTML rendered as formatted text.
- **Images**: from a file, a field of the report or an address, shown in the design and in the preview.
- **Links to D365 forms**: the drill-through functions, listed with their arguments.
- **Labels**: shown as their text in the language you pick, and searched from the expression editor.
- **Preview**: pages rendered by Microsoft's own report engine, with random, typed or captured data. Saved as PDF on
  request.
- **Datasets and parameters**: add and remove them, and Restore (rebuild the fields and parameters from the data provider
  class), as in Visual Studio.
- **Careful saves**: only the design you edited is written, checked against the report schema first, and read back after.
- **Deploy** to the report server of the machine.
- **Unified developer environment** (UDE, preview of the support): your models and Microsoft's packages read from their two
  folders, for creating, designing and previewing reports.

## Requirements

| To... | You need |
|---|---|
| Browse and edit report designs | Windows and access to a packages folder (`PackagesLocalDirectory`) |
| Preview, save, create a report, change datasets, deploy | A one-box development environment (devbox) with Visual Studio 2022 or later and its Finance & Operations development tools |
| Deploy | The *SQL Server Reporting Services* service running on that machine, and usually the tool started as administrator |
| Preview, save, create a report, change datasets on a unified developer environment | Visual Studio 2022 with its Finance & Operations development tools, and the metadata downloaded. See [Unified developer environment](#unified-developer-environment) |
| Build the tool | The devbox above, plus the [.NET 10 SDK](https://dotnet.microsoft.com/download) and the .NET Framework 4.8 developer pack (part of Visual Studio's *.NET desktop development* workload) |

The published tool brings its own .NET runtime and its own report rendering engine (Microsoft's ReportViewer): there is no
Reporting Services to install for the preview.

## Installation

On the devbox. There is no installer, and nothing is written to the registry.

### 1. Download the tool

1. Download `D365SSRSTool-<version>.zip` from the
   [latest release](https://github.com/SogenOvitch/SOG_D365SSRSTool/releases/latest). To build it yourself instead, see
   [Build from the source](#build-from-the-source).
2. Before extracting, right-click the zip, *Properties*, tick **Unblock**, *OK*. Otherwise Windows treats each file as
   coming from the internet, and may refuse to run the script of step 3.
3. Extract it where you like, for example in `C:\Tools`. You get one folder, which is the whole tool:

| In `D365SSRSTool` | What it is |
|---|---|
| `D365SSRSTool.exe` | The application, in one file |
| `engine\` | The rendering engine. Keep it beside the exe |
| `xpp\` | The optional SOG_SSRS model and its install script (step 3) |
| `LICENSE`, `licenses\` | The licences of the tool and of the components it ships |

### 2. First start

1. Start `D365SSRSTool.exe`. It is not signed: if Windows SmartScreen stops it, choose *More info*, then *Run anyway*.
2. Check **Packages folder**, at the top left. It is detected on a devbox (`C:\AOSService\PackagesLocalDirectory` or
   `K:\AosService\PackagesLocalDirectory`); otherwise use **Browse...**.
3. Type part of a report name in **Search**, and click the report.
4. Tick **Preview**, then choose **Random data** in the **Data** list. The first preview of a session loads the D365
   metadata and takes longer than the next ones.

### 3. Optional: the SOG_SSRS model

Install this only to [preview with real data](#preview-with-real-data). SOG_SSRS is a small X++ model with one class,
`SOG_ReportDataCapture`, which saves the data a report run used into a file the tool can import. It changes no standard
object and adds no table.

In PowerShell as administrator, from the tool's folder (or from the root of the repository):

```powershell
.\xpp\install-SOG_SSRS.ps1 -Mode Copy
iisreset
```

The script copies the model into the packages folder and compiles it. `iisreset` restarts D365 on the machine, so that it
loads the model: no database synchronization is needed.

| Option | Effect |
|---|---|
| `-Mode Copy` | Copies the model into the packages folder |
| `-Mode Link` | Default. Links the packages folder to this folder instead: for changing the X++ code. Do not move or delete the folder afterwards |
| `-PackagesFolder <path>` | Another packages folder than the detected one |
| `-Uninstall` | Removes the model |

To see the model in Visual Studio: *Dynamics 365 > Model management > Refresh models*. For a test or sandbox environment,
create a deployable package from Visual Studio or your build pipeline, as for any other model.

### Update or uninstall

The version is in the title of the window.

- **Update**: close the tool, delete its folder and extract the new zip in its place. Settings and data profiles are kept
  elsewhere. For the model: `.\xpp\install-SOG_SSRS.ps1 -Uninstall`, install it again, then `iisreset`.
- **Uninstall**: delete the tool's folder and the [settings](#files-and-settings). For the model:
  `.\xpp\install-SOG_SSRS.ps1 -Uninstall`, then `iisreset`.

### Build from the source

```powershell
git clone https://github.com/SogenOvitch/SOG_D365SSRSTool.git
cd SOG_D365SSRSTool
.\publish.ps1
```

This creates the tool in the `publish` folder. `.\publish.ps1 -Zip` also writes the zip of a release, in `artifacts`.

- PowerShell refuses to run the script? Start it with
  `powershell -ExecutionPolicy Bypass -File .\publish.ps1`.
- *"The Finance and Operations tools for Visual Studio were not found"*: see [Troubleshooting](#troubleshooting).

## Using the tool

### Find a report

Choose a model or type part of a name; the list follows. A report may hold several designs: pick one in **Design**.
**Duplicate...** copies the design shown under a new name in the same report, to start a variant.

The **Outline** tab lists the items of the design, and **Report data** its datasets, fields and parameters. Selecting a
field or a parameter highlights in green the items that use it.

### Unified developer environment

On a UDE, D365 runs in the cloud and the metadata is in two folders of your machine: your models, and Microsoft's packages.
**Environment**, at the top left, says which setup the tool uses:

| Environment | What it reads |
|---|---|
| **Automatic** (default) | The packages folder of a devbox. Only if there is none, the UDE Visual Studio is configured for |
| **Development box** | One packages folder, never a UDE |
| **Unified (UDE)** | The two folders, also on a machine that has a devbox's packages folder |

**Your models** and **Microsoft packages** come from Visual Studio's configuration. To use other folders, type or browse to
them; to come back to the configuration, empty the field and press Enter.

- The support has been tested with the two folders on a devbox, not yet on a real UDE.
- There is no report server on the machine, so **Deploy...** is hidden: deploy your model from Visual Studio.
- The fields of a query dataset are read from the metadata, as there is no D365 on the machine to ask. Two differences with a
  devbox:
  - a field whose configuration key is off in your D365 is listed all the same: do not use it in the report;
  - a composite query cannot be read.
- The two folders are shown to the tool as one, made of links, in `%LOCALAPPDATA%\D365SSRSTool\links`. To delete it, use
  `cmd /c rmdir /s /q "%LOCALAPPDATA%\D365SSRSTool\links"`, which removes the links and leaves the packages alone.

### Create a report

**New report...**, above the list, asks for:

- the **model** it goes into, among those that can be changed, and its **name**;
- the name of its **design** and its page (A4 or Letter);
- its first **dataset**, unless you untick it: a data provider class and its table, a query or an enum. Type part of the name
  and pick one from the list. More datasets can be added later.

The report file is written into the model and opened. Drag the dataset from **Report data** onto the design to start with a
table. To build the report with its model, add it to a Visual Studio project from the Application Explorer.

### Edit the design

- Click an item to select it, then drag it, or drag its handles. Ctrl+click, or a rectangle drawn from an empty place,
  selects several.
- The **Properties** panel edits the values that are underlined. With several items selected, it shows what they share and
  changes them all.
- **Add** puts a new item in the selected rectangle, below the selected item, or at the top of the selected page header or
  footer, else of the body. Items that show data ask what they should show first.
- **Add**, then **Image**, asks where the picture comes from: *Embedded* (a PNG, JPEG, GIF or BMP file, stored in the report),
  *Database* (a field, such as the company logo) or *External* (an address). To replace the picture of an image, right-click it
  and choose **Image from a file...**.
- The page header, footer or body grows to hold what is added, moved or sized past its edge, as in Visual Studio. The status
  bar says so, and whether the body still fits the page. To put an item in another band, cut it, select the band and paste.
- **Name** renames an item, and the expressions that use its name are changed with it. **ToggleItem** lets a click on a textbox
  show or hide the item. *Keep together*, page breaks, *Can grow* and *Hide duplicates* are there too.
- Colours, fonts, weights, alignments and number formats are chosen from a list, or typed.
- Drag a field or a parameter from **Report data** onto a textbox, or onto an empty place for a new textbox. Drop a field
  on the edge of a table cell for a new column. Drop a dataset onto the body for a new table.
- Right-click for the rest: copy and paste, align, same size, even spacing, bring to front, page header and footer.
- **Page** in the Outline has the paper size, margins and columns. The dashed line on the design is the page width: it
  turns red when the body no longer fits.

### Text, paragraphs and HTML

A textbox can hold several texts, each with its own font, colour and format. Right-click it, then **Add text**:

- **In this paragraph**: after the text that is there, on the same line;
- **New paragraph**: on a line of its own;
- **HTML placeholder**: a text whose value is HTML, shown formatted.

To format one word, edit the text, select the word and choose **Split text**: it becomes a text of its own. The properties panel
lists every text, with a cross to remove it.

**HTML** is a choice of **MarkupType**, for any text: its value can be typed or come from a field. While you edit it, the list on
the right has the tags the report server knows: bold, italic, underline, colour and font, links, headings, lists, paragraphs.
Other tags are ignored, and HTML with a mistake in it is shown as it is typed. Lists, headings and alignment need the HTML to be
the only text of the textbox.

**Label**, also on each text, is what the design shows in place of a long expression. It does not print.

### Tables, groups and totals

Select a cell: bars appear above and beside its table. A click on a bar selects the row or column itself, a double click
its cells, and the corner square the table. Drag the edge of a bar to size it.

Right-click a cell to:

- insert or delete a row or column, inside or outside the group it belongs to;
- merge the cells selected (Shift+click extends the selection), or split a merged one. Merged cells keep the content of the first;
- add a group around or beside it, with a header and footer row, or delete one;
- add a total row or column: numeric columns are summed, with the number format of the field.

Groups are also in the Outline. Their properties include sorting, filters, page breaks, visibility and variables. The rows
themselves have *Repeat on new page*, *Keep with group* and *Keep together* (a page break does not split the row): what has
to change with them does, and the status bar says what.

A table as a whole is sorted and filtered the same way: select it, then use *Add sort* and *Add filter* in its properties. The
value of a filter takes the type of the field it is compared with. **Value type** changes it: a number compared with a text
stops the report.

### Expressions and labels

The pane under the design lists every property of the selection that accepts an expression. Pick one, choose **Edit**, and
**Apply** (Ctrl+Enter). While editing, **Field**, **Parameter** and **Label** insert a reference, and the list on the right
explains each entry and inserts it with a double click. Besides the functions, it has:

- the parameters and variables of the report, and the fields of the dataset the item uses;
- **Datasets**: the values of every dataset, for an item that uses another one or none. They come as a sum or a first value,
  with the name of their dataset;
- **Links to D365**: the drill-through functions, for the **Hyperlink** of a textbox. *Any menu item* opens the menu item you
  name; the others open the form of one kind of record (a customer, a voucher...) and are in the Application Suite, which the
  model of the report has to reference.

Drag the bar between the expression and the list to share the width: what the list gains goes to the explanations. The width is
kept for the next time.

**...** beside **Label** (or F4) searches the labels by text or by id.

**Label text** shows labels as their text, in the language chosen beside it; untick it to see their ids.

### Preview

Tick **Preview**, and choose what to render with in **Data**:

- **Random data**: a value of the right type for every field, for as many **Rows** as you ask.
- **A data profile**: your own values. Open **Datasets**, type the rows, or start from the random ones with **Keep the last
  render's rows**. Set the report parameters under **Parameters**. Give a **Name**, then **Save**.

The preview follows the design: every edit is rendered, saved or not. **Save PDF...** keeps the result, **Import...** and
**Export...** share a profile with a colleague, and **Notes** lists what the engine reported.

Images at an address (*External*) are fetched from it, with your Windows sign-in if the server asks for one. A server that does
not answer within 10 seconds is skipped: its images show a red cross.

<details>
<summary>Format of a profile file</summary>

```json
{
  "Format": 1,
  "Report": "CustAccountStatementExt",
  "Name": "One customer",
  "Rows": 2,
  "Parameters": [ { "Name": "FromDate", "Value": "2026-10-01" } ],
  "DataSets": [
    { "Name": "CustAccountStatementExtDS",
      "Columns": [ "CustTable_AccountNum", "CustTrans_TransDate", "CustTrans_Debit" ],
      "Rows": [ [ "US-001", "2026-10-03", "1250.00" ] ] }
  ]
}
```

Columns are the field names used in expressions (`Fields!Name.Value`). Values are text: `1234.5`, `2026-12-31` or
`2026-12-31T08:30:00`, `true`/`false`, Base64 for images. An empty cell is no value, and a dataset that is not listed gets
random rows.

</details>

### Preview with real data

With the [SOG_SSRS model](#3-optional-the-sog_ssrs-model) installed:

1. In D365, print the report to screen and **keep the viewer open**: D365 deletes the data when it closes.
2. In another tab, open `<your environment URL>/?mi=SysClassRunner&cls=SOG_ReportDataCapture`. Running classes this way
   may require the *System administrator* role.
3. Confirm the data provider proposed: the one of your last report. The browser downloads
   `<data provider>.capture.json`.
4. In the tool, open the same report, choose **Import...** in the preview, and pick the file. It becomes a data profile.

This works for the document reports (invoices, confirmations, packing slips...), whose data D365 prepares before printing.
For the others, fill in **Report to run** at step 3 (`Report.Design`): the class asks for the parameters and runs the data provider
itself.

> [!WARNING]
> A captured file holds real business data. Keep it out of source control, and share it as you would the printed report.

### Datasets and parameters

Right-click in **Report data**:

- **Restore...** rebuilds the fields and parameters of a dataset from its data provider class, query or enum, after the X++ code
  changed. The tool lists what would be added, removed or changed, and writes nothing until you accept. It reads a lot of
  metadata: the first one of a session can take a few minutes.
- **Add dataset...** asks what it reads, then shows the fields and parameters it brings before writing them.
- **Remove...** (on a dataset) takes the parameters only it used away with it. A dataset that a design or a parameter still
  uses is not removed: the tool says which one.
- **Properties of...** (on a parameter) edits its prompt, visibility, default value, and whether it accepts blank, null
  or several values.
- **Add parameter...** and **Remove...** (on a parameter): a parameter still used by a design or a dataset stays.

These changes are written into the report file at once: they are not part of undo. A **query** is read through D365, as in Visual
Studio: D365 has to run on the machine. Data provider classes and enums do not need it.

### Save

**Save** (Ctrl+S) writes the design into its report file. It is refused, and nothing is changed, when:

- the model does not allow customization. The standard Microsoft reports can be edited and previewed, but not saved: duplicate
  the report into your own model first;
- the file changed since it was opened, for example in Visual Studio;
- the edits would make the report invalid.

A report open in Visual Studio at the same time has to be reloaded there to show the changes.

### Deploy

**Deploy...** generates the report as the Visual Studio build does, and replaces it on the report server of the machine. It asks
first, saves pending edits, and deploys every design of the report. D365 on the same machine prints the new version from
then on.

### Keyboard and mouse

| Keys | Action |
|---|---|
| Ctrl+S | Save |
| Ctrl+Z, Ctrl+Y | Undo, redo |
| Ctrl+C, Ctrl+X, Ctrl+V | Copy, cut, paste items |
| Ctrl+F | Search the outline or the report data |
| Arrows, Shift+arrows | Move, size the selection |
| Delete | Remove the selection |
| Esc | Cancel a drag, or select nothing |
| Ctrl+Enter, Esc | Apply, cancel an expression |
| F4 in the Label box | Find a label |
| Ctrl while dragging | Ignore the grid and the snap lines |
| Ctrl+click, Shift+click | Add to the selection, extend it over cells, rows or columns |

## Files and settings

| What | Where |
|---|---|
| Settings (window, panes, packages folder) | `%APPDATA%\D365SSRSTool\settings.json` |
| Data profiles | `%LOCALAPPDATA%\D365SSRSTool\profiles\<Report>\<Name>.json` |
| Links to the two folders of a [unified environment](#unified-developer-environment) | `%LOCALAPPDATA%\D365SSRSTool\links` |
| Rendered pages, deleted on exit | `%TEMP%\D365SSRSTool` |

For tests or automation, environment variables point elsewhere: `D365SSRSTOOL_SETTINGS` (settings file),
`D365SSRSTOOL_PROFILES` (profiles folder), `D365SSRSTOOL_ENGINE` (engine executable). `D365SSRSTOOL_KEEP_COPIES=1` keeps
the report definition that was rendered beside its pages.

## How it works

The tool is two programs. The **application** (.NET 10, WPF) reads and edits the report files itself. The **engine** (.NET Framework
4.8) does what needs Microsoft's Finance & Operations libraries: generating the report definition, reading the metadata,
restoring datasets and deploying. It loads those libraries from the Visual Studio extension of the machine, and none of
them is copied into the build. The application starts the engine when needed, and they talk through JSON lines on the
standard input and output.

For a preview, the engine generates the same definition a build would, replaces the connection to D365 with the data you
chose, and renders it with Microsoft's ReportViewer. D365 itself does not need to run.

| Folder | Content |
|---|---|
| `src\D365SSRSTool` | The application: windows, controls, styles |
| `src\D365SSRSTool.Core` | View models, design editing, data profiles. No user interface |
| `src\D365SSRSTool.Contracts` | The messages between the application and the engine |
| `src\D365SSRSTool.Engine` | The engine, also a command-line tool |
| `tests\` | Unit tests (xUnit). Those of the application build and run on any Windows machine, those of the engine on a devbox |
| `xpp\` | The SOG_SSRS model and its install script |
| `build\` | Finds the Finance & Operations tools at build time |

```powershell
dotnet build D365SSRSTool.sln
dotnet test tests\D365SSRSTool.Tests
dotnet test tests\D365SSRSTool.Engine.Tests
dotnet run --project src\D365SSRSTool
```

The engine has commands of its own to check many reports at once: rendering, saving, restoring, validating. `D365SSRSTool.Engine.exe help`
lists them. `probe-deploy` is the only one that changes the report server.

## Limitations

- **Unified developer environments are new here**, and some things need a devbox: see
  [Unified developer environment](#unified-developer-environment).
- **Deploy targets the local report server.** For other environments, use a deployable package.
- **Precision designs only.** Auto designs are not shown.
- **No map item**: a report that has one keeps it, but the tool does not create one.
- **A preview is not a print.** Code that runs in D365 or on its report server is replaced by stand-ins, and the fonts
  are those of the machine. Check the final result in D365.
- **Opening a design in Visual Studio afterwards.** Every kind of item the tool adds has been opened, edited and saved in the
  designers of Visual Studio 2022 and 2026. Two things to know: an RDL 2010 design is first converted, on a question of the
  designer, as Microsoft's own are; and a page header or footer has to be as high as its items, or the designer moves the
  body's items to a negative position, and the report no longer renders. The tool sees to it, except for a band already too
  low when the report was opened: drag its edge past its items.
- **An embedded picture stays in the report** when the image that shows it is removed. Delete it in Visual Studio, under
  *Embedded Images* of the report.

## Troubleshooting

| Problem | What to do |
|---|---|
| *The Finance and Operations tools for Visual Studio were not found* when building | The `DynamicsVSTools` environment variable, set by their installer, is missing or outdated. Create `Directory.Build.user.props` beside the solution: `<Project><PropertyGroup><DynamicsVSTools>folder of the extension</DynamicsVSTools></PropertyGroup></Project>`. It is the folder of `Microsoft.Dynamics.Framework.Tools.Core.17.0.dll`, under `Common7\IDE\Extensions` of Visual Studio |
| The preview does not start | Check that `engine\` is beside `D365SSRSTool.exe`, and that Visual Studio with the Finance & Operations tools is installed |
| The preview stops answering | **Restart engine**, in the preview's toolbar. Your edits are kept |
| The preview does not know a change made in Visual Studio (a new field type, a label) | **Restart engine**: it reads the metadata again |
| A data provider class is not in the list of a new dataset | It was never compiled, for example because it was just pulled from source control. Build its model in Visual Studio, then **Restart engine** |
| *D365 does not answer on this machine, so the queries were read from the metadata* | D365 is not running on the development box. The fields shown can be written; only a field whose configuration key is off should not be there. To read them from D365, start its site (AOSService) in IIS and restore again |
| *D365 does not answer on this machine, and the metadata alone was not enough* | The message gives the reason, for example a composite query or a field that no longer exists. Start D365 (AOSService) in IIS, then try again |
| Adding or restoring a query dataset takes minutes | D365 has just started and answers its first request slowly: wait, the next ones take seconds |
| *model not customizable* beside Save | It is a Microsoft model: duplicate the report into your own model |
| Deploy fails | Start the *SQL Server Reporting Services* service, and start the tool as administrator |
| `SOG_ReportDataCapture` is not found in D365 | Run `iisreset` after installing the model |
| *No run of ... is open* when capturing | Print the report to screen again and leave the viewer open |

## Third-party components

- **Microsoft ReportViewer** and **Microsoft.SqlServer.Types** come with the published engine, from their NuGet packages.
  They are Microsoft's, under Microsoft's licence terms (in the `licenses` folder of the tool), not under this repository's
  licence. By using the tool you agree to those terms for them.
- **Finance & Operations and Visual Studio libraries** are used from your own installation and never distributed.
- [WpfKit](https://www.nuget.org/packages/WpfKit) (theme and controls), `D365KnowledgeBase.*` (reports, labels and metadata
  files) and [CommunityToolkit.Mvvm](https://www.nuget.org/packages/CommunityToolkit.Mvvm) come from NuGet.

Dynamics 365, Visual Studio and SQL Server are trademarks of Microsoft. This project is not affiliated with Microsoft. The
company and people in the screenshots are fictitious.

## License

[MIT](LICENSE)
