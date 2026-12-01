using System;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows.Forms;
using HIDMaestro;

namespace Arcade {
    static class DriverInstaller {
        internal static bool Installed() {
            using var context = new HMContext();
            return context.IsDriverInstalled;
        }

        internal static int Install() {
            try {
                using var context = new HMContext();
                context.InstallDriver();
                if (!context.IsDriverInstalled) throw new InvalidOperationException("Windows could not verify the installed HIDMaestro driver.");
                return 0;
            } catch (Exception ex) {
                MessageBox.Show(ex.Message, "HIDMaestro installation", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
        }

        internal static async Task<int> InstallAsync(IntPtr owner, Action<string> progress) {
            progress("Installing the HIDMaestro driver…");
            using var installer = Process.Start(new ProcessStartInfo(Environment.ProcessPath) {
                UseShellExecute=true, Verb="runas", ErrorDialogParentHandle=owner,
                ArgumentList={ "--install-driver" }
            });
            await installer.WaitForExitAsync();
            return installer.ExitCode;
        }
    }
}
