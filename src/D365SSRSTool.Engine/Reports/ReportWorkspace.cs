using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using D365KnowledgeBase.Devbox;
using D365SSRSTool.Contracts;
using Microsoft.Dynamics.AX.Metadata.Core.MetaModel;          // ParameterVisibility
using Microsoft.Dynamics.AX.Metadata.MetaModel;               // AxReport, ModelInfo, ModelSaveInfo
using Microsoft.Dynamics.AX.Metadata.Providers;               // IMetadataProvider
using Microsoft.Dynamics.AX.Metadata.Service;                 // IMetaModelService, MetaModelServiceFactory
using Microsoft.Dynamics.AX.Metadata.Storage;                 // MetadataProviderFactory

namespace D365SSRSTool.Engine.Reports
{
    /// <summary>A copy of <paramref name="reportFile"/> to change, in <paramref name="folder"/>: <see cref="ScratchReportWorkspace"/>.</summary>
    internal delegate IReportWorkspace ReportWorkspaceFactory(string reportFile, string reportName, string folder);

    /// <summary>
    /// A copy of one AxReport file, read and written through the metadata API, on which datasets are restored or a
    /// parameter changed: the real file is replaced only once the result is checked (<see cref="ReportFileWriter"/>).
    /// Holds every F&amp;O type of those changes.
    /// </summary>
    internal interface IReportWorkspace : IDisposable
    {
        /// <summary>The report's name, as the file holds it.</summary>
        string ReportName { get; }

        /// <summary>The report's datasets, in file order.</summary>
        IReadOnlyList<string> DataSetNames { get; }

        /// <summary>Restores the datasets named (empty: all) on a copy of the report; answers what changed and keeps the result.</summary>
        List<RestoreChange> Restore(IList<string> dataSets);

        /// <summary>Adds a dataset to a copy of the report and restores it; answers what it brought and keeps the result.</summary>
        List<RestoreChange> AddDataSet(NewDataSet dataSet);

        /// <summary>
        /// Takes a dataset away from a copy of the report, with the report parameters only it was bound to and nothing else
        /// names; answers what went and keeps the result.
        /// </summary>
        List<RestoreChange> RemoveDataSet(string name);

        /// <summary>
        /// Sets the properties <paramref name="edit"/> gives of one report parameter on a copy of the report, a new one or one
        /// taken away included; answers what changed and keeps the result. An unknown parameter or value: <see cref="ArgumentException"/>.
        /// </summary>
        List<RestoreChange> EditParameter(ParameterRequest edit);

        /// <summary>Writes the last restore or parameter change into the copy; answers the bytes of the file written.</summary>
        byte[] SaveChanged();
    }

    /// <summary>
    /// The copy of <c>&lt;root&gt;\&lt;Package&gt;\&lt;Model&gt;\AxReport\&lt;Report&gt;.xml</c> in a <see cref="ScratchModel"/> under a
    /// scratch root, read through a disk provider of its own: no cache older than the file, and a scratch packages folder
    /// works as well as PackagesLocalDirectory.
    /// </summary>
    internal sealed class ScratchReportWorkspace : IReportWorkspace
    {
        /// <summary>The Restore of the named datasets (empty: all): <c>ReportRefresher.WithRestoredDataSets</c>.</summary>
        public delegate AxReport Restoration(AxReport report, ICollection<string> dataSets);

        private readonly ScratchModel _scratch;
        private readonly Restoration _restoration;
        private readonly AxReport _stored;
        private AxReport _changed;

        public ScratchReportWorkspace(string reportFile, string reportName, string scratchRoot, Restoration restoration)
        {
            // <root>\<Package>\<Model>\AxReport\<Report>.xml
            DirectoryInfo elements = new FileInfo(reportFile).Directory;
            DirectoryInfo modelFolder = elements?.Parent, packageFolder = modelFolder?.Parent;
            if (elements is null || packageFolder?.Parent is null || !string.Equals(elements.Name, "AxReport", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"{reportFile} is not in a package folder's AxReport folder.");
            _restoration = restoration;
            _scratch = new ScratchModel(modelFolder.FullName, scratchRoot);
            try
            {
                string copy = _scratch.ReportFile(Path.GetFileNameWithoutExtension(reportFile));
                File.Copy(reportFile, copy, overwrite: true);
                File.SetAttributes(copy, FileAttributes.Normal);   // files under source control can be read-only
                _stored = _scratch.Service.GetReport(reportName) ?? throw new InvalidOperationException($"The metadata API finds no report {reportName} in {reportFile}.");
            }
            catch
            {
                _scratch.Dispose();
                throw;
            }
            ReportName = _stored.Name;
            DataSetNames = _stored.DataSets.Select(d => d.Name).ToList();
        }

        public string ReportName { get; }

        public IReadOnlyList<string> DataSetNames { get; }

        public List<RestoreChange> Restore(IList<string> dataSets)
        {
            _changed = _restoration(Read(ReportName), dataSets.ToList());   // a fresh copy: the one compared with stays as read
            return RestoreDiff.Compare(_stored, _changed);
        }

        public List<RestoreChange> AddDataSet(NewDataSet dataSet)
        {
            AxReport report = Read(ReportName);
            if (report.DataSets.Any(d => Same(d.Name, dataSet.Name))) throw new ArgumentException($"{ReportName} has a dataset {dataSet.Name} already.");
            report.DataSets.Add(ReportElements.DataSet(dataSet));
            _changed = _restoration(report, [dataSet.Name]);
            return RestoreDiff.Compare(_stored, _changed);
        }

        public List<RestoreChange> RemoveDataSet(string name)
        {
            AxReport report = Read(ReportName);
            AxReportDataSet dataSet = report.DataSets.FirstOrDefault(d => Same(d.Name, name)) ?? throw new ArgumentException($"{ReportName} has no dataset {name}.");
            report.DataSets.Remove(dataSet);
            ReportElements.RemoveParametersOf(dataSet, report);
            _changed = report;
            return RestoreDiff.Compare(_stored, _changed);
        }

        public List<RestoreChange> EditParameter(ParameterRequest edit)
        {
            AxReport report = Read(ReportName);
            AxReportParameter parameter = RestoreDiff.ReportParameters(report.DefaultParameterGroup).FirstOrDefault(p => Same(p.Name, edit.Parameter));
            if (edit.Action == ParameterRequest.Add)
            {
                if (parameter != null) throw new ArgumentException($"{ReportName} has a parameter {parameter.Name} already.");
                parameter = ReportElements.Parameter(edit.Parameter, edit.DataType);
                report.DefaultParameterGroup.ReportParameterBases.Add(parameter);
            }
            else if (parameter is null) throw new ArgumentException($"{ReportName} has no report parameter {edit.Parameter}.");
            if (edit.Action == ParameterRequest.Remove)
            {
                AxReportDataSet bound = report.DataSets.FirstOrDefault(d => d.Parameters.Any(p => Same(p.Parameter, parameter.Name)));
                if (bound != null) throw new ArgumentException($"{parameter.Name} is a parameter of the dataset {bound.Name}: it goes with it, or with a Restore once its contract no longer has it.");
                ReportElements.Remove(report.DefaultParameterGroup, parameter);
                _changed = report;
                return RestoreDiff.Compare(_stored, _changed);
            }
            if (edit.PromptString != null) parameter.PromptString = edit.PromptString.Length == 0 ? null : edit.PromptString;
            if (edit.UserVisibility != null)
            {
                if (!Enum.TryParse(edit.UserVisibility, ignoreCase: true, out ParameterVisibility visibility) || !Enum.IsDefined(typeof(ParameterVisibility), visibility))
                    throw new ArgumentException($"UserVisibility is {string.Join(", ", Enum.GetNames(typeof(ParameterVisibility)))}, not {edit.UserVisibility}.");
                parameter.UserVisibility = visibility;
            }
            if (edit.AllowBlank is bool allowBlank) parameter.AllowBlank = allowBlank;
            if (edit.Nullable is bool nullable) parameter.Nullable = nullable;
            if (edit.MultiValue is bool multiValue) parameter.MultiValue = multiValue;
            // No default is the base type, empty (<DefaultValue />), as Visual Studio writes it; a value or expression is an unbound one.
            if (edit.DefaultValue != null)
                parameter.DefaultValue = edit.DefaultValue.Length == 0 ? new AxReportParameterDefault() : new AxReportUnboundDefault { Name = "UnboundDefault", Value = edit.DefaultValue };
            _changed = report;
            return RestoreDiff.Compare(_stored, _changed);
        }

        public byte[] SaveChanged()
        {
            if (_changed is null) throw new InvalidOperationException("Nothing was restored or changed.");
            _scratch.Service.UpdateReport(_changed, new ModelSaveInfo(_scratch.Info));
            return File.ReadAllBytes(_scratch.ReportFile(ReportName));
        }

        private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        private AxReport Read(string name) => _scratch.Service.GetReport(name) ?? throw new InvalidOperationException($"The metadata API could not read {name}.");

        public void Dispose() => _scratch.Dispose();
    }
}
