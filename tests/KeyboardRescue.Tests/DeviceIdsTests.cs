using System;
using System.IO;
using KeyboardRescue.Core;
using Xunit;

namespace KeyboardRescue.Tests
{
    public class DeviceIdsTests
    {
        private const string NKeyRawPath =
            @"\\?\HID#VID_0B05&PID_19B6&MI_00&Col02#7&8bfce01&0&0001#{884b96c3-56ef-11d1-bc8c-00a0c91405dd}";

        [Fact]
        public void ParsesRawInputPath()
        {
            ushort vid, pid;
            Assert.True(DeviceIds.TryParseVidPid(NKeyRawPath, out vid, out pid));
            Assert.Equal(0x0B05, vid);
            Assert.Equal(0x19B6, pid);
        }

        [Fact]
        public void ParseFails_WhenNoVidPid()
        {
            ushort vid, pid;
            Assert.False(DeviceIds.TryParseVidPid(@"\\?\ACPI#PNP0303#4&5b10873&0#{...}", out vid, out pid));
        }

        [Fact]
        public void IsNKey_TrueForNKeyPath_FalseForLogitech()
        {
            Assert.True(DeviceIds.IsNKey(NKeyRawPath, DeviceIds.Default));
            Assert.False(DeviceIds.IsNKey(
                @"\\?\HID#VID_046D&PID_C53F&MI_00#7&1435e59e&0&0000#{884b96c3-56ef-11d1-bc8c-00a0c91405dd}",
                DeviceIds.Default));
        }

        [Fact]
        public void Default_IsNKeyComposite()
        {
            Assert.Equal(new[] { @"USB\VID_0B05&PID_19B6" }, DeviceIds.Default);
        }

        [Fact]
        public void Sanitize_StripsInstanceSuffix()
        {
            Assert.Equal(@"USB\VID_0B05&PID_19B6", DeviceIds.Sanitize(@"USB\VID_0B05&PID_19B6\5&274D72C6&0&3"));
            Assert.Equal(@"HID\VID_0B05&PID_19B6&MI_00&COL02",
                DeviceIds.Sanitize(@"HID\VID_0B05&PID_19B6&MI_00&COL02\7&8BFCE01&0&0001"));
            Assert.Null(DeviceIds.Sanitize(null));
        }

        [Fact]
        public void PortFromLocation_ParsesPortNumber()
        {
            Assert.Equal(3, DeviceIds.PortFromLocation("Port_#0003.Hub_#0001"));
            Assert.Null(DeviceIds.PortFromLocation("0000.0014.0000.003.000.000.000.000.000"));
            Assert.Null(DeviceIds.PortFromLocation(null));
        }

        [Fact]
        public void Load_AddsValidOverrideLines_IgnoresJunk_Dedupes()
        {
            var dir = Path.Combine(Path.GetTempPath(), "kr-ids-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                File.WriteAllLines(Path.Combine(dir, "devices.txt"), new[]
                {
                    "# comment",
                    "",
                    @"usb\vid_0b05&pid_1a30",
                    @"USB\VID_0B05&PID_19B6",
                    @"USB\VID_0B05&PID_1A30",
                    @"C:\evil.exe",
                    @"USB\VID_0B05&PID_19B6&MI_00",
                });
                var ids = DeviceIds.Load(dir);
                Assert.Equal(new[] { @"USB\VID_0B05&PID_19B6", @"USB\VID_0B05&PID_1A30" }, ids);
            }
            finally { Directory.Delete(dir, true); }
        }

        [Fact]
        public void Load_NoFile_ReturnsDefault()
        {
            var dir = Path.Combine(Path.GetTempPath(), "kr-ids-missing-" + Guid.NewGuid().ToString("N"));
            Assert.Equal(DeviceIds.Default, DeviceIds.Load(dir));
        }
    }
}
