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
    /// The dataset Restore's two steps, with a fake copy of the report (the metadata API and the Restore itself run in
    /// the real engine only): nothing written until asked, and then only when the file is the one restored and only the
    /// report's datasets and parameters differ.
    /// </summary>
    public sealed class DataSetRestorerTests : IDisposable
    {
        private readonly string _folder = Path.Combine(Path.GetTempPath(), "D365SSRSTool.Engine.Tests", Guid.NewGuid().ToString("N"));
        private readonly string _file;
        private readonly List<FakeReportWorkspace> _workspaces = [];

        public DataSetRestorerTests()
        {
            _file = Path.Combine(_folder, "SOG_Reports", "SOG_Reports", "AxReport", "Invoice.xml");
            Directory.CreateDirectory(Path.GetDirectoryName(_file));
            File.WriteAllText(_file, FakeReportWorkspace.Report(fields: "<AxReportDataSetField><Name>Id</Name></AxReportDataSetField>"), new UTF8Encoding(true));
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

        private static readonly string Restored = FakeReportWorkspace.Report(fields: "<AxReportDataSetField><Name>Id</Name></AxReportDataSetField><AxReportDataSetField><Name>Amount</Name></AxReportDataSetField>");

        private static readonly RestoreChange AmountAdded = new() { Area = RestoreChange.FieldArea, DataSet = "Lines", Name = "Amount", Change = RestoreChange.Added, Details = "System.Decimal" };

        private DataSetRestorer Restorer(string written = null, RestoreChange[] changes = null) =>
            new((file, report, folder) =>
            {
                var workspace = new FakeReportWorkspace(written ?? Restored, changes is null ? [AmountAdded] : changes.ToList());
                _workspaces.Add(workspace);
                return workspace;
            }, Path.Combine(_folder, "work"));

        private RestoreRequest Request(bool save, params string[] dataSets) =>
            new() { Report = "Invoice", ReportFile = _file, Save = save, DataSets = dataSets.Length == 0 ? null : dataSets.ToList() };

        [Fact]
        public void The_changes_come_first_and_the_file_is_written_only_when_saved()
        {
            DataSetRestorer restorer = Restorer();
            string read = File.ReadAllText(_file);
            var steps = new List<string>();

            RestoreResponse computed = restorer.Restore(Request(save: false, "lines"), steps.Add);

            Assert.True(computed.Succeeded, string.Join(" | ", computed.Messages));
            Assert.False(computed.Saved);
            Assert.Equal(["Lines"], computed.DataSets);                                  // the dataset's own name
            Assert.Equal(["Lines"], _workspaces.Single().Restores.Single());
            Assert.Equal("Amount", computed.Changes.Single().Name);
            Assert.Equal(["Restoring the dataset Lines of Invoice from the data provider class, query or enum (a few seconds each)..."], steps);
            Assert.Equal(read, File.ReadAllText(_file));

            RestoreResponse written = restorer.Restore(Request(save: true, "Lines"), steps.Add);

            Assert.True(written.Succeeded, string.Join(" | ", written.Messages));
            Assert.True(written.Saved);
            Assert.Equal(Restored, File.ReadAllText(_file));
            Assert.True(_workspaces.Single().Disposed);
            Assert.False(File.Exists(_file + ".restore.tmp"));
        }

        [Fact]
        public void Every_dataset_is_restored_when_none_is_named()
        {
            var steps = new List<string>();
            RestoreResponse computed = Restorer().Restore(Request(save: false), steps.Add);

            Assert.Equal(["Lines", "Header"], computed.DataSets);
            Assert.Empty(_workspaces.Single().Restores.Single());                        // empty: the Restore of every dataset
            Assert.StartsWith("Restoring 2 datasets (Lines, Header) of Invoice", steps.Single());
        }

        [Fact]
        public void A_save_without_a_restore_before_it_writes_nothing()
        {
            string read = File.ReadAllText(_file);

            RestoreResponse response = Restorer().Restore(Request(save: true), null);

            Assert.False(response.Succeeded);
            Assert.StartsWith("Error: Restore first, then save", response.Messages[0]);
            Assert.Equal(read, File.ReadAllText(_file));
        }

        [Fact]
        public void A_file_changed_since_the_restore_is_left_as_it_is()
        {
            DataSetRestorer restorer = Restorer();
            restorer.Restore(Request(save: false), null);
            File.AppendAllText(_file, "\r\n");                                           // saved meanwhile, in Visual Studio say
            string changed = File.ReadAllText(_file);

            RestoreResponse response = restorer.Restore(Request(save: true), null);

            Assert.False(response.Succeeded);
            Assert.Contains("changed since the restore was computed", response.Messages[0]);
            Assert.Equal(changed, File.ReadAllText(_file));
            Assert.True(_workspaces.Single().Disposed);
        }

        [Fact]
        public void A_save_that_would_change_a_design_too_writes_nothing()
        {
            DataSetRestorer restorer = Restorer(FakeReportWorkspace.Report(fields: "<AxReportDataSetField><Name>Id</Name></AxReportDataSetField>", design: "RDL\n"));
            string read = File.ReadAllText(_file);
            restorer.Restore(Request(save: false), null);

            RestoreResponse response = restorer.Restore(Request(save: true), null);

            Assert.False(response.Succeeded);
            Assert.Equal("Error: Saved through the metadata API, the file would also change its Designs: nothing was written.", response.Messages[0]);
            Assert.Equal(read, File.ReadAllText(_file));
        }

        [Fact]
        public void A_restore_that_changes_nothing_writes_nothing()
        {
            DataSetRestorer restorer = Restorer(changes: []);
            restorer.Restore(Request(save: false), null);
            DateTime written = File.GetLastWriteTimeUtc(_file);

            RestoreResponse saved = restorer.Restore(Request(save: true), null);

            Assert.True(saved.Succeeded);
            Assert.False(saved.Saved);
            Assert.Equal(written, File.GetLastWriteTimeUtc(_file));
        }

        [Fact]
        public void A_dataset_is_added_or_removed_in_the_same_two_steps()
        {
            DataSetRestorer restorer = Restorer();
            RestoreRequest Adding(bool save) => new() { Report = "Invoice", ReportFile = _file, Save = save, Add = new NewDataSet { Name = "More", SourceType = NewDataSet.DataProvider, Source = "MoreDP.MoreTmp" } };
            string read = File.ReadAllText(_file);

            RestoreResponse computed = restorer.Restore(Adding(save: false), null);

            Assert.True(computed.Succeeded, string.Join(" | ", computed.Messages));
            Assert.Equal(["More"], computed.DataSets);
            Assert.Equal(["add More from MoreDP.MoreTmp"], _workspaces.Single().DataSetEdits);
            Assert.Equal(read, File.ReadAllText(_file));

            // A save asked for something else than what was computed: a restore of it, its removal.
            Assert.StartsWith("Error: Restore first, then save", restorer.Restore(Request(save: true, "More"), null).Messages[0]);
            Assert.StartsWith("Error: Restore first, then save", restorer.Restore(new RestoreRequest { Report = "Invoice", ReportFile = _file, Save = true, Remove = "More" }, null).Messages[0]);
            Assert.Equal(read, File.ReadAllText(_file));

            Assert.True(restorer.Restore(Adding(save: true), null).Saved);
            Assert.Equal(Restored, File.ReadAllText(_file));

            restorer.Restore(new RestoreRequest { Report = "Invoice", ReportFile = _file, Remove = "Lines" }, null);
            Assert.Equal(["remove Lines"], _workspaces.Last().DataSetEdits);
        }

        [Fact]
        public void A_read_only_file_is_not_written()
        {
            DataSetRestorer restorer = Restorer();
            restorer.Restore(Request(save: false), null);
            File.SetAttributes(_file, FileAttributes.ReadOnly);

            RestoreResponse response = restorer.Restore(Request(save: true), null);

            Assert.False(response.Succeeded);
            Assert.Contains("is read-only", response.Messages[0]);
        }

        [Theory]
        [InlineData("Nope", "Error: Invoice has no dataset Nope.")]
        [InlineData(null, "Error: A restore needs a report and its file.")]
        public void A_request_naming_what_is_not_there_is_refused(string dataSet, string message)
        {
            RestoreRequest request = dataSet is null ? new RestoreRequest { Report = "Invoice" } : Request(save: false, dataSet);

            RestoreResponse response = Restorer().Restore(request, null);

            Assert.False(response.Succeeded);
            Assert.Equal(message, response.Messages[0]);
        }

        [Fact]
        public void Only_the_datasets_and_parameters_may_differ_and_the_layout_does_not_count()
        {
            string before = FakeReportWorkspace.Report(fields: "<AxReportDataSetField><Name>Id</Name></AxReportDataSetField>");

            string[] restored = DataSetRestorer.Restored;

            Assert.Null(ReportFileWriter.OtherElementChanged(before, Restored, restored));
            Assert.Null(ReportFileWriter.OtherElementChanged(before, before.Replace("\r\n\t", "\n  "), restored));   // laid out otherwise
            Assert.Equal("Designs", ReportFileWriter.OtherElementChanged(before, before.Replace("<Text>RDL</Text>", "<Text>RDL2</Text>"), restored));
            Assert.Equal("DataMethods", ReportFileWriter.OtherElementChanged(before, before.Replace("<DataMethods />", "<DataMethods i:nil=\"true\" />"), restored));
            Assert.Equal("DataSets", ReportFileWriter.OtherElementChanged(before, Restored, ParameterEditor.Changed));   // a parameter change may not touch them
        }
    }
}
