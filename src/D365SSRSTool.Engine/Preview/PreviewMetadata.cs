using System;
using System.Collections.Generic;
using System.Linq;
using D365SSRSTool.Engine.Metadata;
using D365KnowledgeBase.Labels;
using D365KnowledgeBase.Reports;
using Microsoft.Dynamics.AX.Metadata.MetaModel;

namespace D365SSRSTool.Engine.Preview
{
    /// <summary>
    /// What the preview reads from the F&amp;O metadata besides the report: EDT formats and enum values, each read once
    /// per engine (a changed EDT or enum shows after "Restart engine"). Needs <see cref="MetaModelUtils"/> initialised.
    /// </summary>
    internal sealed class PreviewMetadata
    {
        private readonly Dictionary<string, EdtFormat> _edts = new Dictionary<string, EdtFormat>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, EdtFormat> _fields = new Dictionary<string, EdtFormat>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, IList<AxEnumValue>> _enums = new Dictionary<string, IList<AxEnumValue>>(StringComparer.OrdinalIgnoreCase);

        /// <summary>The format properties of an EDT; null when there is no such EDT.</summary>
        public EdtFormat Edt(string name)
        {
            if (!_edts.TryGetValue(name, out EdtFormat format)) _edts[name] = format = ExtendedDataTypeFormats.Of(name);
            return format;
        }

        /// <summary>The format properties of a table field's EDT; null when it has none.</summary>
        public EdtFormat Field(string table, string field)
        {
            string key = table + "." + field;
            if (!_fields.TryGetValue(key, out EdtFormat format)) _fields[key] = format = ExtendedDataTypeFormats.OfField(table, field);
            return format;
        }

        /// <summary>
        /// The values of a base enum and its extensions, labels as text in the preview language (the value's name when
        /// it has no label); empty when there is no such enum.
        /// </summary>
        public IReadOnlyList<EnumRow> Enum(string name, LabelResolver labels)
        {
            if (!_enums.TryGetValue(name, out IList<AxEnumValue> values)) _enums[name] = values = MetadataReader.EnumValues(name);
            return values.Select(v => new EnumRow(v.Name, v.Value, LabelOf(v, labels))).ToList();
        }

        private static string LabelOf(AxEnumValue value, LabelResolver labels)
        {
            string label = value.Label;
            if (string.IsNullOrEmpty(label)) return value.Name;
            if (!label.StartsWith("@", StringComparison.Ordinal)) return label;
            return labels.TryResolve(label, out string text) ? LabelText.Unescape(text) : label;
        }
    }
}
