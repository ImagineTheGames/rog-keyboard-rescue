namespace KeyboardRescue.Core
{
    /// <summary>Power-cycles the USB hub port a device is plugged into (like unplugging and replugging it).</summary>
    internal interface IPortCycler
    {
        bool Cycle(string instanceId, out string detail);
    }
}
