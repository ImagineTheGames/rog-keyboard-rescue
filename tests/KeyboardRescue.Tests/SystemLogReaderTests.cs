using System;
using KeyboardRescue.Core;
using Xunit;

namespace KeyboardRescue.Tests
{
    public class SystemLogReaderTests
    {
        private static readonly DateTimeOffset Since = DateTimeOffset.Parse("2026-12-09T18:30:00-05:00");

        [Fact]
        public void FindsResetRecordWrittenAfterRequest()
        {
            var lines = new[]
            {
                "{\"t\":\"2026-12-09T18:29:59-05:00\",\"mode\":\"reset\",\"level\":1,\"success\":false}",
                "{\"t\":\"2026-12-09T18:30:02-05:00\",\"mode\":\"ensure\",\"level\":0,\"success\":true}",
                "{\"t\":\"2026-12-09T18:30:03-05:00\",\"mode\":\"reset\",\"level\":2,\"success\":true}",
            };

            var r = SystemLogReader.FindResult(lines, Since, "reset");

            Assert.NotNull(r);
            Assert.Equal(2, r["level"]);
            Assert.Equal(true, r["success"]);
        }

        [Fact]
        public void IgnoresOlderAndMalformed_ReturnsNullWhenNoneMatch()
        {
            var lines = new[]
            {
                "garbage",
                "",
                "{\"t\":\"2026-12-09T18:00:00-05:00\",\"mode\":\"reset\",\"level\":1}",
                "{\"mode\":\"reset\",\"level\":1}",
            };

            Assert.Null(SystemLogReader.FindResult(lines, Since, "reset"));
        }

        [Fact]
        public void MatchesRequestedLevelOnly()
        {
            var lines = new[]
            {
                "{\"t\":\"2026-12-09T18:30:01-05:00\",\"mode\":\"reset\",\"level\":2}",
                "{\"t\":\"2026-12-09T18:30:05-05:00\",\"mode\":\"reset\",\"level\":1}",
            };

            Assert.Equal(2, SystemLogReader.FindResult(lines, Since, "reset", 2)["level"]);
            Assert.Null(SystemLogReader.FindResult(lines, Since, "reset", 3));
        }

        [Fact]
        public void PicksLatestMatching()
        {
            var lines = new[]
            {
                "{\"t\":\"2026-12-09T18:30:01-05:00\",\"mode\":\"reset\",\"level\":1}",
                "{\"t\":\"2026-12-09T18:30:05-05:00\",\"mode\":\"reset\",\"level\":3}",
            };

            Assert.Equal(3, SystemLogReader.FindResult(lines, Since, "reset")["level"]);
        }
    }
}
