using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace D365SSRSTool.Engine.Hosting
{
    /// <summary>
    /// The engine's .NET configuration file, written at start with the values of this machine. The F&amp;O label
    /// helper (<c>LabelHelper</c>, behind the report generator's label resolver) finds the compiled labels through the
    /// app setting <c>Microsoft.Dynamics.AX.AosConfig.Config.bindir</c>: the packages folder,
    /// known only at run time.
    /// </summary>
    internal static class EngineConfiguration
    {
        public const string BinDirSetting = "Microsoft.Dynamics.AX.AosConfig.Config.bindir";

        /// <summary>
        /// Points this process at a configuration file holding the settings. Must run before anything reads the
        /// configuration (the first <c>ConfigurationManager</c> use loads it once for the process).
        /// </summary>
        public static void Apply(string packagesFolder)
        {
            string folder = Path.Combine(Path.GetTempPath(), "D365SSRSTool");
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, "engine." + System.Diagnostics.Process.GetCurrentProcess().Id + ".config");

            // The engine's own configuration (startup, binding redirects) with the setting added.
            string own = AppDomain.CurrentDomain.SetupInformation.ConfigurationFile;
            XDocument config = own != null && File.Exists(own) ? XDocument.Load(own) : new XDocument(new XElement("configuration"));
            XElement appSettings = config.Root.Element("appSettings");
            if (appSettings == null) config.Root.Add(appSettings = new XElement("appSettings"));
            appSettings.Elements("add").Where(e => (string)e.Attribute("key") == BinDirSetting).Remove();
            appSettings.Add(new XElement("add", new XAttribute("key", BinDirSetting), new XAttribute("value", packagesFolder)));
            config.Save(path);

            AppDomain.CurrentDomain.SetData("APP_CONFIG_FILE", path);
            AppDomain.CurrentDomain.ProcessExit += (s, e) =>
            {
                try { File.Delete(path); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            };
        }
    }
}
