using System.Collections.Generic;
using System.Runtime.Serialization;

namespace D365SSRSTool.Contracts
{
    /// <summary>A new report in a model: one precision design, and a dataset when one is given.</summary>
    [DataContract]
    public sealed class CreateReportRequest
    {
        [DataMember(Order = 1)]
        public string Report { get; set; }

        /// <summary>The model's folder, <c>&lt;packages&gt;\&lt;Package&gt;\&lt;Model&gt;</c>: the file goes into its <c>AxReport</c>.</summary>
        [DataMember(Order = 2)]
        public string ModelFolder { get; set; }

        [DataMember(Order = 3)]
        public string Design { get; set; }

        /// <summary>The design's RDL.</summary>
        [DataMember(Order = 4)]
        public string DesignText { get; set; }

        /// <summary>Its dataset; null: none yet.</summary>
        [DataMember(Order = 5, EmitDefaultValue = false)]
        public NewDataSet DataSet { get; set; }
    }

    /// <summary>The outcome of a <see cref="CreateReportRequest"/>.</summary>
    [DataContract]
    public sealed class CreateReportResponse
    {
        [DataMember(Order = 1)]
        public bool Succeeded { get; set; }

        /// <summary>The AxReport file written.</summary>
        [DataMember(Order = 2)]
        public string File { get; set; }

        /// <summary>What its dataset brought: fields, dataset parameters and report parameters.</summary>
        [DataMember(Order = 3)]
        public List<RestoreChange> Changes { get; set; } = new List<RestoreChange>();

        /// <summary>"Severity: text", errors first.</summary>
        [DataMember(Order = 4)]
        public List<string> Messages { get; set; } = new List<string>();

        [DataMember(Order = 5)]
        public long Milliseconds { get; set; }
    }
}
