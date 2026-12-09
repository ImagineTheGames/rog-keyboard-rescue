using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Web.Script.Serialization;

namespace KeyboardRescue.Core
{
    internal sealed class CollectionProbe
    {
        public string Up { get; set; }
        public string U { get; set; }
        /// <summary>"rw", "zero" (only attribute access; Windows holds keyboard/mouse collections exclusively) or "fail".</summary>
        public string Open { get; set; }
        public bool Attrs { get; set; }
        /// <summary>"ok", "fail" or "n/a" (only the LampArray attributes report is ever read).</summary>
        public string Feature { get; set; }
        public int Err { get; set; }
    }

    /// <summary>What `KeyboardRescue.exe probe` prints: one JSON object on stdout.</summary>
    internal sealed class HidProbeResult
    {
        public List<CollectionProbe> Collections { get; } = new List<CollectionProbe>();
        /// <summary>"ok", "fail", "absent" (no LampArray collection) or "timeout" (set by the tray when it kills the probe).</summary>
        public string LampArray { get; set; }

        public IDictionary<string, object> ToRecord() => new Dictionary<string, object>
        {
            {
                "collections", Collections.Select(c => (object)new Dictionary<string, object>
                {
                    { "up", c.Up }, { "u", c.U }, { "open", c.Open }, { "attrs", c.Attrs }, { "feature", c.Feature }, { "err", c.Err },
                }).ToArray()
            },
            { "lampArray", LampArray },
        };

        public string ToJson() => new JavaScriptSerializer().Serialize(ToRecord());

        public static HidProbeResult Parse(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            try
            {
                var root = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(json.Trim());
                if (root == null) return null;
                var r = new HidProbeResult { LampArray = root.TryGetValue("lampArray", out var la) ? la as string : null };
                if (root.TryGetValue("collections", out var cs) && cs is IEnumerable list)
                {
                    foreach (var item in list.OfType<Dictionary<string, object>>())
                    {
                        r.Collections.Add(new CollectionProbe
                        {
                            Up = Get<string>(item, "up"),
                            U = Get<string>(item, "u"),
                            Open = Get<string>(item, "open"),
                            Attrs = Get<bool>(item, "attrs"),
                            Feature = Get<string>(item, "feature"),
                            Err = Get<int>(item, "err"),
                        });
                    }
                }
                return r;
            }
            catch (ArgumentException) { return null; }
            catch (InvalidOperationException) { return null; }
        }

        private static T Get<T>(Dictionary<string, object> d, string key) =>
            d.TryGetValue(key, out var v) && v is T t ? t : default(T);
    }
}
