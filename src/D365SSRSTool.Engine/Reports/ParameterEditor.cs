using System;
using System.Diagnostics;
using System.IO;
using System.Xml;
using D365SSRSTool.Contracts;

namespace D365SSRSTool.Engine.Reports
{
    /// <summary>
    /// A report parameter's properties changed for the app, as Visual Studio's Properties window changes them, or a
    /// parameter added or taken away: set on a copy of the report read through the metadata API, saved there, checked (only <c>DefaultParameterGroup</c> may
    /// differ), then the real file is replaced (<see cref="ReportFileWriter"/>). Without Save the change is only answered.
    /// </summary>
    internal sealed class ParameterEditor
    {
        /// <summary>The element of an AxReport a parameter change may change.</summary>
        internal static readonly string[] Changed = ["DefaultParameterGroup"];

        private readonly ReportWorkspaceFactory _workspace;
        private readonly string _workFolder;
        private int _count;

        public ParameterEditor(ReportWorkspaceFactory workspace, string workFolder)
        {
            _workspace = workspace;
            _workFolder = workFolder;
        }

        public ParameterResponse Edit(ParameterRequest request, Action<string> progress)
        {
            Stopwatch watch = Stopwatch.StartNew();
            var response = new ParameterResponse();
            try
            {
                if (string.IsNullOrWhiteSpace(request?.Report) || string.IsNullOrWhiteSpace(request.ReportFile) || string.IsNullOrWhiteSpace(request.Parameter))
                    return Fail(response, "a parameter change needs a report, its file and the parameter.");
                if (!File.Exists(request.ReportFile)) return Fail(response, $"the report file {request.ReportFile} does not exist.");
                if (request.Save && ReportFileWriter.WhyNotWritable(request.ReportFile) is string readOnly) return Fail(response, readOnly);
                byte[] original = File.ReadAllBytes(request.ReportFile);

                using (IReportWorkspace workspace = _workspace(request.ReportFile, request.Report, Path.Combine(_workFolder, "p" + (++_count).ToString("0000"))))
                {
                    if (!string.Equals(workspace.ReportName, request.Report, StringComparison.OrdinalIgnoreCase))
                        return Fail(response, $"{request.ReportFile} holds {workspace.ReportName}, not {request.Report}.");
                    string doing = request.Action == ParameterRequest.Add ? "Adding" : request.Action == ParameterRequest.Remove ? "Removing" : "Changing";
                    progress?.Invoke($"{doing} the parameter {request.Parameter} of {request.Report}...");
                    response.Changes = workspace.EditParameter(request);
                    response.Succeeded = true;
                    if (response.Changes.Count == 0)
                    {
                        response.Messages.Add($"Info: {request.Parameter} already has these values, nothing was written.");
                        return response;
                    }
                    if (!request.Save) return response;

                    string error = ReportFileWriter.Write(request.ReportFile, original, workspace.SaveChanged(), Changed);
                    if (error != null) return Fail(response, error);
                    response.Saved = true;
                    return response;
                }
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

        private static ParameterResponse Fail(ParameterResponse response, string message)
        {
            response.Succeeded = false;
            response.Messages.Insert(0, "Error: " + char.ToUpperInvariant(message[0]) + message.Substring(1));
            return response;
        }
    }
}
