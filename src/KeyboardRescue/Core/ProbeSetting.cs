using System.IO;

namespace KeyboardRescue.Core
{
    /// <summary>The HID health probe runs at each Fix press unless a file named "noprobe" exists in the user log folder.</summary>
    internal static class ProbeSetting
    {
        public const string DisableFile = "noprobe";

        public static bool Enabled(string userLogDir) => !File.Exists(Path.Combine(userLogDir, DisableFile));
    }
}
