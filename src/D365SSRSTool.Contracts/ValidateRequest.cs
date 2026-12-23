using System.Runtime.Serialization;

namespace D365SSRSTool.Contracts
{
    /// <summary>Checks a design's RDL against the report definition schema of its version.</summary>
    [DataContract]
    public sealed class ValidateRequest
    {
        /// <summary>The design's RDL, as it would be saved.</summary>
        [DataMember(Order = 1)]
        public string Rdl { get; set; }
    }
}
