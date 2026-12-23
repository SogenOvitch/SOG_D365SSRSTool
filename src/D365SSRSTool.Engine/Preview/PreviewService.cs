using System;
using System.Collections.Generic;
using System.Data;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using D365KnowledgeBase.Labels;
using D365SSRSTool.Contracts;
using D365SSRSTool.Engine.Reports;

namespace D365SSRSTool.Engine.Preview
{
    /// <summary>A preview that cannot be made, for a reason the user can act on (unknown design, generation failed).</summary>
    internal sealed class PreviewException : Exception
    {
        public PreviewException(string message) : base(message)
        {
        }
    }

    /// <summary>
    /// The engine's preview, request after request in one process: the server RDL (generated as the build does, kept
    /// while the <c>AxReport</c> file is unchanged), its preview copy with label text in the language asked, random
    /// data, then the PDF and page images in this process's temporary folder. Nothing is written anywhere else.
    /// </summary>
    internal sealed class PreviewService : IDisposable
    {
        private const int RendersKept = 3;

        private readonly string _packagesFolder;
        private readonly string _root;
        private readonly Dictionary<string, LabelResolver> _labels = new Dictionary<string, LabelResolver>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Generated> _generated = new Dictionary<string, Generated>(StringComparer.OrdinalIgnoreCase);
        private readonly Queue<string> _renders = new Queue<string>();
        private readonly Dictionary<string, Edited> _edited = new Dictionary<string, Edited>(StringComparer.OrdinalIgnoreCase);
        private ServerRdlGenerator _generator;
        private PreviewMetadata _metadata;
        private Action<string> _progress;
        private int _count;
        private int _editedCount;

        /// <summary>Nested subreports are made down to this level; below, the renderer shows its error in their place.</summary>
        private const int SubreportDepth = 3;

        private sealed class Generated
        {
            public DateTime Stamp { get; set; }

            /// <summary>Design name to its server RDL file.</summary>
            public Dictionary<string, string> Designs { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>The last generation from an edited design (per report and design).</summary>
        private sealed class Edited
        {
            public string Hash { get; set; }

            public DateTime Stamp { get; set; }

            public string File { get; set; }

            public string Folder { get; set; }
        }

        public PreviewService(string packagesFolder)
        {
            _packagesFolder = packagesFolder;
            string parent = Path.Combine(Path.GetTempPath(), "D365SSRSTool", "preview");
            RemoveFoldersOfEndedEngines(parent);
            _root = Path.Combine(parent, Process.GetCurrentProcess().Id.ToString());
            Directory.CreateDirectory(_root);
        }

        /// <param name="request">The design and its data.</param>
        /// <param name="progress">Told each slow step before it starts (the app shows it): the metadata, the labels, rendering.</param>
        public PreviewResponse Preview(PreviewRequest request, Action<string> progress = null)
        {
            if (string.IsNullOrEmpty(request?.Report) || string.IsNullOrEmpty(request.Design))
                throw new PreviewException("A preview needs a report and a design.");

            _progress = progress;
            try
            {
                return Render(request);
            }
            finally
            {
                _progress = null;
            }
        }

        private PreviewResponse Render(PreviewRequest request)
        {
            var response = new PreviewResponse();
            var watch = Stopwatch.StartNew();
            string serverRdl = ServerRdl(request, out bool generated);
            response.GenerateMilliseconds = generated ? watch.ElapsedMilliseconds : 0;

            watch.Restart();
            string language = string.IsNullOrEmpty(request.Language) ? "en-US" : request.Language;
            var steps = new ReportServerSteps(Metadata().Edt, Metadata().Field, RenderingCulture(request, language));
            LabelResolver labels = Labels(language);               // its label files are read as Build resolves them
            PreviewRdl preview = PreviewRdl.Build(File.ReadAllText(serverRdl), TextOfLabels(labels), steps);

            // The session culture follows the preview language (dates and amounts through the stand-ins), unless set.
            SetValue(preview, "AX_RenderingCulture", language);
            foreach (NameValue value in request.Parameters ?? new List<NameValue>()) SetValue(preview, value.Name, value.Value);

            Dictionary<string, DataSetRows> given = Given(request);
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            List<DataTable> tables = Tables(preview, given, used, request.Rows, labels, response.Notes);
            Dictionary<string, SubreportData> subreports = Subreports(preview, given, used, request.Rows, labels, steps, response.Notes);
            string[] unused = given.Keys.Where(name => !used.Contains(name)).ToArray();
            if (unused.Length > 0) response.Notes.Add($"Data for datasets this design does not have: {string.Join(", ", unused)}.");

            string folder = Path.Combine(_root, (++_count).ToString("0000"));
            if (Environment.GetEnvironmentVariable(KeepCopiesVariable) != null) KeepCopies(folder, preview, subreports);
            Step("Rendering the pages...");
            PagesResult pages = PreviewRenderer.RenderPages(PreviewRenderer.Load(preview, tables, subreports), folder, request.Dpi, Math.Max(1, request.MaxPages));
            Forget(folder);
            response.RenderMilliseconds = watch.ElapsedMilliseconds;

            response.Pdf = pages.Pdf;
            response.DataSets.AddRange(preview.DataSets.Select((set, i) => SuppliedData.ToRows(set, tables[i])));
            response.PageCount = pages.Pages;
            response.PageImages.AddRange(pages.PageImages);
            response.Warnings.AddRange(pages.Warnings);
            response.Parameters.AddRange(preview.Parameters.Select(p => new PreviewParameterInfo
            {
                Name = p.Name,
                DataType = p.DataType,
                Value = p.Value,
                Prompt = PromptText(p.Prompt, p.Name, labels),
                IsHidden = p.Hidden,
            }));

            if (preview.LabelsUnresolved.Count > 0)
                response.Notes.Add($"Labels without text in {language}: {string.Join(", ", preview.LabelsUnresolved.Take(10))}"
                                   + (preview.LabelsUnresolved.Count > 10 ? $" and {preview.LabelsUnresolved.Count - 10} more" : string.Empty));
            if (preview.UnknownMethods.Count > 0)
                response.Notes.Add($"Stand-ins returning Nothing (no known contract): {string.Join(", ", preview.UnknownMethods)}");
            if (preview.LeftoverCalls.Count > 0)
                response.Notes.Add($"Calls into D365 left in expressions: {string.Join(", ", preview.LeftoverCalls)}");
            if (preview.EdtsWithoutFormat.Count > 0)
                response.Notes.Add($"GetExtendedDataTypeFormat with no format found (default format used): {string.Join(", ", preview.EdtsWithoutFormat)}");
            if (pages.Pages > pages.PageImages.Count)
                response.Notes.Add($"Page images for the first {pages.PageImages.Count} of {pages.Pages} pages; the PDF has them all.");
            return response;
        }

        /// <summary>
        /// Set (to anything) in the engine's environment, each render folder also holds the copies LocalReport rendered:
        /// <c>preview.rdl</c> and <c>&lt;Report.Design&gt;.preview.rdl</c> per subreport. For finding why a page differs.
        /// </summary>
        public const string KeepCopiesVariable = "D365SSRSTOOL_KEEP_COPIES";

        private static void KeepCopies(string folder, PreviewRdl preview, Dictionary<string, SubreportData> subreports)
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "preview.rdl"), preview.Xml);
            foreach (KeyValuePair<string, SubreportData> sub in subreports)
                File.WriteAllText(Path.Combine(folder, sub.Key + ".preview.rdl"), sub.Value.Preview.Xml);
        }

        /// <summary>The rows the request gives, by dataset name.</summary>
        private static Dictionary<string, DataSetRows> Given(PreviewRequest request)
        {
            var given = new Dictionary<string, DataSetRows>(StringComparer.OrdinalIgnoreCase);
            foreach (DataSetRows rows in request.DataSets ?? new List<DataSetRows>())
                if (!string.IsNullOrEmpty(rows?.Name)) given[rows.Name] = rows;
            return given;
        }

        /// <summary>
        /// One table per dataset of a preview copy, in its order: the rows the request gives, else an enum dataset's
        /// values, else random rows. The names of the given datasets taken go to <paramref name="used"/>: one the design
        /// does not have is noted (another design of the report may use it).
        /// </summary>
        private List<DataTable> Tables(PreviewRdl preview, Dictionary<string, DataSetRows> given, HashSet<string> used, int rows,
                                       LabelResolver labels, List<string> notes)
        {
            int random = Math.Max(0, Math.Min(rows, 1000));
            var tables = new List<DataTable>();
            foreach (PreviewDataSet set in preview.DataSets)
            {
                if (given.TryGetValue(set.Name, out DataSetRows data))
                {
                    tables.Add(SuppliedData.Build(set, data, notes));
                    used.Add(set.Name);
                }
                else if (set.EnumName != null)
                {
                    IReadOnlyList<EnumRow> values = Metadata().Enum(set.EnumName, labels);
                    if (values.Count == 0) notes.Add($"No enum {set.EnumName} for the dataset {set.Name}: left empty.");
                    tables.Add(EnumData.Build(set, values));
                }
                else
                {
                    tables.Add(RandomData.Build(set, random, name => Metadata().Enum(name, labels)));
                }
            }
            return tables;
        }

        /// <summary>
        /// The preview copies of the reports the subreports show (<c>Report.Design</c>), with their tables, nested ones
        /// included down to <see cref="SubreportDepth"/>. A subreport that cannot be made is noted and left out: the
        /// page shows the renderer's error in its place.
        /// </summary>
        private Dictionary<string, SubreportData> Subreports(PreviewRdl preview, Dictionary<string, DataSetRows> given, HashSet<string> used, int rows,
                                                             LabelResolver labels, ReportServerSteps steps, List<string> notes)
        {
            var loaded = new Dictionary<string, SubreportData>(StringComparer.OrdinalIgnoreCase);
            var pending = new Queue<KeyValuePair<string, int>>(preview.Subreports.Select(name => new KeyValuePair<string, int>(name, 1)));
            while (pending.Count > 0)
            {
                KeyValuePair<string, int> next = pending.Dequeue();
                string name = next.Key;
                if (loaded.ContainsKey(name) || next.Value > SubreportDepth) continue;

                int dot = name.IndexOf('.');
                if (dot <= 0 || dot == name.Length - 1)
                {
                    notes.Add($"Subreport {name} left empty: the name is not Report.Design.");
                    continue;
                }
                try
                {
                    var request = new PreviewRequest { Report = name.Substring(0, dot), Design = name.Substring(dot + 1) };
                    PreviewRdl copy = PreviewRdl.Build(File.ReadAllText(ServerRdl(request, out _)), TextOfLabels(labels), steps, asSubreport: true);
                    loaded[name] = new SubreportData(copy, Tables(copy, given, used, rows, labels, notes));
                    foreach (string inner in copy.Subreports) pending.Enqueue(new KeyValuePair<string, int>(inner, next.Value + 1));
                }
                catch (Exception ex)
                {
                    // Whatever the generator or the copy throws for this one: the report itself still renders.
                    notes.Add($"Subreport {name} left empty: {string.Join(" / ", PreviewRenderer.Messages(ex))}");
                }
            }
            return loaded;
        }

        private static Func<string, string> TextOfLabels(LabelResolver labels) =>
            reference => labels.TryResolve(reference, out string text) ? LabelText.Unescape(text) : null;

        /// <summary>
        /// The rendering culture: <c>AX_RenderingCulture</c> when the request sets it, else the preview language; made
        /// specific and without the user's overrides, as the report server does. en-US for a name .NET does not know.
        /// </summary>
        private static CultureInfo RenderingCulture(PreviewRequest request, string language)
        {
            string name = request.Parameters?.LastOrDefault(p => p != null && !string.IsNullOrEmpty(p.Value) &&
                                                                 string.Equals(p.Name, "AX_RenderingCulture", StringComparison.OrdinalIgnoreCase))?.Value ?? language;
            try
            {
                var culture = new CultureInfo(name, false);
                return culture.IsNeutralCulture ? new CultureInfo(CultureInfo.CreateSpecificCulture(name).Name, false) : culture;
            }
            catch (CultureNotFoundException)
            {
                return new CultureInfo("en-US", false);
            }
        }

        /// <summary>The prompt as the dialog shows it: a label id (<c>@SYS5209</c>) as its text; none when it only repeats the name.</summary>
        private static string PromptText(string prompt, string name, LabelResolver labels)
        {
            if (string.IsNullOrEmpty(prompt) || string.Equals(prompt, name, StringComparison.OrdinalIgnoreCase)) return null;
            return prompt.StartsWith("@", StringComparison.Ordinal) && labels.TryResolve(prompt, out string text) ? LabelText.Unescape(text) : prompt;
        }

        private static void SetValue(PreviewRdl preview, string name, string value)
        {
            PreviewParameter parameter = preview.Parameters.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
            if (parameter != null && value != null) parameter.Value = value;
        }

        /// <summary>
        /// The design's server RDL, generated again when the report file changed since the last time; from the request's
        /// <see cref="PreviewRequest.DesignRdl"/> when it has one (an edit not saved).
        /// </summary>
        private string ServerRdl(PreviewRequest request, out bool generated)
        {
            if (!string.IsNullOrEmpty(request.DesignRdl)) return EditedServerRdl(request, out generated);

            generated = false;
            DateTime stamp = Stamp(request);

            if (!_generated.TryGetValue(request.Report, out Generated report) || report.Stamp != stamp)
            {
                ServerRdlGenerator generator = Generator();
                string folder = Path.Combine(_root, "rdl", request.Report);
                Step($"Generating the server RDL of {request.Report}...");
                if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);

                ServerRdlResult result = generator.Generate(request.Report, folder);
                if (result.Files.Count == 0)
                    throw new PreviewException($"The build's report generator wrote nothing for {request.Report}: {string.Join(" | ", result.Diagnostics)}");

                report = new Generated { Stamp = stamp };
                string prefix = request.Report + ".";
                foreach (string file in result.Files)
                {
                    string name = Path.GetFileNameWithoutExtension(file);
                    report.Designs[name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? name.Substring(prefix.Length) : name] = file;
                }
                _generated[request.Report] = report;
                generated = true;
            }

            if (!report.Designs.TryGetValue(request.Design, out string rdl))
                throw new PreviewException($"The generator wrote no design {request.Design} for {request.Report} (designs: {string.Join(", ", report.Designs.Keys)}).");
            return rdl;
        }

        /// <summary>
        /// The server RDL of an edited design: generated from the request's RDL in place of the saved design (the other
        /// designs, the datasets and parameters as saved). Kept while the text and the report file are the same, so
        /// changing only the data does not generate again; one generation kept per design.
        /// </summary>
        private string EditedServerRdl(PreviewRequest request, out bool generated)
        {
            generated = false;
            DateTime stamp = Stamp(request);
            string key = request.Report + "/" + request.Design;
            string hash = Hash(request.DesignRdl);
            if (_edited.TryGetValue(key, out Edited last) && last.Hash == hash && last.Stamp == stamp && File.Exists(last.File)) return last.File;

            ServerRdlGenerator generator = Generator();
            Step($"Generating the server RDL of {request.Report} from the edited design...");
            string folder = Path.Combine(_root, "edited", (++_editedCount).ToString("0000"));
            var texts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [request.Design] = request.DesignRdl };
            ServerRdlResult result = generator.Generate(request.Report, folder, texts);

            string expected = request.Report + "." + request.Design;
            string file = result.Files.FirstOrDefault(f => string.Equals(Path.GetFileNameWithoutExtension(f), expected, StringComparison.OrdinalIgnoreCase));
            if (file == null)
                throw new PreviewException($"The build's report generator wrote no {request.Design} for {request.Report} from the edited design: {string.Join(" | ", result.Diagnostics)}");

            if (last != null) TryDelete(last.Folder);
            _edited[key] = new Edited { Hash = hash, Stamp = stamp, File = file, Folder = folder };
            generated = true;
            return file;
        }

        private static DateTime Stamp(PreviewRequest request) =>
            !string.IsNullOrEmpty(request.ReportFile) && File.Exists(request.ReportFile) ? File.GetLastWriteTimeUtc(request.ReportFile) : DateTime.MinValue;

        private static string Hash(string text)
        {
            using (SHA256 sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(text))).Replace("-", string.Empty);
        }

        /// <summary>The build's generator; its creation also opens the metadata (<c>MetaModelUtils.Init</c>).</summary>
        private ServerRdlGenerator Generator()
        {
            if (_generator == null)
            {
                Step("Opening the F&O metadata (first preview of this engine)...");
                _generator = new ServerRdlGenerator(_packagesFolder);
            }
            return _generator;
        }

        private PreviewMetadata Metadata()
        {
            Generator();
            if (_metadata == null)
            {
                Step("Reading the EDT and enum metadata...");
                _metadata = new PreviewMetadata();
            }
            return _metadata;
        }

        /// <summary>Tells the app what the engine does now (a slow step of the request in progress).</summary>
        private void Step(string text) => _progress?.Invoke(text);

        private LabelResolver Labels(string language)
        {
            if (!_labels.TryGetValue(language, out LabelResolver labels))
            {
                // Only the label files the reports name, found and read when first resolved (LabelResolver.OnDemand).
                Step($"Reading the labels the report uses ({language})...");
                _labels[language] = labels = LabelResolver.OnDemand(_packagesFolder, language);
            }
            return labels;
        }

        /// <summary>Keeps the last renders on disk (the app may still be loading them), deletes older ones.</summary>
        private void Forget(string folder)
        {
            _renders.Enqueue(folder);
            while (_renders.Count > RendersKept) TryDelete(_renders.Dequeue());
        }

        private static void RemoveFoldersOfEndedEngines(string parent)
        {
            if (!Directory.Exists(parent)) return;
            foreach (string folder in Directory.GetDirectories(parent))
            {
                if (!int.TryParse(Path.GetFileName(folder), out int id) || IsRunning(id)) continue;
                TryDelete(folder);
            }
        }

        private static bool IsRunning(int processId)
        {
            try
            {
                using (Process.GetProcessById(processId)) return true;
            }
            catch (ArgumentException)
            {
                return false;
            }
        }

        private static void TryDelete(string folder)
        {
            try
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
            }
            catch (IOException)
            {
                // Still open somewhere: the next engine's start removes it.
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        public void Dispose() => TryDelete(_root);
    }
}
