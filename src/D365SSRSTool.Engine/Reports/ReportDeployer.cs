using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using D365KnowledgeBase.Reports;
using D365SSRSTool.Contracts;

namespace D365SSRSTool.Engine.Reports
{
    /// <summary>
    /// Deploy as Visual Studio's build does it, for one report: the server RDL of every design generated into
    /// <c>&lt;work&gt;\&lt;Package&gt;\Reports</c> (the build's report step), then sent to the report server, each
    /// replacing <c>/Dynamics/&lt;Report&gt;.&lt;Design&gt;</c>. Nothing is sent when generation reports an error.
    /// </summary>
    internal sealed class ReportDeployer
    {
        /// <summary>The build's report step: the report's designs into <c>&lt;root&gt;\&lt;Package&gt;\Reports</c>, some precision designs replaced.</summary>
        public delegate ServerRdlResult Generation(string report, string root, IReadOnlyDictionary<string, string> designTexts);

        private readonly Generation _generate;
        private readonly Func<IReportServer> _server;
        private readonly string _workFolder;
        private readonly bool _keepFiles;
        private int _count;

        /// <param name="generate">The generator (<see cref="ServerRdlGenerator.GenerateInPackageLayout"/>).</param>
        /// <param name="server">The server, made when a deployment first gets that far.</param>
        /// <param name="workFolder">Where each deployment generates, in a folder of its own.</param>
        /// <param name="keepFiles">Keeps the generated files (a probe shows them); deleted after each deployment otherwise.</param>
        public ReportDeployer(Generation generate, Func<IReportServer> server, string workFolder, bool keepFiles = false)
        {
            _generate = generate;
            _server = server;
            _workFolder = workFolder;
            _keepFiles = keepFiles;
        }

        /// <summary>The folder the last deployment generated into.</summary>
        public string LastFolder { get; private set; }

        /// <param name="request">The report, and its AxReport file to take the precision designs from.</param>
        /// <param name="progress">Told each step before it starts: generating, deploying.</param>
        public DeployResponse Deploy(DeployRequest request, Action<string> progress = null)
        {
            var watch = Stopwatch.StartNew();
            var response = new DeployResponse();
            try
            {
                Run(request, response, progress ?? (_ => { }));
            }
            finally
            {
                response.Milliseconds = watch.ElapsedMilliseconds;
            }
            // Errors first: the app shows the first message as the reason.
            response.Messages = response.Messages.OrderBy(m => m.StartsWith("Error", StringComparison.OrdinalIgnoreCase) ? 0 : 1).ToList();
            return response;
        }

        private void Run(DeployRequest request, DeployResponse response, Action<string> progress)
        {
            if (string.IsNullOrEmpty(request?.Report))
            {
                response.Messages.Add("Error: a deployment needs a report.");
                return;
            }

            IReadOnlyDictionary<string, string> designTexts = null;
            if (!string.IsNullOrEmpty(request.ReportFile))
            {
                designTexts = SavedDesigns(request, out string problem);
                if (problem != null)
                {
                    response.Messages.Add("Error: " + problem);
                    return;
                }
            }

            string folder = Path.Combine(_workFolder, (++_count).ToString("0000"));
            LastFolder = folder;
            try
            {
                progress($"Generating the server RDL of {request.Report} (the build's report step)...");
                ServerRdlResult generated = _generate(request.Report, folder, designTexts);
                response.Module = generated.Module;
                bool failed = generated.ErrorCount > 0 || generated.Files.Count == 0;
                string kind = failed ? "Generation" : "Generation warning";
                response.Messages.AddRange(generated.Diagnostics.Select(d => $"{kind}: {d}"));
                if (failed)
                {
                    response.Messages.Insert(0, $"Error: the server RDL of {request.Report} was not generated, nothing was deployed.");
                    return;
                }

                IReportServer server = _server();
                response.Server = server.Url;
                List<string> designs = generated.Files.Select(f => DesignName(request.Report, f)).ToList();
                progress($"Deploying {request.Report} ({string.Join(", ", designs)}) to {response.Server}...");
                IList<DeployMessage> messages = server.Deploy(generated.Files);
                response.Messages.AddRange(messages.Select(m => m.Text));
                response.Succeeded = !messages.Any(m => m.IsError);
                if (response.Succeeded) response.Designs.AddRange(designs);
            }
            finally
            {
                if (!_keepFiles) TryDelete(folder);
            }
        }

        /// <summary>The precision designs of the request's AxReport file, as saved; null with the problem when it cannot be used.</summary>
        private static IReadOnlyDictionary<string, string> SavedDesigns(DeployRequest request, out string problem)
        {
            problem = null;
            if (!File.Exists(request.ReportFile))
            {
                problem = $"The report file {request.ReportFile} does not exist.";
                return null;
            }

            AxReportFile file;
            try
            {
                file = AxReportFile.Read(request.ReportFile);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is System.Xml.XmlException || ex is InvalidOperationException)
            {
                problem = $"The report file {request.ReportFile} could not be read: {ex.Message}";
                return null;
            }
            if (!string.Equals(file.Name, request.Report, StringComparison.OrdinalIgnoreCase))
            {
                problem = $"The report file {request.ReportFile} holds {file.Name}, not {request.Report}.";
                return null;
            }

            var texts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (AxReportDesignEntry design in file.Designs.Where(d => d.IsPrecisionDesign && d.Text != null)) texts[design.Name] = design.Text;
            return texts;
        }

        /// <summary>The design of a server RDL file, <c>&lt;Report&gt;.&lt;Design&gt;.rdl</c>.</summary>
        private static string DesignName(string report, string file)
        {
            string name = Path.GetFileNameWithoutExtension(file);
            string prefix = report + ".";
            return name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? name.Substring(prefix.Length) : name;
        }

        private static void TryDelete(string folder)
        {
            try
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                // A file still open: the folder is left in the temporary folder.
            }
        }
    }
}
