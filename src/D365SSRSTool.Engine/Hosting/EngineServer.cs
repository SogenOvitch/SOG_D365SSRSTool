using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.Serialization;
using D365SSRSTool.Engine.Metadata;
using D365SSRSTool.Contracts;
using D365SSRSTool.Engine.Preview;
using D365SSRSTool.Engine.Reports;

namespace D365SSRSTool.Engine.Hosting
{
    /// <summary>
    /// <c>D365SSRSTool.Engine.exe serve</c>: the engine as the app's server, one request at a time, for as long as its
    /// standard input stays open (<see cref="EngineProtocol"/>). Loading the F&amp;O assemblies, the metadata and the
    /// labels happens once, not per preview. A <c>deploy</c> request generates and deploys one report (<see cref="ReportDeployer"/>).
    /// </summary>
    internal static class EngineServer
    {
        /// <summary>
        /// Takes the standard output for the protocol and sends everything else written to the console (this
        /// program's messages, the F&amp;O libraries') to standard error. Call it before anything is printed.
        /// </summary>
        public static TextWriter TakeStandardOutput()
        {
            var protocol = new StreamWriter(Console.OpenStandardOutput(), EngineProtocol.Encoding) { AutoFlush = true, NewLine = "\n" };
            Console.SetOut(Console.Error);
            return protocol;
        }

        public static int Run(string packagesFolder, TextWriter protocol)
        {
            var input = new StreamReader(Console.OpenStandardInput(), EngineProtocol.Encoding);
            // Deployments generate with their own generator (the metadata it opens is shared), in a folder of this process.
            string deployFolder = Path.Combine(Path.GetTempPath(), "D365SSRSTool", "deploy", Process.GetCurrentProcess().Id.ToString());
            ServerRdlGenerator generator = null;
            var deployer = new ReportDeployer(
                (report, root, texts) => (generator ?? (generator = new ServerRdlGenerator(packagesFolder))).GenerateInPackageLayout(report, root, texts),
                () => new LocalReportServer(),
                deployFolder);
            // Restores and parameter changes read and write a copy of the report file in a folder of this process.
            string restoreFolder = Path.Combine(Path.GetTempPath(), "D365SSRSTool", "restore", Process.GetCurrentProcess().Id.ToString());
            ScratchReportWorkspace.Restoration restoration = (axReport, dataSets) =>
            {
                MetaModelUtils.Init(packagesFolder);   // the data provider classes, queries and enums are read from the metadata
                try
                {
                    return ReportRefresher.WithRestoredDataSets(axReport, MetaModelUtils.ServiceProvider, dataSets);
                }
                catch (Exception ex) when (ex.GetType().Name == "MetadataServiceException" && !MetaModelUtils.IsUnified)
                {
                    // Only queries ask it (MetadataClientOutOfProcess), in Visual Studio too.
                    Console.Error.WriteLine(ex);
                    throw new InvalidOperationException("A query's fields are read through the AOS, as in Visual Studio, and it does not answer: start it (the AOSService site), then try again.", ex);
                }
            };
            ReportWorkspaceFactory workspace = (file, report, folder) => new ScratchReportWorkspace(file, report, folder, restoration);
            var restorer = new DataSetRestorer(workspace, restoreFolder);
            var parameters = new ParameterEditor(workspace, restoreFolder);
            var creator = new ReportCreator((request, folder, changes) => ReportCreator.Build(request, folder, changes, restoration), restoreFolder);
            SourcesResponse Sources(SourcesRequest request)
            {
                MetaModelUtils.Init(packagesFolder);
                return DataSetSources.Find(request ?? new SourcesRequest());
            }

            using (var preview = new PreviewService(packagesFolder))
            {
                Send(protocol, new EngineResponse
                {
                    Kind = EngineResponse.ReadyKind,
                    Message = $"Packages {packagesFolder}; F&O tools {FnoAssemblyResolver.ToolsFolder}",
                });

                string line;
                while ((line = input.ReadLine()) != null)
                {
                    if (line.Trim().Length == 0) continue;

                    EngineRequest request;
                    try
                    {
                        request = EngineProtocol.FromLine<EngineRequest>(line);
                    }
                    catch (SerializationException ex)
                    {
                        Send(protocol, Error(0, "Not a request: " + ex.Message));
                        continue;
                    }

                    if (request.Command == EngineRequest.QuitCommand) break;
                    Send(protocol, Handle(request, preview, deployer, restorer, parameters, creator, Sources, protocol));
                }
            }
            try
            {
                if (Directory.Exists(deployFolder)) Directory.Delete(deployFolder, recursive: true);
                if (Directory.Exists(restoreFolder)) Directory.Delete(restoreFolder, recursive: true);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                // Left in the temporary folder.
            }
            return 0;
        }

        private static EngineResponse Handle(EngineRequest request, PreviewService preview, ReportDeployer deployer, DataSetRestorer restorer,
                                             ParameterEditor parameters, ReportCreator creator, Func<SourcesRequest, SourcesResponse> sources, TextWriter protocol)
        {
            // The slow steps go out as they start (the app shows them); the answer follows them.
            void Progress(string step) => Send(protocol, new EngineResponse { Id = request.Id, Kind = EngineResponse.ProgressKind, Message = step });

            try
            {
                switch (request.Command)
                {
                    case EngineRequest.PreviewCommand:
                        return new EngineResponse { Id = request.Id, Kind = EngineResponse.ResultKind, Preview = preview.Preview(request.Preview, Progress) };
                    case EngineRequest.ValidateCommand:
                        List<string> errors = RdlSchemaValidator.Validate(request.Validate?.Rdl ?? string.Empty, out string schema);
                        return new EngineResponse { Id = request.Id, Kind = EngineResponse.ResultKind, Validation = new ValidateResponse { Schema = schema, Errors = errors } };
                    case EngineRequest.DeployCommand:
                        return new EngineResponse { Id = request.Id, Kind = EngineResponse.ResultKind, Deployment = deployer.Deploy(request.Deploy, Progress) };
                    case EngineRequest.RestoreCommand:
                        return new EngineResponse { Id = request.Id, Kind = EngineResponse.ResultKind, Restoration = restorer.Restore(request.Restore, Progress) };
                    case EngineRequest.ParameterCommand:
                        return new EngineResponse { Id = request.Id, Kind = EngineResponse.ResultKind, ParameterEdit = parameters.Edit(request.Parameter, Progress) };
                    case EngineRequest.CreateCommand:
                        return new EngineResponse { Id = request.Id, Kind = EngineResponse.ResultKind, Creation = creator.Create(request.Create, Progress) };
                    case EngineRequest.SourcesCommand:
                        return new EngineResponse { Id = request.Id, Kind = EngineResponse.ResultKind, Sources = sources(request.Sources) };
                    default:
                        return Error(request.Id, "Unknown command: " + request.Command);
                }
            }
            catch (PreviewException ex)
            {
                return Error(request.Id, ex.Message);
            }
            catch (Exception ex)
            {
                // The renderer's errors nest (LocalProcessingException > the expression's own): every level says something.
                Console.Error.WriteLine(ex);
                return Error(request.Id, string.Join(Environment.NewLine, PreviewRenderer.Messages(ex)));
            }
        }

        private static EngineResponse Error(int id, string message) =>
            new EngineResponse { Id = id, Kind = EngineResponse.ErrorKind, Message = message };

        private static void Send(TextWriter protocol, EngineResponse response) => protocol.WriteLine(EngineProtocol.ToLine(response));
    }
}
