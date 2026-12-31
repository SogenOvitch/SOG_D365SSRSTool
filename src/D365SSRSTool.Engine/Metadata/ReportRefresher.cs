using Microsoft.Dynamics.AX.Metadata.Core.MetaModel;            // DataSourceType
using Microsoft.Dynamics.AX.Metadata.MetaModel;                 // AxReport
using Microsoft.Dynamics.Framework.Tools.Integration;
using Microsoft.Dynamics.Framework.Tools.MetaModel;             // MetaModelUtility, ModelArtifactConverter
using Microsoft.Dynamics.Framework.Tools.MetaModel.Reports;     // Report, ReportDataSet, ReportAutoDesign, ReportDataRegion
using Microsoft.VisualStudio.Modeling;                          // Store, Partition, Transaction

using System;
using System.Collections.Generic;
using System.Linq;

namespace D365SSRSTool.Engine.Metadata
{
    internal static class ReportRefresher
    {
        /// <summary>Returns a copy of the report with dataset fields, dataset parameters and report parameters filled in.</summary>
        public static AxReport WithRefreshedDataSets(AxReport axReport, IServiceProvider serviceProvider)
        {
            return Refresh(axReport, serviceProvider, null, updateAutoDesigns: true);
        }

        /// <summary>
        /// Returns a copy of the report with the named datasets restored as the designer's Restore command does: their
        /// fields, dataset parameters and the report parameters bound to them; the designs are left as they are.
        /// <paramref name="dataSetNames"/> null or empty: every dataset.
        /// </summary>
        public static AxReport WithRestoredDataSets(AxReport axReport, IServiceProvider serviceProvider, ICollection<string> dataSetNames)
        {
            return Refresh(axReport, serviceProvider, dataSetNames, updateAutoDesigns: false);
        }

        private static AxReport Refresh(AxReport axReport, IServiceProvider serviceProvider, ICollection<string> dataSetNames, bool updateAutoDesigns)
        {
            bool all = dataSetNames == null || dataSetNames.Count == 0;
            if (!all)
            {
                string unknown = dataSetNames.FirstOrDefault(n => !axReport.DataSets.Any(d => string.Equals(d.Name, n, StringComparison.OrdinalIgnoreCase)));
                if (unknown != null) throw new ArgumentException($"{axReport.Name} has no dataset {unknown}.", nameof(dataSetNames));
            }

            if (MetaModelUtils.IsUnified)
            {
                // Asked before Microsoft's code tries: it would look for the D365 of a devbox.
                List<string> queries = axReport.DataSets.Where(d => d.DataSourceType == DataSourceType.Query && (all || dataSetNames.Contains(d.Name, StringComparer.OrdinalIgnoreCase)))
                                                        .Select(d => d.Name).ToList();
                if (queries.Count > 0)
                    throw new InvalidOperationException($"The fields of a query dataset ({string.Join(", ", queries)}) are read through D365 on this machine, which a unified developer environment does not have.");
            }

            // Makes sure ReportDataSet.SchemaBuilder is registered: the F&O package did it inside Visual Studio,
            // outside it ReportDesignTime starts the service by hand.
            ReportDesignTime.EnsureInitialized(serviceProvider);

            Store store = MetaModelUtility.AllDomainModelStore;
            Report report;

            // Serializing transaction: builds the designer model without firing its change rules.
            using (Transaction load = store.TransactionManager.BeginTransaction("Load report", true))
            {
                report = (Report)ModelArtifactConverter.Instance.GetModelingType(new Partition(store), axReport);
                load.Commit();
            }

            // Ordinary transaction: what the designer's "Restore" command does, for each dataset asked for.
            using (Transaction refresh = store.TransactionManager.BeginTransaction("Refresh datasets"))
            {
                foreach (ReportDataSet dataSet in report.DataSets)
                {
                    if (all || dataSetNames.Any(n => string.Equals(n, dataSet.Name, StringComparison.OrdinalIgnoreCase)))
                        dataSet.Restore();
                }

                // Optional: one column per dataset field in each table of each auto design (not part of Restore).
                foreach (ReportDesign design in updateAutoDesigns ? report.Designs.ToList() : new List<ReportDesign>())
                {
                    ReportAutoDesign autoDesign = design as ReportAutoDesign;
                    if (autoDesign == null) continue;
                    foreach (ReportDataRegion region in autoDesign.DataRegions)
                    {
                        region.UpdateToDefaultDataRegion();
                    }
                }

                refresh.Commit();
            }

            return (AxReport)ModelArtifactConverter.Instance.GetRuntimeType(report);
        }
    }
}
