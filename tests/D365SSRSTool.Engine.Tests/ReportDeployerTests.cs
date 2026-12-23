using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using D365SSRSTool.Contracts;
using D365SSRSTool.Engine.Reports;
using Xunit;

namespace D365SSRSTool.Engine.Tests
{
    /// <summary>
    /// Deploy from the app: the precision designs as saved in the AxReport file, generated in the package layout, then
    /// sent to the server; nothing sent when generation fails. The generator and the server are stand-ins here.
    /// </summary>
    public sealed class ReportDeployerTests : IDisposable
    {
        private readonly string _folder = Path.Combine(Path.GetTempPath(), "D365SSRSTool.Engine.Tests", Guid.NewGuid().ToString("N"));
        private readonly FakeServer _server = new FakeServer();
        private IReadOnlyDictionary<string, string> _texts;
        private string _root;
        private int _generations;

        public ReportDeployerTests() => Directory.CreateDirectory(_folder);

        public void Dispose()
        {
            try
            {
                Directory.Delete(_folder, recursive: true);
            }
            catch (IOException)
            {
                // Left in the temporary folder.
            }
        }

        private string WriteReport(string name) =>
            Write(name + ".xml",
                "<?xml version=\"1.0\" encoding=\"utf-8\"?>\r\n<AxReport xmlns:i=\"http://www.w3.org/2001/XMLSchema-instance\" xmlns=\"Microsoft.Dynamics.AX.Metadata.V2\">\r\n" +
                $"\t<Name>{name}</Name>\r\n\t<Designs>\r\n" +
                "\t\t<AxReportDesign xmlns=\"\" i:type=\"AxReportAutoDesign\">\r\n\t\t\t<Name>Auto</Name>\r\n\t\t</AxReportDesign>\r\n" +
                "\t\t<AxReportDesign xmlns=\"\" i:type=\"AxReportPrecisionDesign\">\r\n\t\t\t<Name>Report</Name>\r\n" +
                "\t\t\t<Text>&lt;Report&gt;saved&lt;/Report&gt;</Text>\r\n\t\t</AxReportDesign>\r\n" +
                "\t\t<AxReportDesign xmlns=\"\" i:type=\"AxReportPrecisionDesign\">\r\n\t\t\t<Name>Report_CN</Name>\r\n" +
                "\t\t\t<Text>&lt;Report&gt;cn&lt;/Report&gt;</Text>\r\n\t\t</AxReportDesign>\r\n" +
                "\t</Designs>\r\n</AxReport>");

        private string Write(string name, string text)
        {
            string path = Path.Combine(_folder, name);
            File.WriteAllText(path, text);
            return path;
        }

        /// <summary>A generator writing one file per design of <paramref name="designs"/>, with the diagnostics given.</summary>
        private ReportDeployer Deployer(string[] designs, int errors = 0, params string[] diagnostics) =>
            new ReportDeployer((report, root, texts) =>
            {
                _generations++;
                _texts = texts;
                _root = root;
                var result = new ServerRdlResult { ReportName = report, Module = "SOG_Reports", ErrorCount = errors };
                string reports = Path.Combine(root, "SOG_Reports", "Reports");
                Directory.CreateDirectory(reports);
                foreach (string design in designs)
                {
                    string file = Path.Combine(reports, $"{report}.{design}.rdl");
                    File.WriteAllText(file, "<Report />");
                    result.Files.Add(file);
                }
                result.Diagnostics.AddRange(diagnostics);
                return result;
            }, () => _server, Path.Combine(_folder, "work"));

        [Fact]
        public void Deploys_the_designs_as_saved_in_the_report_file()
        {
            string file = WriteReport("SOG_Invoice");
            var steps = new List<string>();

            DeployResponse response = Deployer(new[] { "Auto", "Report", "Report_CN" })
                .Deploy(new DeployRequest { Report = "SOG_Invoice", ReportFile = file }, steps.Add);

            Assert.True(response.Succeeded, string.Join(" | ", response.Messages));
            // Precision designs only, as saved (the metadata's copy may be older); the auto design is the metadata's.
            Assert.Equal(new[] { "Report=<Report>saved</Report>", "Report_CN=<Report>cn</Report>" },
                         _texts.OrderBy(t => t.Key).Select(t => $"{t.Key}={t.Value}"));
            Assert.Equal(new[] { "SOG_Invoice.Auto.rdl", "SOG_Invoice.Report.rdl", "SOG_Invoice.Report_CN.rdl" },
                         _server.Deployed.Select(Path.GetFileName));
            Assert.All(_server.Deployed, f => Assert.Equal("SOG_Reports", Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(f)))));
            Assert.Equal(new[] { "Auto", "Report", "Report_CN" }, response.Designs);
            Assert.Equal("http://fake/ReportServer", response.Server);
            Assert.Equal("SOG_Reports", response.Module);
            Assert.Equal(2, steps.Count);
            Assert.StartsWith("Generating the server RDL of SOG_Invoice", steps[0]);
            Assert.Equal("Deploying SOG_Invoice (Auto, Report, Report_CN) to http://fake/ReportServer...", steps[1]);
            Assert.False(Directory.Exists(_root), "the generated files are deleted after the deployment");
        }

        [Fact]
        public void A_generation_error_deploys_nothing()
        {
            string file = WriteReport("SOG_Invoice");

            DeployResponse response = Deployer(new[] { "Report" }, errors: 1, "Report: the expression is not valid")
                .Deploy(new DeployRequest { Report = "SOG_Invoice", ReportFile = file });

            Assert.False(response.Succeeded);
            Assert.Empty(_server.Deployed);
            Assert.Null(response.Server);
            Assert.Empty(response.Designs);
            Assert.Equal("Error: the server RDL of SOG_Invoice was not generated, nothing was deployed.", response.Messages[0]);
            Assert.Contains("Generation: Report: the expression is not valid", response.Messages);
        }

        [Fact]
        public void Generation_warnings_still_deploy()
        {
            DeployResponse response = Deployer(new[] { "Report" }, errors: 0, "a field is never used")
                .Deploy(new DeployRequest { Report = "SOG_Invoice" });

            Assert.True(response.Succeeded);
            Assert.Null(_texts);                 // no file: the designs the metadata holds
            Assert.Single(_server.Deployed);
            Assert.Contains("Generation warning: a field is never used", response.Messages);
        }

        [Fact]
        public void A_server_error_is_a_failure_and_comes_first()
        {
            _server.Answer = new List<DeployMessage>
            {
                new DeployMessage(false, "Info: SOG_Invoice.Report, SOG_Reports has been deployed"),
                DeployMessage.Error("The request failed with HTTP status 401: Unauthorized."),
            };

            DeployResponse response = Deployer(new[] { "Report" }).Deploy(new DeployRequest { Report = "SOG_Invoice" });

            Assert.False(response.Succeeded);
            Assert.Empty(response.Designs);
            Assert.Equal("Error: The request failed with HTTP status 401: Unauthorized.", response.Messages[0]);
        }

        [Theory]
        [InlineData("missing")]
        [InlineData("other report")]
        [InlineData("not xml")]
        public void A_report_file_that_cannot_be_used_generates_nothing(string kind)
        {
            string file = kind == "missing" ? Path.Combine(_folder, "SOG_Invoice.xml")
                : kind == "other report" ? WriteReport("SOG_Other")
                : Write("SOG_Invoice.xml", "not xml");

            DeployResponse response = Deployer(new[] { "Report" }).Deploy(new DeployRequest { Report = "SOG_Invoice", ReportFile = file });

            Assert.False(response.Succeeded);
            Assert.Equal(0, _generations);
            Assert.Empty(_server.Deployed);
            Assert.StartsWith("Error: The report file ", response.Messages.Single());
        }

        private sealed class FakeServer : IReportServer
        {
            public List<string> Deployed { get; } = new List<string>();

            public IList<DeployMessage> Answer { get; set; } = new List<DeployMessage> { new DeployMessage(false, "Info: deployed") };

            public string Url => "http://fake/ReportServer";

            public IList<DeployMessage> Deploy(IList<string> rdlFiles)
            {
                Deployed.AddRange(rdlFiles);
                return Answer;
            }
        }
    }
}
