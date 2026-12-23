using Microsoft.Dynamics.Framework.Tools.Configuration;           // DevelopmentConfiguration
using Microsoft.Dynamics.Framework.Tools.Core;                    // AxServiceProvider, ConfigurationStatus
using Microsoft.Dynamics.Framework.Tools.Core.Configuration;      // IDevelopmentConfigurationService, IReloadConfigurationService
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
    /// </summary>
    internal sealed class HeadlessDesignServices : IDevelopmentConfigurationService, IReloadConfigurationService
    {
        private const string ConfigurationsKey = @"Software\Microsoft\Dynamics\AX7\Development\Configurations";

        private HeadlessDesignServices(DevelopmentConfiguration configuration, string configurationFile)
        {
            CurrentConfiguration = configuration;
            ConfigurationFile = configurationFile;
        }

        /// <summary>The file the configuration was read from.</summary>
        public string ConfigurationFile { get; }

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
        public static bool Install(out string error)
        {
            error = null;
            if (AxServiceProvider.GetService<IDevelopmentConfigurationService>() != null) return true;

            var container = AxServiceProvider.ServiceProvider as IServiceContainer;
            if (container == null)
            {
                error = "No service container to register the configuration services in: call MetaModelUtils.Init() first.";
                return false;
            }

            string file = CurrentConfigurationFile();
            if (file == null)
            {
                error = "No Visual Studio F&O configuration: HKCU\\" + ConfigurationsKey + " names no existing file.";
                return false;
            }

            DevelopmentConfiguration configuration;
            using (FileStream stream = File.OpenRead(file))
            {
                configuration = (DevelopmentConfiguration)new DataContractSerializer(typeof(DevelopmentConfiguration)).ReadObject(stream);
            }

            var services = new HeadlessDesignServices(configuration, file);
            container.AddService(typeof(IDevelopmentConfigurationService), services);
            container.AddService(typeof(IReloadConfigurationService), services);
            return true;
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
