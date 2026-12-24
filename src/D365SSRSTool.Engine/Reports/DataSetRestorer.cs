using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Xml;
using D365SSRSTool.Contracts;

namespace D365SSRSTool.Engine.Reports
{
    /// <summary>
    /// The designer's dataset Restore for the app, or a dataset added or taken away, in two steps. Without Save: the report
    /// is read from a copy of its file, the datasets asked for are restored, and the changes are answered and kept. With Save: those changes are written
    /// into the copy through the metadata API, checked (only <c>DataSets</c> and <c>DefaultParameterGroup</c> may differ,
    /// the real file must be the one restored), then the real file is replaced. Nothing is written otherwise.
    /// </summary>
    internal sealed class DataSetRestorer
    {
        /// <summary>The elements of an AxReport a Restore may change.</summary>
        internal static readonly string[] Restored = ["DataSets", "DefaultParameterGroup"];

        private readonly ReportWorkspaceFactory _workspace;
        private readonly string _workFolder;
        private Pending _pending;
        private int _count;

        public DataSetRestorer(ReportWorkspaceFactory workspace, string workFolder)
        {
            _workspace = workspace;
            _workFolder = workFolder;
        }

        public RestoreResponse Restore(RestoreRequest request, Action<string> progress)
        {
            Stopwatch watch = Stopwatch.StartNew();
            var response = new RestoreResponse();
            try
            {
                if (string.IsNullOrWhiteSpace(request?.Report) || string.IsNullOrWhiteSpace(request.ReportFile))
                    return Fail(response, "a restore needs a report and its file.");
                if (!File.Exists(request.ReportFile)) return Fail(response, $"the report file {request.ReportFile} does not exist.");
                byte[] original = File.ReadAllBytes(request.ReportFile);
                List<string> asked = request.Add != null ? [request.Add.Name] : request.Remove != null ? [request.Remove]
                                   : (request.DataSets ?? []).Where(d => !string.IsNullOrWhiteSpace(d)).ToList();
                if (asked.Any(string.IsNullOrWhiteSpace)) return Fail(response, "the dataset needs a name.");
                return request.Save ? Save(request, asked, original, response, progress) : Compute(request, asked, original, response, progress);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or XmlException)
            {
                return Fail(response, ex.Message);
            }
            finally
            {
                response.Milliseconds = watch.ElapsedMilliseconds;
            }
        }

        private RestoreResponse Compute(RestoreRequest request, List<string> asked, byte[] original, RestoreResponse response, Action<string> progress)
        {
            Drop();
            string folder = Path.Combine(_workFolder, (++_count).ToString("0000"));
            IReportWorkspace workspace = _workspace(request.ReportFile, request.Report, folder);
            try
            {
                string report = workspace.ReportName;
                if (!string.Equals(report, request.Report, StringComparison.OrdinalIgnoreCase))
                    return Fail(response, $"{request.ReportFile} holds {report}, not {request.Report}.");
                if (request.Add != null || request.Remove != null)
                {
                    if (request.Add != null) progress?.Invoke($"Adding the dataset {request.Add.Name} to {report}: reading the fields and parameters of {request.Add.Source}...");
                    response.Changes = request.Add != null ? workspace.AddDataSet(request.Add) : workspace.RemoveDataSet(request.Remove);
                    response.DataSets = asked;
                    response.Succeeded = true;
                    _pending = new Pending(request.ReportFile, ReportFileWriter.Hash(original), asked, workspace, response.Changes, Kind(request));
                    workspace = null;   // kept for the Save
                    return response;
                }
                List<string> names = asked.Count == 0
                    ? workspace.DataSetNames.ToList()
                    : asked.Select(a => workspace.DataSetNames.FirstOrDefault(d => string.Equals(d, a, StringComparison.OrdinalIgnoreCase))
                                        ?? throw new ArgumentException($"{report} has no dataset {a}.")).ToList();
                if (names.Count == 0) return Fail(response, $"{report} has no dataset.");

                progress?.Invoke($"Restoring {Describe(names)} of {report} from the data provider class, query or enum (a few seconds each)...");
                response.Changes = workspace.Restore(asked.Count == 0 ? [] : names);
                response.DataSets = names;
                response.Succeeded = true;
                _pending = new Pending(request.ReportFile, ReportFileWriter.Hash(original), names, workspace, response.Changes, Kind(request));
                workspace = null;   // kept for the Save
                return response;
            }
            finally
            {
                workspace?.Dispose();
            }
        }

        private RestoreResponse Save(RestoreRequest request, List<string> asked, byte[] original, RestoreResponse response, Action<string> progress)
        {
            Pending pending = _pending;
            if (pending is null || !string.Equals(Path.GetFullPath(pending.File), Path.GetFullPath(request.ReportFile), StringComparison.OrdinalIgnoreCase)
                || pending.Kind != Kind(request) || (asked.Count > 0 && Key(asked) != Key(pending.DataSets)))
                return Fail(response, "restore first, then save: the engine holds no restore of these datasets.");
            response.DataSets = pending.DataSets;
            response.Changes = pending.Changes;
            if (pending.Hash != ReportFileWriter.Hash(original))
            {
                Drop();
                return Fail(response, $"{request.ReportFile} changed since the restore was computed (saved meanwhile?): restore again.");
            }
            if (pending.Changes.Count == 0)
            {
                Drop();
                response.Succeeded = true;
                response.Messages.Add("Info: the restore changes nothing, nothing was written.");
                return response;
            }
            if (ReportFileWriter.WhyNotWritable(request.ReportFile) is string readOnly) return Fail(response, readOnly);

            progress?.Invoke($"Writing the restored datasets into {Path.GetFileName(request.ReportFile)}...");
            string error = ReportFileWriter.Write(request.ReportFile, original, pending.Workspace.SaveChanged(), Restored);
            if (error != null) return Fail(response, error);

            Drop();
            response.Saved = true;
            response.Succeeded = true;
            return response;
        }

        private static string Describe(IList<string> names) =>
            names.Count == 1 ? "the dataset " + names[0] : $"{names.Count} datasets ({string.Join(", ", names)})";

        private static string Kind(RestoreRequest request) => request.Add != null ? "add" : request.Remove != null ? "remove" : "restore";

        private static string Key(IEnumerable<string> names) => string.Join("|", names.OrderBy(n => n, StringComparer.OrdinalIgnoreCase)).ToUpperInvariant();

        private void Drop()
        {
            _pending?.Workspace.Dispose();
            _pending = null;
        }

        private static RestoreResponse Fail(RestoreResponse response, string message)
        {
            response.Succeeded = false;
            response.Messages.Insert(0, "Error: " + char.ToUpperInvariant(message[0]) + message.Substring(1));
            return response;
        }

        private sealed class Pending(string file, string hash, List<string> dataSets, IReportWorkspace workspace, List<RestoreChange> changes, string kind)
        {
            public string Kind { get; } = kind;
            public string File { get; } = file;
            public string Hash { get; } = hash;
            public List<string> DataSets { get; } = dataSets;
            public IReportWorkspace Workspace { get; } = workspace;
            public List<RestoreChange> Changes { get; } = changes;
        }
    }
}
