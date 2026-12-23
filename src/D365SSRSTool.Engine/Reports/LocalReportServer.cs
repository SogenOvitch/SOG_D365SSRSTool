using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Principal;
using System.ServiceProcess;
using Microsoft.Dynamics.AX.Metadata.XppCompiler;             // DiagnosticsHandler, DiagnosticItem, Severity
using Microsoft.Dynamics.Framework.Tools.Reports.DesignTime;    // RdlDeployment

namespace D365SSRSTool.Engine.Reports
{
    /// <summary>
    /// The report server of this machine, through the public <see cref="RdlDeployment"/> Visual Studio's build deploys
    /// with (<c>ReportDeploymentWrapper.Deploy</c>); its address comes from the F&amp;O configuration
    /// (<c>ReportClusterConfig.ReportServerEndpoint</c>). <b>Deploying replaces the reports on the server.</b>
    /// </summary>
    internal sealed class LocalReportServer : IReportServer
    {
        /// <summary>The service of SQL Server Reporting Services 2017 and later; an older server's is not checked.</summary>
        private const string ServiceName = "SQLServerReportingServices";

        private readonly RdlDeployment _deployment = new RdlDeployment();

        public string Url => _deployment.GetReportServerUrl();

        public IList<DeployMessage> Deploy(IList<string> rdlFiles)
        {
            if (ServiceProblem() is string problem) return new List<DeployMessage> { DeployMessage.Error(problem) };

            var sink = new DiagnosticsHandler();
            var messages = new List<DeployMessage>();
            try
            {
                _deployment.Deploy(rdlFiles, sink);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex);
                messages.Add(DeployMessage.Error($"The deployment failed: {ex.GetType().Name}: {ex.Message}" +
                    (IsElevated() ? string.Empty : " The local report server usually needs the app run as administrator.")));
            }
            messages.AddRange(sink.Diagnostics().Select(d =>
                new DeployMessage(d.Severity == Severity.Error || d.Severity == Severity.Fatal, $"{d.Severity}: {d}")));
            return messages;
        }

        /// <summary>Why the server cannot answer: its service is installed and not running; null otherwise.</summary>
        private static string ServiceProblem()
        {
            try
            {
                using (var service = new ServiceController(ServiceName))
                {
                    ServiceControllerStatus status = service.Status;   // throws when the service is not installed
                    return status == ServiceControllerStatus.Running
                        ? null
                        : $"The {ServiceName} service is {status}: start it, then deploy again.";
                }
            }
            catch (InvalidOperationException)
            {
                return null;
            }
        }

        private static bool IsElevated()
        {
            using (WindowsIdentity identity = WindowsIdentity.GetCurrent())
                return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }
    }
}
