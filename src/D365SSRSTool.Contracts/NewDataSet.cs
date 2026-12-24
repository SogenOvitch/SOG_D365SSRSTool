using System.Runtime.Serialization;

namespace D365SSRSTool.Contracts
{
    /// <summary>A dataset to add to a report, as Visual Studio's Properties window describes one.</summary>
    [DataContract]
    public sealed class NewDataSet
    {
        /// <summary>A data provider class's table: <see cref="Source"/> is <c>Class.Table</c>.</summary>
        public const string DataProvider = "ReportDataProvider";

        /// <summary>A query of the application: <see cref="Source"/> is its name.</summary>
        public const string Query = "Query";

        /// <summary>The values of an enum: <see cref="Source"/> is its name.</summary>
        public const string Enum = "EnumProvider";

        [DataMember(Order = 1)]
        public string Name { get; set; }

        /// <summary><see cref="DataProvider"/>, <see cref="Query"/> or <see cref="Enum"/> (the metadata's <c>DataSourceType</c>).</summary>
        [DataMember(Order = 2)]
        public string SourceType { get; set; }

        [DataMember(Order = 3)]
        public string Source { get; set; }

        /// <summary>A parameter through which the report dialog changes the query's ranges is created with it (<c>DynamicFilters</c>).</summary>
        [DataMember(Order = 4)]
        public bool DynamicFilters { get; set; }
    }
}
