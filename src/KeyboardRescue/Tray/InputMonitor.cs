using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using KeyboardRescue.Core;
using KeyboardRescue.Native;

namespace KeyboardRescue.Tray
{
    /// <summary>
    /// Watches input timing in the background (raw input, RIDEV_INPUTSINK). Records only WHEN
    /// the N-KEY keyboard, other keyboards and pointing devices were last used. Key contents are never read.
    /// </summary>
    internal sealed class InputMonitor : NativeWindow, IDisposable
    {
        private const ushort VendorPage = 0xFF31; // ASUS N-KEY vendor collections (hotkeys, lighting)
        private readonly IReadOnlyList<string> _ids;
        private readonly Dictionary<IntPtr, bool> _isNKey = new Dictionary<IntPtr, bool>();

        public InputMonitor(IReadOnlyList<string> ids)
        {
            _ids = ids;
            CreateHandle(new CreateParams { Parent = new IntPtr(-3) }); // HWND_MESSAGE: invisible message-only window
            KeyboardRegistered = RawInput.Register(Handle, 0x01, 0x06, RawInput.RIDEV_INPUTSINK | RawInput.RIDEV_DEVNOTIFY);
            RawInput.Register(Handle, 0x01, 0x02, RawInput.RIDEV_INPUTSINK);
            VendorRegistered = RawInput.Register(Handle, VendorPage, 0, RawInput.RIDEV_INPUTSINK | RawInput.RIDEV_PAGEONLY);
        }

        public bool KeyboardRegistered { get; }
        public bool VendorRegistered { get; }
        public DateTime? LastNkeyKey { get; private set; }
        public DateTime? LastOtherKey { get; private set; }
        public DateTime? LastPointer { get; private set; }
        public int VendorReportsSinceNkeyKey { get; private set; }

        /// <summary>Raised on the UI thread for every N-KEY keyboard event.</summary>
        public event Action NkeyKeyArrived;

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == RawInput.WM_INPUT) OnInput(m.LParam);
            else if (m.Msg == RawInput.WM_INPUT_DEVICE_CHANGE) _isNKey.Remove(m.LParam); // handles change after a reset
            base.WndProc(ref m);
        }

        private void OnInput(IntPtr raw)
        {
            uint size = (uint)Marshal.SizeOf(typeof(RawInput.RAWINPUTHEADER));
            RawInput.RAWINPUTHEADER h;
            if (RawInput.GetRawInputData(raw, RawInput.RID_HEADER, out h, ref size, size) == uint.MaxValue) return;

            var now = DateTime.Now;
            switch (h.Type)
            {
                case RawInput.RIM_TYPEKEYBOARD:
                    if (IsNKey(h.Device))
                    {
                        LastNkeyKey = now;
                        VendorReportsSinceNkeyKey = 0;
                        NkeyKeyArrived?.Invoke();
                    }
                    else
                    {
                        LastOtherKey = now; // other keyboards, and injected keys (no device)
                    }
                    break;
                case RawInput.RIM_TYPEMOUSE:
                    LastPointer = now;
                    break;
                case RawInput.RIM_TYPEHID:
                    if (IsNKey(h.Device)) VendorReportsSinceNkeyKey++;
                    break;
            }
        }

        private bool IsNKey(IntPtr device)
        {
            if (device == IntPtr.Zero) return false;
            bool v;
            if (_isNKey.TryGetValue(device, out v)) return v;
            v = DeviceIds.IsNKey(RawInput.DeviceName(device), _ids);
            _isNKey[device] = v;
            return v;
        }

        public void Dispose() => DestroyHandle();
    }
}
