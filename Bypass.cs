using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Management;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace LumenVPN {
    internal sealed partial class Window {
        private sealed class BypassApp {
            public string name {get;set;}
            public string path {get;set;}
            public bool running {get;set;}
            public bool service {get;set;}
            public string icon {get;set;}
        }
        private Dictionary<string,BypassApp> bypassCatalog=new Dictionary<string,BypassApp>(StringComparer.OrdinalIgnoreCase);
        private bool findingApps;

        private List<string> BypassEntries(bool application) {
            if(application)return model.BypassApps??(model.BypassApps=new List<string>());
            return model.BypassDomains??(model.BypassDomains=new List<string>());
        }

        private async Task RefreshBypassApps() {
            if(findingApps)return;
            findingApps=true;
            try {
                bypassCatalog=await Task.Run(()=>FindBypassApps());
                SendWebEvent(new {kind="bypass-app-list",apps=bypassCatalog.Values.OrderBy(app=>app.name,StringComparer.CurrentCultureIgnoreCase).ToArray()});
            } catch(Exception) {
                SendWebEvent(new {kind="bypass-app-list",error="Could not refresh the app list. Try again."});
            } finally {findingApps=false;}
        }

        private static Dictionary<string,BypassApp> FindBypassApps() {
            var apps=new Dictionary<string,BypassApp>(StringComparer.OrdinalIgnoreCase);
            var shellType=Type.GetTypeFromProgID("WScript.Shell");
            if(shellType!=null) {
                object shell=null;
                try {
                    shell=Activator.CreateInstance(shellType);
                    foreach(var folder in new[]{Environment.SpecialFolder.Programs,Environment.SpecialFolder.CommonPrograms}) {
                        var root=Environment.GetFolderPath(folder);
                        if(!Directory.Exists(root))continue;
                        foreach(var shortcut in Directory.EnumerateFiles(root,"*.lnk",SearchOption.AllDirectories).Take(1200)) {
                            object link=null;
                            try {
                                link=shellType.InvokeMember("CreateShortcut",BindingFlags.InvokeMethod,null,shell,new object[]{shortcut});
                                var path=link.GetType().InvokeMember("TargetPath",BindingFlags.GetProperty,null,link,null) as string;
                                AddBypassApp(apps,path,Path.GetFileNameWithoutExtension(shortcut),false,false);
                            } catch(TargetInvocationException) {} catch(COMException) {}
                            finally {if(link!=null && Marshal.IsComObject(link))Marshal.ReleaseComObject(link);}
                        }
                    }
                } catch(UnauthorizedAccessException) {} catch(IOException) {} catch(COMException) {} catch(TargetInvocationException) {}
                finally {if(shell!=null && Marshal.IsComObject(shell))Marshal.ReleaseComObject(shell);}
            }
            int session;
            using(var current=Process.GetCurrentProcess())session=current.SessionId;
            foreach(var process in Process.GetProcesses()) {
                using(process) {
                    try {
                        if(process.SessionId!=session)continue;
                        AddBypassApp(apps,process.MainModule.FileName,null,true,process.MainWindowHandle==IntPtr.Zero);
                    } catch(Win32Exception) {} catch(InvalidOperationException) {} catch(NotSupportedException) {}
                }
            }
            AddWindowsServices(apps);
            foreach(var app in apps.Values)app.icon=AppIcon(app.path);
            return apps;
        }

        private static void AddWindowsServices(Dictionary<string,BypassApp> apps) {
            try {
                using(var search=new ManagementObjectSearcher("SELECT DisplayName, PathName, Started FROM Win32_Service WHERE ServiceType = 'Own Process' OR ServiceType = 'Share Process'"))
                using(var results=search.Get()) {
                    foreach(ManagementObject service in results)using(service) {
                        var command=Environment.ExpandEnvironmentVariables((string)service["PathName"]??"").TrimStart();
                        var image=Regex.Match(command,"^(?:\"([^\"]+\\.exe)\"|(.+?\\.exe)(?:\\s|$))",RegexOptions.IgnoreCase);
                        if(!image.Success)continue;
                        var path=image.Groups[1].Success?image.Groups[1].Value:image.Groups[2].Value;
                        if(path.StartsWith(@"\SystemRoot\",StringComparison.OrdinalIgnoreCase))path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),path.Substring(12));
                        if(path.Length<4 || path[1]!=':' || path[2]!='\\')continue;
                        path=Path.GetFullPath(path);
                        var name=(string)service["DisplayName"];
                        if(Path.GetFileName(path).Equals("svchost.exe",StringComparison.OrdinalIgnoreCase))continue;
                        AddBypassApp(apps,path,name,Object.Equals(service["Started"],true),true);
                        BypassApp entry;
                        if(apps.TryGetValue(path,out entry)){entry.service=true;if(!String.IsNullOrWhiteSpace(name))entry.name=name;}
                    }
                }
            } catch(ManagementException) {} catch(UnauthorizedAccessException) {} catch(COMException) {}
        }

        private static void AddBypassApp(Dictionary<string,BypassApp> apps,string path,string name,bool running,bool service) {
            if(String.IsNullOrEmpty(path) || path.Length<4 || path[1]!=':' || path[2]!='\\' || !path.EndsWith(".exe",StringComparison.OrdinalIgnoreCase))return;
            path=Path.GetFullPath(path);
            var file=Path.GetFileName(path);
            if(file.Equals("LumenVPN.exe",StringComparison.OrdinalIgnoreCase) || file.Equals("sing-box.exe",StringComparison.OrdinalIgnoreCase) || file.Equals("xray.exe",StringComparison.OrdinalIgnoreCase) || file.Equals("svchost.exe",StringComparison.OrdinalIgnoreCase))return;
            BypassApp app;
            if(apps.TryGetValue(path,out app)){app.running|=running;if(!service)app.service=false;return;}
            if(!running && !File.Exists(path))return;
            if(String.IsNullOrWhiteSpace(name)) {
                try {name=FileVersionInfo.GetVersionInfo(path).FileDescription;} catch(IOException) {} catch(UnauthorizedAccessException) {}
            }
            apps.Add(path,new BypassApp {name=String.IsNullOrWhiteSpace(name)?Path.GetFileNameWithoutExtension(path):name,path=path,running=running,service=service});
        }

        private static string AppIcon(string path) {
            try {
                using(var icon=Icon.ExtractAssociatedIcon(path)) {
                    if(icon==null)return null;
                    using(var bitmap=icon.ToBitmap())using(var small=new Bitmap(bitmap,32,32))using(var stream=new MemoryStream()) {
                        small.Save(stream,ImageFormat.Png);
                        return "data:image/png;base64,"+Convert.ToBase64String(stream.ToArray());
                    }
                }
            } catch(ArgumentException) {} catch(IOException) {} catch(UnauthorizedAccessException) {} catch(System.Runtime.InteropServices.ExternalException) {}
            return null;
        }

        private async Task ChangeBypassApp(string path,bool enable) {
            if(enable && !bypassCatalog.ContainsKey(path)){BypassMessage("Refresh the app list and choose the app again.",true);return;}
            if(BypassEntries(true).Contains(path,StringComparer.OrdinalIgnoreCase)==enable)return;
            await ChangeBypassEntries(true,new[]{path},!enable);
        }

        private async Task ChangeBypassDomain(string input) {
            string domain;
            try {
                if(input.Length>253)throw new FormatException();
                domain=new IdnMapping().GetAscii(input.Trim().TrimEnd('.')).ToLowerInvariant();
                if(domain.Length>253 || !Regex.IsMatch(domain,@"\A(?:[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\.)+[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\z") || Uri.CheckHostName(domain)!=UriHostNameType.Dns)
                    throw new FormatException();
            } catch(ArgumentException) {BypassMessage("Enter a domain such as example.com.",true);return;}
            catch(FormatException) {BypassMessage("Enter a domain such as example.com.",true);return;}
            await ChangeBypassEntries(false,new[]{domain},false);
        }

        private async Task ChangeBypassEntries(bool application,IEnumerable<string> values,bool remove) {
            if(busy){BypassMessage("Wait for the current operation to finish.",true);return;}
            var current=BypassEntries(application);
            var updated=(remove?current.Except(values,StringComparer.OrdinalIgnoreCase):current.Union(values,StringComparer.OrdinalIgnoreCase)).ToList();
            if(updated.Count==current.Count){BypassMessage(remove?"That entry was already removed.":"That entry is already on the list.",true);return;}
            if(updated.Count>100){BypassMessage("You can save up to 100 entries of each type.",true);return;}
            var wasEnabled=model.BypassEnabled;
            var oldApps=model.BypassApps;var oldDomains=model.BypassDomains;
            if(application) {
                model.BypassApps=updated;
                if(!remove)model.BypassEnabled=true;
            } else model.BypassDomains=updated;
            if(!SaveWeb()) {
                if(application)model.BypassApps=current;
                else model.BypassDomains=current;
                model.BypassEnabled=wasEnabled;
                BypassMessage("Could not save your bypass list.",true);SendWeb();return;
            }
            await FinishBypassUpdate(wasEnabled,oldApps,oldDomains,!application && !remove);
        }

        private async Task SetBypass(bool enabled) {
            if(busy){BypassMessage("Wait for the current operation to finish.",true);SendWeb();return;}
            var previous=model.BypassEnabled;
            if(previous==enabled)return;
            model.BypassEnabled=enabled;
            if(!SaveWeb()){model.BypassEnabled=previous;SendWeb();BypassMessage("Could not save your bypass settings.",true);return;}
            await FinishBypassUpdate(previous,model.BypassApps,model.BypassDomains,false);
        }

        private async Task SetTunnel(bool enabled) {
            if(busy || closing){SendWeb();return;}
            var previous=model.Tunnel;
            if(previous==enabled)return;
            model.Tunnel=enabled;
            if(!SaveWeb()){model.Tunnel=previous;SendWeb();BypassMessage("Could not save Windows tunnel settings.",true);return;}
            var target=active;
            if(target==null){SendWeb();BypassMessage("Saved. Applies the next time you connect.",false);return;}
            BypassMessage("Switching the connection mode…",false);
            if(await Connect(target,false)){BypassMessage("Connection mode applied.",false);return;}
            model.Tunnel=previous;
            SaveWeb();
            if(!closing)await Connect(target,false);
            SendWeb();BypassMessage("Could not switch connection mode. Check administrator approval and Diagnostics.",true);
        }

        private async Task SetKillSwitch(bool enabled) {
            if(busy || closing){SendWeb();return;}
            var previous=model.KillSwitch;
            if(previous==enabled)return;
            model.KillSwitch=enabled;
            if(!SaveWeb()){model.KillSwitch=previous;SendWeb();KillSwitchMessage("Could not save Kill Switch settings.",true);return;}
            if(core==null && !stayConnected){SendWeb();KillSwitchMessage(enabled?"Enabled. Applies when you connect.":"Kill Switch disabled.",false);return;}
            if(enabled) {
                if(killSwitch!=null && killSwitch.Alive) {
                    try {
                        await killSwitch.ApplyAsync(Core.Binary,core!=null && core.IsTunnel,core!=null && core.IsTunnel?core.TunnelLuid:0,model.BypassEnabled?model.BypassApps:null,lifetime.Token);
                        SendWeb();KillSwitchMessage("Kill Switch enabled on the active connection.",false);
                    } catch(Exception error) {
                        model.KillSwitch=previous;SaveWeb();SendWeb();
                        KillSwitchMessage(SafeError(error,"Could not enable Kill Switch on the active connection."),true);
                    }
                    return;
                }
                if(core!=null && core.IsTunnel) {
                    KillSwitchMessage("Enabling Kill Switch on the active tunnel…",false);
                    if(await Connect(active,false)){SendWeb();KillSwitchMessage("Kill Switch enabled on the active tunnel.",false);return;}
                    model.KillSwitch=previous;SaveWeb();
                    if(!closing && active!=null)await Connect(active,false);
                    SendWeb();KillSwitchMessage("Could not enable Kill Switch. Check administrator approval.",true);
                    return;
                }
                try {
                    if(!Begin()){model.KillSwitch=previous;SaveWeb();SendWeb();KillSwitchMessage("Wait for the current operation to finish.",true);return;}
                    try {
                        var bypassApps=model.BypassEnabled?model.BypassApps:null;
                        killSwitch=await Task.Run(()=>KillSwitchSession.Start(Core.Binary,false,0,bypassApps,operation.Token),operation.Token);
                    } finally {End();}
                    SendWeb();KillSwitchMessage("Kill Switch enabled on the active connection.",false);
                } catch(Exception error) {
                    model.KillSwitch=previous;SaveWeb();SendWeb();
                    KillSwitchMessage(SafeError(error,"Could not enable Kill Switch. Check administrator approval."),true);
                }
            } else {
                if(killSwitch!=null && killSwitch.Alive) {
                    if(core!=null && core.IsTunnel) {
                        try {await killSwitch.ClearAsync(lifetime.Token);}
                        catch {SendWeb();KillSwitchMessage("Could not disable Kill Switch on the active tunnel.",true);return;}
                    } else {
                        var ks=killSwitch;killSwitch=null;
                        await Task.Run(()=>ks.Dispose());
                    }
                }
                SendWeb();KillSwitchMessage("Kill Switch disabled. Outbound traffic is no longer blocked.",false);
            }
        }

        private void KillSwitchMessage(string message,bool error) {
            SendWebEvent(new {kind="kill-switch-result",message,error});
            Report(message,error);
        }

        private void BypassMessage(string message,bool error,bool clearDomain=false) {
            SendWebEvent(new {kind="bypass-result",message,error,clearDomain});
        }

        private async Task FinishBypassUpdate(bool wasEnabled,List<string> oldApps,List<string> oldDomains,bool clearDomain) {
            bool connected=core!=null;
            var previousApps=wasEnabled?oldApps:null;
            var previousDomains=wasEnabled?oldDomains:null;
            bool rulesChanged=!(previousApps??Enumerable.Empty<string>()).SequenceEqual((model.BypassEnabled?model.BypassApps:null)??Enumerable.Empty<string>()) ||
                !(previousDomains??Enumerable.Empty<string>()).SequenceEqual((model.BypassEnabled?model.BypassDomains:null)??Enumerable.Empty<string>());
            if(connected && rulesChanged) {
                BypassMessage("Applying bypass to the active connection…",false);
                if(!await ApplyBypass(previousApps,previousDomains)) {
                    model.BypassEnabled=wasEnabled;model.BypassApps=oldApps;model.BypassDomains=oldDomains;
                    SaveWeb();SendWeb();
                    BypassMessage(core==null?"Could not apply bypass. The VPN disconnected.":"Could not apply bypass. Previous rules restored.",true);
                    return;
                }
                if(model.KillSwitch && killSwitch!=null && killSwitch.Alive) {
                    try {
                        await killSwitch.ApplyAsync(Core.Binary,core!=null && core.IsTunnel,core!=null && core.IsTunnel?core.TunnelLuid:0,model.BypassEnabled?model.BypassApps:null,lifetime.Token);
                    } catch {
                        BypassMessage("Bypass applied, but Kill Switch app rules could not be updated.",true);
                        SendWeb();return;
                    }
                }
            }
            SendWeb();
            BypassMessage(connected?"Bypass settings applied.":"Saved. Applies the next time you connect.",false,clearDomain);
        }
    }
}
