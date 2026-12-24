using System;
using System.IO;
using System.Linq;
using System.Text;
using D365SSRSTool.Contracts;
using D365SSRSTool.Engine.Reports;
using Xunit;

namespace D365SSRSTool.Engine.Tests
{
    /// <summary>What a new report is checked for, and its file put into the model; the report itself is a stand-in's.</summary>
    public sealed class ReportCreatorTests : IDisposable
    {
        private readonly string _folder = Path.Combine(Path.GetTempPath(), "D365SSRSTool.Engine.Tests", Guid.NewGuid().ToString("N"));
        private readonly string _model;
        private int _built;

        public ReportCreatorTests() => Directory.CreateDirectory(_model = Path.Combine(_folder, "Pkg", "Model"));

        public void Dispose()
        {
            try { Directory.Delete(_folder, recursive: true); }
            catch (IOException) { }
        }

        private ReportCreator Creator(Exception failure = null) => new((request, scratch, changes) =>
        {
            _built++;
            if (failure != null) throw failure;
            if (request.DataSet != null) changes.Add(new RestoreChange { Area = RestoreChange.DataSetArea, Name = request.DataSet.Name, Change = RestoreChange.Added });
            return Encoding.UTF8.GetBytes("<AxReport><Name>" + request.Report + "</Name></AxReport>");
        }, Path.Combine(_folder, "work"));

        private CreateReportRequest Request(string report = "Invoice", string design = "Report") => new() { Report = report, ModelFolder = _model, Design = design, DesignText = "RDL" };

        [Fact]
        public void The_file_goes_into_the_model_and_says_what_its_dataset_brought()
        {
            CreateReportRequest request = Request();
            request.DataSet = new NewDataSet { Name = "Lines", SourceType = NewDataSet.Query, Source = "InvoiceQuery" };

            CreateReportResponse created = Creator().Create(request, null);

            Assert.True(created.Succeeded, string.Join(" | ", created.Messages));
            Assert.Equal(Path.Combine(_model, "AxReport", "Invoice.xml"), created.File);
            Assert.Equal("Lines", created.Changes.Single().Name);
            Assert.Equal("<AxReport><Name>Invoice</Name></AxReport>", File.ReadAllText(created.File));
        }

        [Fact]
        public void A_file_that_exists_is_never_written()
        {
            string file = Creator().Create(Request(), null).File;
            File.WriteAllText(file, "his own");

            CreateReportResponse again = Creator().Create(Request(), null);

            Assert.False(again.Succeeded);
            Assert.EndsWith("exists already.", again.Messages[0]);
            Assert.Equal("his own", File.ReadAllText(file));
            Assert.Equal(1, _built);
        }

        [Theory]
        [InlineData("My report", "Report", "Error: \"My report\" is not a report name.")]
        [InlineData("..\\Invoice", "Report", "Error: \"..\\Invoice\" is not a report name.")]
        [InlineData("Invoice", "", "Error: \"\" is not a design name.")]
        public void A_name_that_cannot_be_is_refused(string report, string design, string message)
        {
            CreateReportResponse refused = Creator().Create(Request(report, design), null);

            Assert.False(refused.Succeeded);
            Assert.Equal(message, refused.Messages[0]);
            Assert.Equal(0, _built);
        }

        [Fact]
        public void A_report_that_could_not_be_made_leaves_nothing_in_the_model()
        {
            CreateReportResponse failed = Creator(new InvalidOperationException("the class does not exist.")).Create(Request(), null);

            Assert.False(failed.Succeeded);
            Assert.Equal("Error: The class does not exist.", failed.Messages[0]);
            Assert.False(Directory.Exists(Path.Combine(_model, "AxReport")));
        }
    }
}
