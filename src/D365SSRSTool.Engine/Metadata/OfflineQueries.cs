using Microsoft.Dynamics.AX.Framework.Services.Client;          // MetadataCache, IProxyFactoryDelegate
using Microsoft.Dynamics.AX.Metadata.Providers;                 // IMetadataProvider
using Microsoft.Dynamics.Framework.Tools.MetaModel.Core;         // DesignMetaModelService
using Microsoft.Dynamics.Framework.Tools.Reports.DesignTime;    // ReportService, for its assembly

using System;
using System.Reflection;

using ClientQuery = Microsoft.Dynamics.AX.Framework.Services.Client.QueryMetadata;

namespace D365SSRSTool.Engine.Metadata
{
    /// <summary>
    /// The fields of a query dataset read from the metadata on disk instead of asked to D365, for a machine that has none
    /// (<see cref="Use"/>) or whose D365 does not answer (<see cref="During{T}"/>).
    /// <para>
    /// The dataset schema builder reads queries through <c>MetadataServiceProxyFactory</c>, which has two sources: the web
    /// services of D365, and a delegate over a metadata provider (<c>ProxyFactoryDelegate</c>). The designer always takes
    /// the first (<c>MetadataServiceProxyHelper.SetWCFProxies</c>); this puts the second there, over
    /// <see cref="QueryMetadata"/> and corrected by <see cref="QueryAnswers"/>. The rest of the schema, names and types
    /// included, is still built by the designer's own code. All of it is internal, hence the reflection.
    /// </para>
    /// </summary>
    internal static class OfflineQueries
    {
        private const string HelperType = "Microsoft.Dynamics.Framework.Tools.Reports.DesignTime.MetadataServiceProxyHelper";
        private const string DelegateAssembly = "Microsoft.Dynamics.AX.Framework.Services.Platform.Client.MetadataProviderProxies";
        private const string DelegateType = DelegateAssembly + ".ProxyFactoryDelegate";
        private const string FactoryType = "Microsoft.Dynamics.AX.Framework.Services.Client.MetadataServiceProxyFactory";
        private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;

        private static readonly object Gate = new object();
        private static bool _installed;
        private static bool _used;

        /// <summary>From now on in this process, queries are read from the metadata. Safe to call more than once.</summary>
        public static void Use()
        {
            Install();
            _used = true;
        }

        /// <summary>Queries are read from the metadata while <paramref name="work"/> runs, then from D365 again.</summary>
        public static T During<T>(Func<T> work)
        {
            Install();
            bool before = _used;
            _used = true;
            try
            {
                return work();
            }
            finally
            {
                _used = before;
                if (!before) MetadataCache.ClearMetadataCaches();   // what was read is not D365's answer
            }
        }

        private static void Install()
        {
            lock (Gate)
            {
                if (_installed) return;
                PropertyInfo helper = Member(typeof(ReportService).Assembly.GetType(HelperType)?.GetProperty("Instance", Any), HelperType + ".Instance");
                helper.SetValue(null, InterceptingProxy.Create(helper.PropertyType, helper.GetValue(null), (method, arguments, next) =>
                {
                    // Called before each query is read.
                    if (!_used || method.Name != "SetWCFProxies") return next();
                    ReadFromMetadata();
                    return null;
                }));
                PropertyInfo cache = Member(typeof(MetadataCache).GetProperty("Cache", Any), nameof(MetadataCache) + ".Cache");
                cache.SetValue(null, InterceptingProxy.Create(cache.PropertyType, cache.GetValue(null), (method, arguments, next) =>
                    _used && method.Name == "GetQueryMetadata" ? QueryAnswers.WithChosenFieldsOnly((ClientQuery)next()) : next()));
                _installed = true;
            }
        }

        private static void ReadFromMetadata()
        {
            // The tables and queries already read are kept there, and the developer may have changed them since.
            MetadataCache.ClearMetadataCaches();

            Type type = Member(Assembly.Load(DelegateAssembly).GetType(DelegateType), DelegateType);
            IMetadataProvider metadata = QueryMetadata.Over(DesignMetaModelService.Instance.CurrentMetadataProvider);
            var source = (IProxyFactoryDelegate)Activator.CreateInstance(type, Any, null, new object[] { metadata }, null);
            Member(typeof(IProxyFactoryDelegate).Assembly.GetType(FactoryType)?.GetMethod("SetDelegateProxy", Any), FactoryType + ".SetDelegateProxy")
                .Invoke(null, new object[] { QueryAnswers.Adapt(source, metadata) });
        }

        private static T Member<T>(T member, string name) where T : class
        {
            return member ?? throw new InvalidOperationException($"These Finance and Operations tools are not supported: {name} was not found.");
        }
    }
}
