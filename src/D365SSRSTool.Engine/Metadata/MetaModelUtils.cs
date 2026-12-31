using D365KnowledgeBase.Devbox;
using Microsoft.Dynamics.AX.Metadata.Providers;
using Microsoft.Dynamics.AX.Metadata.Service;
using Microsoft.Dynamics.AX.Metadata.Storage;
using Microsoft.Dynamics.Framework.Tools.Core;

using System;
using System.ComponentModel.Design;

namespace D365SSRSTool.Engine.Metadata
{
    /// <summary>
    /// The F&amp;O metadata API started without Visual Studio: a disk provider on a packages folder, the service that
    /// reads and saves elements through it, and the service container the F&amp;O tools look both up in.
    /// </summary>
    internal static class MetaModelUtils
    {
        /// <summary>The folder the services were started on.</summary>
        public static string PackagesFolder { get; private set; }

        /// <summary>
        /// The folder is the merged one of a unified developer environment: there is no D365, SQL Server or report
        /// server to count on, and the devbox's Visual Studio configuration does not describe it.
        /// </summary>
        public static bool IsUnified => MergedPackagesFolder.IsMerged(PackagesFolder);

        public static IServiceProvider ServiceProvider { get; private set; }
        public static IMetadataProvider MetadataProvider { get; private set; }
        public static IMetaModelService MetaModelService { get; private set; }

        /// <summary>
        /// Starts the services on <paramref name="packagesFolder"/>, once per process; later calls do nothing. The app
        /// starts another engine for another folder.
        /// </summary>
        public static void Init(string packagesFolder)
        {
            if (ServiceProvider != null) return;

            var container = new AsyncServiceProvider();
            IMetadataProvider metadataProvider = new MetadataProviderFactory().CreateDiskProvider(packagesFolder);
            container.AddService(typeof(IMetadataProvider), metadataProvider);
            IMetaModelService metaModelService = new MetaModelServiceFactory().Create(metadataProvider);
            container.AddService(typeof(IMetaModelService), metaModelService);

            MetadataProvider = metadataProvider;
            MetaModelService = metaModelService;
            PackagesFolder = packagesFolder;
            ServiceProvider = container;
            AxServiceProvider.SetSite(container);
        }
    }
}
