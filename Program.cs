using System;
using System.Diagnostics;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("Lumen VPN")]
[assembly: AssemblyProduct("Lumen VPN")]
[assembly: AssemblyDescription("Lumen VPN for Windows")]
[assembly: AssemblyVersion("0.6.0.0")]
[assembly: AssemblyFileVersion("0.6.0.0")]
namespace LumenVPN {
    internal static class Program {
        internal static readonly string Version=typeof(Program).Assembly.GetName().Version.ToString(3);
        private static bool Enter(Mutex mutex,int delay) {try {return mutex.WaitOne(delay);} catch(AbandonedMutexException) {return true;} }
        [STAThread] internal static int Main(string[] args) {
            System.Net.ServicePointManager.SecurityProtocol=System.Net.SecurityProtocolType.Tls12;
            int tunnelParent;
            Guid tunnelId;
            if(args.Length==3 && args[0]=="--tunnel-engine" && Int32.TryParse(args[1],out tunnelParent) && args[2].StartsWith("LumenVPN-Tunnel-",StringComparison.Ordinal) && Guid.TryParseExact(args[2].Substring(16),"N",out tunnelId))
                return Core.RunTunnelHost(tunnelParent,args[2]);
            if(args.Length==3 && args[0]=="--kill-switch" && Int32.TryParse(args[1],out tunnelParent) && args[2].StartsWith("LumenVPN-KS-",StringComparison.Ordinal) && Guid.TryParseExact(args[2].Substring(12),"N",out tunnelId))
                return KillSwitchHost.Run(tunnelParent,args[2]);
            if(args.Length==2 && args[0]=="--watch") {
                try {
                    try {using(var parent=Process.GetProcessById(Int32.Parse(args[1]))) parent.WaitForExit();} catch(ArgumentException) {}
                    using(var mutex=new Mutex(false,Proxy.MutexName)) if(Enter(mutex,10000)) {try {Proxy.Recover();} finally {mutex.ReleaseMutex();}}
                    return 0;
                } catch {return 1;}
            }
            using(var mutex=new Mutex(false,Proxy.MutexName)) {
                string reopenName=Proxy.MutexName+"-Reopen",exitName=Proxy.MutexName+"-Exit";
                if(!Enter(mutex,0)) {
                    if(args.Length==0 || (args.Length==1 && args[0]=="--exit")) {
                        EventWaitHandle existing;
                        if(EventWaitHandle.TryOpenExisting(args.Length==0?reopenName:exitName,out existing)) {using(existing)existing.Set();return 0;}
                        if(args.Length!=0)return 2;
                        MessageBox.Show("Lumen VPN is already running. Open it from the notification area.","Lumen VPN");
                    }
                    return 2;
                }
                try {
                    if(args.Length==1 && args[0]=="--exit")return 0;
                    if(args.Length==1 && args[0]=="--before-uninstall") {Proxy.Recover(); return 0;}
                    Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
                    string recovery=null;
                    try {if(Proxy.Recover()) recovery="Windows proxy settings were changed externally and left untouched.";} catch {recovery="Windows proxy recovery failed. Review Diagnostics before connecting.";}
                    using(var reopen=new EventWaitHandle(false,EventResetMode.AutoReset,reopenName))
                    using(var exit=new EventWaitHandle(false,EventResetMode.AutoReset,exitName))
                    using(var ui=new Window(Data.Load(),recovery,reopen,exit)) Application.Run(ui);
                    return 0;
                } catch {if(args.Length==0) MessageBox.Show("Lumen VPN could not open its local data or recover Windows proxy settings. Existing data was not replaced.","Lumen VPN"); return 1;}
                finally {mutex.ReleaseMutex();}
            }
        }
        internal static Process Watch() {
            using(var current=Process.GetCurrentProcess()) return Process.Start(new ProcessStartInfo(Application.ExecutablePath,"--watch "+current.Id) {UseShellExecute=false,CreateNoWindow=true});
        }
    }
}
