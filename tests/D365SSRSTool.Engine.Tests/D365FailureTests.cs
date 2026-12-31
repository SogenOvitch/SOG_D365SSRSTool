using System;
using System.Net;
using System.ServiceModel;
using System.ServiceModel.Security;
using D365SSRSTool.Engine.Metadata;
using Xunit;

namespace D365SSRSTool.Engine.Tests
{
    /// <summary>What the exception of the metadata service's client means: no answer (the metadata is read instead) or a refusal.</summary>
    public class D365FailureTests
    {
        /// <summary>Named as the client's, which is known by its name.</summary>
        private sealed class MetadataServiceException : Exception
        {
            public MetadataServiceException(string message, Exception inner) : base(message, inner)
            {
            }
        }

        private static D365Failure From(Exception reason) => D365Failure.Of(new InvalidOperationException("outer", new MetadataServiceException("service", reason)));

        [Fact]
        public void A_stopped_site_or_a_timeout_is_no_answer()
        {
            Assert.True(From(new EndpointNotFoundException("refused", new WebException("no connection"))).IsSilence);
            Assert.True(From(new ServerTooBusyException("503")).IsSilence);
            Assert.True(From(new TimeoutException()).IsSilence);
        }

        [Fact]
        public void An_error_or_a_refusal_of_D365_is_an_answer()
        {
            Assert.False(From(new FaultException("no such query")).IsSilence);
            Assert.False(From(new MessageSecurityException("403", new WebException("forbidden"))).IsSilence);
            Assert.False(From(null).IsSilence);
            Assert.Equal("service", From(new FaultException("no such query")).Message);
        }

        [Fact]
        public void Other_exceptions_are_not_D365_s()
        {
            Assert.Null(D365Failure.Of(new InvalidOperationException("a field does not exist", new TimeoutException())));
        }
    }
}
