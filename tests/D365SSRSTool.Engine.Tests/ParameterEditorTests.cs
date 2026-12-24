using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using D365SSRSTool.Contracts;
using D365SSRSTool.Engine.Reports;
using Xunit;

namespace D365SSRSTool.Engine.Tests
{
    /// <summary>
    /// A report parameter's properties changed: answered, written only with Save, and then only when the copy the
    /// metadata API wrote differs from the file in its parameters alone.
    /// </summary>
    public sealed class ParameterEditorTests : IDisposable
    {
        private const string Parameter = "<AxReportParameterBase i:type=\"AxReportParameter\"><Name>ShowTotals</Name><DataType>System.Boolean</DataType><DefaultValue /><Values /></AxReportParameterBase>";

        private readonly string _folder = Path.Combine(Path.GetTempPath(), "D365SSRSTool.Engine.Tests", Guid.NewGuid().ToString("N"));
        private readonly string _file;
        private readonly List<FakeReportWorkspace> _workspaces = [];

        private static readonly string Read = FakeReportWorkspace.Report("<AxReportDataSetField><Name>Id</Name></AxReportDataSetField>", parameters: Parameter);
        private static readonly string Edited = Read.Replace("<DataType>System.Boolean</DataType>", "<DataType>System.Boolean</DataType><PromptString>@SYS1</PromptString>");

        private static readonly RestoreChange PromptChanged = new()
        {
            Area = RestoreChange.ReportParameterArea, Name = "ShowTotals", Change = RestoreChange.Changed, Details = "PromptString:  -> @SYS1",
        };

        public ParameterEditorTests()
        {
            _file = Path.Combine(_folder, "Pkg", "Model", "AxReport", "Invoice.xml");
            Directory.CreateDirectory(Path.GetDirectoryName(_file));
            File.WriteAllText(_file, Read, new UTF8Encoding(true));
        }

        public void Dispose()
        {
            try
            {
                File.SetAttributes(_file, FileAttributes.Normal);
                Directory.Delete(_folder, recursive: true);
            }
            catch (IOException) { }
        }

        private ParameterEditor Editor(string written = null, List<RestoreChange> changes = null) =>
            new((file, report, folder) =>
            {
                var workspace = new FakeReportWorkspace(written ?? Edited, changes ?? [PromptChanged]);
                _workspaces.Add(workspace);
                return workspace;
            }, Path.Combine(_folder, "work"));

        private ParameterRequest Request(bool save) => new() { Report = "Invoice", ReportFile = _file, Parameter = "ShowTotals", PromptString = "@SYS1", Save = save };

        [Fact]
        public void The_change_is_answered_and_written_only_with_save()
        {
            var steps = new List<string>();

            ParameterResponse answered = Editor().Edit(Request(save: false), steps.Add);

            Assert.True(answered.Succeeded, string.Join(" | ", answered.Messages));
            Assert.False(answered.Saved);
            Assert.Equal("PromptString:  -> @SYS1", answered.Changes.Single().Details);
            Assert.Equal("@SYS1", _workspaces.Single().Edits.Single().PromptString);
            Assert.Equal(["Changing the parameter ShowTotals of Invoice..."], steps);
            Assert.Equal(Read, File.ReadAllText(_file));

            ParameterResponse written = Editor().Edit(Request(save: true), null);

            Assert.True(written.Saved, string.Join(" | ", written.Messages));
            Assert.Equal(Edited, File.ReadAllText(_file));
            Assert.All(_workspaces, w => Assert.True(w.Disposed));
        }

        [Fact]
        public void A_change_that_would_touch_more_than_the_parameters_writes_nothing()
        {
            string withField = Edited.Replace("<Name>Id</Name>", "<Name>Id</Name></AxReportDataSetField><AxReportDataSetField><Name>Amount</Name>");

            ParameterResponse response = Editor(withField).Edit(Request(save: true), null);

            Assert.False(response.Succeeded);
            Assert.Equal("Error: Saved through the metadata API, the file would also change its DataSets: nothing was written.", response.Messages[0]);
            Assert.Equal(Read, File.ReadAllText(_file));
        }

        [Fact]
        public void Values_it_already_has_write_nothing()
        {
            DateTime written = File.GetLastWriteTimeUtc(_file);

            ParameterResponse response = Editor(changes: []).Edit(Request(save: true), null);

            Assert.True(response.Succeeded);
            Assert.False(response.Saved);
            Assert.Equal("Info: ShowTotals already has these values, nothing was written.", response.Messages.Single());
            Assert.Equal(written, File.GetLastWriteTimeUtc(_file));
        }

        [Fact]
        public void A_read_only_file_is_refused_before_anything_is_read()
        {
            File.SetAttributes(_file, FileAttributes.ReadOnly);

            ParameterResponse response = Editor().Edit(Request(save: true), null);

            Assert.False(response.Succeeded);
            Assert.Contains("is read-only", response.Messages[0]);
            Assert.Empty(_workspaces);
        }

        [Fact]
        public void An_unknown_parameter_or_value_is_refused()
        {
            var editor = new ParameterEditor((file, report, folder) => new ThrowingWorkspace(), _folder);

            ParameterResponse response = editor.Edit(Request(save: true), null);

            Assert.False(response.Succeeded);
            Assert.Equal("Error: Invoice has no report parameter ShowTotals.", response.Messages[0]);
            Assert.Equal(Read, File.ReadAllText(_file));
            Assert.Equal("Error: A parameter change needs a report, its file and the parameter.",
                         Editor().Edit(new ParameterRequest { Report = "Invoice", ReportFile = _file }, null).Messages[0]);
        }

        private sealed class ThrowingWorkspace : IReportWorkspace
        {
            public string ReportName => "Invoice";
            public IReadOnlyList<string> DataSetNames => [];
            public List<RestoreChange> Restore(IList<string> dataSets) => throw new NotSupportedException();
            public List<RestoreChange> AddDataSet(NewDataSet dataSet) => throw new NotSupportedException();
            public List<RestoreChange> RemoveDataSet(string name) => throw new NotSupportedException();
            public List<RestoreChange> EditParameter(ParameterRequest edit) => throw new ArgumentException("Invoice has no report parameter ShowTotals.");
            public byte[] SaveChanged() => throw new InvalidOperationException("Nothing was restored or changed.");
            public void Dispose() { }
        }
    }
}
