using System.Collections.Generic;
using System.Runtime.Serialization;

namespace D365SSRSTool.Contracts
{
    /// <summary>The answer to a <see cref="ValidateRequest"/>.</summary>
    [DataContract]
    public sealed class ValidateResponse
    {
        /// <summary>The schema's namespace checked against; null when none is known for the report's (nothing checked).</summary>
        [DataMember(Order = 1, EmitDefaultValue = false)]
        public string Schema { get; set; }

        /// <summary>The schema errors, at most 50, each <c>(line 12, 5) message</c>; none when valid.</summary>
        [DataMember(Order = 2)]
        public List<string> Errors { get; set; } = new List<string>();
    }
}
