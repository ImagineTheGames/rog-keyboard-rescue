using System;
using System.Collections.Generic;
using KeyboardRescue.Native;

namespace KeyboardRescue.Core
{
    internal sealed class WindowsPnp : IPnp
    {
        public string FindParent(IReadOnlyList<string> hardwareIds)
        {
            string phantom = null;
            foreach (var instanceId in CfgMgr.DeviceIdList("USB"))
            {
                if (!MatchesParent(instanceId, hardwareIds)) continue;
                uint devInst;
                if (CfgMgr.CM_Locate_DevNodeW(out devInst, instanceId, CfgMgr.CM_LOCATE_DEVNODE_NORMAL) == CfgMgr.CR_SUCCESS)
                    return instanceId; // present beats phantom
                if (phantom == null) phantom = instanceId;
            }
            return phantom;
        }

        public DeviceState GetState(string instanceId)
        {
            var s = DeviceState.Missing(instanceId);
            uint devInst;
            if (CfgMgr.CM_Locate_DevNodeW(out devInst, instanceId, CfgMgr.CM_LOCATE_DEVNODE_PHANTOM) != CfgMgr.CR_SUCCESS)
                return s;

            s.LastArrival = CfgMgr.FileTimeProperty(devInst, CfgMgr.DEVPKEY_Device_LastArrivalDate);
            s.Port = DeviceIds.PortFromLocation(CfgMgr.StringProperty(devInst, CfgMgr.DEVPKEY_Device_LocationInfo));

            uint status, problem;
            if (CfgMgr.CM_Get_DevNode_Status(out status, out problem, devInst, 0) != CfgMgr.CR_SUCCESS)
                return s; // phantom: known to Windows but not connected right now

            s.Present = true;
            s.ProblemCode = (status & CfgMgr.DN_HAS_PROBLEM) != 0 ? (int)problem : 0;
            s.Disabled = s.ProblemCode == CfgMgr.CM_PROB_DISABLED;
            s.StatusOk = (status & CfgMgr.DN_STARTED) != 0 && (status & CfgMgr.DN_HAS_PROBLEM) == 0;
            return s;
        }

        /// <summary>Child devnodes (interfaces and HID collections) for diagnostics, depth-first.</summary>
        public IEnumerable<(int Depth, string InstanceId, string Name, DeviceState State)> Tree(string instanceId)
        {
            uint root;
            if (CfgMgr.CM_Locate_DevNodeW(out root, instanceId, CfgMgr.CM_LOCATE_DEVNODE_NORMAL) != CfgMgr.CR_SUCCESS)
                yield break;
            foreach (var x in Walk(root, 0)) yield return x;
        }

        private IEnumerable<(int, string, string, DeviceState)> Walk(uint devInst, int depth)
        {
            var id = CfgMgr.DeviceId(devInst);
            var name = CfgMgr.StringProperty(devInst, CfgMgr.DEVPKEY_Device_FriendlyName)
                       ?? CfgMgr.StringProperty(devInst, CfgMgr.DEVPKEY_Device_DeviceDesc);
            yield return (depth, id, name, GetState(id));

            uint child;
            if (CfgMgr.CM_Get_Child(out child, devInst, 0) != CfgMgr.CR_SUCCESS) yield break;
            while (true)
            {
                foreach (var x in Walk(child, depth + 1)) yield return x;
                uint next;
                if (CfgMgr.CM_Get_Sibling(out next, child, 0) != CfgMgr.CR_SUCCESS) break;
                child = next;
            }
        }

        private static bool MatchesParent(string instanceId, IReadOnlyList<string> hardwareIds)
        {
            foreach (var id in hardwareIds)
                if (instanceId.StartsWith(id + "\\", StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
    }
}
