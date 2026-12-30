using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace LumenVPN {
    internal sealed partial class Core {
        private static Process Spawn(string binary,string config,out Job created,bool useConsole=false,string arguments="run -c stdin") {
            var proc=new Process { StartInfo=new ProcessStartInfo(binary,arguments) { UseShellExecute=false,CreateNoWindow=!useConsole,WindowStyle=ProcessWindowStyle.Hidden,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,WorkingDirectory=Path.GetDirectoryName(binary) } };
            created=null;
            try {
                proc.Start(); created=new Job(proc); proc.BeginOutputReadLine(); proc.BeginErrorReadLine();
                var bytes=new UTF8Encoding(false).GetBytes(config); proc.StandardInput.BaseStream.Write(bytes,0,bytes.Length); proc.StandardInput.Close(); return proc;
            } catch { if (created!=null) created.Dispose(); try {if(!proc.HasExited) proc.Kill();} catch(InvalidOperationException) {} proc.Dispose(); throw; }
        }
        internal static Process SpawnTunnelCore(string binary,string config,out Job created) {
            return Spawn(binary,config,out created,true);
        }
        internal static bool WaitForCoreExit(Process child,int milliseconds) {
            return WaitForExit(child,milliseconds);
        }
        internal static async Task<Core> Start(string binary,Profile profile,int port,CancellationToken cancel,IList<string> apps=null,IList<string> domains=null,bool liveRouting=false,bool tunnel=false,IProgress<string> progress=null,KillSwitchSession killSwitch=null) {
            return await Task.Run(async () => {
                Verify(binary);
                var core=new Core(port,tunnel || liveRouting || profile.XrayOutbound!=null || (apps!=null && apps.Count>0) || (domains!=null && domains.Count>0),tunnel);
                try {
                    cancel.ThrowIfCancellationRequested();
                    if(core.rules!=null)core.rules.Write(apps,domains);
                    if(profile.XrayOutbound!=null)core.StartXray(profile,binary);
                    var config=core.Configuration(profile);
                    if(tunnel) {
                        if(killSwitch!=null) {
                            core.sharedKillSwitch=killSwitch;
                            killSwitch.StartTunnelCore(config);
                        } else core.StartTunnel(config,cancel);
                    } else core.process=Spawn(binary,config,out core.job);
                    if(progress!=null)progress.Report("Checking the Windows tunnel listener…");
                    await core.WaitUntilReady(cancel,tunnel?12:8).ConfigureAwait(false);
                    return core;
                } catch { core.Dispose(); throw; }
            },cancel).ConfigureAwait(false);
        }
        private async Task WaitUntilReady(CancellationToken cancel,int seconds) {
            using(var deadline=CancellationTokenSource.CreateLinkedTokenSource(cancel)) {
                deadline.CancelAfter(TimeSpan.FromSeconds(seconds));
                try {
                    while(true) {
                        deadline.Token.ThrowIfCancellationRequested();
                        if(!Alive)throw new InvalidOperationException("Core exited before readiness. Check the profile and local proxy port.");
                        try {
                            await Stats(deadline.Token).ConfigureAwait(false);
                            using(var listenerProbe=new System.Net.Sockets.TcpClient())using(deadline.Token.Register(listenerProbe.Close)) {
                                await listenerProbe.ConnectAsync(System.Net.IPAddress.Loopback,Port).ConfigureAwait(false);
                            }
                            if(Alive)return;
                        } catch(HttpRequestException) {}
                        catch(System.Net.Sockets.SocketException) {}
                        catch(ObjectDisposedException) {deadline.Token.ThrowIfCancellationRequested();throw;}
                        catch(TaskCanceledException) {deadline.Token.ThrowIfCancellationRequested();}
                        await Task.Delay(60,deadline.Token).ConfigureAwait(false);
                    }
                } catch(OperationCanceledException) {
                    cancel.ThrowIfCancellationRequested();
                    throw new InvalidOperationException("Core did not become ready before the timeout.");
                }
            }
        }
        public void Dispose() {
            if(disposed)return;
            disposed=true;
            try {
                if(sharedKillSwitch!=null) {
                    sharedKillSwitch.StopTunnelCore();
                    sharedKillSwitch=null;
                } else if(tunnelStop!=null) {
                    tunnelStop.Set();
                    if(elevatedHost!=null && tunnelStopped!=null)tunnelStopped.WaitOne(6500);
                }
                if(IsTunnel)try {TunnelHost.FlushDns();} catch {}
                if(job!=null)job.Dispose();
                if(xrayJob!=null)xrayJob.Dispose();
                if(xrayProcess!=null){try {WaitForExit(xrayProcess,2500);} finally {xrayProcess.Dispose();}}
                if(process!=null){try {WaitForExit(process,2500);} finally {process.Dispose();process=null;}}
            } finally {
                if(tunnelStop!=null)tunnelStop.Dispose();
                if(tunnelStopped!=null)tunnelStopped.Dispose();
                if(elevatedHost!=null)elevatedHost.Dispose();
                if(rules!=null)rules.Dispose();
            }
        }
        private static bool WaitForExit(Process child,int milliseconds) {
            var elapsed=Stopwatch.StartNew();
            while(elapsed.ElapsedMilliseconds<milliseconds && !child.HasExited)Thread.Sleep(30);
            return child.HasExited;
        }
    }
}
