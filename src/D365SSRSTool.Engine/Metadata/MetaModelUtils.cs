using Microsoft.Dynamics.AX.Metadata.Providers;
using Microsoft.Dynamics.AX.Metadata.Service;
using Microsoft.Dynamics.AX.Metadata.Storage;
using Microsoft.Dynamics.Framework.Tools.Core;

using System;
using System.ComponentModel.Design;

using D365KnowledgeBase.Devbox;

namespace D365SSRSTool.Engine.Metadata
{
    /// <summary>
    /// The F&amp;O metadata API started without Visual Studio: a disk provider on this machine's packages folder, the
    /// service that reads and saves elements through it, and the service container the F&amp;O tools look both up in.
    /// </summary>
    internal static class MetaModelUtils
    {
        public static IServiceProvider ServiceProvider { get; private set; }
        public static IMetadataProvider MetadataProvider { get; private set; }
        public static IMetaModelService MetaModelService { get; private set; }

        /// <summary>Starts the services once; later calls do nothing.</summary>
        public static void Init()
        {
            if (ServiceProvider != null) return;

            string packages = PackagesLocalDirectory.Detect()
                ?? throw new InvalidOperationException("No PackagesLocalDirectory found on this machine: the F&O metadata cannot be read.");

            var container = new AsyncServiceProvider();
            IMetadataProvider metadataProvider = new MetadataProviderFactory().CreateDiskProvider(packages);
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
