using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace KeyboardRescue.Core
{
    /// <summary>Append-only JSON-lines log. Never throws: logging must never break a fix.</summary>
    internal static class JsonLog
    {
        public const long DefaultMaxBytes = 1048576;
        private static readonly object Gate = new object();


        public static void Append(string path, IDictionary<string, object> record, long maxBytes = DefaultMaxBytes)
        {
            try
            {
                var line = new Dictionary<string, object>
                {
                    { "t", DateTimeOffset.Now.ToString("o", CultureInfo.InvariantCulture) },
                };
                foreach (var kv in record)
                    if (kv.Key != "t") line[kv.Key] = kv.Value;

                var text = new JavaScriptSerializer().Serialize(line) + Environment.NewLine;
                var encoding = new UTF8Encoding(false);

                lock (Gate)
                {
                    var dir = Path.GetDirectoryName(path);
                    if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

                    // Rotate when this line would push the file past the cap, so the live file never exceeds it.
                    var info = new FileInfo(path);
                    if (info.Exists && info.Length > 0 && info.Length + encoding.GetByteCount(text) > maxBytes)
                    {
                        var rotated = path + ".1";
                        if (File.Exists(rotated)) File.Delete(rotated);
                        File.Move(path, rotated);
                    }

                    File.AppendAllText(path, text, encoding);
                }
            }
            catch (Exception)
            {
                // Swallowed on purpose (see class summary).
            }
        }
    }
}
