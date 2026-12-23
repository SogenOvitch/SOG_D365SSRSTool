using System;
using System.Globalization;

namespace D365SSRSTool.Contracts
{
    /// <summary>
    /// How a dataset value is written as text, in requests, answers and data profiles alike: invariant culture, dates as
    /// <c>yyyy-MM-dd</c> or <c>yyyy-MM-ddTHH:mm:ss</c>, <c>true</c>/<c>false</c>, binary as Base64. Empty text is no
    /// value, except for a string, where it is the empty string.
    /// </summary>
    public static class PreviewValues
    {
        private static readonly string[] DateFormats =
        {
            "yyyy-MM-dd", "yyyy-MM-ddTHH:mm", "yyyy-MM-ddTHH:mm:ss", "yyyy-MM-ddTHH:mm:ss.FFFFFFF", "yyyy-MM-dd HH:mm", "yyyy-MM-dd HH:mm:ss",
        };

        /// <summary>The .NET type of a field's <c>rd:TypeName</c> (or the report element's <c>DataType</c>); string when unknown.</summary>
        public static Type ClrType(string typeName)
        {
            Type type = string.IsNullOrEmpty(typeName) ? null : Type.GetType(typeName, throwOnError: false);
            return type == null || type == typeof(object) ? typeof(string) : type;
        }

        /// <summary>Reads <paramref name="text"/> as a <paramref name="type"/>; false when it is not one (see <see cref="Expected"/>).</summary>
        public static bool TryParse(string text, Type type, out object value)
        {
            value = DBNull.Value;
            if (text == null) return true;
            if (type == typeof(string)) { value = text; return true; }

            string s = text.Trim();
            if (s.Length == 0) return true;

            CultureInfo invariant = CultureInfo.InvariantCulture;
            bool ok;
            if (type == typeof(double)) { ok = double.TryParse(s, NumberStyles.Float, invariant, out double d); value = d; }
            else if (type == typeof(float)) { ok = float.TryParse(s, NumberStyles.Float, invariant, out float f); value = f; }
            else if (type == typeof(decimal)) { ok = decimal.TryParse(s, NumberStyles.Float, invariant, out decimal m); value = m; }
            else if (type == typeof(int)) { ok = int.TryParse(s, NumberStyles.Integer, invariant, out int i); value = i; }
            else if (type == typeof(long)) { ok = long.TryParse(s, NumberStyles.Integer, invariant, out long l); value = l; }
            else if (type == typeof(short)) { ok = short.TryParse(s, NumberStyles.Integer, invariant, out short h); value = h; }
            else if (type == typeof(byte)) { ok = byte.TryParse(s, NumberStyles.Integer, invariant, out byte b); value = b; }
            else if (type == typeof(bool)) { ok = TryParseBoolean(s, out bool b); value = b; }
            else if (type == typeof(DateTime)) { ok = DateTime.TryParseExact(s, DateFormats, invariant, DateTimeStyles.None, out DateTime t); value = t; }
            else if (type == typeof(Guid)) { ok = Guid.TryParse(s, out Guid g); value = g; }
            else if (type == typeof(byte[])) { ok = TryParseBase64(s, out byte[] bytes); value = bytes; }
            else { value = s; return true; }

            if (!ok) value = DBNull.Value;
            return ok;
        }

        /// <summary>What a <paramref name="type"/> value looks like, for a message: "a number (1234.5)".</summary>
        public static string Expected(Type type)
        {
            if (type == typeof(double) || type == typeof(float) || type == typeof(decimal)) return "a number (1234.5)";
            if (type == typeof(int) || type == typeof(long) || type == typeof(short) || type == typeof(byte)) return "a whole number";
            if (type == typeof(bool)) return "true or false";
            if (type == typeof(DateTime)) return "a date (2026-12-31 or 2026-12-31T08:30:00)";
            if (type == typeof(Guid)) return "a GUID";
            if (type == typeof(byte[])) return "Base64 data";
            return "text";
        }

        /// <summary>A value as text; null for no value.</summary>
        public static string Format(object value)
        {
            switch (value)
            {
                case null:
                case DBNull _:
                    return null;
                case string s:
                    return s;
                case DateTime t:
                    return t.TimeOfDay == TimeSpan.Zero
                        ? t.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                        : t.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture);
                case bool b:
                    return b ? "true" : "false";
                case double d:
                    return d.ToString("R", CultureInfo.InvariantCulture);
                case float f:
                    return f.ToString("R", CultureInfo.InvariantCulture);
                case byte[] bytes:
                    return Convert.ToBase64String(bytes);
                case IFormattable formattable:
                    return formattable.ToString(null, CultureInfo.InvariantCulture);
                default:
                    return value.ToString();
            }
        }

        private static bool TryParseBoolean(string s, out bool value)
        {
            if (bool.TryParse(s, out value)) return true;
            if (s == "1" || s.Equals("yes", StringComparison.OrdinalIgnoreCase)) { value = true; return true; }
            if (s == "0" || s.Equals("no", StringComparison.OrdinalIgnoreCase)) { value = false; return true; }
            return false;
        }

        private static bool TryParseBase64(string s, out byte[] bytes)
        {
            try
            {
                bytes = Convert.FromBase64String(s);
                return true;
            }
            catch (FormatException)
            {
                bytes = null;
                return false;
            }
        }
    }
}
