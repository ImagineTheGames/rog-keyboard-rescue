using System;
using KeyboardRescue.Tray;
using Xunit;

namespace KeyboardRescue.Tests
{
    public class TrayPinTests
    {
        private const string Exe = @"C:\Program Files\KeyboardRescue\KeyboardRescue.exe";
        private static readonly Guid ProgramFiles = new Guid("6D809377-6AF0-444B-8957-A3773F02200E");

        private static string Resolve(Guid g) => g == ProgramFiles ? @"C:\Program Files" : null;

        [Fact]
        public void Matches_KnownFolderForm()
        {
            Assert.True(TrayPin.Matches(@"{6D809377-6AF0-444B-8957-A3773F02200E}\KeyboardRescue\KeyboardRescue.exe", Exe, Resolve));
        }

        [Fact]
        public void Matches_LiteralPath_CaseInsensitive()
        {
            Assert.True(TrayPin.Matches(@"c:\program files\keyboardrescue\KEYBOARDRESCUE.EXE", Exe, Resolve));
        }

        [Fact]
        public void DoesNotMatch_OtherExe_OrUnknownFolder()
        {
            Assert.False(TrayPin.Matches(@"{6D809377-6AF0-444B-8957-A3773F02200E}\Other\Other.exe", Exe, Resolve));
            Assert.False(TrayPin.Matches(@"{11111111-1111-1111-1111-111111111111}\KeyboardRescue\KeyboardRescue.exe", Exe, Resolve));
            Assert.False(TrayPin.Matches(null, Exe, Resolve));
        }

        [Fact]
        public void PromotesOnlyWhenUserNeverChoseVisibility()
        {
            Assert.True(TrayPin.ShouldPromote(null));
            Assert.False(TrayPin.ShouldPromote(0));
            Assert.False(TrayPin.ShouldPromote(1));
        }
    }
}
