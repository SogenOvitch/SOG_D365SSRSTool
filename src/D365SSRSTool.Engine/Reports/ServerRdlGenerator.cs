using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using D365KnowledgeBase.Reports;
using D365SSRSTool.Engine.Metadata;
using Microsoft.Dynamics.AX.Metadata.Core.MetaModel;          // RdlGenerationModes
using Microsoft.Dynamics.AX.Metadata.MetaModel;               // AxReport, ModelInfo
using Microsoft.Dynamics.AX.Metadata.XppCompiler;             // DiagnosticsHandler
using Microsoft.Dynamics.Framework.Tools.Reports.Build;       // ReportGenerator, ReportGeneratorContext, ResourceAssemblyLabelResolver

namespace D365SSRSTool.Engine.Reports
{
    /// <summary>The server RDL files of one report, and what the generator reported.</summary>
    internal sealed class ServerRdlResult
    {
        public string ReportName { get; set; }

        /// <summary>The report's package (where the build writes <c>Reports\*.rdl</c>), null when the report is unknown.</summary>
        public string Module { get; set; }

        /// <summary><c>&lt;Report&gt;.&lt;Design&gt;.rdl</c> files written, one per design.</summary>
        public List<string> Files { get; } = new List<string>();

        /// <summary>For each file: true for a precision design (RDL edited by hand), false for an auto design.</summary>
        public Dictionary<string, bool> IsPrecisionDesign { get; } = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

        public List<string> Diagnostics { get; } = new List<string>();

        /// <summary>How many of <see cref="Diagnostics"/> are errors (severity Error or Fatal, or the report or a design not found).</summary>
        public int ErrorCount { get; set; }

        public bool Succeeded => Module != null && Files.Count > 0 && Diagnostics.Count == 0;
    }

    /// <summary>
    /// The build's report step outside Visual Studio: the server RDL of every design of a report, generated with the
    /// public <see cref="ReportGenerator"/> in Server mode, set up as <c>ReportRDLGeneratorWrapper.GenerateReports</c>
    /// (<c>Microsoft.Dynamics.Framework.Tools.BuildTasks.17.0</c>) sets it up. What it writes is what Visual Studio's
    /// build writes into <c>&lt;Package&gt;\Reports</c> and what the deployment sends to SSRS.
    /// </summary>
    internal sealed class ServerRdlGenerator
    {
        private readonly string _packagesFolder;

        public ServerRdlGenerator(string packagesFolder)
        {
            _packagesFolder = packagesFolder;
            MetaModelUtils.Init(packagesFolder);   // disk metadata provider on the packages folder, outside Visual Studio
        }

        /// <summary>
        /// Generates the report's designs into <paramref name="outputFolder"/> (the build's own folder is
        /// <c>&lt;Package&gt;\Reports</c>; pass it only to do what a build does).
        /// </summary>
        public ServerRdlResult Generate(string reportName, string outputFolder)
        {
            return Generate(reportName, _ => outputFolder, null);
        }

        /// <summary>
        /// As <see cref="Generate(string, string)"/>, with the RDL of some precision designs (by design name) replaced
        /// for this generation only: a design edited and not saved. The report's datasets and parameters are the saved
        /// ones; the metadata provider's report object is put back as it was afterwards.
        /// </summary>
        public ServerRdlResult Generate(string reportName, string outputFolder, IReadOnlyDictionary<string, string> designTexts)
        {
            return Generate(reportName, _ => outputFolder, designTexts);
        }

        /// <summary>
        /// Generates the report's designs into <c>&lt;root&gt;\&lt;Package&gt;\Reports</c>, the build's layout. The
        /// deployer names the package after the folder above <c>Reports</c> in its messages. <paramref name="designTexts"/>
        /// replaces precision designs for this generation only, as <see cref="Generate(string, string, IReadOnlyDictionary{string, string})"/> does.
        /// </summary>
        public ServerRdlResult GenerateInPackageLayout(string reportName, string root, IReadOnlyDictionary<string, string> designTexts = null)
        {
            return Generate(reportName, module => Path.Combine(root, module, "Reports"), designTexts);
        }

        private ServerRdlResult Generate(string reportName, Func<string, string> outputFolderForModule,
                                         IReadOnlyDictionary<string, string> designTexts)
        {
            var result = new ServerRdlResult { ReportName = reportName };

            ModelInfo model = MetaModelUtils.MetaModelService.GetReportModelInfo(reportName).FirstOrDefault();
            AxReport report = MetaModelUtils.MetaModelService.GetReport(reportName);
            if (model == null || report == null)
            {
                result.Diagnostics.Add("Report not found: " + reportName);
                result.ErrorCount++;
                return result;
            }
            result.Module = model.Module;
            string outputFolder = outputFolderForModule(model.Module);

            var referencedFolders = new List<string> { _packagesFolder };
            var diagnostics = new DiagnosticsHandler();
            var context = new ReportGeneratorContext
            {
                DiagnosticSink = diagnostics,
                GenerationMode = RdlGenerationModes.Server,
                MetadataProvider = MetaModelUtils.MetadataProvider,
                LabelResolver = new ResourceAssemblyLabelResolver(),
                OutputPath = outputFolder,
                ReferencedAssembliesFolders = referencedFolders,
                ReportModelInfo = model,
            };

            // The build maps the report's data methods to the business-logic assemblies of its modules first.
            InitializeBusinessLogic(model, referencedFolders);

            Directory.CreateDirectory(outputFolder);
            DateTime started = DateTime.UtcNow.AddSeconds(-1);
            var replaced = new List<KeyValuePair<AxReportPrecisionDesign, string>>();
            var added = new List<AxReportEmbeddedImage>();
            try
            {
                foreach (AxReportPrecisionDesign design in report.Designs.OfType<AxReportPrecisionDesign>())
                {
                    if (designTexts == null || !designTexts.TryGetValue(design.Name, out string text)) continue;
                    replaced.Add(new KeyValuePair<AxReportPrecisionDesign, string>(design, design.Text));
                    design.Text = text;
                    added.AddRange(AddImages(report, text));
                }
                foreach (string name in designTexts?.Keys ?? Enumerable.Empty<string>())
                {
                    if (replaced.Any(r => string.Equals(r.Key.Name, name, StringComparison.OrdinalIgnoreCase))) continue;
                    result.Diagnostics.Add($"No precision design {name} in {reportName} to replace.");
                    result.ErrorCount++;
                }

                new ReportGenerator().GenerateRdls(context, report);
            }
            finally
            {
                // The provider may hand out the same object again: it keeps the saved text.
                foreach (KeyValuePair<AxReportPrecisionDesign, string> design in replaced) design.Key.Text = design.Value;
                foreach (AxReportEmbeddedImage image in added) report.EmbeddedImages.Remove(image);
            }

            foreach (AxReportDesign design in report.Designs)
            {
                string file = Path.Combine(outputFolder, report.Name + "." + design.Name + ".rdl");
                if (File.Exists(file) && File.GetLastWriteTimeUtc(file) >= started)
                {
                    result.Files.Add(file);
                    result.IsPrecisionDesign[file] = design is AxReportPrecisionDesign;
                }
            }
            foreach (DiagnosticItem item in diagnostics.Diagnostics())
            {
                result.Diagnostics.Add(item.ToString());
                if (item.Severity == Severity.Error || item.Severity == Severity.Fatal) result.ErrorCount++;
            }
            return result;
        }

        /// <summary>
        /// The pictures an edited design embeds and the report has not, added to the report's as a save does: the
        /// generator writes the report's into the RDL and drops the design's own.
        /// </summary>
        private static List<AxReportEmbeddedImage> AddImages(AxReport report, string rdl)
        {
            var added = new List<AxReportEmbeddedImage>();
            foreach (RdlEmbeddedImage image in RdlDocument.Parse(rdl).EmbeddedImages)
            {
                if (image.Data == null || report.EmbeddedImages.Any(i => string.Equals(i.Name, image.Name, StringComparison.OrdinalIgnoreCase))) continue;
                var copy = new AxReportEmbeddedImage { Name = image.Name, MimeType = image.MimeType, Base64Data = Convert.ToBase64String(image.Data) };
                report.EmbeddedImages.Add(copy);
                added.Add(copy);
            }
            return added;
        }

        /// <summary>
        /// <c>BusinessLogicAssemblyUtil.Initialize(new ParserTypeDiscoverer(), model, folders)</c>, as the build calls
        /// it. Both types are internal to <c>Microsoft.Dynamics.AX.Metadata.Extensions</c>.
        /// </summary>
        private static void InitializeBusinessLogic(ModelInfo model, IEnumerable<string> referencedFolders)
        {
            // Loaded by simple name: the resolver hands back the tools' copy.
            Assembly extensions = Assembly.Load("Microsoft.Dynamics.AX.Metadata.Extensions");
            Type util = extensions.GetType("Microsoft.Dynamics.AX.Metadata.Extensions.Reports.BusinessLogicAssemblyUtil", throwOnError: true);
            Type discovererType = extensions.GetType("Microsoft.Dynamics.AX.Metadata.Extensions.Reports.ParserTypeDiscoverer", throwOnError: true);
            object discoverer = Activator.CreateInstance(discovererType, nonPublic: true);

            MethodInfo initialize = util.GetMethod("Initialize", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)
                ?? throw new MissingMethodException(util.FullName, "Initialize");
            initialize.Invoke(null, new[] { discoverer, model, referencedFolders });
        }
    }
}
