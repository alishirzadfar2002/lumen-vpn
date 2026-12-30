using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace LumenVPN {
    internal sealed partial class Window {
        private TextBox logBox;
        private Panel Card(Control body,int top,int height) {
            var card=new Canvas {BackColor=Color.Transparent};card.Paint+=(sender,args)=>PaintGlass(card,args.Graphics);
            Put(body,card,22,top,Math.Max(520,body.ClientSize.Width-44),height);card.Anchor=AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Right;
            return card;
        }
        private void Dashboard(Panel body) {
            Orbit(body,126);
            statusText=LabelOf("",28,TextColor,true);Center(body,statusText,267,58);
            var route=Card(body,343,66);
            detailText=LabelOf("",11,TextColor,true);Put(route,detailText,18,18,route.Width-133,31);
            detailText.TextAlign=ContentAlignment.MiddleLeft;detailText.Anchor=AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Right;
            var pick=Action("Configs  ›",()=>ShowPage("Servers"));Put(route,pick,route.Width-112,16,96,34);pick.Anchor=AnchorStyles.Top|AnchorStyles.Right;
            compactTraffic=LabelOf("",10,Muted);Center(body,compactTraffic,418,34);
            connect=Action("Connect",async ()=>await Toggle(),true);connect.Font=new Font("Segoe UI",14,FontStyle.Bold);Shape(connect,28);
            Put(body,connect,(body.Width-310)/2,472,310,56);connect.Anchor=AnchorStyles.Top;
            var details=Action("Traffic details  ›",()=>ShowPage("Statistics"));Put(body,details,(body.Width-156)/2,546,156,33);details.Anchor=AnchorStyles.Top;
        }
        private void Statistics(Panel body) {
            var card=Card(body,121,230);
            Put(card,LabelOf("SESSION TRAFFIC",10,Teal,true),22,22,300,31);
            sampleText=LabelOf("",19,TextColor,true);Put(card,sampleText,22,65,510,104);
            sessionText=LabelOf("",13,Muted,true);Put(card,sessionText,23,177,200,37);
            Put(body,LabelOf("Includes health checks. This is not a system-wide traffic counter.",10,Muted),29,372,510,52);
        }
        private void Settings(Panel body) {
            AppearanceSettings(body);
            var card=Card(body,326,362);
            Put(card,LabelOf("NETWORK & BACKGROUND",10,Teal,true),19,18,400,26);
            Put(card,LabelOf("Local proxy port",10,TextColor),20,57,180,27);var port=Field(model.Port.ToString());Put(card,port,207,57,130,28);
            Put(card,LabelOf("HTTPS health probe",10,TextColor),20,97,180,27);var probe=Field(model.Probe);Put(card,probe,207,97,card.Width-229,28);probe.Anchor=AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Right;
            Put(card,LabelOf("This HTTPS URL must return 204 through the selected server.",9,Muted),20,131,490,38);
            Put(card,LabelOf("Feed refresh (hours; 0 = off)",10,TextColor),20,178,185,29);var hours=Field(model.UpdateHours.ToString());Put(card,hours,207,178,130,28);
            var retry=new CheckBox {Text="Retry a dropped connection (up to 3 attempts)",Checked=model.Reconnect,ForeColor=TextColor};Put(card,retry,20,220,400,32);
            var trayBox=new CheckBox {Text="Minimize to the system tray",Checked=model.Tray,ForeColor=TextColor};Put(card,trayBox,20,258,400,32);
            Put(card,Action("Save settings",()=>{
                if(busy || core!=null || stayConnected){Report("Disconnect before changing network settings.",true);return;}
                int replacement,interval;
                if(!Int32.TryParse(port.Text,out replacement) || replacement<1024 || replacement>65535 || !Int32.TryParse(hours.Text,out interval) || interval<0 || interval>720){Report("Use port 1024–65535 and a refresh interval of 0–720 hours.",true);return;}
                try {Http.Https(probe.Text.Trim());} catch(FormatException){Report("Enter a valid HTTPS probe URL.",true);return;}
                model.Port=replacement;model.Probe=probe.Text.Trim();model.UpdateHours=interval;model.Tray=trayBox.Checked;model.Reconnect=retry.Checked;
                if(Save())Report("Settings saved.");
            },true),20,304,137,39);
            var engine=Card(body,706,128);
            Put(engine,LabelOf("SING-BOX  /  "+Core.Version+(File.Exists(Core.Binary)?"  ·  Installed":"  ·  Not installed"),10,Teal,true),19,18,500,26);
            Put(engine,Action("Download verified core",async ()=>await InstallCore(null),true),19,53,190,42);
            Put(engine,Action("Open official ZIP",async ()=>{
                using(var file=new OpenFileDialog {Filter="Official sing-box ZIP|*.zip"})
                    if(file.ShowDialog(this)==DialogResult.OK)await InstallCore(file.FileName);
            }),220,53,141,42);
            Put(engine,LabelOf("SHA-256 pinned",9,Muted),378,64,150,25);
        }
        private async Task InstallCore(string archive) {
            if(core!=null || stayConnected || !Begin())return;
            State("Installing core");Report(archive==null?"Downloading the pinned official sing-box archive…":"Verifying the selected sing-box archive…");
            try {
                var token=operation.Token;
                if(archive==null)await Core.Install(token);
                else await Task.Run(()=>{using(var file=File.OpenRead(archive))Core.InstallArchive(file,token);},token);
                Report("Core installed and SHA-256 verified.");
            } catch(Exception){Report(operation.IsCancellationRequested?"Core installation canceled.":"Core installation failed. Check GitHub access or select the exact official Windows amd64 ZIP.",true);}
            finally {State("Disconnected");End();RefreshPage("Settings");}
        }
        private void Diagnostics(Panel body) {
            var card=Card(body,117,426);
            Put(card,LabelOf("SANITIZED SESSION EVENTS",10,Teal,true),20,16,460,35);
            logBox=Field(String.Join(Environment.NewLine,events));logBox.Multiline=true;logBox.ReadOnly=true;logBox.ScrollBars=ScrollBars.Vertical;
            Put(card,logBox,20,59,card.Width-40,285);logBox.Anchor=AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Right;
            Put(card,Action("Export text",()=>{
                using(var dialog=new SaveFileDialog {Filter="Text files|*.txt",FileName="LumenVPN-diagnostics.txt"})
                    if(dialog.ShowDialog(this)==DialogResult.OK) {try {File.WriteAllLines(dialog.FileName,events);Report("Sanitized diagnostics exported.");} catch {Report("Could not write the selected file.",true);}}
            }),20,365,130,41);
            Put(card,Action("Retry proxy recovery",()=>{
                if(core!=null || stayConnected || busy){Report("Disconnect first.",true);return;}
                try {Report(Proxy.Recover()?"External settings were left untouched.":"No pending Lumen VPN proxy recovery remains.");} catch {Report("Recovery failed. Review Windows Settings → Network & internet → Proxy.",true);}
            }),161,365,163,41);
        }
    }
}
