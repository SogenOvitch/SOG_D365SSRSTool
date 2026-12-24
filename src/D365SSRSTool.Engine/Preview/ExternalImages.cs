using System;
using System.Collections.Generic;
using System.Net;
using System.Threading;

namespace D365SSRSTool.Engine.Preview
{
    /// <summary>
    /// How long a render waits for the images it fetches from an address (an <c>Image</c> whose source is External).
    /// <see cref="Microsoft.Reporting.WinForms.LocalReport"/> gives a server that does not answer 10 minutes, for each image
    /// and each page rendered, and the engine serves nothing else meanwhile; between <see cref="Limit"/> and its disposal,
    /// a server gets <see cref="Wait"/>, once. The image left out shows the renderer's red cross.
    /// </summary>
    internal sealed class ExternalImages : IWebRequestCreate, IDisposable
    {
        public static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

        // LocalReport takes no timeout: requests are limited where .NET creates them, on the thread that renders only (the
        // engine also calls the report server). These prefixes are longer than .NET's own ("http:"), so they come first.
        private static readonly Lazy<bool> Registered = new Lazy<bool>(() =>
        {
            var creator = new ExternalImages(TimeSpan.Zero);
            return WebRequest.RegisterPrefix("http://", creator) && WebRequest.RegisterPrefix("https://", creator);
        });

        [ThreadStatic]
        private static ExternalImages _current;

        private readonly TimeSpan _wait;
        private readonly List<Timer> _timers = new List<Timer>();
        private readonly HashSet<string> _silent = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private ExternalImages(TimeSpan wait) => _wait = wait;

        /// <summary>Limits the wait on this thread until the result is disposed.</summary>
        public static ExternalImages Limit(TimeSpan? wait = null)
        {
            _ = Registered.Value;
            return _current = new ExternalImages(wait ?? Wait);
        }

        /// <summary>The servers that did not answer in time (<c>host:port</c>).</summary>
        public IReadOnlyCollection<string> Silent
        {
            get { lock (_silent) return new List<string>(_silent); }
        }

        /// <summary>.NET's own request, aborted when its server is, or was, too long to answer.</summary>
        WebRequest IWebRequestCreate.Create(Uri uri)
        {
            WebRequest request = WebRequest.CreateDefault(uri);
            _current?.Watch(request, uri.Authority);
            return request;
        }

        private void Watch(WebRequest request, string server)
        {
            lock (_silent)
            {
                if (_silent.Contains(server))
                {
                    request.Abort();
                    return;
                }
            }
            _timers.Add(new Timer(_ =>
            {
                if (request is HttpWebRequest http && http.HaveResponse) return;
                lock (_silent) _silent.Add(server);
                request.Abort();
            }, null, _wait, Timeout.InfiniteTimeSpan));
        }

        public void Dispose()
        {
            foreach (Timer timer in _timers) timer.Dispose();
            if (_current == this) _current = null;
        }
    }
}
