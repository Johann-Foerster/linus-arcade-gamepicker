using HIDMaestro;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using System;
using System.Runtime.InteropServices;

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
        internal HMGamepadState ToState(HMProfile profile) {
            HMButton buttons=HMButton.None;
            for (int i=0;i<10;i++)
                if ((Buttons & masks[i]) != 0) buttons |= (HMButton)(1u << i);
            int x=((Buttons & 8)!=0 ? 1 : 0)-((Buttons & 4)!=0 ? 1 : 0);
            int y=((Buttons & 2)!=0 ? 1 : 0)-((Buttons & 1)!=0 ? 1 : 0);
            HMHat hat = (x,y) switch {
                (0,-1)=>HMHat.North, (1,-1)=>HMHat.NorthEast, (1,0)=>HMHat.East,
                (1,1)=>HMHat.SouthEast, (0,1)=>HMHat.South, (-1,1)=>HMHat.SouthWest,
                (-1,0)=>HMHat.West, (-1,-1)=>HMHat.NorthWest, _=>HMHat.None
            };
            return new HMGamepadState { Buttons=buttons, Hat=hat,
                Axes=HMGamepadStateHelpers.StandardAxes(profile, Unit(LX), 1-Unit(LY), Unit(RX), 1-Unit(RY), LT/255f, RT/255f) };
        }
        static float Unit(short axis) { return axis==0 ? .5f : axis>0 ? 1f : 0f; }
        static bool Held(uint active, PadTarget target) { return (active & (1u << (int)target)) != 0; }
    }

    // Keep game launches at the cabinet user's privilege level. Only the device
    // worker requests elevation. Closing the pipe releases its controller.
    sealed class XboxSession : IDisposable {
        readonly NamedPipeServerStream pipe;
        Process worker;

        internal XboxSession(PadBinding[] bindings) {
            if (bindings == null || bindings.Length == 0 || bindings.Length > 48)
                throw new InvalidOperationException("Assign Xbox controls in Arcade Setup.");
            if (!DriverInstaller.Installed())
                throw new InvalidOperationException("Install HIDMaestro in Arcade Setup first.");
            byte[] mapping = new byte[bindings.Length * 3];
            for (int i=0; i<bindings.Length; i++) {
                var b = bindings[i];
                if (b == null || !b.Valid) throw new InvalidOperationException("Invalid Xbox assignment in Arcade Setup.");
                mapping[i*3] = (byte)b.Target;
                mapping[i*3+1] = (byte)b.Device;
                mapping[i*3+2] = (byte)b.Input;
            }
            string id = Guid.NewGuid().ToString("N");
            var access = new PipeSecurity();
            using (var user = WindowsIdentity.GetCurrent())
                access.AddAccessRule(new PipeAccessRule(user.User, PipeAccessRights.FullControl, AccessControlType.Allow));
            access.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid,null),
                PipeAccessRights.ReadWrite, AccessControlType.Allow));
            pipe = NamedPipeServerStreamAcl.Create("LinusArcade-"+id, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous | PipeOptions.FirstPipeInstance, 0, 0, access);
            try {
                worker = Process.Start(new ProcessStartInfo(Environment.ProcessPath) {
                    UseShellExecute=true, Verb="runas", ArgumentList={ "--controller", id, Convert.ToBase64String(mapping) }
                });
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
                pipe.WaitForConnectionAsync(timeout.Token).GetAwaiter().GetResult();
                using var reader = new StreamReader(pipe, leaveOpen:true);
                var response = reader.ReadLineAsync(timeout.Token).AsTask().GetAwaiter().GetResult();
                if (response != "READY") throw new InvalidOperationException(response ?? "HIDMaestro worker stopped during startup.");
            } catch { Dispose(); throw; }
        }

        internal void Update() {
            if (worker.HasExited) throw new InvalidOperationException("The HIDMaestro controller stopped. Relaunch the game.");
        }
        public void Dispose() {
            pipe.Dispose();
            worker?.Dispose();
        }

        internal static void RunWorker(string id, string encoded) {
            if (!Guid.TryParseExact(id,"N",out _) || encoded.Length > 192) return;
            using var channel = new NamedPipeClientStream(".", "LinusArcade-"+id, PipeDirection.InOut,
                PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
            channel.Connect(10000);
            using var reply = new StreamWriter(channel, leaveOpen:true) { AutoFlush=true };
            var mapping = Convert.FromBase64String(encoded);
            try {
                if (mapping.Length == 0 || mapping.Length % 3 != 0) throw new InvalidDataException("Invalid controller mapping.");
                var bindings = new PadBinding[mapping.Length/3];
                var sources = new bool[Native.JoystickSlots];
                var inputs = new ulong[Native.JoystickSlots];
                for (int i=0; i<bindings.Length; i++) {
                    var b = new PadBinding { Target=(PadTarget)mapping[i*3], Device=mapping[i*3+1], Input=mapping[i*3+2] };
                    if (!b.Valid) throw new InvalidDataException("Invalid controller mapping.");
                    if (!Native.ReadPad(b.Device,out inputs[b.Device]))
                        throw new InvalidOperationException("Connect controller " + (b.Device+1) + " before launching.");
                    sources[b.Device] = true;
                    bindings[i] = b;
                }
                using var ctx = new HMContext();
                if (!ctx.IsDriverInstalled) throw new InvalidOperationException("Install HIDMaestro in Arcade Setup first.");
                ctx.LoadDefaultProfiles();
                var profile = ctx.GetProfile("xbox-360-wired") ?? throw new InvalidOperationException("Xbox profile missing.");
                using var pad = ctx.CreateController(profile);
                var stop = channel.ReadAsync(new byte[1]).AsTask();
                PadReport? previous = null;
                while (!stop.IsCompleted) {
                    for (int i=0;i<sources.Length;i++)
                        if (sources[i]) sources[i]=Native.ReadPad(i,out inputs[i]);
                    var report = PadReport.Compose(bindings,inputs);
                    if (!report.Equals(previous)) pad.SubmitState(report.ToState(profile));
                    if (!previous.HasValue) reply.WriteLine("READY");
                    previous = report;
                    Thread.Sleep(12);
                }
            } catch (Exception ex) {
                try { reply.WriteLine(ex.Message.ReplaceLineEndings(" ")); } catch (IOException) { }
                throw;
            }
        }
    }
}