using System;
using System.Collections.Generic;
using System.IO;
using System.Web.Script.Serialization;
using KeyboardRescue.Core;
using Xunit;

namespace KeyboardRescue.Tests
{
    public class JsonLogTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "kr-log-" + Guid.NewGuid().ToString("N"));

        public void Dispose()
        {
            if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
        }

        [Fact]
        public void AppendsOneLinePerRecord()
        {
            var path = Path.Combine(_dir, "sub", "x.jsonl");
            JsonLog.Append(path, new Dictionary<string, object> { { "mode", "reset" }, { "level", 1 } });
            JsonLog.Append(path, new Dictionary<string, object> { { "mode", "ensure" } });

            var lines = File.ReadAllLines(path);
            Assert.Equal(2, lines.Length);
            var ser = new JavaScriptSerializer();
            var first = ser.Deserialize<Dictionary<string, object>>(lines[0]);
            Assert.Equal("reset", first["mode"]);
            Assert.Equal(1, first["level"]);
            Assert.True(DateTimeOffset.TryParse((string)first["t"], out _));
            Assert.True(ser.Deserialize<Dictionary<string, object>>(lines[1]).ContainsKey("t"));
        }

        [Fact]
        public void RotatesAtCap()
        {
            var path = Path.Combine(_dir, "x.jsonl");
            for (int i = 0; i < 10; i++)
                JsonLog.Append(path, new Dictionary<string, object> { { "i", i } }, maxBytes: 200);

            Assert.True(File.Exists(path + ".1"));
            Assert.True(new FileInfo(path).Length < 200);
        }

        [Fact]
        public void UnwritablePath_DoesNotThrow()
        {
            Directory.CreateDirectory(_dir);
            var aFile = Path.Combine(_dir, "iam-a-file");
            File.WriteAllText(aFile, "x");
            var impossible = Path.Combine(aFile, "sub", "x.jsonl"); // parent "directory" is a file

            JsonLog.Append(impossible, new Dictionary<string, object> { { "k", "v" } });
        }
    }
}
