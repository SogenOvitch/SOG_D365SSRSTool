using Microsoft.Dynamics.AX.Metadata.MetaModel;
using Microsoft.Dynamics.AX.Metadata.Providers;
using Microsoft.Dynamics.AX.Metadata.Storage;
using Microsoft.Dynamics.Framework.Tools.Core;

using System;
using System.Collections.Generic;
using System.Linq;

namespace D365SSRSTool.Engine.Metadata
{
    /// <summary>
    /// Tables, extended data types and enums read by name (case ignored) from the models or the kernel, which no model
    /// holds (NoYes, MoneyMST). Any text can be asked about: what cannot be a name is simply not found.
    /// Needs <see cref="MetaModelUtils.Init"/> first.
    /// </summary>
    internal static class MetadataReader
    {
        private static readonly HashSet<string> DeviceNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "CON", "PRN", "AUX", "NUL",
            "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
            "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
        };

        /// <summary>The table, or null when there is none.</summary>
        public static AxTable Table(string name) =>
            Read(name, MetaModelUtils.MetaModelService.GetTable, StaticMetaModelService.TableNames, StaticMetaModelService.GetTable);

        /// <summary>The extended data type, or null when there is none.</summary>
        public static AxEdt ExtendedDataType(string name) =>
            Read(name, MetaModelUtils.MetaModelService.GetExtendedDataType, StaticMetaModelService.ExtendedDataTypeNames, StaticMetaModelService.GetExtendedDataType);

        /// <summary>
        /// The values of the enum, then those of each of its extensions, as written: an extensible enum's integers are
        /// assigned per environment (<c>ENUMVALUETABLE</c>) and can differ from these. Empty when there is no such enum.
        /// </summary>
        public static IList<AxEnumValue> EnumValues(string name)
        {
            var values = new List<AxEnumValue>();
            AxEnum axEnum = Read(name, MetaModelUtils.MetaModelService.GetEnum, StaticMetaModelService.EnumerationNames, StaticMetaModelService.GetEnum);
            if (axEnum == null) return values;

            values.AddRange(axEnum.EnumValues.Where(v => v != null));
            foreach (string extension in ExtensionsOf(MetaModelUtils.MetadataProvider.EnumExtensions, axEnum.Name))
            {
                IEnumerable<AxEnumValue> more = MetaModelUtils.MetaModelService.GetEnumExtension(extension)?.EnumValues;
                if (more != null) values.AddRange(more.Where(v => v != null));
            }
            return values;
        }

        /// <summary>The extensions of an element in every model: an extension is named &lt;Base&gt;.&lt;suffix&gt;.</summary>
        public static IEnumerable<string> ExtensionsOf<T>(IReadOnlySingleKeyedMetadataProvider<T> extensions, string baseName)
        {
            string prefix = baseName + ".";
            return extensions.GetPrimaryKeys().Where(x => x.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
        }

        private static T Read<T>(string name, Func<string, T> read, Func<IEnumerable<string>> kernelNames, Func<string, T> readKernel)
            where T : class
        {
            if (string.IsNullOrWhiteSpace(name)) return null;
            name = name.Trim();
            // The provider looks a name up as a file: it throws on a character a file name cannot hold ("List<str>"), and
            // it finds the device names of Windows (con, nul...) in every model.
            if (!MetadataStorageUtility.IsValidArtifactName(name) || DeviceNames.Contains(name.Split('.')[0].TrimEnd())) return null;

            // The metadata provider is the collection of its per-type providers.
            IMetadataObjectProvider provider = MetaModelUtils.MetadataProvider.First(p => p.MetadataType == typeof(T));
            if (provider.Exists(name)) return read(name);
            return kernelNames().Contains(name, StringComparer.OrdinalIgnoreCase) ? readKernel(name) : null;
        }
    }
}
