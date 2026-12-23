using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace D365SSRSTool.Engine.Reports
{
    /// <summary>
    /// Compares two RDL files line by line, after removing what every generation changes on its own: the data
    /// source ids (<c>rd:DataSourceID</c>, a new GUID per generation).
    /// </summary>
    internal sealed class RdlComparison
    {
        private static readonly Regex DataSourceId = new Regex(@"<rd:DataSourceID>[^<]*</rd:DataSourceID>", RegexOptions.Compiled);

        public bool Identical => DifferentLines == 0 && ExpectedLineCount == ActualLineCount;

        /// <summary>True when the files are equal byte for byte, before any normalisation.</summary>
        public bool ByteIdentical { get; private set; }

        public int ExpectedLineCount { get; private set; }

        public int ActualLineCount { get; private set; }

        public int DifferentLines { get; private set; }

        /// <summary>1-based line of the first difference, 0 when none.</summary>
        public int FirstDifference { get; private set; }

        public string ExpectedLine { get; private set; }

        public string ActualLine { get; private set; }

        public static RdlComparison Compare(string expectedFile, string actualFile)
        {
            byte[] expectedBytes = File.ReadAllBytes(expectedFile);
            byte[] actualBytes = File.ReadAllBytes(actualFile);
            var comparison = new RdlComparison { ByteIdentical = expectedBytes.SequenceEqual(actualBytes) };

            string[] expected = Lines(File.ReadAllText(expectedFile));
            string[] actual = Lines(File.ReadAllText(actualFile));
            comparison.ExpectedLineCount = expected.Length;
            comparison.ActualLineCount = actual.Length;

            int max = Math.Max(expected.Length, actual.Length);
            for (int i = 0; i < max; i++)
            {
                string e = i < expected.Length ? expected[i] : null;
                string a = i < actual.Length ? actual[i] : null;
                if (string.Equals(e, a, StringComparison.Ordinal)) continue;

                comparison.DifferentLines++;
                if (comparison.FirstDifference == 0)
                {
                    comparison.FirstDifference = i + 1;
                    comparison.ExpectedLine = e;
                    comparison.ActualLine = a;
                }
            }
            return comparison;
        }

        private static string[] Lines(string text)
        {
            return DataSourceId.Replace(text, "<rd:DataSourceID />").Replace("\r\n", "\n").Split('\n');
        }
    }
}
