using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;

namespace D365SSRSTool.Engine.Reports
{
    /// <summary>
    /// An AxReport file replaced by the copy the metadata API wrote (<see cref="IReportWorkspace.SaveChanged"/>), only
    /// when it is still the file read, it is not read-only, and the copy differs from it in the elements allowed only.
    /// Written beside it, then swapped in, then read back (put back as it was when it does not read back).
    /// </summary>
    internal static class ReportFileWriter
    {
        /// <summary>Why <paramref name="file"/> cannot be written; null when it can.</summary>
        public static string WhyNotWritable(string file) =>
            (File.GetAttributes(file) & FileAttributes.ReadOnly) != 0 ? $"{file} is read-only (checked in, not checked out?)." : null;

        /// <summary>
        /// Replaces <paramref name="file"/>, read as <paramref name="original"/>, by <paramref name="written"/>. Null when
        /// written; otherwise why nothing was (the file left as it is).
        /// </summary>
        public static string Write(string file, byte[] original, byte[] written, ICollection<string> allowed)
        {
            if (WhyNotWritable(file) is string readOnly) return readOnly;
            string other = OtherElementChanged(Decode(original), Decode(written), allowed);
            if (other != null) return $"saved through the metadata API, the file would also change its {other}: nothing was written.";
            if (!File.ReadAllBytes(file).SequenceEqual(original)) return $"{file} changed meanwhile (saved elsewhere?): nothing was written.";

            string temporary = file + ".write.tmp";
            File.WriteAllBytes(temporary, written);
            File.Replace(temporary, file, null);
            if (File.ReadAllBytes(file).SequenceEqual(written)) return null;
            File.WriteAllBytes(file, original);
            return $"{file} did not read back as written: it was put back as it was.";
        }

        /// <summary>
        /// The first top-level element of the AxReport, other than the ones <paramref name="allowed"/>, that differs between
        /// the two texts (compared as XML: the metadata API may lay the file out differently); null when none does.
        /// </summary>
        public static string OtherElementChanged(string before, string after, ICollection<string> allowed)
        {
            XElement[] old = XDocument.Parse(before).Root.Elements().Where(e => !allowed.Contains(e.Name.LocalName)).ToArray();
            XElement[] now = XDocument.Parse(after).Root.Elements().Where(e => !allowed.Contains(e.Name.LocalName)).ToArray();
            for (int i = 0; i < Math.Max(old.Length, now.Length); i++)
            {
                if (i >= old.Length) return now[i].Name.LocalName + " (added)";
                if (i >= now.Length) return old[i].Name.LocalName + " (removed)";
                if (!XNode.DeepEquals(old[i], now[i])) return old[i].Name.LocalName;
            }
            return null;
        }

        public static string Hash(byte[] bytes)
        {
            using (SHA256 sha = SHA256.Create()) return Convert.ToBase64String(sha.ComputeHash(bytes));
        }

        private static string Decode(byte[] bytes)
        {
            using (var reader = new StreamReader(new MemoryStream(bytes), Encoding.UTF8, detectEncodingFromByteOrderMarks: true))
                return reader.ReadToEnd();
        }
    }
}
