using System.Collections.Generic;
using System.Runtime.Serialization;

namespace D365SSRSTool.Contracts
{
    /// <summary>
    /// The designer's dataset Restore: fields, dataset parameters and the report parameters bound to them, computed from
    /// the data provider class, the query or the enum. First without <see cref="Save"/>: the changes it would make are
    /// answered and kept by the engine. Then with it: those changes are written into the AxReport file.
    /// With <see cref="Add"/> or <see cref="Remove"/>: a dataset added, and restored, or taken away, in the same two steps.
    /// </summary>
    [DataContract]
    public sealed class RestoreRequest
    {
        [DataMember(Order = 1)]
        public string Report { get; set; }

        /// <summary>The report's AxReport file, read and written as it is on disk (not the engine's metadata copy).</summary>
        [DataMember(Order = 2)]
        public string ReportFile { get; set; }

        /// <summary>The datasets to restore; null or empty: every dataset.</summary>
        [DataMember(Order = 3, EmitDefaultValue = false)]
        public List<string> DataSets { get; set; }

        /// <summary>
        /// Writes the restore answered last for this file and these datasets, refused when the file changed since. False:
        /// computes the changes and writes nothing.
        /// </summary>
        [DataMember(Order = 4)]
        public bool Save { get; set; }

        /// <summary>The dataset to add; null: none.</summary>
        [DataMember(Order = 5, EmitDefaultValue = false)]
        public NewDataSet Add { get; set; }

        /// <summary>The dataset to take away; null: none.</summary>
        [DataMember(Order = 6, EmitDefaultValue = false)]
        public string Remove { get; set; }
    }
}
