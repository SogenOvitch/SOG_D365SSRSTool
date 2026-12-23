using System.Collections.Generic;
using System.Runtime.Serialization;

namespace D365SSRSTool.Contracts
{
    /// <summary>Render one design of a report with made-up data.</summary>
    [DataContract]
    public sealed class PreviewRequest
    {
        [DataMember(Order = 1)]
        public string Report { get; set; }

        /// <summary>The <c>AxReport</c> file: a change of its time stamp makes the engine generate the server RDL again.</summary>
        [DataMember(Order = 2)]
        public string ReportFile { get; set; }

        [DataMember(Order = 3)]
        public string Design { get; set; }

        /// <summary>The language label text is shown in (<c>en-US</c>).</summary>
        [DataMember(Order = 4)]
        public string Language { get; set; }

        /// <summary>Random rows per dataset, for the datasets <see cref="DataSets"/> does not give.</summary>
        [DataMember(Order = 5)]
        public int Rows { get; set; }

        /// <summary>Parameter values replacing those the preview chooses; the others keep theirs.</summary>
        [DataMember(Order = 6)]
        public List<NameValue> Parameters { get; set; } = new List<NameValue>();

        /// <summary>Resolution of the page images; WPF shows a 192 dpi image at its real size, sharp up to 200 %.</summary>
        [DataMember(Order = 7)]
        public int Dpi { get; set; } = 192;

        /// <summary>The most page images rendered; the PDF has every page.</summary>
        [DataMember(Order = 8)]
        public int MaxPages { get; set; } = 30;

        /// <summary>
        /// Rows for these datasets instead of random ones (by dataset name); a dataset with no rows is empty. Datasets not
        /// listed get <see cref="Rows"/> random rows.
        /// </summary>
        [DataMember(Order = 9)]
        public List<DataSetRows> DataSets { get; set; } = new List<DataSetRows>();

        /// <summary>
        /// The design's RDL as edited and not saved yet: rendered instead of the design in <see cref="ReportFile"/> (the
        /// report's datasets and parameters still come from the file). Null renders the file as saved.
        /// </summary>
        [DataMember(Order = 10)]
        public string DesignRdl { get; set; }
    }
}
