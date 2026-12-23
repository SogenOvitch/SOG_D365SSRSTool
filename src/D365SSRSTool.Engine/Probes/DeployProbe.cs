using System;
using System.Collections.Generic;
using System.IO;
using D365SSRSTool.Contracts;
using D365SSRSTool.Engine.Reports;

namespace D365SSRSTool.Engine.Probes
{
    /// <summary>
    /// "Build then deploy" outside Visual Studio, as the app's Deploy does it (<see cref="ReportDeployer"/>): the server
    /// RDL of each report generated into a scratch folder (as the build would into <c>&lt;Package&gt;\Reports</c>),
    /// then deployed with the public <c>RdlDeployment</c> Visual Studio's build calls. <b>Changes the report server</b>
    /// (the reports are replaced there) unless <c>--dry-run</c> is given.
    /// </summary>
    internal static class DeployProbe
    {
        /// <param name="reportFile">An AxReport file to take the precision designs from (one report only); null: the metadata's.</param>
        /// <param name="dryRun">Generates and keeps the files, deploys nothing.</param>
        public static int Run(string packagesFolder, IList<string> reportNames, string outputFolder, string reportFile = null, bool dryRun = false)
        {
            if (reportNames.Count == 0)
            {
                Console.Error.WriteLine("Name the reports to deploy: --report <name> (repeatable). Nothing is deployed by default.");
                return 2;
            }
            if (reportFile != null && reportNames.Count != 1)
            {
                Console.Error.WriteLine("--file goes with one --report.");
                return 2;
            }

            ServerRdlGenerator generator = null;
            var deployer = new ReportDeployer(
                (report, root, texts) => (generator ?? (generator = new ServerRdlGenerator(packagesFolder))).GenerateInPackageLayout(report, root, texts),
                () => dryRun ? (IReportServer)new DryRunServer() : new LocalReportServer(),
                outputFolder,
                keepFiles: true);

            int deployed = 0, failed = 0;
            foreach (string name in reportNames)
            {
                DeployResponse response = deployer.Deploy(new DeployRequest { Report = name, ReportFile = reportFile }, Console.WriteLine);
                if (response.Succeeded) deployed++; else failed++;
                Console.WriteLine($"{(response.Succeeded ? "DONE  " : "FAIL  ")} {name} ({response.Module}): {string.Join(", ", response.Designs)} " +
                                  $"in {response.Milliseconds / 1000.0:0.0} s, files in {deployer.LastFolder}");
                foreach (string message in response.Messages) Console.WriteLine($"         {message}");
            }

            Console.WriteLine();
            Console.WriteLine($"Reports: {deployed} {(dryRun ? "generated (--dry-run: nothing deployed)" : "deployed")}, {failed} failed.");
            return failed == 0 ? 0 : 1;
        }

        /// <summary>A server that receives nothing: what would be deployed, and where.</summary>
        private sealed class DryRunServer : IReportServer
        {
            public string Url => "(dry run, nothing deployed)";

            public IList<DeployMessage> Deploy(IList<string> rdlFiles)
            {
                var messages = new List<DeployMessage>();
                foreach (string file in rdlFiles)
                    messages.Add(new DeployMessage(false, $"Info: would deploy /Dynamics/{Path.GetFileNameWithoutExtension(file)} ({new FileInfo(file).Length} bytes)"));
                return messages;
            }
        }
    }
}
