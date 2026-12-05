using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using HIDMaestro;

namespace Arcade {
    static class DriverInstaller {
        [DllImport("msi.dll", CharSet=CharSet.Unicode)]
        static extern uint MsiEnumRelatedProducts(string upgradeCode,uint reserved,uint index,StringBuilder product);

        internal static string InstalledServiceProduct() {
            var product=new StringBuilder(39);
            uint result=MsiEnumRelatedProducts("{F463D43A-9458-4250-BDB6-1A9A42B64991}",0,0,product);
            if (result==259) return null; // ERROR_NO_MORE_ITEMS
            if (result!=0) throw new System.ComponentModel.Win32Exception((int)result);
            return Guid.ParseExact(product.ToString(),"B").ToString("B").ToUpperInvariant();
        }
        internal static async Task<int> RemoveServiceAsync(string product,IntPtr owner) {
            using var remover=Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"msiexec.exe")) {
                UseShellExecute=true, Verb="runas", ErrorDialogParentHandle=owner,
                ArgumentList={ "/x",product,"/qn","/norestart" }
            });
            await remover.WaitForExitAsync();
            return remover.ExitCode;
        }
        [DllImport("advapi32.dll", CharSet=CharSet.Unicode)]
        static extern IntPtr OpenSCManager(string machine, string database, uint access);
        [DllImport("advapi32.dll", CharSet=CharSet.Unicode)]
        static extern IntPtr OpenService(IntPtr manager, string name, uint access);
        [DllImport("advapi32.dll")]
        static extern bool QueryServiceStatus(IntPtr service, out ServiceStatus status);
        [DllImport("advapi32.dll")]
        static extern bool CloseServiceHandle(IntPtr handle);
        [StructLayout(LayoutKind.Sequential)]
        struct ServiceStatus { public uint Type, State, Accepted, Error, SpecificError, Checkpoint, WaitHint; }

        internal static bool ServiceRunning() {
            var manager=OpenSCManager(null,null,1);
            if (manager==IntPtr.Zero) return false;
            try {
                var service=OpenService(manager,"LinusArcadeController",4);
                if (service==IntPtr.Zero) return false;
                try { return QueryServiceStatus(service,out var status) && status.State==4; }
                finally { CloseServiceHandle(service); }
            } finally { CloseServiceHandle(manager); }
        }
        internal static bool Installed() {
            using var context = new HMContext();
            return context.IsDriverInstalled;
        }

        internal static int Install() {
            try {
                using var context = new HMContext();
                if (!context.IsDriverInstalled) context.InstallDriver();
                if (!context.IsDriverInstalled) throw new InvalidOperationException("Windows could not verify the installed HIDMaestro driver.");
                string package=Path.Combine(AppContext.BaseDirectory,"ArcadeController.msi");
                if (!File.Exists(package)) throw new FileNotFoundException("Extract the entire Arcade ZIP, including ArcadeController.msi.");
                var start=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"msiexec.exe")) {
                    UseShellExecute=false, ArgumentList={ "/i",package,"/qn","/norestart" }
                };
                using var installer=Process.Start(start);
                installer.WaitForExit();
                if (installer.ExitCode!=0) return installer.ExitCode;
                if (!ServiceRunning()) throw new IOException("Windows could not start the Linus Arcade Controller service. Check the .NET 10 Desktop Runtime installation and repair the controller service under Installed apps.");
                return 0;
            } catch (Exception ex) {
                MessageBox.Show(ex.Message, "HIDMaestro installation", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
        }

        internal static async Task<int> InstallAsync(IntPtr owner, Action<string> progress) {
            progress("Setting up the Xbox controller driver and service…");
            using var installer = Process.Start(new ProcessStartInfo(Environment.ProcessPath) {
                UseShellExecute=true, Verb="runas", ErrorDialogParentHandle=owner,
                ArgumentList={ "--install-driver" }
            });
            await installer.WaitForExitAsync();
            return installer.ExitCode;
        }
    }
}
