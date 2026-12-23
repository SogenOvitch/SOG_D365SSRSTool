using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using D365KnowledgeBase.Devbox;

namespace D365SSRSTool.Engine.Hosting
{
    /// <summary>
    /// Loads the Finance and Operations assemblies, and the Visual Studio assemblies they reference, from where the
    /// F&amp;O tools are installed (<see cref="DynamicsVSTools"/>), as Visual Studio does for add-ins. Install it before
    /// any F&amp;O type is touched: a method that names one is compiled, and the assembly loaded, when it is first called.
    /// </summary>
    internal static class FnoAssemblyResolver
    {
        private static readonly object Gate = new object();
        private static Dictionary<string, string> _index;

        /// <summary>The F&amp;O tools' folder in use.</summary>
        public static string ToolsFolder { get; private set; }

        /// <summary>
        /// Finds the tools, indexes the assemblies of their folders (by simple name, first folder wins) and hooks the
        /// resolver. Returns false, with the reason, when the tools are not installed.
        /// </summary>
        public static bool Install(out string error)
        {
            error = null;
            string tools = DynamicsVSTools.Detect();
            if (tools == null)
            {
                error = "The Finance and Operations tools for Visual Studio were not found (no DynamicsVSTools environment variable, " +
                        "and no Visual Studio extension holding " + DynamicsVSTools.MarkerFile + ").";
                return false;
            }

            ToolsFolder = tools;
            var index = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string folder in DynamicsVSTools.ProbingFolders(tools))
            {
                // The tools keep some dependencies one level down (LanguageServerDependencies...), Visual Studio
                // keeps versioned copies in subfolders (Microsoft.VisualStudio.Threading.17.x).
                foreach (string file in SafeFiles(folder, depth: folder == tools ? 2 : 1))
                {
                    string name = Path.GetFileNameWithoutExtension(file);
                    if (!index.ContainsKey(name)) index[name] = file;
                }
            }

            lock (Gate) _index = index;
            AppDomain.CurrentDomain.AssemblyResolve += OnAssemblyResolve;
            return true;
        }

        private static Assembly OnAssemblyResolve(object sender, ResolveEventArgs args)
        {
            string name = new AssemblyName(args.Name).Name;
            if (name.EndsWith(".resources", StringComparison.OrdinalIgnoreCase)) return null;

            // Already loaded under another version: hand that one back (what a binding redirect would do).
            Assembly loaded = AppDomain.CurrentDomain.GetAssemblies()
                .FirstOrDefault(a => string.Equals(a.GetName().Name, name, StringComparison.OrdinalIgnoreCase));
            if (loaded != null) return loaded;

            string path;
            lock (Gate)
            {
                if (_index == null || !_index.TryGetValue(name, out path)) return null;
            }
            return Assembly.LoadFrom(path);
        }

        /// <summary>The DLLs of a folder, then of its subfolders down to <paramref name="depth"/> levels.</summary>
        private static IEnumerable<string> SafeFiles(string folder, int depth)
        {
            var result = new List<string>();
            try
            {
                result.AddRange(Directory.GetFiles(folder, "*.dll"));
                if (depth > 0)
                {
                    foreach (string sub in Directory.GetDirectories(folder))
                        result.AddRange(SafeFiles(sub, depth - 1));
                }
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException || ex is IOException)
            {
                // A folder that cannot be read holds nothing we can load anyway.
            }
            return result;
        }
    }
}
