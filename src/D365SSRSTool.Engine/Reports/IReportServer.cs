using System.Collections.Generic;

namespace D365SSRSTool.Engine.Reports
{
    /// <summary>Where <see cref="ReportDeployer"/> sends server RDL files: the local report server, or a stand-in.</summary>
    internal interface IReportServer
    {
        /// <summary>The server's address, for the messages.</summary>
        string Url { get; }

        /// <summary>Deploys the files, each replacing <c>/Dynamics/&lt;file name&gt;</c>; what the deployer said.</summary>
        IList<DeployMessage> Deploy(IList<string> rdlFiles);
    }

    /// <summary>One message of a deployment, <c>Severity: text</c>.</summary>
    internal sealed class DeployMessage
    {
        public DeployMessage(bool isError, string text)
        {
            IsError = isError;
            Text = text;
        }

        public bool IsError { get; }

        public string Text { get; }

        public static DeployMessage Error(string text) => new DeployMessage(true, "Error: " + text);

        public override string ToString() => Text;
    }
}
