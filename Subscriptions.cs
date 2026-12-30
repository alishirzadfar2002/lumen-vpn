using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace LumenVPN {
    internal sealed partial class Window {
        private readonly Dictionary<string,DateTime> lastAttempt=new Dictionary<string,DateTime>();
        private string refreshingFeed;
        private void SendWebEvent(object data) {
            if(webReady && !closing && web!=null && !web.IsDisposed)
                web.CoreWebView2.PostWebMessageAsJson(Data.Json().Serialize(data));
        }

        private async Task SaveSubscription(string id,string input,string title) {
            string error=null;
            Uri address=null;
            var existing=id==null?null:model.Feeds.FirstOrDefault(feed=>feed.Id==id);
            if(busy || feedBusy)error="Wait for the current operation to finish and try again.";
            else if(id!=null && existing==null)error="This subscription no longer exists.";
            else {
                try {if(input.Length<=8192)address=Http.Https(input.Trim());}
                catch(FormatException) {}
                if(address==null)error="Enter a valid HTTPS subscription link.";
                else if(model.Feeds.Any(feed=>feed.Id!=id && feed.Url==address.AbsoluteUri))error="This subscription is already in your library.";
                else if(existing==null && model.Feeds.Count>=40)error="Your library can hold up to 40 subscriptions.";
            }
            if(error!=null){SendWebEvent(new {kind="feed-result",ok=false,message=error});return;}
            var name=Profiles.Clean(title);
            if(name.Length==0)name=address.IdnHost;
            bool saved=false;
            if(existing!=null && existing.Url==address.AbsoluteUri) {
                var previous=existing.Name;existing.Name=name;
                saved=SaveWeb();
                if(saved)Report("Subscription updated.");
                else {existing.Name=previous;SendWeb();error="Could not save your changes. Try again.";}
            } else {
                var candidate=new Feed {Id=id??Guid.NewGuid().ToString("N"),Name=name,Url=address.AbsoluteUri};
                saved=await RefreshFeed(candidate,existing==null,false,existing);
                if(saved) {
                    if(existing==null){feedScope=candidate.Id;filter="";ShowPage("Servers");}
                } else error=notice.Text;
            }
            SendWebEvent(new {kind="feed-result",ok=saved,message=error??""});
        }
        private async Task AddSubscription(string suppliedUrl=null) {
            if(feedBusy || busy)return;
            using(var dialog=new Form {Text="Add subscription",BackColor=Rail,ForeColor=TextColor,ClientSize=new System.Drawing.Size(500,269),FormBorderStyle=FormBorderStyle.FixedDialog,StartPosition=FormStartPosition.CenterParent,MinimizeBox=false,MaximizeBox=false,ShowInTaskbar=false,Font=Font}) {
                Put(dialog,LabelOf("Add subscription",19,TextColor,true),19,15,455,40);
                Put(dialog,LabelOf("Name (optional)",9,Muted),22,65,440,22);
                var title=Field();title.AccessibleName="Subscription name";title.MaxLength=100;Put(dialog,title,22,87,456,27);
                Put(dialog,LabelOf("HTTPS subscription URL · stored encrypted",9,Muted),22,124,445,22);
                var address=Field(suppliedUrl??"");address.AccessibleName="Subscription HTTPS URL";address.MaxLength=8192;Put(dialog,address,22,147,456,27);
                var error=LabelOf("",9,Red);Put(dialog,error,22,182,450,25);
                Uri url=null;
                var add=Action("Add subscription",()=>{
                    try {url=Http.Https(address.Text.Trim());} catch(FormatException){error.Text="Enter a valid HTTPS subscription URL.";return;}
                    if(model.Feeds.Any(item=>item.Url==url.AbsoluteUri)){error.Text="This subscription is already registered.";return;}
                    if(model.Feeds.Count>=40){error.Text="The maximum of 40 subscriptions has been reached.";return;}
                    dialog.DialogResult=DialogResult.OK;
                },true);Put(dialog,add,322,217,156,36);dialog.AcceptButton=add;
                var cancel=Action("Cancel",()=>dialog.DialogResult=DialogResult.Cancel);Put(dialog,cancel,225,217,88,36);dialog.CancelButton=cancel;
                dialog.ActiveControl=suppliedUrl==null?address:title;
                if(dialog.ShowDialog(this)!=DialogResult.OK)return;
                var name=Profiles.Clean(title.Text);if(name.Length==0)name=url.IdnHost;
                var candidate=new Feed {Id=Guid.NewGuid().ToString("N"),Name=name,Url=url.AbsoluteUri};
                if(await RefreshFeed(candidate,true,false)){
                    filter="";feedScope=candidate.Id;ShowPage("Servers");
                }
            }
        }
        private void Subscriptions(Panel body) {
            var card=Card(body,110,385);
            var list=new ListView {View=View.Details,FullRowSelect=true,HideSelection=false,MultiSelect=false,BackColor=Back,ForeColor=TextColor,BorderStyle=BorderStyle.None};
            list.Columns.Add("Source",140);list.Columns.Add("Servers",65);list.Columns.Add("Last refreshed",149);list.Columns.Add("Status",132);
            foreach(var feed in model.Feeds) {
                DateTime date;var stamp=DateTime.TryParse(feed.Updated,CultureInfo.InvariantCulture,DateTimeStyles.RoundtripKind,out date)?date.ToLocalTime().ToString("g"):"—";
                var item=new ListViewItem(new[]{feed.Name,model.Profiles.Count(profile=>profile.Feed==feed.Id).ToString(),stamp,feedFailures.ContainsKey(feed.Id)?feedFailures[feed.Id]:"Ready"});item.Tag=feed;list.Items.Add(item);
            }
            Put(card,list,15,17,card.Width-30,282);list.Anchor=AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Right;
            Func<Feed> current=()=>list.SelectedItems.Count==0?null:(Feed)list.SelectedItems[0].Tag;
            Put(card,Action("Add subscription",async ()=>await AddSubscription(),true),15,320,146,40);
            Put(card,Action("Update selected",async ()=>{var feed=current();if(feed!=null)await RefreshFeed(feed,false,false);}),170,320,138,40);
            Put(card,Action("Remove",()=>{
                var feed=current();if(feed==null || feedBusy || busy)return;
                if(active!=null && active.Feed==feed.Id){Report("Disconnect before removing the active subscription.",true);return;}
                if(feedScope==feed.Id)feedScope=null;
                model.Feeds.Remove(feed);model.Profiles.RemoveAll(item=>item.Feed==feed.Id);if(Selected()==null)model.Selected=model.Profiles.Select(item=>item.Key).FirstOrDefault();Save();RefreshPage("Subscriptions");
            }),317,320,83,40);
            Put(card,Action("Test servers",async ()=>{
                var feed=current();
                if(feed==null){Report("Select a subscription to test its servers.",true);return;}
                if(busy || feedBusy)return;
                feedScope=feed.Id;filter="";sort=1;ShowPage("Servers");
                await TestRoutes(model.Profiles.Where(item=>item.Feed==feed.Id).ToArray(),true);
            }),408,320,116,40);
            Put(body,Action("‹  Configs",()=>ShowPage("Servers")),433,43,119,40);
            Put(body,LabelOf("Refresh uses the active proxy when connected.\nIf an update fails, saved configs are kept.",9,Muted),25,511,495,54);
        }
        private async Task<bool> RefreshFeed(Feed feed,bool add,bool automatic,Feed replace=null) {
            if(feedBusy || busy || closing)return false;
            feedBusy=true;refreshingFeed=feed.Id;lastAttempt[feed.Id]=DateTime.UtcNow;
            try {
                if(!automatic)Report("Downloading and validating subscription profiles…");
                var incoming=await Http.Feed(feed,lifetime.Token,core==null?-1:core.UpstreamPort);
                if(closing)return false;
                var previous=model.Profiles;var selection=model.Selected;var stamp=feed.Updated;
                var next=Profiles.Merge(previous,incoming,feed.Id);
                if(next.Count>10000)throw new FormatException();
                int position=replace==null?-1:model.Feeds.IndexOf(replace);
                model.Profiles=next;feed.Updated=DateTime.UtcNow.ToString("o");
                if(add)model.Feeds.Add(feed);
                if(position>=0)model.Feeds[position]=feed;
                if(Selected()==null)model.Selected=next.Select(item=>item.Key).FirstOrDefault();
                if(!SaveWeb()){
                    model.Profiles=previous;feed.Updated=stamp;model.Selected=selection;
                    if(add)model.Feeds.Remove(feed);
                    if(position>=0)model.Feeds[position]=replace;
                    return false;
                }
                feedFailures.Remove(feed.Id);
                if(!automatic)Report("Subscription refreshed: "+incoming.Count+" unique supported profiles.");
                return true;
            } catch(Exception error) {
                if(!closing){if(!add)feedFailures[feed.Id]="Refresh failed";Report(Http.FeedError(error),true);}
                return false;
            }
            finally {
                if(add && !model.Feeds.Contains(feed))lastAttempt.Remove(feed.Id);
                feedBusy=false;refreshingFeed=null;RefreshPage("Subscriptions");RefreshPage("Servers");UpdateDisplay();
            }
        }
        private async void AutoFeeds() {
            if(feedAuto || feedBusy || busy || closing || model.UpdateHours<=0)return;
            var now=DateTime.UtcNow;
            var due=model.Feeds.Where(feed=>{
                DateTime updated,last;
                return (!lastAttempt.TryGetValue(feed.Id,out last) || now-last>TimeSpan.FromMinutes(15)) && (!DateTime.TryParse(feed.Updated,CultureInfo.InvariantCulture,DateTimeStyles.RoundtripKind,out updated)||now-updated>=TimeSpan.FromHours(model.UpdateHours));
            }).ToArray();
            if(due.Length==0)return;
            feedAuto=true;
            try {foreach(var feed in due)if(model.Feeds.Contains(feed))await RefreshFeed(feed,false,true);} finally {feedAuto=false;}
        }
    }
}
