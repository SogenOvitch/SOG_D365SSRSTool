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
            ServiceProvider = container;
            AxServiceProvider.SetSite(container);
        }
    }
}
