using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using D365SSRSTool.Contracts;
using Microsoft.Dynamics.AX.Metadata.MetaModel;               // AxReport, AxReportPrecisionDesign, ModelSaveInfo

namespace D365SSRSTool.Engine.Reports
{
    /// <summary>
    /// A new report for the app: the element made and saved through the metadata API in a <see cref="ScratchModel"/>, its
    /// dataset restored, and its file then put into the model's <c>AxReport</c> folder. A file that exists is never written.
    /// </summary>
    internal sealed class ReportCreator
    {
        /// <summary>The bytes of the new report's file, made under <paramref name="scratchRoot"/>, and what its dataset brought.</summary>
        internal delegate byte[] Builder(CreateReportRequest request, string scratchRoot, List<RestoreChange> changes);

        private static readonly Regex ElementName = new Regex("^[A-Za-z][A-Za-z0-9_]*$", RegexOptions.CultureInvariant);

        private readonly Builder _build;
        private readonly string _workFolder;
        private int _count;

        public ReportCreator(Builder build, string workFolder)
        {
            _build = build;
            _workFolder = workFolder;
        }

        public CreateReportResponse Create(CreateReportRequest request, Action<string> progress)
        {
            Stopwatch watch = Stopwatch.StartNew();
            var response = new CreateReportResponse();
            try
            {
                if (string.IsNullOrWhiteSpace(request?.ModelFolder) || !Directory.Exists(request.ModelFolder)) return Fail(response, "a new report needs an existing model.");
                if (!ElementName.IsMatch(request.Report ?? string.Empty)) return Fail(response, $"\"{request.Report}\" is not a report name.");
                if (!ElementName.IsMatch(request.Design ?? string.Empty)) return Fail(response, $"\"{request.Design}\" is not a design name.");
                string folder = Path.Combine(request.ModelFolder, ScratchModel.ReportFolder), file = Path.Combine(folder, request.Report + ".xml");
                if (File.Exists(file)) return Fail(response, $"{file} exists already.");

                progress?.Invoke(request.DataSet is null ? $"Creating {request.Report}..." : $"Creating {request.Report} and reading the fields of {request.DataSet.Source}...");
                byte[] written = _build(request, Path.Combine(_workFolder, "n" + (++_count).ToString("0000")), response.Changes);
                Directory.CreateDirectory(folder);
                using (var stream = new FileStream(file, FileMode.CreateNew, FileAccess.Write)) stream.Write(written, 0, written.Length);
                response.File = file;
                response.Succeeded = true;
                return response;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
            {
                return Fail(response, ex.Message);
            }
            finally
            {
                response.Milliseconds = watch.ElapsedMilliseconds;
            }
        }

        /// <summary>The builder of the engine: the report made with the metadata API.</summary>
        public static byte[] Build(CreateReportRequest request, string scratchRoot, List<RestoreChange> changes, ScratchReportWorkspace.Restoration restoration)
        {
            using (var scratch = new ScratchModel(request.ModelFolder, scratchRoot))
            {
                var report = new AxReport { Name = request.Report, DefaultParameterGroup = new AxReportParameterGroup { Name = "Parameters" } };
                report.Designs.Add(new AxReportPrecisionDesign
                {
                    Name = request.Design,
                    Text = request.DesignText,
                    DisableIndividualTransformation = new AxReportDisableIndividualTransformation { Name = "DisableIndividualTransformation" },
                });
                if (request.DataSet != null)
                {
                    report.DataSets.Add(ReportElements.DataSet(request.DataSet));
                    AxReport restored = restoration(report, [request.DataSet.Name.Trim()]);
                    changes.AddRange(RestoreDiff.Compare(new AxReport { Name = request.Report }, restored));
                    report = restored;
                }
                scratch.Service.CreateReport(report, new ModelSaveInfo(scratch.Info));
                return File.ReadAllBytes(scratch.ReportFile(request.Report));
            }
        }

        private static CreateReportResponse Fail(CreateReportResponse response, string message)
        {
            response.Succeeded = false;
            response.Messages.Insert(0, "Error: " + char.ToUpperInvariant(message[0]) + message.Substring(1));
            return response;
        }
    }
}
