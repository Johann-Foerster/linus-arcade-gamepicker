using System;
using System.Runtime.InteropServices;
using Nefarius.ViGEm.Client;
using Nefarius.ViGEm.Client.Targets;
using Nefarius.ViGEm.Client.Targets.Xbox360;

namespace Arcade {
    public enum PadTarget {
        A, B, X, Y, LB, RB, Back, Start, LS, RS, Up, Right, Down, Left,
        LT, RT, LeftUp, LeftRight, LeftDown, LeftLeft, RightUp, RightRight, RightDown, RightLeft
    }

    public class PadBinding {
        public PadTarget Target;
        public int Device, Input;
        [System.ComponentModel.DefaultValue(0)]
        public int Slot;
        internal bool Valid {
            get { return Enum.IsDefined(typeof(PadTarget), Target) && Device >= 0 &&
                Device < Native.JoystickSlots && Input >= 0 && Input < 40; }
        }
        internal string Description {
            get {
                string[] directions = { "up", "right", "down", "left" };
                string source = Input < 32 ? "Button " + (Input + 1) :
                    (Input < 36 ? "D-pad " : "Stick ") + directions[Input % 4];
                return "Controller " + (Device + 1) + " / " + source;
            }
        }
    }

    static partial class Native {
        internal static bool ReadPad(int id, out ulong inputs) {
            var state = new Joystick { size = 52, flags = 0xC3 }; // X, Y, buttons and POV
            JoyCaps caps;
            inputs = 0;
            if (joyGetPosEx((uint)id, ref state) != 0 ||
                joyGetDevCaps((UIntPtr)(uint)id, out caps, (uint)Marshal.SizeOf(typeof(JoyCaps))) != 0) return false;
            inputs = state.buttons;
            if ((caps.caps & 16) != 0 && state.pov < 36000) {
                int octant = (int)((state.pov + 2250) / 4500) % 8;
                inputs |= 1UL << (32 + octant / 2);
                inputs |= 1UL << (32 + ((octant + 1) / 2) % 4);
            }
            double x = Normalize(state.x, caps.xmin, caps.xmax);
            double y = Normalize(state.y, caps.ymin, caps.ymax);
            if (y < -.5) inputs |= 1UL << 36;
            if (x >  .5) inputs |= 1UL << 37;
            if (y >  .5) inputs |= 1UL << 38;
            if (x < -.5) inputs |= 1UL << 39;
            return true;
        }
        static double Normalize(uint value, uint min, uint max) {
            return max <= min ? 0 : 2 * (value - (double)min) / (max - (double)min) - 1;
        }
    }

    struct PadReport {
        public ushort Buttons;
        public byte LT, RT;
        public short LX, LY, RX, RY;
        static readonly ushort[] masks = { 0x1000,0x2000,0x4000,0x8000,0x100,0x200,32,16,64,128,1,8,2,4 };
        static short Axis(bool positive, bool negative) {
            if (positive == negative) return 0;
            return positive ? short.MaxValue : short.MinValue;
        }
        internal static PadReport Compose(PadBinding[] bindings, ulong[] states) {
            uint active = 0;
            foreach (var binding in bindings) {
                if ((states[binding.Device] & (1UL << binding.Input)) != 0)
                    active |= 1u << (int)binding.Target;
            }
            var report = new PadReport();
            for (int i = 0; i < masks.Length; i++)
                if ((active & (1u << i)) != 0) report.Buttons |= masks[i];
            report.LT = Held(active, PadTarget.LT) ? (byte)255 : (byte)0;
            report.RT = Held(active, PadTarget.RT) ? (byte)255 : (byte)0;
            report.LX = Axis(Held(active, PadTarget.LeftRight), Held(active, PadTarget.LeftLeft));
            report.LY = Axis(Held(active, PadTarget.LeftUp), Held(active, PadTarget.LeftDown));
            report.RX = Axis(Held(active, PadTarget.RightRight), Held(active, PadTarget.RightLeft));
            report.RY = Axis(Held(active, PadTarget.RightUp), Held(active, PadTarget.RightDown));
            return report;
        }
        static bool Held(uint active, PadTarget target) { return (active & (1u << (int)target)) != 0; }
    }

    sealed class XboxSession : IDisposable {
        ViGEmClient client;
        IXbox360Controller pad;
        bool connected;
        readonly PadBinding[] bindings;
        readonly ulong[] states = new ulong[Native.JoystickSlots];
        readonly bool[] sources = new bool[Native.JoystickSlots];

        internal XboxSession(PadBinding[] bindings) {
            this.bindings = bindings;
            if (bindings == null || bindings.Length == 0) throw new InvalidOperationException("Assign Xbox controls in Arcade Setup.");
            foreach (var b in bindings) {
                if (b == null || !b.Valid) throw new InvalidOperationException("Invalid Xbox assignment in Arcade Setup.");
                if (!Native.ReadPad(b.Device, out states[b.Device]))
                    throw new InvalidOperationException("Connect controller " + (b.Device + 1) + " before launching.");
                sources[b.Device] = true;
            }
            try {
                client = new ViGEmClient();
                pad = client.CreateXbox360Controller();
                pad.AutoSubmitReport = false;
                pad.Connect();
                connected = true;
                Update();
            } catch (Exception ex) {
                Dispose();
                throw new InvalidOperationException("Could not connect the virtual Xbox controller. Check ViGEmBus and free Xbox controller slots. " + ex.Message, ex);
            }
        }
        internal void Update() {
            for (int i = 0; i < sources.Length; i++)
                if (sources[i]) sources[i] = Native.ReadPad(i, out states[i]);
            var report = PadReport.Compose(bindings, states);
            pad.SetButtonsFull(report.Buttons);
            pad.SetSliderValue(Xbox360Slider.LeftTrigger, report.LT);
            pad.SetSliderValue(Xbox360Slider.RightTrigger, report.RT);
            pad.SetAxisValue(Xbox360Axis.LeftThumbX, report.LX);
            pad.SetAxisValue(Xbox360Axis.LeftThumbY, report.LY);
            pad.SetAxisValue(Xbox360Axis.RightThumbX, report.RX);
            pad.SetAxisValue(Xbox360Axis.RightThumbY, report.RY);
            pad.SubmitReport();
        }
        public void Dispose() {
            try { if (connected) pad.Disconnect(); }
            finally { connected = false; pad = null; if (client != null) client.Dispose(); client = null; }
        }
    }
}
