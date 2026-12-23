using D365KnowledgeBase.Reports;

using Microsoft.Dynamics.AX.Metadata.MetaModel;

using System;
using System.Collections.Generic;
using System.Linq;

namespace D365SSRSTool.Engine.Metadata
{
    /// <summary>
    /// The display properties of an extended data type, or of a table field's, as the report server reads them for a
    /// textbox's Format and TextAlign (<see cref="EdtFormat"/>, D365KnowledgeBase.Reports, holds the rules).
    /// </summary>
    internal static class ExtendedDataTypeFormats
    {
        /// <summary>
        /// The EDT's properties, each inherited along Extends as the AOS does: one left at Auto (or -1) takes the value of
        /// the EDT it extends, kernel EDTs included (AmountMST extends the kernel's MoneyMST). Null when there is no
        /// such EDT.
        /// </summary>
        public static EdtFormat Of(string edtName)
        {
            AxEdt edt = MetadataReader.ExtendedDataType(edtName);
            if (edt == null) return null;

            var format = new EdtFormat { Kind = KindOf(edt) };
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            // A loop of Extends stops at the first EDT seen twice.
            while (edt != null && seen.Add(edt.Name))
            {
                Inherit(format, edt);
                edt = string.IsNullOrWhiteSpace(edt.Extends) ? null : MetadataReader.ExtendedDataType(edt.Extends);
            }
            return format;
        }

        /// <summary>
        /// The properties of a table field's EDT: the field as the table or one of its extensions declares it. Null for a
        /// field without an EDT, as on the report server (<c>TableFieldMetadata.GetExtendedDataType</c>), for a display
        /// method (<c>name()</c>), and for a table or field that does not exist.
        /// </summary>
        public static EdtFormat OfField(string tableName, string fieldName)
        {
            if (string.IsNullOrWhiteSpace(tableName) || string.IsNullOrWhiteSpace(fieldName) || fieldName.EndsWith("()", StringComparison.Ordinal)) return null;
            AxTable table = MetadataReader.Table(tableName);
            if (table == null) return null;

            AxTableField field = Find(table.Fields, fieldName);
            if (field == null)
            {
                foreach (string extension in MetadataReader.ExtensionsOf(MetaModelUtils.MetadataProvider.TableExtensions, table.Name))
                {
                    field = Find(MetaModelUtils.MetaModelService.GetTableExtension(extension)?.Fields, fieldName);
                    if (field != null) break;
                }
            }
            return string.IsNullOrWhiteSpace(field?.ExtendedDataType) ? null : Of(field.ExtendedDataType);
        }

        private static AxTableField Find(IEnumerable<AxTableField> fields, string name)
        {
            return fields?.FirstOrDefault(x => x != null && string.Equals(x.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));
        }

        private static EdtFormatKind KindOf(AxEdt edt)
        {
            if (edt is AxEdtReal) return EdtFormatKind.Real;
            if (edt is AxEdtInt || edt is AxEdtInt64) return EdtFormatKind.Integer;
            if (edt is AxEdtDate) return EdtFormatKind.Date;
            if (edt is AxEdtUtcDateTime) return EdtFormatKind.UtcDateTime;
            if (edt is AxEdtTime) return EdtFormatKind.Time;
            return EdtFormatKind.None;
        }

        /// <summary>Takes from <paramref name="edt"/> each property the EDTs below it left unset.</summary>
        private static void Inherit(EdtFormat format, AxEdt edt)
        {
            format.Alignment = Pick(format.Alignment, edt.Alignment);

            var real = edt as AxEdtReal;
            if (real != null)
            {
                format.NoOfDecimals = Pick(format.NoOfDecimals, real.NoOfDecimals);
                format.ThousandSeparator = Pick(format.ThousandSeparator, real.ThousandSeparator);
                Number(format, real.SignDisplay, real.RotateSign, real.ShowZero, real.DisplaceNegative);
            }
            var integer = edt as AxEdtInt;
            if (integer != null) Number(format, integer.SignDisplay, integer.RotateSign, integer.ShowZero, integer.DisplaceNegative);
            var int64 = edt as AxEdtInt64;
            if (int64 != null) Number(format, int64.SignDisplay, int64.RotateSign, int64.ShowZero, int64.DisplaceNegative);

            var date = edt as AxEdtDate;
            if (date != null) Date(format, date.DateFormat, date.DateDay, date.DateMonth, date.DateYear);
            var dateTime = edt as AxEdtUtcDateTime;
            if (dateTime != null)
            {
                Date(format, dateTime.DateFormat, dateTime.DateDay, dateTime.DateMonth, dateTime.DateYear);
                format.TimeHours = Pick(format.TimeHours, dateTime.TimeHours);
                format.TimeMinute = Pick(format.TimeMinute, dateTime.TimeMinute);
                format.TimeSeconds = Pick(format.TimeSeconds, dateTime.TimeSeconds);
            }
        }

        private static void Number(EdtFormat format, object signDisplay, object rotateSign, object showZero, int displaceNegative)
        {
            format.SignDisplay = Pick(format.SignDisplay, signDisplay);
            format.RotateSign = Pick(format.RotateSign, rotateSign);
            format.ShowZero = Pick(format.ShowZero, showZero);
            format.DisplaceNegative = Pick(format.DisplaceNegative, displaceNegative);
        }

        private static void Date(EdtFormat format, object order, object day, object month, object year)
        {
            format.DateFormat = Pick(format.DateFormat, order);
            format.DateDay = Pick(format.DateDay, day);
            format.DateMonth = Pick(format.DateMonth, month);
            format.DateYear = Pick(format.DateYear, year);
        }

        // The metadata's enums are read by name: the AOT's words (Auto, Yes, Parentheses...), which EdtFormat expects.
        private static string Pick(string current, object value)
        {
            string text = value == null ? null : value.ToString();
            return string.Equals(current, EdtFormat.Auto, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(text) ? text : current;
        }

        private static int Pick(int current, int value)
        {
            return current == -1 ? value : current;
        }
    }
}
