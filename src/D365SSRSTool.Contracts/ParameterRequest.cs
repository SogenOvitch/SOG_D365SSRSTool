using System.Runtime.Serialization;

namespace D365SSRSTool.Contracts
{
    /// <summary>
    /// A report parameter's properties changed, as Visual Studio's Properties window changes them, and written into the
    /// AxReport file (its <c>DefaultParameterGroup</c> only) through the metadata API. A property left null keeps its
    /// value. Without <see cref="Save"/>: the change is answered, nothing written.
    /// </summary>
    [DataContract]
    public sealed class ParameterRequest
    {
        [DataMember(Order = 1)]
        public string Report { get; set; }

        /// <summary>The report's AxReport file, read and written as it is on disk.</summary>
        [DataMember(Order = 2)]
        public string ReportFile { get; set; }

        /// <summary>The report parameter's name (in a parameter group or not).</summary>
        [DataMember(Order = 3)]
        public string Parameter { get; set; }

        /// <summary>The dialog prompt: a label id or a text; empty: none.</summary>
        [DataMember(Order = 4, EmitDefaultValue = false)]
        public string PromptString { get; set; }

        /// <summary>Visible, Hidden or Internal.</summary>
        [DataMember(Order = 5, EmitDefaultValue = false)]
        public string UserVisibility { get; set; }

        [DataMember(Order = 6, EmitDefaultValue = false)]
        public bool? AllowBlank { get; set; }

        [DataMember(Order = 7, EmitDefaultValue = false)]
        public bool? Nullable { get; set; }

        [DataMember(Order = 8, EmitDefaultValue = false)]
        public bool? MultiValue { get; set; }

        /// <summary>
        /// The default: a value, or an expression starting with <c>=</c> (an unbound default, replacing a dataset one);
        /// empty: no default.
        /// </summary>
        [DataMember(Order = 9, EmitDefaultValue = false)]
        public string DefaultValue { get; set; }

        [DataMember(Order = 10)]
        public bool Save { get; set; }
    }
}
