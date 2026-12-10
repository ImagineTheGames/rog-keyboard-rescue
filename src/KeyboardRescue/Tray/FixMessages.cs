using System.Collections.Generic;

namespace KeyboardRescue.Tray
{
    internal struct FixMessage
    {
        public TrayState State;
        public string Title;
        public string Text;

        public FixMessage(TrayState state, string title, string text)
        {
            State = state;
            Title = title;
            Text = text;
        }
    }

    /// <summary>What the tray tells the user after a reset, from the SYSTEM task's result record.</summary>
    internal static class FixMessages
    {
        private const string LastResort = "Put the laptop to sleep and wake it, or restart Windows.";

        public static FixMessage For(int level, int taskExit, IDictionary<string, object> r)
        {
            bool strongest = level >= Core.EscalationPolicy.MaxLevel;
            if (taskExit != 0)
                return Problem("Couldn't start the reset", "The Keyboard Rescue tasks are missing. Reinstall Keyboard Rescue.");
            if (r == null)
                return Problem("The reset didn't answer", strongest ? LastResort : "Press Fix again to try a stronger reset.");
            if (r.TryGetValue("blockedBy", out var b) && b is string app && app.Length > 0)
                return Problem(app + " blocked the reset", "Close " + app + " (it keeps the keyboard open), then press Fix again.");
            if (!Flag(r, "found"))
                return Problem("Keyboard not found", "No ASUS N-KEY keyboard was found on this PC.");
            if (Flag(r, "needsReboot"))
                return Problem("Restart needed", "Windows needs a restart to finish resetting the keyboard.");
            if (!Flag(r, "success"))
                return Problem("Reset level " + level + " had a problem",
                    strongest ? "That was the strongest reset. " + LastResort : "Press Fix again for a stronger reset.");
            return new FixMessage(TrayState.Ok, "Keyboard reset (level " + level + ")",
                strongest
                    ? "Type something to check. Still dead? " + LastResort
                    : "Type something to check. Still dead? Press Fix again for a stronger reset.");
        }

        private static FixMessage Problem(string title, string text) => new FixMessage(TrayState.Problem, title, text);

        private static bool Flag(IDictionary<string, object> r, string key) => r.TryGetValue(key, out var v) && v is bool x && x;
    }
}
