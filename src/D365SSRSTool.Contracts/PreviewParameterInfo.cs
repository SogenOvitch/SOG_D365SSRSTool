using System.Runtime.Serialization;

namespace D365SSRSTool.Contracts
{
    /// <summary>A report parameter of the rendered copy and the value it was rendered with.</summary>
    [DataContract]
    public sealed class PreviewParameterInfo
    {
        [DataMember(Order = 1)]
        public string Name { get; set; }

        /// <summary>The RDL type: <c>String</c>, <c>Boolean</c>, <c>DateTime</c>, <c>Integer</c>, <c>Float</c>.</summary>
        [DataMember(Order = 2)]
        public string DataType { get; set; }

        [DataMember(Order = 3)]
        public string Value { get; set; }

        /// <summary>The prompt, labels resolved; null when none.</summary>
        [DataMember(Order = 4, EmitDefaultValue = false)]
        public string Prompt { get; set; }

        /// <summary>Hidden from the user on the report server: the <c>AX_*</c> session values and the like.</summary>
        [DataMember(Order = 5)]
        public bool IsHidden { get; set; }
    }
}
