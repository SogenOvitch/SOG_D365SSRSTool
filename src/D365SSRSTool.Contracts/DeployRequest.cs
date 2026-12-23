using System.Runtime.Serialization;

namespace D365SSRSTool.Contracts
{
    /// <summary>
    /// Deploys a report to the local report server as Visual Studio's build does: the server RDL of every design,
    /// generated from the report as saved, each replacing <c>/Dynamics/&lt;Report&gt;.&lt;Design&gt;</c>.
    /// </summary>
    [DataContract]
    public sealed class DeployRequest
    {
        [DataMember(Order = 1)]
        public string Report { get; set; }

        /// <summary>
        /// The report's AxReport file: its precision designs are generated from it as it is on disk now (the engine's
        /// metadata may hold an older copy). Null: the designs the metadata holds.
        /// </summary>
        [DataMember(Order = 2, EmitDefaultValue = false)]
        public string ReportFile { get; set; }
    }
}
