using System.Collections.Generic;
using System.Runtime.Serialization;

namespace D365SSRSTool.Contracts
{
    /// <summary>What a dataset Restore changes, and whether it was written.</summary>
    [DataContract]
    public sealed class RestoreResponse
    {
        /// <summary>The restore ran (and, when asked, was written); false: see <see cref="Messages"/>.</summary>
        [DataMember(Order = 1)]
        public bool Succeeded { get; set; }

        [DataMember(Order = 2)]
        public bool Saved { get; set; }

        /// <summary>The datasets restored.</summary>
        [DataMember(Order = 3)]
        public List<string> DataSets { get; set; } = new List<string>();

        /// <summary>Every field, dataset parameter and report parameter added, removed or changed; empty: nothing changes.</summary>
        [DataMember(Order = 4)]
        public List<RestoreChange> Changes { get; set; } = new List<RestoreChange>();

        /// <summary>"Severity: text", errors first.</summary>
        [DataMember(Order = 5)]
        public List<string> Messages { get; set; } = new List<string>();

        [DataMember(Order = 6)]
        public long Milliseconds { get; set; }
    }

    /// <summary>One element a Restore adds, removes or changes.</summary>
    [DataContract]
    public sealed class RestoreChange
    {
        public const string DataSetArea = "Dataset";
        public const string FieldArea = "Field";
        public const string DataSetParameterArea = "Dataset parameter";
        public const string ReportParameterArea = "Report parameter";

        public const string Added = "Added";
        public const string Removed = "Removed";
        public const string Changed = "Changed";

        /// <summary><see cref="DataSetArea"/>, <see cref="FieldArea"/>, <see cref="DataSetParameterArea"/> or <see cref="ReportParameterArea"/>.</summary>
        [DataMember(Order = 1)]
        public string Area { get; set; }

        /// <summary>The dataset of a field or dataset parameter; null for a report parameter.</summary>
        [DataMember(Order = 2, EmitDefaultValue = false)]
        public string DataSet { get; set; }

        [DataMember(Order = 3)]
        public string Name { get; set; }

        /// <summary><see cref="Added"/>, <see cref="Removed"/> or <see cref="Changed"/>.</summary>
        [DataMember(Order = 4)]
        public string Change { get; set; }

        /// <summary>Added or removed: its type and alias; changed: each property, "DataType: System.String -> System.Int64".</summary>
        [DataMember(Order = 5)]
        public string Details { get; set; }
    }
}
