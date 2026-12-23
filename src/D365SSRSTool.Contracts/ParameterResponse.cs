using System.Collections.Generic;
using System.Runtime.Serialization;

namespace D365SSRSTool.Contracts
{
    /// <summary>The outcome of a <see cref="ParameterRequest"/>: the properties changed, written or not.</summary>
    [DataContract]
    public sealed class ParameterResponse
    {
        [DataMember(Order = 1)]
        public bool Succeeded { get; set; }

        /// <summary>The AxReport file was written.</summary>
        [DataMember(Order = 2)]
        public bool Saved { get; set; }

        /// <summary>The parameter's change (<see cref="RestoreChange.Changed"/>, its properties in the details); empty: none.</summary>
        [DataMember(Order = 3)]
        public List<RestoreChange> Changes { get; set; } = new List<RestoreChange>();

        /// <summary>"Severity: text", errors first.</summary>
        [DataMember(Order = 4)]
        public List<string> Messages { get; set; } = new List<string>();

        [DataMember(Order = 5)]
        public long Milliseconds { get; set; }
    }
}
