using Microsoft.Dynamics.Framework.Tools.Reports.DesignTime;    // IReportService, ReportService

using System;

namespace D365SSRSTool.Engine.Metadata
{
    /// <summary>
    /// The report design-time service behind <c>ReportDataSet.Restore()</c> and the dataset Query change rule: the
    /// dataset schema builder. Visual Studio's F&amp;O package starts it (<c>VSProjectPackage.InitializeAsync</c>
    /// requests <see cref="IReportService"/>); outside Visual Studio it has to be started by hand, together with the
    /// configuration services it reads through (<see cref="HeadlessDesignServices"/>). Without it, Restore throws
    /// <see cref="NullReferenceException"/> on its first line.
    /// </summary>
    internal static class ReportDesignTime
    {
        private static readonly object Gate = new object();
        private static bool _initialized;

        /// <summary>Makes sure the schema builder is registered. Safe to call more than once, inside Visual Studio too.</summary>
        public static void EnsureInitialized(IServiceProvider serviceProvider)
        {
            // Inside Visual Studio, asking for the service is enough: the F&O package registered the builder.
            if (serviceProvider != null && serviceProvider.GetService(typeof(IReportService)) != null) return;

            lock (Gate)
            {
                if (_initialized) return;

                string error;
                if (!HeadlessDesignServices.Install(MetaModelUtils.PackagesFolder, out error)) throw new InvalidOperationException(error);
                try
                {
                    new ReportService().Initialize(serviceProvider);
                }
                catch (InvalidOperationException)
                {
                    // Already registered (ReportDataSet.RegisterSchemaBuilder refuses a second builder): nothing to do.
                }
                _initialized = true;
            }
        }
    }
}
