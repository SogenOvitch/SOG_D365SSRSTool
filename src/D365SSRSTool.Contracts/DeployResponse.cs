using System.Collections.Generic;
using System.Runtime.Serialization;

namespace D365SSRSTool.Contracts
{
    /// <summary>The answer to a <see cref="DeployRequest"/>: deployed or not, and what the generator and the deployer said.</summary>
    [DataContract]
    public sealed class DeployResponse
    {
        /// <summary>True when every design was generated and deployed without an error.</summary>
        [DataMember(Order = 1)]
        public bool Succeeded { get; set; }

        /// <summary>The report server deployed to; null when nothing reached it.</summary>
        [DataMember(Order = 2, EmitDefaultValue = false)]
        public string Server { get; set; }

        /// <summary>The report's package, as the deployer's log names it.</summary>
        [DataMember(Order = 3, EmitDefaultValue = false)]
        public string Module { get; set; }

        /// <summary>The designs sent to the server (each <c>/Dynamics/&lt;Report&gt;.&lt;Design&gt;</c>); none when generation failed.</summary>
        [DataMember(Order = 4)]
        public List<string> Designs { get; set; } = new List<string>();

        /// <summary>The generator's and the deployer's messages, each <c>Severity: text</c>; errors first.</summary>
        [DataMember(Order = 5)]
        public List<string> Messages { get; set; } = new List<string>();

        [DataMember(Order = 6)]
        public long Milliseconds { get; set; }
    }
}
