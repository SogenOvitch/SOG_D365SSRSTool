using System.Collections.Generic;
using System.Runtime.Serialization;

namespace D365SSRSTool.Contracts
{
    /// <summary>Asks what a new dataset can read: the data provider tables, queries or enums whose name holds a text.</summary>
    [DataContract]
    public sealed class SourcesRequest
    {
        /// <summary><see cref="NewDataSet.DataProvider"/>, <see cref="NewDataSet.Query"/> or <see cref="NewDataSet.Enum"/>.</summary>
        [DataMember(Order = 1)]
        public string SourceType { get; set; }

        /// <summary>Part of the name (of the class, for a data provider), case ignored.</summary>
        [DataMember(Order = 2)]
        public string Text { get; set; }

        [DataMember(Order = 3)]
        public int Maximum { get; set; } = 50;
    }

    /// <summary>The sources found, each as <see cref="NewDataSet.Source"/> takes it.</summary>
    [DataContract]
    public sealed class SourcesResponse
    {
        [DataMember(Order = 1)]
        public List<string> Sources { get; set; } = new List<string>();

        /// <summary>There are more than the maximum asked for.</summary>
        [DataMember(Order = 2)]
        public bool More { get; set; }
    }
}
