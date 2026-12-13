using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace Arcade {
    // The wired Switch Pro needs a host handshake and uses Nintendo's 0x30 input layout.
    internal sealed class SwitchProUsb {
        static readonly Guid HidInterface = new Guid("4d1e55b2-f16f-11cf-88cb-001111000030");
        const string ProPath = @"\\?\HID#VID_057E&PID_2009#";
        volatile int direction;
        internal int Direction { get { return direction; } }

        [DllImport("cfgmgr32.dll", CharSet=CharSet.Unicode)]
        static extern int CM_Get_Device_Interface_List_SizeW(out uint size, [In] ref Guid type, string device, uint flags);
        [DllImport("cfgmgr32.dll", CharSet=CharSet.Unicode)]
        static extern int CM_Get_Device_Interface_ListW([In] ref Guid type, string device, [Out] char[] paths, uint size, uint flags);
        [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
        static extern SafeFileHandle CreateFileW(string path, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);

        internal static string FindController() {
            Guid type = HidInterface;
            uint size;
            if (CM_Get_Device_Interface_List_SizeW(out size, ref type, null, 0) != 0) return null;
            var buffer = new char[size];
            if (CM_Get_Device_Interface_ListW(ref type, null, buffer, size, 0) != 0) return null;
            foreach (string path in new string(buffer).Split('\0'))
                if (path.StartsWith(ProPath, StringComparison.OrdinalIgnoreCase)) return path;
            return null;
        }

        internal async Task Run(CancellationToken stop) {
            while (!stop.IsCancellationRequested) {
                try {
                    string path = FindController();
                    if (path != null) await ReadController(path, stop).ConfigureAwait(false);
                } catch (IOException) {
                    // Unplugged or temporarily busy. Rediscover after the delay.
                } catch (OperationCanceledException) {
                    if (stop.IsCancellationRequested) throw;
                    // A missing reply or stalled input stream needs a fresh handshake.
                } finally { direction = 0; }
                await Task.Delay(1500, stop).ConfigureAwait(false);
            }
        }

        async Task ReadController(string path, CancellationToken stop) {
            using (var handle = CreateFileW(path, 0xc0000000, 3, IntPtr.Zero, 3, 0x40000000, IntPtr.Zero)) {
                if (handle.IsInvalid) throw new IOException("Opening Switch Pro USB", new Win32Exception());
                using (var stream = new FileStream(handle, FileAccess.ReadWrite, 1, true))
                using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop)) {
                    await ReadReports(stream, timeout).ConfigureAwait(false);
                }
            }
        }

        async Task ReadReports(FileStream stream, CancellationTokenSource timeout) {
            var output = new byte[64];
            var input = new byte[64];
            output[0] = 0x80;
            foreach (byte command in new byte[] { 2, 3, 2, 4 }) {
                output[1] = command;
                timeout.CancelAfter(1500);
                await stream.WriteAsync(output, 0, output.Length, timeout.Token).ConfigureAwait(false);
                if (command != 4) {
                    do { await ReadReport(stream, input, timeout.Token).ConfigureAwait(false); }
                    while (input[0] != 0x81 || input[1] != command);
                }
            }
            // Subcommand 03 selects full input reports. Bytes 2..9 encode neutral rumble.
            byte[] mode = { 1, 0, 0, 1, 0x40, 0x40, 0, 1, 0x40, 0x40, 3, 0x30 };
            mode.CopyTo(output, 0);
            await stream.WriteAsync(output, 0, output.Length, timeout.Token).ConfigureAwait(false);
            timeout.CancelAfter(2000);
            bool playerLightSent = false;
            bool sawNeutral = false;
            while (true) {
                int count = await ReadReport(stream, input, timeout.Token).ConfigureAwait(false);
                if (input[0] != 0x30 || count < 9) continue;
                int current = DecodeDirection(input);
                if (current == 0) sawNeutral = true;
                direction = sawNeutral ? current : 0;
                timeout.CancelAfter(2000);
                if (!playerLightSent) {
                    // Set player LED 1 steady once full reports are flowing.
                    output[1] = 1;
                    output[10] = 0x30;
                    output[11] = 0x01;
                    await stream.WriteAsync(output, 0, output.Length, timeout.Token).ConfigureAwait(false);
                    playerLightSent = true;
                }
            }
        }

        static async Task<int> ReadReport(FileStream stream, byte[] input, CancellationToken token) {
            int count = await stream.ReadAsync(input, 0, input.Length, token).ConfigureAwait(false);
            if (count < 2) throw new EndOfStreamException();
            return count;
        }

        internal static int DecodeDirection(byte[] report) {
            int buttons = report[5];
            if ((buttons & 2) != 0) return 1;
            if ((buttons & 4) != 0) return 2;
            if ((buttons & 1) != 0) return 3;
            if ((buttons & 8) != 0) return 4;
            int x = (report[6] | (report[7] & 15) << 8) - 2048;
            int y = ((report[7] >> 4) | report[8] << 4) - 2048;
            if (Math.Max(Math.Abs(x), Math.Abs(y)) < 700) return 0;
            return Math.Abs(x) > Math.Abs(y) ? (x > 0 ? 2 : 4) : (y > 0 ? 1 : 3);
        }
    }
}
