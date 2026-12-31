using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using D365KnowledgeBase.Devbox;
using D365SSRSTool.Contracts;
using D365SSRSTool.Engine.Hosting;
using D365SSRSTool.Engine.Probes;

namespace D365SSRSTool.Engine
{
    /// <summary>
    /// <c>D365SSRSTool.Engine.exe &lt;command&gt; [options]</c>. <c>serve</c> is what the app starts; the
    /// <c>probe-</c> commands check many reports at once.
    /// </summary>
    internal static class Program
    {
        private const string Usage =
@"D365SSRSTool.Engine <command> [options]

  probe-generate   Generate the server RDL of reports (as Visual Studio's build does) into a scratch folder and
                   compare each design with <Package>\Reports, the last build's output.
                     --report <name>   a report (repeatable)
                     --sample <n>      n reports picked at random among packages with build output
                     --seed <n>        random seed for --sample (default 1)
                     --out <folder>    where to write (default %TEMP%\D365SSRSTool\probe-generate)

  probe-roundtrip  Load reports and save them unchanged through the F&O metadata API (as Visual Studio saves),
                   each on a scratch copy, and compare the saved file with the original byte for byte.
                     --report <name>, --sample <n>, --seed <n>, --out <folder>   as above

  probe-restore    Rebuild the datasets of reports with the designer's Restore (ReportRefresher), outside Visual
                   Studio; compare with the stored fields and parameters. Saves nothing.
                     --report <name>, --sample <n>, --seed <n>   as above
                     --empty           empty every dataset first (rebuild from scratch)
                     --offline         read query datasets from the metadata, as on a unified environment, not from D365
                     --out <folder>    write the restored fields and parameters there, one text file per report

  probe-deploy     Build then deploy, as the app's Deploy: generate the server RDL of reports into a scratch folder and
                   deploy it to the report server with the deployer of Visual Studio's build. CHANGES THE REPORT SERVER.
                     --report <name>   a report (repeatable, required)
                     --file <AxReport> its precision designs from this file (one --report), e.g. a scratch copy
                     --dry-run         generate only, deploy nothing
                     --out <folder>    where to generate (default %TEMP%\D365SSRSTool\probe-deploy)

  serve            Run as the app's preview server: JSON requests on standard input, one per line, answers on
                   standard output (D365SSRSTool.Contracts). Started by the app; not meant for a console.

  probe-validate   Check the precision designs of reports against the report definition schema of their version (as
                   the app checks an edited design before saving). Writes nothing.
                     --report <name>, --sample <n>, --seed <n>   as above (--sample among all reports)

  probe-render     Render reports without D365: the server RDL, made renderable by Microsoft's LocalReport (local
                   data sources, code-module stand-ins, label text), with random data, to PDF and a PNG of page 1.
                     --report <name>, --sample <n>, --seed <n>   as above
                     --rows <n>        rows per dataset (default 3)
                     --out <folder>    where to write (default %TEMP%\D365SSRSTool\probe-render)

  --packages <folder>  PackagesLocalDirectory (default: detected)";

        [STAThread]
        private static int Main(string[] args)
        {
            try
            {
                var options = Options.Parse(args);
                // In server mode the standard output carries the protocol only: take it before anything is printed.
                TextWriter protocol = options.Command == EngineProtocol.ServeCommand ? EngineServer.TakeStandardOutput() : null;
                if (options.Command == null || options.Command == "help")
                {
                    Console.WriteLine(Usage);
                    return options.Command == null ? 2 : 0;
                }

                // No F&O type may be named in this method: they load only once the resolver is in place.
                string packages = options.Value("packages") ?? PackagesLocalDirectory.Detect();
                if (packages == null || !PackagesLocalDirectory.LooksValid(packages))
                {
                    Console.Error.WriteLine("No PackagesLocalDirectory found: pass --packages <folder>.");
                    return 2;
                }

                EngineConfiguration.Apply(packages);
                if (!FnoAssemblyResolver.Install(out string error))
                {
                    Console.Error.WriteLine(error);
                    return 2;
                }
                Console.WriteLine($"Packages: {packages}");
                Console.WriteLine($"F&O tools: {FnoAssemblyResolver.ToolsFolder}");

                return Run(options, packages, protocol);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex);
                return 3;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int Run(Options options, string packages, TextWriter protocol)
        {
            switch (options.Command)
            {
                case EngineProtocol.ServeCommand:
                    return EngineServer.Run(packages, protocol);

                case "probe-generate":
                    return GenerateProbe.Run(
                        packages,
                        options.Values("report"),
                        int.TryParse(options.Value("sample"), out int sample) ? sample : 0,
                        int.TryParse(options.Value("seed"), out int seed) ? seed : 1,
                        options.Value("out") ?? Path.Combine(Path.GetTempPath(), "D365SSRSTool", "probe-generate"));

                case "probe-roundtrip":
                    return RoundTripProbe.Run(
                        packages,
                        options.Values("report"),
                        int.TryParse(options.Value("sample"), out int roundTripSample) ? roundTripSample : 0,
                        int.TryParse(options.Value("seed"), out int roundTripSeed) ? roundTripSeed : 1,
                        options.Value("out") ?? Path.Combine(Path.GetTempPath(), "D365SSRSTool", "probe-roundtrip"));

                case "probe-restore":
                    return DatasetRestoreProbe.Run(
                        packages,
                        options.Values("report"),
                        int.TryParse(options.Value("sample"), out int restoreSample) ? restoreSample : 0,
                        int.TryParse(options.Value("seed"), out int restoreSeed) ? restoreSeed : 1,
                        options.Value("empty") != null,
                        options.Value("offline") != null,
                        options.Value("out"));

                case "probe-deploy":
                    return DeployProbe.Run(
                        packages,
                        options.Values("report"),
                        options.Value("out") ?? Path.Combine(Path.GetTempPath(), "D365SSRSTool", "probe-deploy"),
                        options.Value("file"),
                        options.Value("dry-run") != null);

                case "probe-validate":
                    return ValidateProbe.Run(
                        packages,
                        options.Values("report"),
                        int.TryParse(options.Value("sample"), out int validateSample) ? validateSample : 0,
                        int.TryParse(options.Value("seed"), out int validateSeed) ? validateSeed : 1);

                case "probe-render":
                    return RenderProbe.Run(
                        packages,
                        options.Values("report"),
                        int.TryParse(options.Value("sample"), out int renderSample) ? renderSample : 0,
                        int.TryParse(options.Value("seed"), out int renderSeed) ? renderSeed : 1,
                        int.TryParse(options.Value("rows"), out int rows) ? rows : 3,
                        options.Value("out") ?? Path.Combine(Path.GetTempPath(), "D365SSRSTool", "probe-render"));

                default:
                    Console.Error.WriteLine($"Unknown command: {options.Command}");
                    Console.Error.WriteLine(Usage);
                    return 2;
            }
        }

        /// <summary><c>command --name value --name value...</c>; a name may repeat.</summary>
        private sealed class Options
        {
            private readonly Dictionary<string, List<string>> _values = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

            public string Command { get; private set; }

            public static Options Parse(string[] args)
            {
                var options = new Options();
                for (int i = 0; i < args.Length; i++)
                {
                    string arg = args[i];
                    if (arg.StartsWith("--", StringComparison.Ordinal))
                    {
                        string name = arg.Substring(2);
                        string value = i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal) ? args[++i] : "true";
                        if (!options._values.TryGetValue(name, out List<string> list)) options._values[name] = list = new List<string>();
                        list.Add(value);
                    }
                    else if (options.Command == null)
                    {
                        options.Command = arg.ToLowerInvariant();
                    }
                }
                return options;
            }

            public string Value(string name) => _values.TryGetValue(name, out List<string> list) ? list[list.Count - 1] : null;

            public IList<string> Values(string name) => _values.TryGetValue(name, out List<string> list) ? list : new List<string>();
        }
    }
}
