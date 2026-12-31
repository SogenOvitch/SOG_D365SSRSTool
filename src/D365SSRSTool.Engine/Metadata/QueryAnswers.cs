using Microsoft.Dynamics.AX.Framework.Services.Client;           // IProxyFactoryDelegate, ITableMetadataProxy...
using Microsoft.Dynamics.AX.Metadata.Core.MetaModel;             // NoYes
using Microsoft.Dynamics.AX.Metadata.MetaModel;                  // AxTable, AxTableField
using Microsoft.Dynamics.AX.Metadata.MetaModel.Extensions;       // GetBackingTableAndField, TryGetSurrogateForeignKeyExpansionField
using Microsoft.Dynamics.AX.Metadata.Providers;                  // IMetadataProvider

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

using ClientQuery = Microsoft.Dynamics.AX.Framework.Services.Client.QueryMetadata;

namespace D365SSRSTool.Engine.Metadata
{
    /// <summary>
    /// Corrects what <c>ProxyFactoryDelegate</c> answers about tables and queries where D365 answers otherwise, and where
    /// the metadata it reads (<see cref="QueryMetadata"/>) cannot carry the difference.
    /// </summary>
    internal static class QueryAnswers
    {
        private static ILookup<string, string> _derivedTables;

        public static IProxyFactoryDelegate Adapt(IProxyFactoryDelegate source, IMetadataProvider metadata)
        {
            return InterceptingProxy.Create(source, (method, arguments, next) =>
            {
                switch (next())
                {
                    case ITableMetadataProxy table: return table.IsView ? AdaptView(table, source, metadata) : AdaptTable(table, source, metadata);
                    case IQueryMetadataProxy query: return AdaptQuery(query, source, metadata);
                    case object other: return other;
                    default: return null;
                }
            });
        }

        /// <summary>
        /// Over a table of a hierarchy, the client joins the tables above and below, with all their fields. When the data
        /// source names its fields, only those are read, each from the table that has it: the client sees to it itself,
        /// but only for a query that came from the web service (<c>QueryDataSourceProxyTransformer</c>).
        /// </summary>
        public static ClientQuery WithChosenFieldsOnly(ClientQuery query)
        {
            foreach (QueryDataSourceMetadata source in query.GetAllDataSources().ToList())
            {
                if (source.ExpansionType != ExpansionType.Original || source.DynamicFieldList || !source.Table.IsPolymorphic) continue;

                Dictionary<string, QueryDataSourceMetadata> hierarchy = source.GetTypeExpansionDataSources().ToDictionary(s => s.Table.Name, StringComparer.OrdinalIgnoreCase);
                hierarchy[source.Table.Name] = source;
                List<QueryFieldMetadata> chosen = source.Fields.ToList();
                foreach (QueryDataSourceMetadata joined in hierarchy.Values)
                {
                    joined.DynamicFieldList = false;
                    joined.Fields.Clear();
                }

                foreach (QueryFieldMetadata field in chosen.Where(f => !IsOnEachTable(f)))
                {
                    TableFieldMetadata read = (TableFieldMetadata)(field as QueryDataFieldMetadataBase)?.TableField ?? (field as QueryCalculatedFieldMetadata)?.TableField;
                    (read != null && hierarchy.TryGetValue(read.Table.Name, out QueryDataSourceMetadata owner) ? owner : source).Fields.Add(field);
                }
                foreach (QueryFieldMetadata field in chosen.Where(IsOnEachTable))
                    foreach (QueryDataSourceMetadata joined in hierarchy.Values)
                        joined.Fields.Add(new QueryDataFieldMetadata(joined.Table.FindDataField(field.Name)));
            }
            return query;
        }

        private static bool IsOnEachTable(QueryFieldMetadata field) => field is QueryDataFieldMetadata && (Same(field.Name, "RecId") || Same(field.Name, "recVersion"));

        private static ITableMetadataProxy AdaptTable(ITableMetadataProxy table, IProxyFactoryDelegate source, IMetadataProvider metadata)
        {
            AxTable element = metadata.Tables.Read(table.Name);
            bool inheritance = element.SupportInheritance == NoYes.Yes;
            var fields = new Lazy<List<ITableDataFieldMetadataProxy>>(() => table.FieldProxies.Where(f => !IsObsolete(element, f.Name)).ToList());
            var indexes = new Lazy<List<ITableIndexMetadataProxy>>(() => table.Indexes.Where(i => !i.FieldProxies.Any(f => IsObsolete(element, f.Name))).ToList());
            return InterceptingProxy.Create(table, (method, arguments, next) =>
            {
                switch (method.Name)
                {
                    case "get_FieldProxies": return fields.Value;
                    case "get_FieldGroupProxies": return table.FieldGroupProxies.Select(g => WithoutObsolete(g, element)).ToList();
                    case "get_Indexes": return indexes.Value;
                    case "get_PrimaryIndex":
                    case "get_DefaultUniqueIndex":
                    case "get_ClusterIndex": return AmongOrNone(next, indexes.Value);
                    // The source gives the parent instead.
                    case "get_DirectDescendants": return inheritance ? DerivedTables(metadata)[table.Name].Select(t => source.CreateTableMetadataProxy(t).Id).ToList() : new List<int>();
                    case "get_IsPolymorphic": return inheritance;
                    case "get_TypeDiscriminatorValue": return inheritance ? next() : 0L;
                    // The field that says which table of the hierarchy a record belongs to; on the root only.
                    case "get_TypeDiscriminatorField": return inheritance ? fields.Value.FirstOrDefault(f => Same(f.Name, element.InstanceRelationType)) : null;
                    default: return next();
                }
            });
        }

        /// <summary>The index a table names, or null when it names none; the source fails then.</summary>
        private static ITableIndexMetadataProxy AmongOrNone(Func<object> index, List<ITableIndexMetadataProxy> indexes)
        {
            try
            {
                return index() is ITableIndexMetadataProxy named ? indexes.FirstOrDefault(i => i.Id == named.Id) : null;
            }
            catch (TargetInvocationException ex) when (ex.InnerException is InvalidOperationException)
            {
                return null;
            }
        }

        private static ITableFieldGroupMetadataProxy WithoutObsolete(ITableFieldGroupMetadataProxy group, AxTable table)
        {
            return InterceptingProxy.Create(group, (method, arguments, next) =>
                method.Name == "get_Fields" ? group.Fields.Where(f => !IsObsolete(table, f.Name)).ToList() : next());
        }

        private static ITableMetadataProxy AdaptView(ITableMetadataProxy view, IProxyFactoryDelegate source, IMetadataProvider metadata)
        {
            AxView element = metadata.Views.Read(view.Name);
            var fields = new Lazy<List<ITableDataFieldMetadataProxy>>(() => view.FieldProxies.Select(f => AdaptViewField(f, element, source, metadata)).ToList());
            return InterceptingProxy.Create(view, (method, arguments, next) => method.Name == "get_FieldProxies" ? fields.Value : next());
        }

        /// <summary>A view's field is a foreign key when the table field behind it is one.</summary>
        private static ITableDataFieldMetadataProxy AdaptViewField(ITableDataFieldMetadataProxy field, AxView view, IProxyFactoryDelegate source, IMetadataProvider metadata)
        {
            Tuple<AxTable, AxTableField> backing = field.IsSystemField ? null : view.GetBackingTableAndField(field.Name, metadata);
            if (backing?.Item1 == null || backing.Item2 == null) return field;
            if (!backing.Item1.TryGetSurrogateForeignKeyExpansionField(backing.Item2, metadata, out AxTableExpansionField expansion, out _)) return field;

            int target = source.CreateTableMetadataProxy(expansion.Relation.RelatedTable).Id;
            return InterceptingProxy.Create(field, (method, arguments, next) =>
            {
                switch (method.Name)
                {
                    case "get_IsSurrogateForeignKey": return true;
                    case "get_TargetTable": return target;
                    default: return next();
                }
            });
        }

        private static IQueryMetadataProxy AdaptQuery(IQueryMetadataProxy query, IProxyFactoryDelegate source, IMetadataProvider metadata)
        {
            var element = metadata.Queries.Read(query.Name) as AxQuerySimple;
            return InterceptingProxy.Create(query, (method, arguments, next) =>
                method.Name == "get_DataSources" ? AdaptSources(query.DataSources, element?.DataSources, source, metadata) : next());
        }

        private static IEnumerable<IQueryDataSourceMetadataProxy> AdaptSources(
            IEnumerable<IQueryDataSourceMetadataProxy> dataSources, IEnumerable<AxQuerySimpleDataSource> elements, IProxyFactoryDelegate source, IMetadataProvider metadata)
        {
            return dataSources.Select(dataSource => InterceptingProxy.Create(dataSource, (method, arguments, next) =>
            {
                AxQuerySimpleDataSource element = elements?.FirstOrDefault(e => Same(e.Name, dataSource.Name));
                switch (method.Name)
                {
                    case "get_Datasources": return AdaptSources(dataSource.Datasources, element?.DataSources, source, metadata);
                    case "get_Fields":
                        AxTable table = metadata.Tables.Read(dataSource.Table);
                        if (table == null) return next();
                        List<IFieldMetadataProxy> fields = dataSource.Fields.Where(f => !IsObsolete(table, (f as IQueryDataFieldMetadataBaseProxy)?.FieldName)).ToList();
                        return element == null || dataSource.DynamicFieldList ? fields : ChosenFields(element, fields, source, metadata);
                    default: return next();
                }
            })).ToList();
        }

        /// <summary>
        /// The fields a data source names. The source leaves out those it does not find in the table under their name in the
        /// query: the fields of the tables it extends, and those the query names otherwise.
        /// </summary>
        private static List<IFieldMetadataProxy> ChosenFields(AxQuerySimpleDataSource element, List<IFieldMetadataProxy> found, IProxyFactoryDelegate source, IMetadataProvider metadata)
        {
            var fields = new List<IFieldMetadataProxy>();
            foreach (AxQuerySimpleDataSourceField field in element.Fields)
            {
                IFieldMetadataProxy known = found.FirstOrDefault(f => Same((f as IQueryDataFieldMetadataBaseProxy)?.FieldName, field.Name)) ?? FieldOf(element.Table, field.Field, source, metadata);
                if (known != null) fields.Add(known);
            }
            return fields;
        }

        private static IQueryDataFieldMetadataProxy FieldOf(string tableName, string fieldName, IProxyFactoryDelegate source, IMetadataProvider metadata)
        {
            AxTable table = metadata.Tables.Read(tableName);
            while (table != null && !table.Fields.Any(f => Same(f.Name, fieldName))) table = string.IsNullOrEmpty(table.Extends) ? null : metadata.Tables.Read(table.Extends);
            if (table == null || IsObsolete(table, fieldName)) return null;

            ITableMetadataProxy owner = source.CreateTableMetadataProxy(table.Name);
            int id = owner.FieldProxies.First(f => Same(f.Name, fieldName)).FieldId;
            return InterceptingProxy.Create<IQueryDataFieldMetadataProxy>(null, (method, arguments, next) =>
            {
                switch (method.Name)
                {
                    case "get_FieldId": return id;
                    case "get_FieldName": return fieldName;
                    case "get_TableId": return owner.Id;
                    case "get_TableName": return owner.Name;
                    case "get_SelectionField": return SelectionField.Database;
                    default: return null;
                }
            });
        }

        /// <summary>The tables by the table they extend. Every table's file is looked at, so once per process.</summary>
        private static ILookup<string, string> DerivedTables(IMetadataProvider metadata)
        {
            return _derivedTables ?? (_derivedTables = metadata.Tables.GetTableExtendedByList().ToLookup(t => t.Item2, t => t.Item1, StringComparer.OrdinalIgnoreCase));
        }

        private static bool IsObsolete(AxTable table, string field) => QueryMetadata.IsObsolete(table.Fields.FirstOrDefault(f => Same(f.Name, field)));

        private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    }
}
