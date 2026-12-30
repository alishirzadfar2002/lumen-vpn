using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Threading;

namespace LumenVPN {
    internal sealed partial class Core {
        private void StartTunnel(string config,CancellationToken cancel) {
            var id="LumenVPN-Tunnel-"+Guid.NewGuid().ToString("N");
            using(var control=new NamedPipeServerStream(id,PipeDirection.InOut,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous))
            using(var current=Process.GetCurrentProcess()) {
                tunnelStop=new EventWaitHandle(false,EventResetMode.ManualReset,@"Local\"+id);
                tunnelStopped=new EventWaitHandle(false,EventResetMode.ManualReset,@"Local\"+id+"-Stopped");
                try {
                    elevatedHost=Process.Start(new ProcessStartInfo(typeof(Program).Assembly.Location,"--tunnel-engine "+current.Id+" "+id) {
                        UseShellExecute=true,Verb=TunnelHost.IsElevated()?"":"runas",WindowStyle=ProcessWindowStyle.Hidden
                    });
                } catch(Win32Exception error) {
                    if(error.NativeErrorCode==1223)throw new InvalidOperationException("Windows administrator approval was canceled.");
                    throw;
                }
                using(var limit=CancellationTokenSource.CreateLinkedTokenSource(cancel)) {
                    limit.CancelAfter(TimeSpan.FromSeconds(12));
                    try {
                        control.WaitForConnectionAsync(limit.Token).GetAwaiter().GetResult();
                        uint peer;
                        if(elevatedHost==null || !TunnelHost.GetNamedPipeClientProcessId(control.SafePipeHandle.DangerousGetHandle(),out peer) || peer!=elevatedHost.Id)
                            throw new InvalidOperationException("Windows tunnel startup identity could not be verified.");
                        using(var output=new BinaryWriter(control,Encoding.UTF8,true)) {
                            output.Write(config);output.Flush();
                        }
                        var response=new byte[1];
                        if(control.ReadAsync(response,0,1,limit.Token).GetAwaiter().GetResult()!=1 || response[0]!=1)
                            throw new InvalidOperationException("Windows tunnel helper did not start the core.");
                    } catch(OperationCanceledException) {
                        cancel.ThrowIfCancellationRequested();
                        throw new InvalidOperationException("Windows tunnel helper did not respond.");
                    }
                }
            }
        }

        internal static int RunTunnelHost(int parentId,string id) {
            if(!TunnelHost.IsElevated())return 2;
            try {
                using(var parent=Process.GetProcessById(parentId))
                using(var stop=EventWaitHandle.OpenExisting(@"Local\"+id))
                using(var stopped=EventWaitHandle.OpenExisting(@"Local\"+id+"-Stopped")) {
                    try {
                        Process running;Job job;
                        using(var pipe=new NamedPipeClientStream(".",id,PipeDirection.InOut,PipeOptions.None,TokenImpersonationLevel.Identification)) {
                            pipe.Connect(5000);
                            uint owner;
                            if(!TunnelHost.GetNamedPipeServerProcessId(pipe.SafePipeHandle.DangerousGetHandle(),out owner) || owner!=parentId)return 2;
                            using(var reader=new BinaryReader(pipe,Encoding.UTF8,true)) {
                                string config=reader.ReadString();
                                Verify(Binary);
                                if(!TunnelHost.CreateHiddenConsole())return 2;
                                running=Spawn(Binary,config,out job,true);
                            }
                            try {
                                using(var writer=new BinaryWriter(pipe,Encoding.UTF8,true)){writer.Write((byte)1);writer.Flush();}
                            } catch {job.Dispose();running.Dispose();throw;}
                        }
                        using(running)using(job) {
                            while(!running.HasExited && !parent.HasExited && !stop.WaitOne(130)){}
                            if(!running.HasExited && TunnelHost.SignalInterrupt())WaitForExit(running,5000);
                        }
                    } finally {stopped.Set();}
                }
                return 0;
            } catch {return 1;}
        }
    }

    internal static class TunnelHost {
        internal const string InterfaceName="LumenVPN Tunnel";
        [DllImport("iphlpapi.dll")] internal static extern uint GetBestInterface(uint address,out uint index);
        [DllImport("kernel32.dll", SetLastError=true)] internal static extern bool GetNamedPipeClientProcessId(IntPtr pipe,out uint id);
        [DllImport("kernel32.dll", SetLastError=true)] internal static extern bool GetNamedPipeServerProcessId(IntPtr pipe,out uint id);
        [DllImport("kernel32.dll")] private static extern bool AllocConsole();
        [DllImport("kernel32.dll")] private static extern IntPtr GetConsoleWindow();
        [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr window,int command);
        [DllImport("kernel32.dll")] private static extern bool SetConsoleCtrlHandler(IntPtr handler,bool ignore);
        [DllImport("kernel32.dll")] private static extern bool GenerateConsoleCtrlEvent(uint signal,uint group);
        [DllImport("dnsapi.dll",EntryPoint="DnsFlushResolverCache")] private static extern bool FlushResolverCache();

        internal static void FlushDns() {FlushResolverCache();}

        internal static ulong GetInterfaceLuid(uint index) {
            ulong luid;
            if(WfpNative.ConvertInterfaceIndexToLuid(index,out luid)!=0)
                throw new InvalidOperationException("Windows tunnel interface LUID could not be resolved.");
            return luid;
        }

        internal static bool HasNativeIpv6() {
            return NetworkInterface.GetAllNetworkInterfaces().Any(adapter=>adapter.OperationalStatus==OperationalStatus.Up &&
                adapter.Name!=InterfaceName && adapter.GetIPProperties().GatewayAddresses.Any(gateway=>gateway.Address.AddressFamily==AddressFamily.InterNetworkV6));
        }

        internal static bool IsElevated() {
            using(var identity=WindowsIdentity.GetCurrent())return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }

        internal static bool CreateHiddenConsole() {
            if(!AllocConsole())return false;
            var console=GetConsoleWindow();
            if(console!=IntPtr.Zero)ShowWindow(console,0);
            return true;
        }

        internal static bool SignalInterrupt() {
            SetConsoleCtrlHandler(IntPtr.Zero,true);
            return GenerateConsoleCtrlEvent(0,0);
        }

        internal static void RestoreInterrupt() {
            SetConsoleCtrlHandler(IntPtr.Zero,false);
        }
    }
}
