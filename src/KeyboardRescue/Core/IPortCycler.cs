namespace KeyboardRescue.Core
{
    /// <summary>Power-cycles the USB hub port a device is plugged into (like unplugging and replugging it).</summary>
    internal interface IPortCycler
    {
        bool Cycle(string instanceId, out string detail);

        /// <summary>
        /// Asks every USB hub which port has a device with one of these VID/PIDs and cycles it.
        /// Works even when Windows' record of the device is broken (half-removed).
        /// </summary>
        bool CycleByIds(System.Collections.Generic.IReadOnlyList<string> ids, out string detail);
    }
}
