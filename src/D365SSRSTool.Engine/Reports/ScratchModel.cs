using System;
using System.IO;
using D365KnowledgeBase.Devbox;
using Microsoft.Dynamics.AX.Metadata.MetaModel;               // ModelInfo
using Microsoft.Dynamics.AX.Metadata.Providers;               // IMetadataProvider
using Microsoft.Dynamics.AX.Metadata.Service;                 // IMetaModelService, MetaModelServiceFactory
using Microsoft.Dynamics.AX.Metadata.Storage;                 // MetadataProviderFactory

namespace D365SSRSTool.Engine.Reports
{
    /// <summary>
    /// A model reduced to its descriptor under a scratch root, with a metadata provider of its own: report elements are
    /// read and written there as Visual Studio would in the real folder, which is not touched.
    /// </summary>
    internal sealed class ScratchModel : IDisposable
    {
        private readonly string _root;
        private readonly string _name;
        private readonly string _elements;
        private IMetadataProvider _provider;

        /// <param name="modelFolder"><c>&lt;packages&gt;\&lt;Package&gt;\&lt;Model&gt;</c>.</param>
        /// <param name="scratchRoot">Created here, deleted with it.</param>
        public ScratchModel(string modelFolder, string scratchRoot)
        {
            var model = new DirectoryInfo(modelFolder);
            if (model.Parent is null) throw new InvalidOperationException($"{modelFolder} is not a model's folder.");
            string descriptor = ModelStoreLayout.DescriptorFile(model.Parent.FullName, model.Name);
            if (!File.Exists(descriptor)) throw new InvalidOperationException($"The model descriptor {descriptor} does not exist.");

            _root = scratchRoot;
            _name = model.Name;
            string scratchDescriptor = ModelStoreLayout.DescriptorFile(Path.Combine(scratchRoot, model.Parent.Name), model.Name);
            _elements = Path.Combine(scratchRoot, model.Parent.Name, model.Name, ReportFolder);
            Directory.CreateDirectory(Path.GetDirectoryName(scratchDescriptor));
            Directory.CreateDirectory(_elements);
            File.Copy(descriptor, scratchDescriptor, overwrite: true);
            File.SetAttributes(scratchDescriptor, FileAttributes.Normal);
        }

        /// <summary>The folder of a model its reports are in.</summary>
        public const string ReportFolder = "AxReport";

        /// <summary>The service reading and writing the scratch folder: started at the first use, once the files read are there.</summary>
        public IMetaModelService Service => field ??= new MetaModelServiceFactory().Create(Provider);

        public ModelInfo Info => field ??= Provider.ModelManifest.Read(_name) ?? throw new InvalidOperationException($"The metadata API could not read the model {_name}.");

        private IMetadataProvider Provider => _provider ??= new MetadataProviderFactory().CreateDiskProvider(_root);

        /// <summary>The file of a report in the scratch model.</summary>
        public string ReportFile(string name) => Path.Combine(_elements, name + ".xml");

        public void Dispose()
        {
            try { Directory.Delete(_root, recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
