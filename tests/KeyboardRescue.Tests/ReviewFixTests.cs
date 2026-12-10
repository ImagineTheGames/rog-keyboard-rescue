using System;
using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using KeyboardRescue.Core;
using KeyboardRescue.Tray;
using Xunit;

namespace KeyboardRescue.Tests
{
    public class LogFolderTrustTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "kr-trust-" + Guid.NewGuid().ToString("N"));

        public void Dispose()
        {
            try { if (Directory.Exists(_dir + "-link")) Directory.Delete(_dir + "-link", false); } catch (IOException) { }
            if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
        }

        [Fact]
        public void TrustedOwners_AreSystemAndAdministrators_Only()
        {
            Assert.True(LogFolderTrust.IsTrustedOwner(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null)));
            Assert.True(LogFolderTrust.IsTrustedOwner(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null)));
            Assert.False(LogFolderTrust.IsTrustedOwner(WindowsIdentity.GetCurrent().User));
            Assert.False(LogFolderTrust.IsTrustedOwner(null));
        }

        [Fact]
        public void MissingFolder_NotTrusted()
        {
            Assert.False(LogFolderTrust.IsTrusted(_dir));
        }

        [Fact]
        public void FolderOwnedByNormalUser_NotTrusted()
        {
            Directory.CreateDirectory(_dir);
            // Elevated runners (CI) create folders owned by Administrators: make the owner a plain user explicitly.
            var sec = Directory.GetAccessControl(_dir, System.Security.AccessControl.AccessControlSections.Owner);
            sec.SetOwner(WindowsIdentity.GetCurrent().User);
            Directory.SetAccessControl(_dir, sec);
            Assert.False(LogFolderTrust.IsTrusted(_dir));
        }

        [Fact]
        public void FolderOwnedByAdministrators_Trusted_WhenElevated()
        {
            if (!new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator)) return; // needs elevation
            Directory.CreateDirectory(_dir);
            var sec = Directory.GetAccessControl(_dir, System.Security.AccessControl.AccessControlSections.Owner);
            sec.SetOwner(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null));
            Directory.SetAccessControl(_dir, sec);
            Assert.True(LogFolderTrust.IsTrusted(_dir));
        }

        [Fact]
        public void Junction_NotTrusted()
        {
            Directory.CreateDirectory(_dir);
            var link = _dir + "-link";
            var p = Process.Start(new ProcessStartInfo("cmd.exe", "/c mklink /J \"" + link + "\" \"" + _dir + "\"")
                { UseShellExecute = false, CreateNoWindow = true });
            p.WaitForExit();
            Assert.True(Directory.Exists(link));
            Assert.True(LogFolderTrust.IsReparsePoint(link));
            Assert.False(LogFolderTrust.IsTrusted(link));
        }
    }

    public class ProbeSettingTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "kr-probe-" + Guid.NewGuid().ToString("N"));
        public void Dispose() { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }

        [Fact]
        public void EnabledByDefault_DisabledByNoprobeFile()
        {
            Assert.True(ProbeSetting.Enabled(_dir));
            Directory.CreateDirectory(_dir);
            File.WriteAllText(Path.Combine(_dir, "noprobe"), "");
            Assert.False(ProbeSetting.Enabled(_dir));
        }
    }

    public class LogTextTests
    {
        [Fact]
        public void Scrub_ReplacesUserProfilePath()
        {
            var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var scrubbed = LogText.Scrub("Could not find file '" + profile + @"\AppData\x.txt'.");
            Assert.DoesNotContain(profile, scrubbed, StringComparison.OrdinalIgnoreCase);
            Assert.Contains(@"%USERPROFILE%\AppData\x.txt", scrubbed);
            Assert.Null(LogText.Scrub(null));
        }
    }

    public class FixMessagesTests
    {
        private static System.Collections.Generic.Dictionary<string, object> Result(bool found, bool success, bool reboot = false, string blockedBy = null) =>
            new System.Collections.Generic.Dictionary<string, object>
            { { "found", found }, { "success", success }, { "needsReboot", reboot }, { "blockedBy", blockedBy } };

        [Fact]
        public void Level3Failure_SuggestsSleepOrRestart_NotStrongerReset()
        {
            var m = FixMessages.For(3, 0, Result(true, false));
            Assert.Equal(TrayState.Problem, m.State);
            Assert.Contains("sleep", m.Text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("stronger", m.Text, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void Level3Success_DoesNotPromiseStrongerReset()
        {
            var m = FixMessages.For(3, 0, Result(true, true));
            Assert.Equal(TrayState.Ok, m.State);
            Assert.DoesNotContain("stronger", m.Text, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void Level1Failure_OffersStrongerReset()
        {
            Assert.Contains("stronger", FixMessages.For(1, 0, Result(true, false)).Text, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void Blocked_NamesTheApp()
        {
            var m = FixMessages.For(2, 0, Result(true, false, blockedBy: "GHelper.exe"));
            Assert.Contains("GHelper.exe", m.Title);
        }

        [Fact]
        public void NoAnswer_And_TaskMissing_AndNotFound()
        {
            Assert.Contains("didn't answer", FixMessages.For(1, 0, null).Title);
            Assert.Contains("Reinstall", FixMessages.For(1, 1, null).Text);
            Assert.Contains("not found", FixMessages.For(1, 0, Result(false, false)).Title);
        }
    }
}
