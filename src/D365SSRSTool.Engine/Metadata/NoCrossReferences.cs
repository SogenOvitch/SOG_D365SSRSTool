using Microsoft.Dynamics.AX.Framework.Xlnt.XReference;            // ICrossReferenceProvider
using Microsoft.Dynamics.Framework.Tools.Core.Configuration;      // IDevelopmentConfiguration
using Microsoft.Dynamics.Framework.Tools.Core.Services;           // ICrossReferenceProviderService

using System;
using System.Collections.Generic;
using System.Reflection;

namespace D365SSRSTool.Engine.Metadata
{
    /// <summary>
    /// A cross-reference store that knows nothing, for a machine without the devbox's SQL Server.
    /// <c>DesignMetaModelService</c> asks for one before it reads any metadata, and the F&amp;O package's own connects to
    /// the database the configuration names, and creates it when it is not there. Reports use none of it.
    /// </summary>
    internal static class NoCrossReferences
    {
        private static object Answer(MethodInfo method)
        {
            Type type = method.ReturnType;
            if (type == typeof(void)) return null;
            if (type == typeof(bool)) return true;       // IsXRefDbInitialized: nothing to create
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IEnumerable<>)) return Array.CreateInstance(type.GetGenericArguments()[0], 0);
            throw new NotSupportedException("There are no cross references on a unified developer environment: " + method.Name);
        }

        internal sealed class Service : ICrossReferenceProviderService
        {
            private readonly ICrossReferenceProvider _provider = InterceptingProxy.Create<ICrossReferenceProvider>(null, (method, arguments, next) => Answer(method));

            public ICrossReferenceProvider GetSqlCrossReferenceProvider(IDevelopmentConfiguration config) => _provider;
        }
    }
}
