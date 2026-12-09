using System.Linq;
using System.Xml.Linq;
using KeyboardRescue.Setup;
using Xunit;

namespace KeyboardRescue.Tests
{
    public class TaskXmlTests
    {
        private static readonly XNamespace Ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";
        private const string Exe = @"C:\Program Files\KeyboardRescue\KeyboardRescue.exe";

        private static XDocument Build(bool boot) => XDocument.Parse(TaskXml.Build(Exe, "reset 2", boot));

        [Fact]
        public void RunsAsSystem_WithLimits()
        {
            var x = Build(false);
            Assert.Equal("S-1-5-18", x.Descendants(Ns + "UserId").Single().Value);
            Assert.Equal("PT2M", x.Descendants(Ns + "ExecutionTimeLimit").Single().Value);
            Assert.Equal("IgnoreNew", x.Descendants(Ns + "MultipleInstancesPolicy").Single().Value);
            Assert.Equal("false", x.Descendants(Ns + "DisallowStartIfOnBatteries").Single().Value);
            Assert.Equal("false", x.Descendants(Ns + "StopIfGoingOnBatteries").Single().Value);
            Assert.Equal("true", x.Descendants(Ns + "AllowStartOnDemand").Single().Value);
        }

        [Fact]
        public void Action_QuotesExePath_AndPassesArgs()
        {
            var x = Build(false);
            Assert.Equal("\"" + Exe + "\"", x.Descendants(Ns + "Command").Single().Value);
            Assert.Equal("reset 2", x.Descendants(Ns + "Arguments").Single().Value);
        }

        [Fact]
        public void BootTrigger_OnlyWhenAsked()
        {
            Assert.Empty(Build(false).Descendants(Ns + "BootTrigger"));
            Assert.Single(Build(true).Descendants(Ns + "BootTrigger"));
        }
    }
}
