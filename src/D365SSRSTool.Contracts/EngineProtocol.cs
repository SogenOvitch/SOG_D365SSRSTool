using System;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace D365SSRSTool.Contracts
{
    /// <summary>
    /// The wire format: each message is one line of JSON (UTF-8, no byte order mark) on the engine's standard input
    /// (requests) or standard output (answers). Everything else the engine prints goes to its standard error.
    /// </summary>
    public static class EngineProtocol
    {
        /// <summary>The engine's command line verb that starts it as a server.</summary>
        public const string ServeCommand = "serve";

        public static readonly Encoding Encoding = new UTF8Encoding(false);

        public static string ToLine<T>(T message)
        {
            var serializer = new DataContractJsonSerializer(typeof(T));
            using (var stream = new MemoryStream())
            {
                serializer.WriteObject(stream, message);
                // DataContractJsonSerializer escapes control characters, so the JSON holds no raw line break.
                return Encoding.GetString(stream.ToArray());
            }
        }

        /// <exception cref="SerializationException">The line is not a message of that type.</exception>
        public static T FromLine<T>(string line)
        {
            if (line == null) throw new ArgumentNullException(nameof(line));
            var serializer = new DataContractJsonSerializer(typeof(T));
            using (var stream = new MemoryStream(Encoding.GetBytes(line)))
            {
                return (T)serializer.ReadObject(stream);
            }
        }
    }
}
