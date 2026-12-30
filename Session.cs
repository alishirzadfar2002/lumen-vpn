using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace LumenVPN {
    internal sealed partial class Window {
        private void State(string value) {status=value;tray.Text="Lumen VPN · "+value;if(orbit!=null)orbit.Invalidate();UpdateDisplay();}
        private void UpdateDisplay() {
            if(statusText!=null) {statusText.Text=status;statusText.ForeColor=status=="Connected"?Teal:status=="Error"?Red:TextColor;}
            if(detailText!=null) {
                var selected=active??Selected();long delay;
                detailText.Text=selected==null?"No server selected · Import a profile to begin":selected.Label+"  /  "+Profiles.Get(selected.Outbound,"type").ToUpperInvariant()+(delays.TryGetValue(selected.Key,out delay) && delay>=0?"  /  "+delay+" ms probe":"");
            }
            if(connect!=null) {connect.Text=busy?"Cancel":(core==null && !stayConnected)?"Connect":"Disconnect";connect.Enabled=!closing && (!busy || operation!=null);}
            if(sessionText!=null) sessionText.Text=clock==null?"—":clock.Elapsed.ToString(@"hh\:mm\:ss");
            if(sampleText!=null) sampleText.Text=totals==null?"—  /  No active traffic sample":String.Format("↑  {0}/s       ↓  {1}/s\n\n↑  {2} sent      ↓  {3} received",SizeOf(upSpeed),SizeOf(downSpeed),SizeOf(totals[0]),SizeOf(totals[1]));
            if(compactTraffic!=null)compactTraffic.Text=totals==null?"No active traffic":String.Format("↓  {0}/s     ↑  {1}/s     ·     {2}",SizeOf(downSpeed),SizeOf(upSpeed),clock==null?"00:00:00":clock.Elapsed.ToString(@"hh\:mm\:ss"));
            SendWeb();
        }
        private static string SizeOf(double bytes) {
            if(bytes>=1073741824)return (bytes/1073741824).ToString("0.0")+" GiB";
            if(bytes>=1048576)return (bytes/1048576).ToString("0.0")+" MiB";
            if(bytes>=1024)return (bytes/1024).ToString("0.0")+" KiB";
            return bytes.ToString("0")+" B";
        }
        private bool Begin() {
            if(busy || closing)return false;
            busy=true;operation=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);UpdateDisplay();return true;
        }
        private void End() {operation.Dispose();operation=null;busy=false;UpdateDisplay();}
        private void OnNetworkResume() {
            if(closing || IsDisposed || !IsHandleCreated)return;
            try {
                BeginInvoke((Action)(()=>{
                    if(closing)return;
                    if(core!=null && stayConnected) {
                        networkChanged=true;
                        nextProbeAt=DateTime.UtcNow.AddSeconds(1);
                    } else if(stayConnected && core==null) {
                        reconnectAttempt=0;
                        nextReconnectAt=DateTime.UtcNow.AddSeconds(1);
                    }
                }));
            } catch(ObjectDisposedException) {} catch(InvalidOperationException) {}
        }
        private async Task Toggle() {
            if(closing)return;
            if(busy) {stayConnected=false;if(operation!=null)operation.Cancel();return;}
            if(core!=null || stayConnected) {await Disconnect("Disconnected",true);return;}
            if(Selected()==null) {OpenFromTray("Servers");Report("Import a profile and select a server before connecting.");return;}
            if(!File.Exists(Core.Binary)) {OpenFromTray("Settings");Report("Download the official core from Settings first.",true);return;}
            await Connect(Selected(),false);
        }
        private async Task<bool> Connect(Profile target,bool retry) {
            if(!Begin())return false;
            Core candidate=null;
            int cleanupMode=0;
            Exception cleanupError=null;
            try {
                try {
                    var token=operation.Token;
                    bool keepProxy=!model.Tunnel && (retry || core!=null || stayConnected);
                    bool keepKillSwitch=model.KillSwitch && (retry || core!=null || stayConnected);
                    if(core!=null && !await Release(keepProxy,true,keepKillSwitch))throw new InvalidOperationException("Previous Windows proxy settings could not be restored.");
                    State(retry?"Reconnecting":"Connecting");
                    if(!keepProxy && Proxy.Recover())Report("External proxy edits were preserved before connecting.");
                    if(model.Tunnel && Proxy.HasConfiguredProxy())throw new InvalidOperationException("Windows proxy is already active. Clear it before starting Windows tunnel mode.");
                    if(model.KillSwitch) {
                        var bypassApps=model.BypassEnabled?model.BypassApps:null;
                        if(killSwitch==null || !killSwitch.Alive) {
                            Report("Starting Windows Kill Switch…");
                            killSwitch=await Task.Run(()=>KillSwitchSession.Start(Core.Binary,model.Tunnel,0,bypassApps,token),token);
                        } else {
                            await killSwitch.ApplyAsync(Core.Binary,model.Tunnel,0,bypassApps,token);
                        }
                    } else if(killSwitch!=null && killSwitch.Alive) {
                        await killSwitch.ClearAsync(token);
                    }
                    IProgress<string> progress=model.Tunnel?new Progress<string>(message=>{if(busy && (status=="Connecting" || status=="Reconnecting"))Report(message);}):null;
                    if(model.Tunnel)Report("Starting the Windows tunnel…");
                    candidate=await Core.Start(Core.Binary,target,model.Port,token,
                        model.BypassEnabled?model.BypassApps:null,model.BypassEnabled?model.BypassDomains:null,true,model.Tunnel,progress,killSwitch);
                    token.ThrowIfCancellationRequested();
                    candidate.VerifyTunnel();
                    if(model.KillSwitch && killSwitch!=null && killSwitch.Alive && candidate.IsTunnel)
                        await killSwitch.ApplyAsync(Core.Binary,true,candidate.TunnelLuid,model.BypassEnabled?model.BypassApps:null,token);
                    if(!candidate.Alive)throw new InvalidOperationException("Core exited after startup.");
                    if(watchdog==null || watchdog.HasExited) {if(watchdog!=null)watchdog.Dispose();watchdog=Program.Watch();}
                    if(watchdog==null || watchdog.HasExited)throw new InvalidOperationException("Could not start Windows proxy recovery helper.");
                    if(!candidate.IsTunnel)Proxy.EnsureEnabled(candidate.Port);
                    core=candidate;candidate=null;active=target;stayConnected=true;reconnectAttempt=0;
                    clock=Stopwatch.StartNew();heartbeats=misses=0;degraded=false;networkChanged=false;
                    if(core.IsTunnel)Report("Checking the VPN server through the Windows tunnel…");
                    try {
                        long delay=await core.Probe(Http.Https(model.Probe),token);
                        token.ThrowIfCancellationRequested();
                        if(!core.Alive)throw new InvalidOperationException("Core exited after the health check.");
                        delays[target.Key]=delay;misses=0;degraded=false;nextProbeAt=DateTime.UtcNow.AddSeconds(15);
                        State("Connected");Report(core.IsTunnel?(model.KillSwitch?"Windows tunnel verified with HTTP 204. Kill Switch is active.":"Windows tunnel verified with an HTTP 204 response."):(model.KillSwitch?"Proxy verified with HTTP 204. Windows system proxy and Kill Switch are active.":"Proxy verified with an HTTP 204 response. Windows system proxy is active."));
                        return true;
                    } catch(OperationCanceledException) {
                        if(operation.IsCancellationRequested)throw;
                        if(core==null || !core.Alive)throw new InvalidOperationException("Core exited after the health check.");
                        degraded=true;misses=1;nextProbeAt=DateTime.UtcNow.AddSeconds(4);
                        State("Reconnecting");
                        Report(core.IsTunnel?"Windows tunnel is active. Waiting for the server route to respond…":"Windows proxy is active. Waiting for the server route to respond…");
                        return true;
                    } catch(Exception) {
                        if(operation.IsCancellationRequested)throw new OperationCanceledException(token);
                        if(core==null || !core.Alive)throw new InvalidOperationException("Core exited after the health check.");
                        degraded=true;misses=1;nextProbeAt=DateTime.UtcNow.AddSeconds(4);
                        State("Reconnecting");
                        Report(core.IsTunnel?"Windows tunnel is active. Waiting for the server route to respond…":"Windows proxy is active. Waiting for the server route to respond…");
                        return true;
                    }
                } catch(OperationCanceledException) {
                    if(operation.IsCancellationRequested) {
                        stayConnected=false;degraded=false;cleanupMode=1;
                    } else if(retry && stayConnected) {
                        ScheduleReconnect(target,"Reconnect timed out. Retrying automatically…");
                    } else {
                        stayConnected=false;degraded=false;cleanupMode=2;
                    }
                } catch(Exception error) {
                    if(retry && stayConnected) {
                        ScheduleReconnect(target,"Reconnect attempt failed. Retrying automatically…");
                    } else {
                        stayConnected=false;degraded=false;cleanupMode=3;cleanupError=error;
                    }
                }
                if(cleanupMode!=0) {
                    await Release(false,false);
                    if(cleanupMode==1) {State("Disconnected");Report("Connection canceled.");}
                    else if(cleanupMode==2) {State("Error");Report("The HTTPS health probe timed out through the selected server.",true);}
                    else {State("Error");Report(SafeError(cleanupError,"Connection failed. Check the remote endpoint, TLS and local port."),true);}
                }
                return false;
            } finally {try {if(candidate!=null)candidate.Dispose();} finally {End();}}
        }
        private void ScheduleReconnect(Profile target,string message) {
            active=target;degraded=true;
            int wait=Math.Min(15,2<<Math.Min(reconnectAttempt,3));
            reconnectAttempt++;
            nextReconnectAt=DateTime.UtcNow.AddSeconds(wait);
            State("Reconnecting");
            Report(message,true);
        }
        private async Task<bool> ApplyBypass(IList<string> oldApps,IList<string> oldDomains) {
            if(core==null)return true;
            if(!Begin())return false;
            var running=core;
            try {
                try {
                    await running.ApplyRules(model.BypassEnabled?model.BypassApps:null,model.BypassEnabled?model.BypassDomains:null,operation.Token);
                    return true;
                } catch(Exception) {}
                if(closing)return false;
                try {
                    await running.ApplyRules(oldApps,oldDomains,lifetime.Token);
                    return false;
                } catch(Exception) {}
                stayConnected=false;degraded=false;
                await Release(false,false);
                State("Error");
                return false;
            } finally {
                End();
            }
        }
        private static string SafeError(Exception error,string fallback) {
            if(error is InvalidDataException || error is FileNotFoundException)return "The connection engine file is missing or damaged. Reinstall Lumen VPN.";
            if(error is InvalidOperationException && (error.Message.StartsWith("Core ") || error.Message.StartsWith("sing-box ") || error.Message.StartsWith("The configured probe ") || error.Message.StartsWith("Windows ") || error.Message.StartsWith("Previous Windows ") || error.Message.StartsWith("Could not start Windows ")))return error.Message;
            return fallback;
        }
        private async Task<bool> Release(bool keepProxy=false,bool keepActive=false,bool keepKillSwitch=false) {
            var running=core;core=null;if(!keepActive)active=null;clock=null;totals=null;upSpeed=downSpeed=0;bool restored=true;
            if(running!=null) await Task.Run(()=>running.Dispose());
            if(!keepProxy) {
                try {if(Proxy.Recover())Report("External proxy edits detected; Lumen VPN left them untouched.",true);}
                catch {restored=false;Report("Windows proxy recovery failed. Retry from Diagnostics.",true);}
            }
            if(!keepKillSwitch) {
                var ks=killSwitch;killSwitch=null;
                if(ks!=null) await Task.Run(()=>ks.Dispose());
            }
            return restored;
        }
        private async Task Disconnect(string next,bool user) {
            stayConnected=false;degraded=false;networkChanged=false;reconnectAttempt=0;
            if(!Begin())return;
            try {bool clean=await Release(false,false,false);State(clean?next:"Error");if(clean && user)Report(model.KillSwitch?"Disconnected. Kill Switch released and Windows proxy restored.":"Disconnected. Windows proxy settings restored.");}
            finally {End();}
        }
        private async Task Tick() {
            if(polling || closing)return;
            if(core==null) {
                if(stayConnected && !busy && DateTime.UtcNow>=nextReconnectAt) {
                    var reconnectTarget=active??Selected();
                    if(reconnectTarget==null) {
                        await Disconnect("Disconnected",false);
                    } else {
                        polling=true;
                        try {await Connect(reconnectTarget,true);}
                        catch(OperationCanceledException) {}
                        finally {polling=false;UpdateDisplay();}
                    }
                }
                AutoFeeds();return;
            }
            polling=true;var running=core;var target=active;
            try {
                if(!running.Alive || (model.KillSwitch && killSwitch!=null && !killSwitch.Alive)) {
                    if(core==running && !closing && !busy) {
                        bool keepProxy=!running.IsTunnel && stayConnected;
                        bool keepKs=model.KillSwitch && stayConnected && killSwitch!=null && killSwitch.Alive;
                        await Release(keepProxy,stayConnected,keepKs);
                        if(stayConnected) {
                            reconnectAttempt=0;
                            ScheduleReconnect(target??Selected(),model.KillSwitch?"Connection engine stopped unexpectedly. Kill Switch is holding traffic while restarting…":"Connection engine stopped unexpectedly. Restarting automatically…");
                        } else {
                            State("Error");Report("The connection engine stopped unexpectedly.",true);
                        }
                    }
                    return;
                }
                try {
                    var current=await running.Stats(lifetime.Token);
                    if(core!=running)return;
                    double now=clock.Elapsed.TotalSeconds, span=now-statsAt;
                    if(totals!=null && span>0) {upSpeed=Math.Max(0,(current[0]-totals[0])/span);downSpeed=Math.Max(0,(current[1]-totals[1])/span);}
                    totals=current;statsAt=now;
                } catch {if(core==running){totals=null;upSpeed=downSpeed=0;}}
                if(core!=running)return;
                if(networkChanged) {
                    networkChanged=false;
                    try {await running.ResetConnections(lifetime.Token);} catch {}
                    nextProbeAt=DateTime.UtcNow;
                }
                if(DateTime.UtcNow>=nextProbeAt) {
                    bool probeFailed=false;
                    try {
                        long delay=await running.Probe(Http.Https(model.Probe),lifetime.Token);
                        if(core!=running)return;
                        if(target!=null)delays[target.Key]=delay;
                        misses=0;nextProbeAt=DateTime.UtcNow.AddSeconds(15);
                        if(degraded) {
                            degraded=false;
                            State("Connected");
                            Report("Connection recovered ("+delay+" ms).");
                        }
                    } catch(OperationCanceledException) {
                        if(lifetime.IsCancellationRequested)throw;
                        probeFailed=true;
                    } catch {
                        probeFailed=true;
                    }
                    if(probeFailed && core==running) {
                        misses++;
                        nextProbeAt=DateTime.UtcNow.AddSeconds(5);
                        if(!degraded && misses>=2) {
                            degraded=true;
                            State("Reconnecting");
                            Report("Connection unstable. Staying connected and retrying…");
                        }
                        if(misses==2 || (misses>2 && misses%3==0)) {
                            try {await running.ResetConnections(lifetime.Token);} catch {}
                        }
                    }
                }
            } catch(OperationCanceledException) {} finally {polling=false;UpdateDisplay();AutoFeeds();}
        }
        private async void OnClose(object sender,FormClosingEventArgs args) {
            if(closing)return;
            if(args.CloseReason==CloseReason.UserClosing && !quit){args.Cancel=true;HideToTray();return;}
            if(args.CloseReason==CloseReason.WindowsShutDown){try {Proxy.Recover();} catch {} return;}
            args.Cancel=true;closing=true;stayConnected=false;timer.Stop();lifetime.Cancel();
            while(busy || feedBusy)await Task.Delay(80);
            try {await Release(false,false,false);} finally {if(watchdog!=null)watchdog.Dispose();Close();}
        }
    }
}
