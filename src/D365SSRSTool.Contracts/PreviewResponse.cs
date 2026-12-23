using System.Collections.Generic;
using System.Runtime.Serialization;

namespace D365SSRSTool.Contracts
{
    /// <summary>A rendered preview: files in the engine's temporary folder, and what the preview copy changed.</summary>
    [DataContract]
    public sealed class PreviewResponse
    {
        /// <summary>PNG files, one per page from page 1, at most <see cref="PreviewRequest.MaxPages"/>.</summary>
        [DataMember(Order = 1)]
        public List<string> PageImages { get; set; } = new List<string>();

        /// <summary>The PDF of every page.</summary>
        [DataMember(Order = 2)]
        public string Pdf { get; set; }

        [DataMember(Order = 3)]
        public int PageCount { get; set; }

        [DataMember(Order = 4)]
        public List<PreviewParameterInfo> Parameters { get; set; } = new List<PreviewParameterInfo>();

        /// <summary>The renderer's warnings (an expression that failed on a value...).</summary>
        [DataMember(Order = 5)]
        public List<string> Warnings { get; set; } = new List<string>();

        /// <summary>What the preview could not reproduce: labels without text, stand-ins without a known contract...</summary>
        [DataMember(Order = 6)]
        public List<string> Notes { get; set; } = new List<string>();

        /// <summary>Time spent generating the server RDL; 0 when it came from the engine's cache.</summary>
        [DataMember(Order = 7)]
        public long GenerateMilliseconds { get; set; }

        [DataMember(Order = 8)]
        public long RenderMilliseconds { get; set; }

        /// <summary>The rows each dataset had, given or random, by field name (calculated fields left out).</summary>
        [DataMember(Order = 9)]
        public List<DataSetRows> DataSets { get; set; } = new List<DataSetRows>();
    }
}
