using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace LumenVPN {
    internal sealed partial class Window {
        private string filter="";
        private string feedScope;
        private int sort;
        private bool measuring;
        private Action refreshLatencyList;
        private string SourceName(Profile profile) {var feed=model.Feeds.FirstOrDefault(item=>item.Id==profile.Feed);return feed==null?"Manual":feed.Name;}
        private void Servers(Panel body) {
            if(!String.IsNullOrEmpty(feedScope) && !model.Feeds.Any(feed=>feed.Id==feedScope))feedScope=null;
            var sources=new FlowLayoutPanel {FlowDirection=FlowDirection.LeftToRight,WrapContents=false,AutoScroll=true,BackColor=Color.Transparent};
            Put(body,sources,22,102,Math.Max(520,body.Width-44),54);sources.Anchor=AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Right;
            foreach(var group in new[]{new Feed {Name="All"},new Feed {Id="",Name="Manual"}}.Concat(model.Feeds)) {
                var label=group.Name;
                if(label.Length>18)label=label.Substring(0,17)+"…";
                var tab=Action(label,()=>{feedScope=group.Id;filter="";ShowPage("Servers");},feedScope==group.Id);
                tab.AccessibleName=group.Name;tab.Width=Math.Max(61,TextRenderer.MeasureText(label,tab.Font).Width+22);tab.Height=32;tab.Margin=new Padding(0,3,7,2);
                sources.Controls.Add(tab);
            }
            var card=Card(body,159,407);
            var search=Field(filter);Put(card,search,15,19,205,32);search.AccessibleName="Search configs";
            var order=new ComboBox {DropDownStyle=ComboBoxStyle.DropDownList,BackColor=Surface,ForeColor=TextColor};order.Items.AddRange(new object[]{"Name","Latency","Protocol","Subscription"});order.SelectedIndex=sort;Put(card,order,224,17,120,30);
            Put(card,Action("Subscriptions",()=>ShowPage("Subscriptions")),355,14,140,34);
            var addMenu=new ContextMenuStrip {BackColor=Surface,ForeColor=TextColor};
            body.Disposed+=(sender,args)=>addMenu.Dispose();
            addMenu.Items.Add("Add subscription",null,async (sender,args)=>await AddSubscription());
            addMenu.Items.Add("Import from clipboard",null,async (sender,args)=>{
                string clipboard;
                try {clipboard=Clipboard.GetText();} catch {Report("Could not read the clipboard.",true);return;}
                if(String.IsNullOrWhiteSpace(clipboard)){Report("The clipboard has no profile text.",true);return;}
                Uri url;
                if(Uri.TryCreate(clipboard.Trim(),UriKind.Absolute,out url) && url.Scheme=="https")await AddSubscription(clipboard.Trim());
                else await Import(()=>Profiles.Parse(clipboard));
            });
            addMenu.Items.Add("Paste or enter config",null,(sender,args)=>ImportDialog());
            addMenu.Items.Add("Open local file",null,(sender,args)=>{
                using(var open=new OpenFileDialog {Filter="Profile text and JSON|*.txt;*.json|All files|*.*",Multiselect=true}) if(open.ShowDialog(this)==DialogResult.OK)ImportFiles(open.FileNames);
            });
            Button plus=null;
            plus=Action("+",()=>addMenu.Show(plus,new Point(0,plus.Height+3)),true);plus.AccessibleName="Add config";plus.Font=new Font("Segoe UI",18,FontStyle.Bold);
            Put(body,plus,Math.Max(500,body.Width-76),38,50,48);plus.Anchor=AnchorStyles.Top|AnchorStyles.Right;
            var list=new ListBox {DrawMode=DrawMode.OwnerDrawFixed,ItemHeight=66,IntegralHeight=false,BackColor=Rail,ForeColor=TextColor,BorderStyle=BorderStyle.None,AllowDrop=true,DisplayMember="Label",AccessibleName="Connection profiles"};
            List<Profile> shown=new List<Profile>();
            Func<Profile> current=()=>list.SelectedItem as Profile;
            var titleFont=new Font("Segoe UI",11,FontStyle.Bold);var smallFont=new Font("Segoe UI",9);
            list.Disposed+=(sender,args)=>{titleFont.Dispose();smallFont.Dispose();};
            list.DrawItem+=(sender,args)=>{
                if(args.Index<0 || args.Index>=list.Items.Count)return;
                var item=(Profile)list.Items[args.Index];long delay;
                bool tested=delays.TryGetValue(item.Key,out delay),chosen=item.Key==model.Selected;
                var result=tested?(delay==Latency.Timeout?"Timeout":delay<0?"Failed":delay+" ms"):chosen?"Selected":"Untested";
                var area=new Rectangle(args.Bounds.X,args.Bounds.Y+2,args.Bounds.Width-3,args.Bounds.Height-7);
                args.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
                using(var path=Rounded(area,12))using(var fill=new SolidBrush((args.State&DrawItemState.Selected)!=0?SelectedFill:Surface))args.Graphics.FillPath(fill,path);
                var flags=TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix;
                TextRenderer.DrawText(args.Graphics,Profiles.Get(item.Outbound,"type").ToUpperInvariant(),smallFont,new Rectangle(area.X+11,area.Y+2,84,area.Height-4),Teal,flags);
                TextRenderer.DrawText(args.Graphics,(item.Star?"★  ":"")+item.Label,titleFont,new Rectangle(area.X+93,area.Y+4,area.Width-190,25),TextColor,flags);
                TextRenderer.DrawText(args.Graphics,SourceName(item),smallFont,new Rectangle(area.X+93,area.Y+29,area.Width-190,22),Muted,flags);
                TextRenderer.DrawText(args.Graphics,result,smallFont,new Rectangle(area.Right-91,area.Y+2,77,area.Height-4),tested?(delay<0?Red:Teal):Muted,flags|TextFormatFlags.Right);
                args.DrawFocusRectangle();
            };
            var empty=Action("No configs yet · Add a subscription",async ()=>await AddSubscription());
            Put(card,empty,25,149,318,51);
            Action refill=()=>{
                var prior=current(); int topItem=list.Items.Count>0?list.TopIndex:0;
                var source=model.Profiles.Where(item=>(feedScope==null || (item.Feed??"")==feedScope) && (item.Label+" "+SourceName(item)+" "+Profiles.Get(item.Outbound,"type")).IndexOf(filter,StringComparison.OrdinalIgnoreCase)>=0);
                shown=(sort==1?Latency.Order(source,delays):sort==2?source.OrderBy(item=>Profiles.Get(item.Outbound,"type")).ThenBy(item=>item.Label):sort==3?source.OrderBy(SourceName).ThenBy(item=>item.Label):source.OrderByDescending(item=>item.Star).ThenBy(item=>item.Label)).ToList();
                list.BeginUpdate();list.Items.Clear();list.Items.AddRange(shown.Cast<object>().ToArray());
                int index=shown.FindIndex(item=>item.Key==(prior==null?model.Selected:prior.Key));if(index>=0)list.SelectedIndex=index;
                if(list.Items.Count>0)list.TopIndex=Math.Min(topItem,list.Items.Count-1);
                list.EndUpdate();list.Invalidate();empty.Visible=model.Profiles.Count==0;list.Visible=!empty.Visible;
            };
            search.TextChanged+=(o,e)=>{filter=search.Text;refill();};order.SelectedIndexChanged+=(o,e)=>{sort=order.SelectedIndex;refill();};
            Put(card,list,15,58,card.Width-30,240);list.Anchor=AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Right;
            foreach(var target in new Control[]{list,card,empty}) {
                target.AllowDrop=true;
                target.DragEnter+=(o,e)=>{if(e.Data.GetDataPresent(DataFormats.FileDrop))e.Effect=DragDropEffects.Copy;};
                target.DragDrop+=(o,e)=>{var paths=e.Data.GetData(DataFormats.FileDrop) as string[];if(paths!=null)ImportFiles(paths);};
            }
            Action choose=async ()=>{
                var item=current();if(item==null || busy || (item.Key==model.Selected && (active==null || active.Key==item.Key)))return;
                var previous=model.Selected;model.Selected=item.Key;if(!Save()){model.Selected=previous;return;}refill();
                if(core!=null || stayConnected)await Connect(item,false);else Report("Server selected.");
            };
            list.DoubleClick+=(o,e)=>choose();
            list.KeyDown+=(sender,args)=>{if(args.KeyCode==Keys.Enter){args.SuppressKeyPress=true;choose();}};
            Put(card,Action("Use config",choose,true),15,312,96,39);
            Put(card,Action("Test one",async ()=>{var item=current();if(item!=null)await TestRoutes(new[]{item});}),118,312,75,39);
            var test=Action("Test servers",async ()=>{
                if(measuring){operation.Cancel();return;}
                var items=feedScope==null?shown:model.Profiles.Where(item=>(item.Feed??"")==feedScope).ToList();
                if(feedScope!=null) {filter="";search.Text=""; }
                await TestRoutes(items.ToArray(),true);
            });Put(card,test,200,312,118,39);
            refreshLatencyList=()=>{
                test.Text=measuring?"Cancel test":"Test servers";
                if(order.SelectedIndex!=sort)order.SelectedIndex=sort;else refill();
            };
            body.Disposed+=(sender,args)=>refreshLatencyList=null;
            test.Text=measuring?"Cancel test":"Test servers";
            Put(card,Action("Favorite",()=>{var item=current();if(item==null)return;item.Star=!item.Star;Save();refill();}),325,312,78,39);
            var moreMenu=new ContextMenuStrip {BackColor=Surface,ForeColor=TextColor};body.Disposed+=(sender,args)=>moreMenu.Dispose();
            moreMenu.Items.Add("Rename",null,(sender,args)=>{var item=current();if(item==null)return;var alias=Prompt("Rename server","Enter a local alias, or leave it blank to reset.",item.Alias??"");if(alias==null)return;item.Alias=Profiles.Clean(alias);Save();refill();});
            moreMenu.Items.Add("Remove",null,(sender,args)=>{
                var item=current();if(item==null || busy)return;
                if(active!=null && item.Key==active.Key){Report("Disconnect before removing the active profile.",true);return;}
                model.Profiles.Remove(item);if(model.Selected==item.Key)model.Selected=model.Profiles.FirstOrDefault()==null?null:model.Profiles[0].Key;Save();refill();
            });
            moreMenu.Items.Add("Technical details",null,(sender,args)=>{
                var item=current();if(item!=null)MessageBox.Show(this,"Protocol: "+Profiles.Get(item.Outbound,"type")+"\nEndpoint: "+Profiles.Get(item.Outbound,"server")+":"+Profiles.Get(item.Outbound,"server_port")+"\nTLS: "+(item.Outbound.ContainsKey("tls")?"Configured":"Not configured"),item.Label);
            });
            moreMenu.Items.Add("Use fastest tested config",null,(sender,args)=>{
                var fastest=shown.Where(item=>delays.ContainsKey(item.Key) && delays[item.Key]>=0).OrderBy(item=>delays[item.Key]).FirstOrDefault();
                if(fastest==null){Report("Run Test servers first. No successful test is available yet.",true);return;}
                list.SelectedItem=fastest;choose();
            });
            Button more=null;more=Action("More  ⋯",()=>moreMenu.Show(more,new Point(0,more.Height)));Put(card,more,410,312,95,39);
            Put(card,LabelOf("Latency is measured over HTTPS through each config.",9,Muted),18,366,450,22);
            refill();
        }
        private async Task TestRoutes(Profile[] items,bool autoSort=false) {
            if(items.Length==0){Report("There are no matching configs to test.",true);return;}
            if(feedBusy){Report("Wait for the subscription update to finish.",true);return;}
            if(!Begin())return;
            try {
                if(!File.Exists(Core.Binary)){Report("Install the verified core from Settings first.",true);return;}
                var token=operation.Token;var uri=Http.Https(model.Probe);
                await Task.Run(()=>Core.Verify(Core.Binary),token);
                if(autoSort)sort=1;
                measuring=true;int completed=0,passed=0;
                var redraw=Stopwatch.StartNew();
                notice.Text="Testing "+items.Length+" configs over HTTPS…";
                if(refreshLatencyList!=null)refreshLatencyList();
                await Latency.Measure(Core.Binary,items,uri,(item,delay)=>{
                    delays[item.Key]=delay;completed++;if(delay>=0)passed++;
                    notice.Text="HTTPS latency · "+completed+"/"+items.Length+" tested · "+passed+" reachable";
                    SendWeb();
                    if(redraw.ElapsedMilliseconds>=300 && refreshLatencyList!=null){refreshLatencyList();redraw.Restart();}
                },token);
                Report("HTTPS test complete: "+passed+"/"+items.Length+" reachable."+ (autoSort?" Sorted by latency.":""),passed==0);
            } catch(OperationCanceledException){Report("Latency test canceled. Available results were kept.");}
            catch{Report("Could not run latency tests. Check the verified core and HTTPS probe.",true);}
            finally {measuring=false;if(!closing && refreshLatencyList!=null)refreshLatencyList();End();}
        }
        private string Prompt(string title,string hint,string value="",bool secret=false,bool multiline=false) {
            using(var dialog=new Form {Text=title,BackColor=Rail,ForeColor=TextColor,ClientSize=new Size(520,multiline?305:165),FormBorderStyle=FormBorderStyle.FixedDialog,StartPosition=FormStartPosition.CenterParent,MinimizeBox=false,MaximizeBox=false,ShowInTaskbar=false,Font=Font}) {
                Put(dialog,LabelOf(hint,10,Muted),17,17,480,42);
                var box=Field(value,secret);box.Multiline=multiline;box.ScrollBars=multiline?ScrollBars.Vertical:ScrollBars.None;box.MaxLength=Data.Limit;
                Put(dialog,box,17,59,482,multiline?181:28);
                var confirm=Action("Continue",()=>dialog.DialogResult=DialogResult.OK,true);Put(dialog,confirm,386,dialog.ClientSize.Height-49,113,33);dialog.AcceptButton=confirm;
                var cancel=Action("Cancel",()=>dialog.DialogResult=DialogResult.Cancel);Put(dialog,cancel,283,dialog.ClientSize.Height-49,94,33);dialog.CancelButton=cancel;
                return dialog.ShowDialog(this)==DialogResult.OK?box.Text:null;
            }
        }
        private async void ImportDialog() {
            var text=Prompt("Import profiles","Paste one or more supported URI links, base64 or sing-box JSON.",multiline:true);
            if(text!=null)await Import(()=>Profiles.Parse(text));
        }
        private async void ImportFiles(string[] paths) {
            await Import(()=>{
                if(paths.Length>30)throw new FormatException();
                var collection=new List<Profile>();
                foreach(var path in paths){using(var file=File.OpenRead(path))collection.AddRange(Profiles.Parse(Data.Text(file)));if(collection.Count>5000)throw new FormatException();}
                return collection;
            });
        }
        private async Task Import(Func<List<Profile>> read) {
            if(!Begin())return;
            try {
                var added=await Task.Run(read,operation.Token);operation.Token.ThrowIfCancellationRequested();int before=model.Profiles.Count;
                var previous=model.Profiles; var selection=model.Selected;
                model.Profiles=Profiles.Merge(previous,added,null);if(model.Profiles.Count>10000){model.Profiles=previous;throw new FormatException();}
                if(Selected()==null)model.Selected=model.Profiles[0].Key;
                if(!SaveWeb()){model.Profiles=previous;model.Selected=selection;return;}
                feedScope=null;filter="";
                ShowPage("Servers");Report((model.Profiles.Count-before)+" new profiles imported. Duplicates skipped.");
            } catch(OperationCanceledException){} catch{Report("Import failed. Check the file size, syntax and supported protocol options.",true);} finally{End();}
        }
    }
}
