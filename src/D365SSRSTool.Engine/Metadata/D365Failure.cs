using System;
using System.Net;
using System.ServiceModel;
using System.ServiceModel.Security;

namespace D365SSRSTool.Engine.Metadata
{
    /// <summary>
    /// A request to the metadata service of D365 that failed. Its client wraps every failure in the same exception, with
    /// the reason inside: nothing answered, or D365 did and refused.
    /// </summary>
    internal sealed class D365Failure
    {
        /// <summary>Known by name: the type is loaded from the F&amp;O tools.</summary>
        private const string ServiceException = "MetadataServiceException";

        private D365Failure(bool isSilence, string message)
        {
            IsSilence = isSilence;
            Message = message;
        }

        /// <summary>No answer: the site is stopped, or too slow.</summary>
        public bool IsSilence { get; }

        public string Message { get; }

        /// <summary>The failure <paramref name="exception"/> tells of; null when D365 is not what failed.</summary>
        public static D365Failure Of(Exception exception)
        {
            Exception service = exception;
            while (service != null && service.GetType().Name != ServiceException) service = service.InnerException;
            if (service == null) return null;

            for (Exception reason = service.InnerException; reason != null; reason = reason.InnerException)
            {
                // Both are communication exceptions too, but D365 did answer.
                if (reason is FaultException || reason is MessageSecurityException) break;
                if (reason is TimeoutException || reason is CommunicationException || (reason is WebException web && web.Response == null)) return new D365Failure(true, reason.Message);
            }
            return new D365Failure(false, service.Message);
        }
    }
}
