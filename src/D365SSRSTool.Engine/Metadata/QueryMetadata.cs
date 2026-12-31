using Microsoft.Dynamics.AX.Metadata.Core.MetaModel;            // QueryFieldListDynamic
using Microsoft.Dynamics.AX.Metadata.MetaModel;                 // AxTable, AxQuerySimple...
using Microsoft.Dynamics.AX.Metadata.MetaModel.Extensions;      // GetBackingTableAndField
using Microsoft.Dynamics.AX.Metadata.Providers;                 // IMetadataProvider
using Microsoft.Dynamics.AX.Metadata.Storage;                   // extension loaders
using Microsoft.Dynamics.AX.Metadata.Storage.Extension;         // ReadTableWithExtensions...

using System;
using System.Collections.Generic;
using System.Linq;

namespace D365SSRSTool.Engine.Metadata
{
    /// <summary>
    /// The metadata as D365 describes it to a report's query: extensions applied, and what only the running system adds
    /// (its fields on views, its names' letter case, which expressions of a report depend on, its table methods).
    /// </summary>
    internal static class QueryMetadata
    {
        /// <summary>The system fields as D365 writes them; the metadata writes some of them otherwise.</summary>
        private static readonly string[] SystemFields =
        {
            "RecId", "recVersion", "dataAreaId", "Partition", "createdBy", "createdDateTime", "createdTransactionId",
            "modifiedBy", "modifiedDateTime", "modifiedTransactionId", "SYSROWVERSION",
        };

        /// <summary>The ones every view has; it has a <c>dataAreaId</c> as well when its first table is kept per company.</summary>
        private static readonly string[] ViewSystemFields = { "Partition", "RecId" };

        /// <summary>A new reading of <paramref name="metadata"/>: what it returns is kept, so take one per use.</summary>
        public static IMetadataProvider Over(IMetadataProvider metadata)
        {
            // An extension that does not fit its element is left out, as the errors say; the rest of the element is read.
            var ignored = new List<string>();
            var tableExtensions = new TableExtensionLoader(metadata);
            var viewExtensions = new ViewExtensionLoader(metadata);
            var queryExtensions = new QuerySimpleExtensionLoader(metadata);

            IMetadataProvider adapted = null;
            IMetaTableProvider tables = Reading(metadata.Tables, name => AsInD365(metadata.ReadTableWithExtensions(name, tableExtensions, ignored), metadata));
            IMetaViewProvider views = Reading(metadata.Views, name => AsInD365(metadata.ReadViewWithExtensions(name, viewExtensions, ignored), metadata));
            IMetaQueryProvider queries = Reading(metadata.Queries, name => WithViewSystemFields(metadata.ReadQueryWithExtensions(name, queryExtensions, ignored), adapted));
            // Already in the tables and views. The tools would look for them again for each field, through every model's folder.
            IMetaTableExtensionProvider noTableExtensions = Empty(metadata.TableExtensions);
            IMetaViewExtensionProvider noViewExtensions = Empty(metadata.ViewExtensions);
            IMetaEdtProvider dataTypes = Reading(metadata.Edts, name => metadata.Edts.Read(name));   // asked for many times
            IMetaEnumProvider enums = Reading(metadata.Enums, name => NamedAsReferred(metadata.Enums.Read(name), name));

            adapted = InterceptingProxy.Create(metadata, (method, arguments, next) =>
            {
                switch (method.Name)
                {
                    case "get_Tables": return tables;
                    case "get_Views": return views;
                    case "get_Queries": return queries;
                    case "get_Edts": return dataTypes;
                    case "get_Enums": return enums;
                    case "get_TableExtensions": return noTableExtensions;
                    case "get_ViewExtensions": return noViewExtensions;
                    default: return next();
                }
            });
            return adapted;
        }

        /// <summary>The provider, listing no element.</summary>
        private static TProvider Empty<TProvider>(TProvider provider) where TProvider : class
        {
            return InterceptingProxy.Create(provider, (method, arguments, next) =>
            {
                switch (method.Name)
                {
                    case "GetPrimaryKeys": return new List<string>();
                    case "GetPrimaryKeysWithModelInfo": return new List<Tuple<string, ModelInfoCollection>>();
                    default: return next();
                }
            });
        }

        /// <summary>The provider, with elements read by <paramref name="read"/>, each once.</summary>
        private static TProvider Reading<TProvider>(TProvider provider, Func<string, object> read) where TProvider : class
        {
            var elements = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            return InterceptingProxy.Create(provider, (method, arguments, next) =>
            {
                if (method.Name != "Read" || arguments.Length != 1 || !(arguments[0] is string name)) return next();
                if (!elements.TryGetValue(name, out object element)) elements[name] = element = read(name);
                return element;
            });
        }

        private static AxTable AsInD365(AxTable table, IMetadataProvider metadata)
        {
            if (table == null) return null;
            table = table.MakeCopy();
            if (string.Equals(table.Name, "Common", StringComparison.OrdinalIgnoreCase))
            {
                foreach (AxTableField field in table.Fields.ToList())
                    field.Name = SystemFields.FirstOrDefault(n => string.Equals(n, field.Name, StringComparison.OrdinalIgnoreCase)) ?? field.Name;
            }
            else
            {
                // In "all fields" of a table too.
                AddField(table, new AxTableFieldInt { Name = "recVersion" });
                AddField(table, new AxTableFieldInt64 { Name = "RecId" });
                if (table.AllowRowVersionChangeTracking == NoYes.Yes) AddField(table, new AxTableFieldInt64 { Name = "SYSROWVERSION" });
            }

            // An enum field may name its data type only.
            foreach (AxTableFieldEnum field in table.Fields.OfType<AxTableFieldEnum>().Where(f => string.IsNullOrEmpty(f.EnumType)))
                field.EnumType = EnumOf(field.ExtendedDataType, metadata);

            // Obsolete fields stay for what still names them; QueryAnswers leaves them out. Relations over them go.
            var obsolete = new HashSet<string>(table.Fields.Where(IsObsolete).Select(f => f.Name), StringComparer.OrdinalIgnoreCase);
            foreach (AxTableRelation relation in table.Relations.ToList())
            {
                foreach (AxTableRelationConstraint constraint in relation.Constraints.Where(c => obsolete.Contains(OwnField(c) ?? "")).ToList())
                    if (relation.Constraints.Remove(constraint) && relation.Constraints.Count == 0) table.Relations.Remove(relation);
            }

            // A method of the kernel on every table, which reports show as any display method.
            if (!table.Methods.Any(m => string.Equals(m.Name, "titleFields", StringComparison.OrdinalIgnoreCase)))
                table.Methods.Add(new AxMethod { Name = "titleFields", ReturnType = new AxMethodReturnType { Type = CompilerBaseType.String } });
            foreach (AxMethod method in table.Methods) ReturnAsInD365(method, metadata);
            return table;
        }

        private static string OwnField(AxTableRelationConstraint constraint)
        {
            return (constraint as AxTableRelationConstraintField)?.Field ?? (constraint as AxTableRelationConstraintFixed)?.Field;
        }

        private static void AddField(AxTable table, AxTableField field)
        {
            if (!table.Fields.Any(f => string.Equals(f.Name, field.Name, StringComparison.OrdinalIgnoreCase))) table.Fields.Add(field);
        }

        private static AxView AsInD365(AxView view, IMetadataProvider metadata)
        {
            if (view == null) return null;
            view = view.MakeCopy();
            foreach (AxMethod method in view.Methods) ReturnAsInD365(method, metadata);
            return view;
        }

        /// <summary>A display method that returns an enum or a boolean gives a report its number.</summary>
        private static void ReturnAsInD365(AxMethod method, IMetadataProvider metadata)
        {
            AxMethodReturnType type = method.ReturnType;
            if (type?.Type == CompilerBaseType.Enum || (type?.Type == CompilerBaseType.ExtendedDataType && metadata.Edts.Read(type.TypeName) is AxEdtEnum))
                type.Type = CompilerBaseType.Int32;
        }

        /// <summary>The configuration keys of obsolete fields are off, unless a data upgrade is under way.</summary>
        public static bool IsObsolete(AxTableField field)
        {
            return field?.ConfigurationKey?.StartsWith("SysDeletedObjects", StringComparison.OrdinalIgnoreCase) == true;
        }

        private static string EnumOf(string dataType, IMetadataProvider metadata)
        {
            while (!string.IsNullOrEmpty(dataType) && metadata.Edts.Read(dataType) is AxEdtEnum edt)
            {
                if (!string.IsNullOrEmpty(edt.EnumType)) return edt.EnumType;
                dataType = edt.Extends;
            }
            return null;
        }

        /// <summary>A data source over a view that takes "all fields" gets the view's own only: names them, with the system's.</summary>
        private static AxQuery WithViewSystemFields(AxQuery query, IMetadataProvider metadata)
        {
            if (!(query is AxQuerySimple simple)) return query;
            simple = simple.MakeCopy();
            foreach (AxQuerySimpleRootDataSource source in simple.DataSources) AddViewSystemFields(source, metadata);
            return simple;
        }

        private static void AddViewSystemFields(AxQuerySimpleDataSource source, IMetadataProvider metadata)
        {
            foreach (AxQuerySimpleEmbeddedDataSource joined in source.DataSources) AddViewSystemFields(joined, metadata);

            if (source.DynamicFields != QueryFieldListDynamic.Yes || metadata.Tables.Read(source.Table) != null) return;
            AxView view = metadata.Views.Read(source.Table);
            if (view == null) return;

            IEnumerable<string> names = view.Fields.Select(f => f.Name).Where(f => !IsObsolete(view.GetBackingTableAndField(f, metadata)?.Item2));
            if (IsPerCompany(source.Table, metadata)) names = names.Concat(new[] { "dataAreaId" });
            names = names.Concat(ViewSystemFields).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

            source.DynamicFields = QueryFieldListDynamic.No;
            source.Fields.Clear();
            foreach (string name in names) source.Fields.Add(new AxQuerySimpleDataSourceField { Name = name, Field = name });
        }

        private static bool IsPerCompany(string tableOrView, IMetadataProvider metadata)
        {
            if (metadata.Tables.Read(tableOrView) is AxTable table) return table.SaveDataPerCompany == NoYes.Yes;

            AxView view = metadata.Views.Read(tableOrView);
            string first = view == null ? null : QueryDataSourceResolver.ResolveBaseQueryForView(view, metadata)?.DataSources.FirstOrDefault()?.Table;
            return first == null || IsPerCompany(first, metadata);
        }

        /// <summary>D365 writes an enum in a field's name as the table does, whatever the case of the enum's own name.</summary>
        private static AxEnum NamedAsReferred(AxEnum element, string name)
        {
            if (element == null || element.Name == name) return element;
            element = element.MakeCopy();
            element.Name = name;
            return element;
        }
    }
}
