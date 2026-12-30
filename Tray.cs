using System;
using System.Drawing;
using System.Windows.Forms;

namespace LumenVPN {
    internal sealed partial class Window {
        private readonly ContextMenuStrip trayMenu=new ContextMenuStrip();
        private bool trayHintShown;

        private void ConfigureTray() {
            tray.ContextMenuStrip=trayMenu;
            tray.DoubleClick+=(sender,args)=>Reveal();
            trayMenu.ShowImageMargin=false;
            trayMenu.Font=new Font("Segoe UI",10);
            trayMenu.Padding=new Padding(5);
            trayMenu.Opening+=(sender,args)=>BuildTrayMenu();
        }

        private void BuildTrayMenu() {
            while(trayMenu.Items.Count>0) {
                var previous=trayMenu.Items[0];
                trayMenu.Items.RemoveAt(0);
                previous.Dispose();
            }
            trayMenu.Renderer=new ToolStripProfessionalRenderer(new TrayColors(Rail,Surface,SelectedFill,Edge));
            trayMenu.BackColor=Rail;
            AddTrayItem("Lumen VPN · "+status,null,false);
            var profile=active??Selected();
            if(profile!=null) {
                string label=profile.Label;
                if(label.Length>40)label=label.Substring(0,39)+"…";
                AddTrayItem(label,null,false);
            }
            trayMenu.Items.Add(new ToolStripSeparator());
            AddTrayItem("Open Lumen VPN", (sender,args)=>Reveal());
            AddTrayItem(busy?"Cancel current task":(core==null && !stayConnected)?"Connect":"Disconnect", async (sender,args)=>await Toggle());
            var ksItem=AddTrayItem(model.KillSwitch?"Kill switch: On":"Kill switch: Off", async (sender,args)=>await SetKillSwitch(!model.KillSwitch), !busy);
            if(model.KillSwitch)ksItem.ForeColor=Teal;
            AddTrayItem("Configs", (sender,args)=>OpenFromTray("Servers"));
            AddTrayItem("Subscriptions", (sender,args)=>OpenFromTray("Subscriptions"));
            AddTrayItem("Settings", (sender,args)=>OpenFromTray("Settings"));
            trayMenu.Items.Add(new ToolStripSeparator());
            var exit=AddTrayItem("Exit Lumen VPN", (sender,args)=>{quit=true;Close();});
            exit.ForeColor=Red;
        }

        private ToolStripMenuItem AddTrayItem(string title,EventHandler command,bool enabled=true) {
            var item=new ToolStripMenuItem(title) {ForeColor=enabled?TextColor:Muted,Enabled=enabled,Margin=new Padding(1),Padding=new Padding(7,3,7,3)};
            if(command!=null)item.Click+=command;
            trayMenu.Items.Add(item);
            return item;
        }

        private void OpenFromTray(string destination) {
            ShowPage(destination);
            Reveal();
        }

        private void HideToTray() {
            Hide();
            if(trayHintShown)return;
            trayHintShown=true;
            tray.ShowBalloonTip(3000,"Lumen VPN is running","Open the arrow next to the Windows clock to find Lumen VPN.",ToolTipIcon.Info);
        }

        private sealed class TrayColors : ProfessionalColorTable {
            private readonly Color background,hover,selected,border;
            internal TrayColors(Color background,Color hover,Color selected,Color border) {
                this.background=background;this.hover=hover;this.selected=selected;this.border=border;
                UseSystemColors=false;
            }
            public override Color ToolStripDropDownBackground {get {return background;}}
            public override Color MenuBorder {get {return border;}}
            public override Color MenuItemSelected {get {return selected;}}
            public override Color MenuItemSelectedGradientBegin {get {return selected;}}
            public override Color MenuItemSelectedGradientEnd {get {return hover;}}
            public override Color MenuItemBorder {get {return border;}}
            public override Color SeparatorDark {get {return border;}}
            public override Color SeparatorLight {get {return background;}}
        }
    }
}
