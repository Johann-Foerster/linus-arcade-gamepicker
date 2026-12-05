using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using HIDMaestro;

namespace Arcade {
    static class ControllerService {
        const string Name = "LinusArcadeController";
        static readonly CancellationTokenSource stop = new();
        static readonly ServiceMainCallback main = Run;
        static readonly HandlerCallback handler = Control;
        static IntPtr statusHandle;

        delegate void ServiceMainCallback(uint argc, IntPtr argv);
        delegate uint HandlerCallback(uint command, uint eventType, IntPtr data, IntPtr context);
        [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
        struct Entry { public string Name; public ServiceMainCallback Main; }
        [StructLayout(LayoutKind.Sequential)]
        struct Status { public uint Type, State, Accepted, Error, SpecificError, Checkpoint, WaitHint; }
        [DllImport("advapi32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
        static extern bool StartServiceCtrlDispatcher([In] Entry[] table);
        [DllImport("advapi32.dll", CharSet=CharSet.Unicode)]
        static extern IntPtr RegisterServiceCtrlHandlerEx(string name, HandlerCallback callback, IntPtr context);
        [DllImport("advapi32.dll")]
        static extern bool SetServiceStatus(IntPtr handle, ref Status value);

        static int Main() {
            Directory.SetCurrentDirectory(AppContext.BaseDirectory);
            return StartServiceCtrlDispatcher(new[] { new Entry { Name=Name, Main=main }, default })
                ? 0 : Marshal.GetLastWin32Error();
        }
        static void Report(uint state, uint error=0) {
            var value = new Status { Type=0x10, State=state, Accepted=state==4 ? 1u : 0u,
                Error=error, WaitHint=state==3 ? 15000u : 0u };
            SetServiceStatus(statusHandle, ref value);
        }
        static uint Control(uint command, uint eventType, IntPtr data, IntPtr context) {
            if (command==1) { Report(3); stop.Cancel(); }
            return 0;
        }
        static void Run(uint argc, IntPtr argv) {
            statusHandle=RegisterServiceCtrlHandlerEx(Name,handler,IntPtr.Zero);
            if (statusHandle==IntPtr.Zero) return;
            uint error=0;
            try {
                var acl=new PipeSecurity();
                acl.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid,null),
                    PipeAccessRights.FullControl,AccessControlType.Deny));
                acl.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid,null),
                    PipeAccessRights.FullControl,AccessControlType.Allow));
                acl.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.InteractiveSid,null),
                    PipeAccessRights.ReadWrite,AccessControlType.Allow));
                using var pipe=NamedPipeServerStreamAcl.Create(XboxSession.PipeName,PipeDirection.InOut,1,
                    PipeTransmissionMode.Byte,PipeOptions.Asynchronous | PipeOptions.FirstPipeInstance,4096,4096,acl);
                Report(4);
                Listen(pipe,stop.Token).GetAwaiter().GetResult();
            } catch (OperationCanceledException) when (stop.IsCancellationRequested) {
            } catch (Exception) { error=1064; }
            finally { Report(1,error); }
        }
        static async Task Listen(NamedPipeServerStream pipe,CancellationToken cancel) {
            while (!cancel.IsCancellationRequested) {
                await pipe.WaitForConnectionAsync(cancel);
                try {
                    await Serve(pipe,cancel);
                } catch (Exception ex) when (!cancel.IsCancellationRequested) {
                    try {
                        using var reply=new StreamWriter(pipe,leaveOpen:true);
                        await reply.WriteLineAsync(ex.Message.ReplaceLineEndings(" "));
                    } catch (IOException) { }
                } finally { pipe.Disconnect(); }
            }
        }
        static async Task Serve(NamedPipeServerStream pipe,CancellationToken cancel) {
            // The entire client protocol is a 24-bit mask of Xbox controls.
            var frame=new byte[4];
            using (var handshake=CancellationTokenSource.CreateLinkedTokenSource(cancel)) {
                handshake.CancelAfter(TimeSpan.FromSeconds(5));
                await pipe.ReadExactlyAsync(frame,handshake.Token);
            }
            using var context=new HMContext();
            context.LoadDefaultProfiles();
            var profile=context.GetProfile("xbox-360-wired") ?? throw new IOException("Xbox profile missing.");
            using var pad=context.CreateController(profile);
            using var response=new StreamWriter(pipe,leaveOpen:true) { AutoFlush=true };
            pad.SubmitState(PadReport.FromActive(BinaryPrimitives.ReadUInt32LittleEndian(frame)).ToState(profile));
            await response.WriteLineAsync("READY");
            while (await pipe.ReadAsync(frame.AsMemory(0,1),cancel)!=0) {
                await pipe.ReadExactlyAsync(frame.AsMemory(1),cancel);
                pad.SubmitState(PadReport.FromActive(BinaryPrimitives.ReadUInt32LittleEndian(frame)).ToState(profile));
            }
        }
    }
}
