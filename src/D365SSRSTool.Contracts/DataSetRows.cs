using System.Collections.Generic;
using System.Runtime.Serialization;

namespace D365SSRSTool.Contracts
{
    /// <summary>
    /// A dataset's rows as text: the field names, then one list of values per row in the same order. Values are written
    /// as <see cref="PreviewValues"/> formats them (invariant culture, ISO dates); null is no value.
    /// </summary>
    [DataContract]
    public sealed class DataSetRows
    {
        public DataSetRows()
        {
        }

        public DataSetRows(string name)
        {
            Name = name;
        }

        [DataMember(Order = 1)]
        public string Name { get; set; }

        /// <summary>The fields' names, as <c>Fields!Name.Value</c> reads them (not their data field).</summary>
        [DataMember(Order = 2)]
        public List<string> Columns { get; set; } = new List<string>();

        [DataMember(Order = 3)]
        public List<List<string>> Rows { get; set; } = new List<List<string>>();
    }
}
