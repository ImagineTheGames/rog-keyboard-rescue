using System;

namespace KeyboardRescue.Core
{
    internal enum FixDecision
    {
        Run,
        IgnoreInFlight,
        Exhausted,
    }

    /// <summary>
    /// Decides which reset level a Fix press should use. A press within the window after a reset,
    /// with no N-KEY keystroke since that reset, means the last level did not help: go one stronger.
    /// </summary>
    internal sealed class EscalationPolicy
    {
        public const int MaxLevel = 3;
        public static readonly TimeSpan Window = TimeSpan.FromMinutes(3);

        public (FixDecision Decision, int Level) Decide(
            DateTime now, DateTime? lastResetAt, int lastLevel, DateTime? lastNkeyKeyAt, bool inFlight)
        {
            if (inFlight)
                return (FixDecision.IgnoreInFlight, 0);

            if (lastResetAt == null || now - lastResetAt.Value > Window || lastLevel < 1)
                return (FixDecision.Run, 1);

            bool keyboardWorkedSinceReset = lastNkeyKeyAt.HasValue && lastNkeyKeyAt.Value > lastResetAt.Value;
            if (keyboardWorkedSinceReset)
                return (FixDecision.Run, 1);

            if (lastLevel >= MaxLevel)
                return (FixDecision.Exhausted, MaxLevel);

            return (FixDecision.Run, lastLevel + 1);
        }
    }
}
