using System.Runtime.Serialization;

namespace D365SSRSTool.Contracts
{
    /// <summary>
    /// What the engine writes: first one <see cref="ReadyKind"/> message once it has started (id 0), then one answer
    /// per request, <see cref="ResultKind"/> or <see cref="ErrorKind"/>, which <see cref="ProgressKind"/> messages may
    /// precede: what the engine is doing for that request (loading the metadata, the labels of a language, rendering).
    /// </summary>
    [DataContract]
    public sealed class EngineResponse
    {
        public const string ReadyKind = "ready";
        public const string ResultKind = "result";
        public const string ErrorKind = "error";

        /// <summary>Not an answer: the step a request is at, in <see cref="Message"/>; its answer follows.</summary>
        public const string ProgressKind = "progress";

        [DataMember(Order = 1)]
        public int Id { get; set; }

        [DataMember(Order = 2)]
        public string Kind { get; set; }

        /// <summary>
        /// The error of an <see cref="ErrorKind"/> answer, what a <see cref="ReadyKind"/> message says about the engine,
        /// or the step of a <see cref="ProgressKind"/> message.
        /// </summary>
        [DataMember(Order = 3, EmitDefaultValue = false)]
        public string Message { get; set; }

        [DataMember(Order = 4, EmitDefaultValue = false)]
        public PreviewResponse Preview { get; set; }

        [DataMember(Order = 5, EmitDefaultValue = false)]
        public ValidateResponse Validation { get; set; }

        [DataMember(Order = 6, EmitDefaultValue = false)]
        public DeployResponse Deployment { get; set; }

        [DataMember(Order = 7, EmitDefaultValue = false)]
        public RestoreResponse Restoration { get; set; }

        [DataMember(Order = 8, EmitDefaultValue = false)]
        public ParameterResponse ParameterEdit { get; set; }

        [DataMember(Order = 9, EmitDefaultValue = false)]
        public CreateReportResponse Creation { get; set; }

        [DataMember(Order = 10, EmitDefaultValue = false)]
        public SourcesResponse Sources { get; set; }
    }
}
