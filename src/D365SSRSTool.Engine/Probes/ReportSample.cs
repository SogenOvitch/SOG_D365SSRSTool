using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using D365KnowledgeBase.Devbox;

namespace D365SSRSTool.Engine.Probes
{
    /// <summary>Reports picked at random for a probe; the same seed picks the same reports.</summary>
    internal static class ReportSample
    {
        /// <param name="withBuildOutputOnly">Only reports whose package holds build output (<c>&lt;Package&gt;\Reports</c>).</param>
        public static List<string> Pick(string packagesFolder, int count, int seed, bool withBuildOutputOnly = false)
        {
            if (count <= 0) return new List<string>();
            List<MetadataElementRef> candidates = ModelStore.EnumerateElements(packagesFolder, new[] { AxElementTypes.Report })
                .Where(r => !withBuildOutputOnly || Directory.Exists(Path.Combine(packagesFolder, r.Package, "Reports")))
                .OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
            var random = new Random(seed);
            return candidates.OrderBy(_ => random.Next()).Take(count).Select(r => r.Name).ToList();
        }
    }
}
