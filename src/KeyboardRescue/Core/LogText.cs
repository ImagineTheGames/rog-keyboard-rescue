using System;
using System.Text.RegularExpressions;

namespace KeyboardRescue.Core
{
    internal static class LogText
    {
        /// <summary>Removes the user's profile path (it contains the account name) from text bound for a log.</summary>
        public static string Scrub(string text)
        {
            if (text == null) return null;
            var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return string.IsNullOrEmpty(profile)
                ? text
                : Regex.Replace(text, Regex.Escape(profile), "%USERPROFILE%", RegexOptions.IgnoreCase);
        }
    }
}
