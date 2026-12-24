using System.Collections.Generic;
using System.Linq;
using System.Text;
using D365SSRSTool.Contracts;
using D365SSRSTool.Engine.Reports;

namespace D365SSRSTool.Engine.Tests
{
    /// <summary>
    /// The copy of a report the engine changes, without the metadata API: a Restore or parameter change answers the
    /// changes given, and the save writes the text given (as the metadata API would, with a BOM).
    /// </summary>
    internal sealed class FakeReportWorkspace(string written, List<RestoreChange> changes) : IReportWorkspace
    {
        public string ReportName => "Invoice";
        public IReadOnlyList<string> DataSetNames { get; } = ["Lines", "Header"];
        public List<IList<string>> Restores { get; } = [];
        public List<ParameterRequest> Edits { get; } = [];
        public List<string> DataSetEdits { get; } = [];
        public bool Disposed { get; private set; }

        public List<RestoreChange> Restore(IList<string> dataSets)
        {
            Restores.Add(dataSets);
            return changes;
        }

        public List<RestoreChange> AddDataSet(NewDataSet dataSet)
        {
            DataSetEdits.Add($"add {dataSet.Name} from {dataSet.Source}");
            return changes;
        }

        public List<RestoreChange> RemoveDataSet(string name)
        {
            DataSetEdits.Add("remove " + name);
            return changes;
        }

        public List<RestoreChange> EditParameter(ParameterRequest edit)
        {
            Edits.Add(edit);
            return changes;
        }

        public byte[] SaveChanged() => new UTF8Encoding(true).GetPreamble().Concat(Encoding.UTF8.GetBytes(written)).ToArray();

        public void Dispose() => Disposed = true;

        /// <summary>A small AxReport file: Invoice, its datasets Lines (with <paramref name="fields"/>) and Header, one design.</summary>
        public static string Report(string fields, string design = "RDL", string parameters = "") =>
            "<?xml version=\"1.0\" encoding=\"utf-8\"?>\r\n<AxReport xmlns:i=\"http://www.w3.org/2001/XMLSchema-instance\" xmlns=\"Microsoft.Dynamics.AX.Metadata.V2\">\r\n" +
            "\t<Name>Invoice</Name>\r\n\t<DataMethods />\r\n" +
            $"\t<DataSets>\r\n\t\t<AxReportDataSet xmlns=\"\"><Name>Lines</Name><Fields>{fields}</Fields></AxReportDataSet>\r\n" +
            "\t\t<AxReportDataSet xmlns=\"\"><Name>Header</Name></AxReportDataSet>\r\n\t</DataSets>\r\n" +
            $"\t<DefaultParameterGroup><Name xmlns=\"\">Parameters</Name><ReportParameterBases xmlns=\"\">{parameters}</ReportParameterBases></DefaultParameterGroup>\r\n" +
            $"\t<Designs>\r\n\t\t<AxReportDesign xmlns=\"\" i:type=\"AxReportPrecisionDesign\"><Name>Report</Name><Text>{design}</Text></AxReportDesign>\r\n\t</Designs>\r\n" +
            "</AxReport>";
    }
}
