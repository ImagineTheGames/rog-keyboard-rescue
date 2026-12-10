using System;
using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;

namespace KeyboardRescue.Core
{
    /// <summary>
    /// The SYSTEM side only writes into a log folder that a normal user cannot have planted or redirected:
    /// it must exist, must not be a junction/symlink, and must be owned by SYSTEM or Administrators.
    /// </summary>
    internal static class LogFolderTrust
    {
        public static bool IsTrustedOwner(SecurityIdentifier owner) =>
            owner != null && (owner.IsWellKnown(WellKnownSidType.LocalSystemSid)
                              || owner.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid));

        public static bool IsReparsePoint(string dir)
        {
            try { return (File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0; }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        public static bool IsTrusted(string dir)
        {
            try
            {
                if (!Directory.Exists(dir) || IsReparsePoint(dir)) return false;
                var owner = Directory.GetAccessControl(dir, AccessControlSections.Owner).GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier;
                return IsTrustedOwner(owner);
            }
            catch (Exception) { return false; }
        }
    }
}
