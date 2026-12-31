using D365KnowledgeBase.Devbox;
using Microsoft.Dynamics.Framework.Tools.Configuration;           // DevelopmentConfiguration
using Microsoft.Dynamics.Framework.Tools.Core;                    // AxServiceProvider, ConfigurationStatus
using Microsoft.Dynamics.Framework.Tools.Core.Configuration;      // IDevelopmentConfigurationService, IReloadConfigurationService
using Microsoft.Dynamics.Framework.Tools.Core.Services;           // ICrossReferenceProviderService
using Microsoft.Win32;

using System;
using System.ComponentModel.Design;
using System.IO;
using System.Runtime.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace D365SSRSTool.Engine.Metadata
{
    /// <summary>
    /// The two configuration services the F&amp;O package registers in Visual Studio, for a process without it.
    /// <c>DesignMetaModelService.Instance</c> (behind the dataset schema, the X++ metadata provider...) is built from
    /// <see cref="IDevelopmentConfigurationService.CurrentConfiguration"/> and subscribes to
    /// <see cref="IReloadConfigurationService"/>; with neither, it stays null.
    /// <para>
    /// The configuration is Visual Studio's current one, read from the file the registry names, <b>without</b>
    /// <c>ConfigurationHelper.CurrentConfiguration</c>: that getter may write the file back.
    /// </para>
    /// <para>
    /// On a unified developer environment that file does not exist, or is another environment's: the configuration is
    /// made for the packages folder the engine was given, the merged one of the two metadata folders.
    /// </para>
    /// </summary>
    internal sealed class HeadlessDesignServices : IDevelopmentConfigurationService, IReloadConfigurationService
    {
        private const string ConfigurationsKey = @"Software\Microsoft\Dynamics\AX7\Development\Configurations";

        private HeadlessDesignServices(DevelopmentConfiguration configuration)
        {
            CurrentConfiguration = configuration;
        }

        public IDevelopmentConfiguration CurrentConfiguration { get; }

        public ConfigurationStatus ConfigurationStatus => default(ConfigurationStatus);

        /// <summary>Never raised: the configuration does not change while the process runs.</summary>
        public event EventHandler ConfigurationReloaded
        {
            add { }
            remove { }
        }

        /// <summary>
        /// Registers the services in the <see cref="AxServiceProvider"/> site, the container
        /// <see cref="MetaModelUtils.Init"/> sets up outside Visual Studio. Does nothing inside Visual Studio, where the
        /// real services exist.
        /// </summary>
        /// <param name="packagesFolder">The packages folder of the engine; a merged one is a unified environment's.</param>
        public static bool Install(string packagesFolder, out string error)
        {
            error = null;
            if (AxServiceProvider.GetService<IDevelopmentConfigurationService>() != null) return true;

            var container = AxServiceProvider.ServiceProvider as IServiceContainer;
            if (container == null)
            {
                error = "No service container to register the configuration services in: call MetaModelUtils.Init first.";
                return false;
            }

            bool unified = MergedPackagesFolder.IsMerged(packagesFolder);
            DevelopmentConfiguration configuration = unified ? UnifiedConfiguration(packagesFolder) : VisualStudioConfiguration();
            if (configuration == null)
            {
                error = "No Visual Studio F&O configuration: HKCU\\" + ConfigurationsKey + " names no existing file.";
                return false;
            }

            var services = new HeadlessDesignServices(configuration);
            container.AddService(typeof(IDevelopmentConfigurationService), services);
            container.AddService(typeof(IReloadConfigurationService), services);
            if (unified) container.AddService(typeof(ICrossReferenceProviderService), new NoCrossReferences.Service());
            return true;
        }

        /// <summary>One packages folder with everything in it, as on a devbox, and no D365 behind it.</summary>
        private static DevelopmentConfiguration UnifiedConfiguration(string packagesFolder)
        {
            return new DevelopmentConfiguration
            {
                ModelStoreFolder = packagesFolder,
                CompiledILFolder = packagesFolder,
                FrameworkDirectory = packagesFolder,
                DebugSourceFolder = packagesFolder,
                UseAdditionalMetadataPaths = false,
                RuntimeHostType = RuntimeHostType.CloudRuntime,
            };
        }

        /// <summary>The configuration Visual Studio uses, null when there is none.</summary>
        private static DevelopmentConfiguration VisualStudioConfiguration()
        {
            string file = CurrentConfigurationFile();
            if (file == null) return null;
            using (FileStream stream = File.OpenRead(file))
            {
                return (DevelopmentConfiguration)new DataContractSerializer(typeof(DevelopmentConfiguration)).ReadObject(stream);
            }
        }

        /// <summary>The file of the configuration Visual Studio uses (<c>CurrentConfig</c> names it), null when none.</summary>
        private static string CurrentConfigurationFile()
        {
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(ConfigurationsKey))
            {
                string name = key?.GetValue("CurrentConfig") as string;
                string file = string.IsNullOrEmpty(name) ? null : key.GetValue(name) as string;
                return !string.IsNullOrEmpty(file) && File.Exists(file) ? file : null;
            }
        }

        public void RaiseConfigurationReloaded()
        {
        }

        public IDevelopmentConfiguration GetDefaultConfig() => CurrentConfiguration;

        public bool CheckUserConfiguration() => true;

        public string GetVsixExtensionPath(string vsixIdentifier) => null;

        public Task CheckVersionUpdateAsync() => Task.FromResult(0);

        public Task ReloadUserConfigurationAsync(CancellationToken cancellationToken, IProgress<double> progress = null) => Task.FromResult(0);

        public Task<bool> InstallDependencyFilesAsync(CancellationToken cancellationToken, IProgress<double> progress = null) => Task.FromResult(false);

        public void ShowUpdateConfigurationDialog()
        {
            throw new NotSupportedException("No configuration dialog outside Visual Studio.");
        }
    }
}
