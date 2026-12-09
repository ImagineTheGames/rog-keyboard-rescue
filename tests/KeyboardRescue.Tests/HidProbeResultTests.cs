using KeyboardRescue.Core;
using Xunit;

namespace KeyboardRescue.Tests
{
    public class HidProbeResultTests
    {
        [Fact]
        public void RoundTrips()
        {
            var r = new HidProbeResult { LampArray = "ok" };
            r.Collections.Add(new CollectionProbe { Up = "FF31", U = "0079", Open = "rw", Attrs = true, Feature = "n/a", Err = 0 });
            r.Collections.Add(new CollectionProbe { Up = "0001", U = "0006", Open = "zero", Attrs = true, Feature = "n/a", Err = 5 });

            var back = HidProbeResult.Parse(r.ToJson());

            Assert.Equal("ok", back.LampArray);
            Assert.Equal(2, back.Collections.Count);
            Assert.Equal("FF31", back.Collections[0].Up);
            Assert.Equal("0006", back.Collections[1].U);
            Assert.Equal("zero", back.Collections[1].Open);
            Assert.Equal(5, back.Collections[1].Err);
            Assert.True(back.Collections[0].Attrs);
        }

        [Fact]
        public void Json_UsesPlanKeys()
        {
            var r = new HidProbeResult { LampArray = "absent" };
            r.Collections.Add(new CollectionProbe { Up = "FF31", U = "0079", Open = "rw", Attrs = true, Feature = "n/a" });
            var json = r.ToJson();

            Assert.Contains("\"collections\":[", json);
            Assert.Contains("\"lampArray\":\"absent\"", json);
            Assert.Contains("\"up\":\"FF31\"", json);
            Assert.Contains("\"feature\":\"n/a\"", json);
        }

        [Fact]
        public void Parse_Garbage_ReturnsNull()
        {
            Assert.Null(HidProbeResult.Parse("not json"));
            Assert.Null(HidProbeResult.Parse(""));
            Assert.Null(HidProbeResult.Parse(null));
        }
    }
}
