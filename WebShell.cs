using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace LumenVPN {
    internal sealed partial class Window {
        private const string WebHome="https://lumenvpn.app.invalid/index.html";
        private WebView2 web;
        private bool webReady;
        private bool webSmoke;
        private async Task StartWeb() {
            try {
                ApplyFrame();
                var profilePath=webSmoke?smokeProfile:Path.Combine(Data.Root,"WebView2");
                web=new WebView2 {Dock=DockStyle.Fill,DefaultBackgroundColor=Back,AllowExternalDrop=false};
                Controls.Add(web);web.BringToFront();screen.Visible=dock.Visible=false;
                var environment=await CoreWebView2Environment.CreateAsync(null,profilePath);
                if(closing)return;
                await web.EnsureCoreWebView2Async(environment);
                if(closing)return;
                var browser=web.CoreWebView2;
                browser.NavigationCompleted+=(sender,args)=>{
                    if(!args.IsSuccess && !closing && !webSmoke){
                        MessageBox.Show(this,"Could not load the local interface. Reinstall Lumen VPN or extract every file in the portable ZIP.","Lumen VPN");
                        quit=true;Close();
                    }
                };
                browser.Settings.AreDevToolsEnabled=false;
                browser.Settings.AreDefaultContextMenusEnabled=false;
                browser.Settings.AreBrowserAcceleratorKeysEnabled=false;
                browser.Settings.IsStatusBarEnabled=false;
                browser.Settings.IsZoomControlEnabled=false;
                browser.Settings.AreHostObjectsAllowed=false;
                browser.Settings.AreDefaultScriptDialogsEnabled=false;
                browser.NavigationStarting+=(sender,args)=>args.Cancel=args.Uri!=WebHome;
                browser.FrameNavigationStarting+=(sender,args)=>args.Cancel=true;
                browser.NewWindowRequested+=(sender,args)=>args.Handled=true;
                browser.PermissionRequested+=(sender,args)=>args.State=CoreWebView2PermissionState.Deny;
                browser.DownloadStarting+=(sender,args)=>args.Cancel=true;
                browser.SetVirtualHostNameToFolderMapping("lumenvpn.app.invalid",Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"web"),CoreWebView2HostResourceAccessKind.Deny);
                browser.WebMessageReceived+=OnWebMessage;
                browser.Navigate(WebHome);
            } catch {
                if(closing)return;
                if(web!=null)web.Dispose();
                if(webSmoke)return;
                MessageBox.Show(this,"Lumen VPN needs the Microsoft Edge WebView2 Runtime and the complete app folder. Install WebView2 or reinstall Lumen VPN.","Lumen VPN");
                quit=true;Close();
            }
        }
        private string smokeProfile;
        internal async Task<bool> CaptureWeb(string folder,bool latencyCheck=false) {
            webSmoke=true;model.UpdateHours=0;smokeProfile=Path.Combine(folder,"webview-smoke-profile");Show();
            var deadline=DateTime.UtcNow.AddSeconds(18);
            while(!webReady && !IsDisposed && DateTime.UtcNow<deadline)await Task.Delay(100);
            if(!webReady)return false;
            var browser=web.CoreWebView2;
            if(latencyCheck) {
                await browser.ExecuteScriptAsync("document.querySelector('nav [data-page=configs]').click()");
                await Task.Delay(200);
                await browser.ExecuteScriptAsync("document.querySelector('#test').click()");
                await Task.Delay(150);
                var finished=DateTime.UtcNow.AddSeconds(100);
                while(busy && DateTime.UtcNow<finished)await Task.Delay(100);
                await Task.Delay(200);
                var rows=await browser.ExecuteScriptAsync("Array.from(document.querySelectorAll('#server-list .latency'),item=>item.textContent)");
                File.WriteAllText(Path.Combine(folder,"latency-statuses.json"),rows);
                return !busy && sort==1 && delays.Count>0 && rows.Contains(" ms");
            }
            var steps=new[]{"home","configs","settings"};
            foreach(var step in steps) {
                await browser.ExecuteScriptAsync("document.querySelector('[data-page="+step+"]').click()");
                await Task.Delay(300);
                using(var file=File.Create(Path.Combine(folder,"LumenVPN-Web-"+step+".png")))await browser.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,file);
            }
            var test=await browser.ExecuteScriptAsync("({title:document.title,settings:!document.querySelector('#settings').hidden,dark:document.querySelector('[data-theme-choice=Dark]') !== null,killSwitch:document.querySelector('#kill-switch') !== null,font:document.fonts.check('14px Inter')})");
            await browser.ExecuteScriptAsync("document.querySelector('[data-page=configs]').click()");
            await Task.Delay(160);
            await browser.ExecuteScriptAsync("Array.from(document.querySelectorAll('#feed-tabs button')).find(button=>button.textContent==='West').click()");
            await Task.Delay(160);
            var scoped=await browser.ExecuteScriptAsync("document.querySelectorAll('#server-list .server').length === 1 && document.querySelector('#server-list').textContent.includes('Lisbon')");
            await browser.ExecuteScriptAsync("document.querySelector('[data-page=settings]').click();document.querySelector('[data-theme-choice=Dark]').click();document.querySelector('[data-finish=matte]').click()");
            await Task.Delay(200);
            var style=await browser.ExecuteScriptAsync("document.documentElement.dataset.theme==='dark' && document.documentElement.dataset.finish==='matte'");
            using(var file=File.Create(Path.Combine(folder,"LumenVPN-Web-matte.png")))await browser.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,file);
            return test.Contains("\"settings\":true") && test.Contains("\"dark\":true") && test.Contains("\"killSwitch\":true") && test.Contains("\"font\":true") && scoped=="true" && style=="true";
        }
        private void SendWeb() {
            if(!webReady || closing || web==null || web.IsDisposed)return;
            var selection=active??Selected();long delay;
            string selectedDelay=selection!=null && delays.TryGetValue(selection.Key,out delay)&&delay>=0?delay+" ms":null;
            var profileCounts=model.Profiles.ToLookup(item=>item.Feed);
            var groups=model.Feeds.Select(feed=>new {
                id=feed.Id,name=feed.Name,count=profileCounts[feed.Id].Count(),updated=feed.Updated,
                error=feedFailures.ContainsKey(feed.Id),refreshing=refreshingFeed==feed.Id
            }).ToArray();
            var source=model.Profiles.Where(item=>page=="Servers" && (feedScope==null || (item.Feed??"")==feedScope));
            var sorted=sort==1?Latency.Order(source,delays):source.OrderByDescending(item=>item.Star).ThenBy(item=>item.Label);
            var items=sorted.Select(item=>new {
                id=item.Key,name=item.Label,source=SourceName(item),type=Profiles.Get(item.Outbound,"type"),favorite=item.Star,selected=item.Key==model.Selected,
                latency=delays.ContainsKey(item.Key)?(long?)delays[item.Key]:null
            }).ToArray();
            var snapshot=new {
                page,status,busy,measuring,feedBusy,connected=core!=null || stayConnected,message=notice.Text,theme=model.Theme,dark,matte=model.Matte,
                accent=ColorTranslator.ToHtml(Accent),ink=ColorTranslator.ToHtml(Ink),accessibleAccent=ColorTranslator.ToHtml(Teal), ready=File.Exists(Core.Binary),
                active=selection==null?null:selection.Label,latency=selectedDelay,
                up=totals==null?null:SizeOf(upSpeed)+"/s",down=totals==null?null:SizeOf(downSpeed)+"/s",
                uptime=clock==null?null:clock.Elapsed.ToString(@"hh\:mm\:ss"),scope=feedScope,sort,groups,items,events=events.ToArray(),
                port=model.Port,probe=model.Probe,refresh=model.UpdateHours,reconnect=model.Reconnect,tray=model.Tray,version=Core.Version,
                bundled=Core.IsBundled,bypass=model.BypassEnabled,tunnel=core!=null?core.IsTunnel:model.Tunnel,killSwitch=model.KillSwitch,killSwitchActive=killSwitch!=null && killSwitch.Alive && model.KillSwitch,appVersion=Program.Version,
                bypassApps=page=="Settings"?model.BypassApps:null,bypassDomains=page=="Settings"?model.BypassDomains:null
            };
            web.CoreWebView2.PostWebMessageAsJson(Data.Json().Serialize(snapshot));
        }
        private async void OnWebMessage(object sender,CoreWebView2WebMessageReceivedEventArgs args) {
            if(closing || args.Source!=WebHome)return;
            try {
                var json=args.WebMessageAsJson;
                if(json.Length>Data.Limit)return;
                var message=Data.Json().Deserialize<Dictionary<string,object>>(json);
                var command=Profiles.Get(message,"action");var id=Profiles.Get(message,"id");var value=Profiles.Get(message,"value");
                switch(command) {
                    case "ready":webReady=true;SendWeb();break;
                    case "page":
                        if(new[]{"Dashboard","Servers","Subscriptions","Diagnostics","Settings"}.Contains(value))ShowPage(value);
                        break;
                    case "scope":
                        if(id!="all" && id!="" && !model.Feeds.Any(feed=>feed.Id==id))return;
                        feedScope=id=="all"?null:id;ShowPage("Servers");break;
                    case "toggle":await Toggle();break;
                    case "test":
                        if(measuring){operation.Cancel();return;}
                        await TestRoutes(model.Profiles.Where(item=>feedScope==null || (item.Feed??"")==feedScope).ToArray(),true);
                        break;
                    case "test-one":
                        var route=model.Profiles.FirstOrDefault(item=>item.Key==id);if(route!=null)await TestRoutes(new[]{route});
                        break;
                    case "latency-sort":sort=1;SendWeb();break;
                    case "use":
                        var selected=model.Profiles.FirstOrDefault(item=>item.Key==id);
                        if(selected==null || busy)return;
                        var previous=model.Selected;model.Selected=id;
                        if(!SaveWeb()){model.Selected=previous;return;}
                        if((core!=null || stayConnected) && (active==null || active.Key!=id))await Connect(selected,false);else Report("Server selected.");
                        break;
                    case "favorite":
                        var favorite=model.Profiles.FirstOrDefault(item=>item.Key==id);
                        if(favorite!=null){favorite.Star=!favorite.Star;if(!SaveWeb())favorite.Star=!favorite.Star;SendWeb();}
                        break;
                    case "rename":
                        var renamed=model.Profiles.FirstOrDefault(item=>item.Key==id);
                        if(renamed!=null){var alias=renamed.Alias;renamed.Alias=Profiles.Clean(value);if(!SaveWeb())renamed.Alias=alias;SendWeb();}
                        break;
                    case "remove-profile":
                        var deleted=model.Profiles.FirstOrDefault(item=>item.Key==id);
                        if(deleted==null || busy || feedBusy || (active!=null && active.Key==id)){Report("Disconnect or wait for the current operation before removing this profile.",true);return;}
                        var savedProfiles=model.Profiles;var oldSelection=model.Selected;
                        model.Profiles=savedProfiles.Where(item=>item.Key!=id).ToList();
                        if(model.Selected==id)model.Selected=model.Profiles.Select(item=>item.Key).FirstOrDefault();
                        if(!SaveWeb()){model.Profiles=savedProfiles;model.Selected=oldSelection;return;}
                        Report("Profile removed.");break;
                    case "add-feed":
                    case "save-feed":
                        await SaveSubscription(command=="add-feed" || String.IsNullOrEmpty(id)?null:id,value,Profiles.Get(message,"name"));
                        break;
                    case "edit-feed":
                        var editable=model.Feeds.FirstOrDefault(feed=>feed.Id==id);
                        if(editable!=null && !busy && !feedBusy)
                            SendWebEvent(new { kind="feed-edit",id=editable.Id,name=editable.Name,url=editable.Url });
                        break;
                    case "update-feed":
                        var target=model.Feeds.FirstOrDefault(feed=>feed.Id==id);
                        if(target!=null)await RefreshFeed(target,false,false);
                        break;
                    case "delete-feed":
                        var removed=model.Feeds.FirstOrDefault(feed=>feed.Id==id);
                        if(removed==null || busy || feedBusy)return;
                        if(active!=null && active.Feed==id){Report("Disconnect before removing the active subscription.",true);return;}
                        var savedFeeds=model.Feeds;var savedItems=model.Profiles;var savedSelection=model.Selected;
                        model.Feeds=savedFeeds.Where(feed=>feed.Id!=id).ToList();model.Profiles=savedItems.Where(item=>item.Feed!=id).ToList();
                        if(Selected()==null)model.Selected=model.Profiles.Select(item=>item.Key).FirstOrDefault();
                        if(!SaveWeb()){model.Feeds=savedFeeds;model.Profiles=savedItems;model.Selected=savedSelection;SendWeb();return;}
                        if(feedScope==id)feedScope=null;
                        feedFailures.Remove(id);lastAttempt.Remove(id);Report("Subscription removed.");break;
                    case "import":await Import(()=>Profiles.Parse(value));break;
                    case "open-profiles":
                        using(var open=new OpenFileDialog {Filter="Profile text and JSON|*.txt;*.json|All files|*.*",Multiselect=true})
                            if(open.ShowDialog(this)==DialogResult.OK)ImportFiles(open.FileNames);
                        break;
                    case "theme":
                        if(new[]{"Light","Dark","System"}.Contains(value))SetWebAppearance(value,model.Matte,model.AccentRgb);
                        break;
                    case "matte":SetWebAppearance(model.Theme,value=="true",model.AccentRgb);break;
                    case "accent":
                        int rgb;
                        if(value.Length==7 && value[0]=='#' && Int32.TryParse(value.Substring(1),NumberStyles.HexNumber,CultureInfo.InvariantCulture,out rgb))
                            SetWebAppearance(model.Theme,model.Matte,rgb);
                        break;
                    case "download-core":await InstallCore(null);break;
                    case "open-core":
                        using(var dialog=new OpenFileDialog {Filter="Official sing-box ZIP|*.zip"})
                            if(dialog.ShowDialog(this)==DialogResult.OK)await InstallCore(dialog.FileName);
                        break;
                    case "network":SaveWebNetwork(message);break;
                    case "bypass-toggle":await SetBypass(value=="true");break;
                    case "tunnel-mode":await SetTunnel(value=="true");break;
                    case "kill-switch":await SetKillSwitch(value=="true");break;
                    case "bypass-app-list":await RefreshBypassApps();break;
                    case "bypass-app":await ChangeBypassApp(value,id=="enable");break;
                    case "bypass-domain":await ChangeBypassDomain(value);break;
                    case "bypass-remove":await ChangeBypassEntries(false,new[]{value},true);break;
                    case "recover":
                        if(core!=null || stayConnected || busy){Report("Disconnect first.",true);return;}
                        Report(Proxy.Recover()?"External settings were left untouched.":"No pending proxy recovery remains.");break;
                    case "export":
                        using(var save=new SaveFileDialog {Filter="Text files|*.txt",FileName="LumenVPN-diagnostics.txt"})
                            if(save.ShowDialog(this)==DialogResult.OK){File.WriteAllLines(save.FileName,events);Report("Sanitized diagnostics exported.");}
                        break;
                }
            } catch(FormatException){Report("Enter a valid HTTPS URL or supported profile.",true);}
            catch(Exception){Report("Lumen VPN could not complete the requested action.",true);}
        }
        private bool SaveWeb(){return webSmoke || Save();}
        private void SetWebAppearance(string mode,bool matte,int rgb) {
            var oldTheme=model.Theme;var oldMatte=model.Matte;var oldRgb=model.AccentRgb;
            model.Theme=mode;model.Matte=matte;model.AccentRgb=rgb;
            if(!SaveWeb()){model.Theme=oldTheme;model.Matte=oldMatte;model.AccentRgb=oldRgb;}
            ApplyTheme();SendWeb();
        }
        private void SaveWebNetwork(Dictionary<string,object> message) {
            if(busy || core!=null || stayConnected){Report("Disconnect before changing network settings.",true);return;}
            int port,interval;var probe=Http.Https(Profiles.Get(message,"probe"));
            if(probe.IsLoopback || !Int32.TryParse(Profiles.Get(message,"port"),out port) || port<1024 || port>65535 || !Int32.TryParse(Profiles.Get(message,"refresh"),out interval) || interval<0 || interval>720){Report("Use port 1024–65535 and refresh 0–720 hours.",true);return;}
            model.Port=port;model.UpdateHours=interval;model.Probe=probe.AbsoluteUri;model.Reconnect=Profiles.Get(message,"reconnect")=="true";model.Tray=Profiles.Get(message,"tray")=="true";
            if(SaveWeb())Report("Network settings saved.");
        }
    }
}
