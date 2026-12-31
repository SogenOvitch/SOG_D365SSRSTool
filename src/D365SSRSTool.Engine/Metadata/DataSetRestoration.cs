using Microsoft.Dynamics.AX.Metadata.MetaModel;   // AxReport

using System;
using System.Collections.Generic;

namespace D365SSRSTool.Engine.Metadata
{
    /// <summary>
    /// Datasets restored for the app: as the designer does and, on a development box whose D365 does not answer, with the
    /// queries read from the metadata. D365 is asked first each time, so it is used again as soon as it is back.
    /// </summary>
    internal static class DataSetRestoration
    {
        public const string ReadFromMetadata =
            "Warning: D365 does not answer on this machine, so the queries were read from the metadata. " +
            "A field whose configuration key is off is listed all the same.";

        /// <param name="notes">Receives what the user has to know about the result.</param>
        public static AxReport Restore(AxReport report, ICollection<string> dataSets, ICollection<string> notes)
        {
            try
            {
                return Restore(report, dataSets);
            }
            catch (Exception ex) when (!MetaModelUtils.IsUnified && D365Failure.Of(ex) is D365Failure failure)
            {
                Console.Error.WriteLine(ex);
                if (!failure.IsSilence) throw new InvalidOperationException("D365, which describes the queries, refused: " + failure.Message, ex);

                AxReport restored;
                try
                {
                    restored = OfflineQueries.During(() => Restore(report, dataSets));
                }
                catch (Exception offline)
                {
                    throw new InvalidOperationException(
                        $"D365 does not answer on this machine, and the metadata alone was not enough: {offline.Message} Start D365 (the AOSService site), then try again.", offline);
                }
                notes.Add(ReadFromMetadata);
                return restored;
            }
        }

        private static AxReport Restore(AxReport report, ICollection<string> dataSets)
        {
            return ReportRefresher.WithRestoredDataSets(report, MetaModelUtils.ServiceProvider, dataSets);
        }
    }
}
