using Microsoft.VisualStudio.Shell.Interop;

using System;
using System.ComponentModel.Design;
using System.Threading.Tasks;

namespace D365SSRSTool.Engine.Metadata
{
    internal class AsyncServiceProvider : ServiceContainer, IServiceProvider, Microsoft.VisualStudio.Shell.IAsyncServiceProvider
    {
        public Task<object> GetServiceAsync(Type serviceType)
        {
            // Just wrap the synchronous lookup
            var service = GetService(serviceType);
            return Task.FromResult(service);
        }

        public Task<object> GetServiceAsync(Type serviceType, bool swallowErrors)
        {
            try
            {
                return GetServiceAsync(serviceType);
            }
            catch when (swallowErrors)
            {
                return Task.FromResult<object>(null);
            }
        }

        public IVsTask QueryServiceAsync(ref Guid guidService)
        {
            throw new NotImplementedException();
        }
    }
}
