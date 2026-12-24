using System.Runtime.Serialization;

namespace D365SSRSTool.Contracts
{
    /// <summary>One request to the engine. The engine answers each with an <see cref="EngineResponse"/> of the same id, in order.</summary>
    [DataContract]
    public sealed class EngineRequest
    {
        public const string PreviewCommand = "preview";
        public const string QuitCommand = "quit";
        public const string ValidateCommand = "validate";
        public const string DeployCommand = "deploy";
        public const string RestoreCommand = "restore";
        public const string ParameterCommand = "parameter";
        public const string CreateCommand = "create";
        public const string SourcesCommand = "sources";

        [DataMember(Order = 1)]
        public int Id { get; set; }

        /// <summary><see cref="PreviewCommand"/>, <see cref="ValidateCommand"/>, <see cref="DeployCommand"/>, <see cref="RestoreCommand"/>, <see cref="ParameterCommand"/>, <see cref="CreateCommand"/>, <see cref="SourcesCommand"/> or <see cref="QuitCommand"/>.</summary>
        [DataMember(Order = 2)]
        public string Command { get; set; }

        [DataMember(Order = 3, EmitDefaultValue = false)]
        public PreviewRequest Preview { get; set; }

        [DataMember(Order = 4, EmitDefaultValue = false)]
        public ValidateRequest Validate { get; set; }

        [DataMember(Order = 5, EmitDefaultValue = false)]
        public DeployRequest Deploy { get; set; }

        [DataMember(Order = 6, EmitDefaultValue = false)]
        public RestoreRequest Restore { get; set; }

        [DataMember(Order = 7, EmitDefaultValue = false)]
        public ParameterRequest Parameter { get; set; }

        [DataMember(Order = 8, EmitDefaultValue = false)]
        public CreateReportRequest Create { get; set; }

        [DataMember(Order = 9, EmitDefaultValue = false)]
        public SourcesRequest Sources { get; set; }
    }
}
