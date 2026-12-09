using System;
using System.Collections.Generic;
using System.Globalization;

namespace KeyboardRescue.Core
{
    internal sealed class DeviceState
    {
        public string InstanceId { get; set; }
        public bool Present { get; set; }
        public bool StatusOk { get; set; }
        public bool Disabled { get; set; }
        public int ProblemCode { get; set; }
        public DateTime? LastArrival { get; set; }
        public int? Port { get; set; }

        public static DeviceState Missing(string instanceId) => new DeviceState { InstanceId = instanceId };

        /// <summary>Log-safe form: the instance-specific suffix is stripped.</summary>
        public IDictionary<string, object> ToRecord() => new Dictionary<string, object>
        {
            { "id", DeviceIds.Sanitize(InstanceId) },
            { "present", Present },
            { "statusOk", StatusOk },
            { "disabled", Disabled },
            { "problem", ProblemCode },
            { "port", Port },
            { "lastArrival", LastArrival?.ToString("o", CultureInfo.InvariantCulture) },
        };
    }

    internal interface IPnp
    {
        /// <summary>Instance ID of the keyboard's USB composite parent (present preferred over phantom), or null.</summary>
        string FindParent(IReadOnlyList<string> hardwareIds);

        DeviceState GetState(string instanceId);
    }
}
