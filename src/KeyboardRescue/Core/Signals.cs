namespace KeyboardRescue.Core
{
    /// <summary>Session-local kernel object names shared by the tray, `fix` and the installer.</summary>
    internal static class Signals
    {
        public const string FixEvent = @"Local\KeyboardRescue.Fix";
        public const string ExitEvent = @"Local\KeyboardRescue.Exit";
        public const string TrayMutex = @"Local\KeyboardRescue.Tray";
    }
}
