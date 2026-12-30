using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace LumenVPN {
    internal sealed partial class Window : Form {
        private Color Back,Rail,Surface,TextColor,Muted,Accent,Ink,Teal,Red,Edge,SelectedFill;
        private readonly Model model;
        private readonly Panel screen=new Canvas { Dock=DockStyle.Fill };
        private readonly TableLayoutPanel nav=new TableLayoutPanel { Dock=DockStyle.Fill, ColumnCount=4, RowCount=1, Padding=new Padding(9,5,9,5) };
        private readonly Panel dock=new Canvas {Dock=DockStyle.Bottom, Height=80, Padding=new Padding(22,2,22,12)};
        private readonly Label notice=LabelOf("",9,Color.Black);
        private readonly CancellationTokenSource lifetime=new CancellationTokenSource();
        private readonly Dictionary<string,long> delays=new Dictionary<string,long>();
        private readonly Dictionary<string,string> feedFailures=new Dictionary<string,string>();
        private readonly List<string> events=new List<string>();
        private readonly NotifyIcon tray;
        private readonly System.Windows.Forms.Timer timer=new System.Windows.Forms.Timer {Interval=1300};
        private Core core;
        private KillSwitchSession killSwitch;
        private Process watchdog;
        private CancellationTokenSource operation;
        private Stopwatch clock;
        private Profile active;
        private string page="Dashboard", status="Disconnected";
        private Label statusText, sessionText, detailText, sampleText, compactTraffic;
        private Button connect;
        private bool busy, polling, closing, feedBusy, feedAuto, quit, stayConnected, degraded, networkChanged;
        private int heartbeats, misses, reconnectAttempt;
        private DateTime nextReconnectAt, nextProbeAt;
        private readonly NetworkAddressChangedEventHandler onNetworkChange;
        private readonly PowerModeChangedEventHandler onPowerChange;
        private readonly EventHandler onDisplayChange;
        private long[] totals;
        private double statsAt, upSpeed, downSpeed;
        private static readonly string[] Pages={"Dashboard","Servers","Diagnostics","Settings"};
        internal Window(Model loaded,string recovery,EventWaitHandle reopen=null,EventWaitHandle exit=null) {
            model=loaded; Text="Lumen VPN"; AutoScaleMode=AutoScaleMode.None; MinimumSize=new Size(420,480); ClientSize=new Size(620,740);
            StartPosition=FormStartPosition.Manual; BackColor=Back; ForeColor=TextColor; Font=new Font("Segoe UI",10); KeyPreview=true;
            Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            Controls.Add(screen); Controls.Add(dock);dock.Controls.Add(nav);Shape(nav,25);
            nav.Paint+=(sender,args)=>PaintGlass(nav,args.Graphics);
            notice.Dock=DockStyle.Bottom; notice.Padding=new Padding(25,4,25,4); notice.Height=48; notice.TextAlign=ContentAlignment.MiddleLeft; notice.BackColor=Back; screen.Controls.Add(notice);
            tray=new NotifyIcon {Icon=Icon, Text="Lumen VPN · Disconnected", Visible=true};
            ConfigureTray();
            Resize+=(o,e)=>{if(model.Tray && WindowState==FormWindowState.Minimized)HideToTray();};
            onNetworkChange=(o,e)=>OnNetworkResume();
            onPowerChange=(o,e)=>{if(e.Mode==PowerModes.Resume)OnNetworkResume();};
            onDisplayChange=(o,e)=>{if(!closing && !IsDisposed && IsHandleCreated)BeginInvoke((Action)(()=>EnsureOnScreen(false)));};
            NetworkChange.NetworkAddressChanged+=onNetworkChange;
            SystemEvents.PowerModeChanged+=onPowerChange;
            SystemEvents.DisplaySettingsChanged+=onDisplayChange;
            FormClosing+=OnClose; FormClosed+=(o,e)=>{NetworkChange.NetworkAddressChanged-=onNetworkChange;SystemEvents.PowerModeChanged-=onPowerChange;SystemEvents.DisplaySettingsChanged-=onDisplayChange;timer.Dispose();tray.Dispose();trayMenu.Dispose();lifetime.Dispose();};
            KeyDown+=(o,e)=>{if(e.Control && e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;Toggle().ContinueWith(task=>{}, System.Threading.Tasks.TaskScheduler.Default);} if(e.Control && e.KeyCode==Keys.I){e.SuppressKeyPress=true;ImportDialog();}};
            timer.Tick+=async (o,e)=>{
                if(!closing && exit!=null && exit.WaitOne(0)){quit=true;Close();return;}
                if(!closing && reopen!=null && reopen.WaitOne(0))Reveal();
                if(model.Theme=="System" && SystemDark()!=dark){ApplyTheme();ShowPage(page);}
                await Tick();
            };timer.Start();
            for(int index=0;index<4;index++)nav.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,25));
            ApplyTheme();Load+=(sender,args)=>EnsureOnScreen(true);Shown+=async (sender,args)=>{EnsureOnScreen(true);await StartWeb();};
            if(recovery!=null) Report(recovery,true);
        }
        private void EnsureOnScreen(bool center=false) {
            if(IsDisposed || WindowState==FormWindowState.Minimized)return;
            var anchor=center?Cursor.Position:new Point(Left+Math.Max(1,Width/2),Top+Math.Max(1,Height/2));
            var area=Screen.FromPoint(anchor).WorkingArea;
            if(area.Width<200 || area.Height<200)area=Screen.PrimaryScreen.WorkingArea;
            int minW=Math.Min(420,Math.Max(320,area.Width-24));
            int minH=Math.Min(480,Math.Max(360,area.Height-24));
            MinimumSize=new Size(minW,minH);
            if(WindowState==FormWindowState.Maximized)return;
            int targetW=Math.Max(minW,Math.Min(620,(int)(area.Width*0.92)));
            int targetH=Math.Max(minH,Math.Min(740,(int)(area.Height*0.88)));
            if(center || Width>area.Width || Height>area.Height) {
                int w=Math.Min(Math.Max(minW,center?targetW:Width),area.Width);
                int h=Math.Min(Math.Max(minH,center?targetH:Height),area.Height);
                Size=new Size(w,h);
            }
            int x=center?area.Left+(area.Width-Width)/2:Left;
            int y=center?area.Top+(area.Height-Height)/2:Top;
            if(x+Width>area.Right)x=area.Right-Width;
            if(y+Height>area.Bottom)y=area.Bottom-Height;
            if(x<area.Left)x=area.Left;
            if(y<area.Top)y=area.Top;
            Location=new Point(x,y);
        }
        internal void Reveal() {
            if(!Visible)Show();
            if(WindowState==FormWindowState.Minimized)WindowState=FormWindowState.Normal;
            var area=Screen.FromControl(this).WorkingArea;
            bool offScreen=Left<area.Left-Width/2 || Top<area.Top || Left>area.Right-80 || Top>area.Bottom-80;
            EnsureOnScreen(offScreen);
            BringToFront();
            Activate();
        }
        private void DrawNav() {
            foreach(Control item in nav.Controls.Cast<Control>().ToArray()) item.Dispose();
            var labels=new[]{"⌂\nHome","☷\nConfigs","≋\nLogs","⚙\nSettings"};
            for(int index=0;index<Pages.Length;index++) {
                var name=Pages[index];bool selected=page==name || (name=="Servers" && page=="Subscriptions") || (name=="Dashboard" && page=="Statistics");
                var item=Action(labels[index],()=>ShowPage(name));
                item.AccessibleName=labels[index].Split('\n')[1];item.Dock=DockStyle.Fill;item.Margin=new Padding(4,1,4,1);
                item.ForeColor=selected?Teal:Muted;item.BackColor=selected?SelectedFill:Rail;
                item.FlatAppearance.MouseOverBackColor=SelectedFill;
                nav.Controls.Add(item,index,0);
            }
        }
        private void ShowPage(string name) {
            if(webReady){page=name;SendWeb();return;}
            page=name; DrawNav();
            foreach(Control item in screen.Controls.Cast<Control>().Where(item=>item!=notice).ToArray()) item.Dispose();
            statusText=sessionText=detailText=sampleText=compactTraffic=null; connect=null;orbit=null;
            var body=new Canvas {Dock=DockStyle.Fill,AutoScroll=true,BackColor=Back};body.Paint+=(sender,args)=>PaintBackdrop(body,args.Graphics);
            screen.Controls.Add(body); body.BringToFront(); screen.PerformLayout();
            var title=name=="Dashboard"?"Lumen VPN":name=="Servers"?"Configs":name=="Diagnostics"?"Logs":name;
            var caption=name=="Dashboard"?"WINDOWS SYSTEM PROXY":name=="Servers"?"CONNECTION PROFILES":name=="Subscriptions"?"HTTPS PROFILE SOURCES":name=="Diagnostics"?"SANITIZED SESSION EVENTS":name=="Statistics"?"LIVE PROXY COUNTERS":"PERSONALIZE YOUR SPACE";
            if(name=="Dashboard"){Center(body,LabelOf(title,30,TextColor,true),20,63);Center(body,LabelOf(caption,9,Teal,true),88,24);}
            else {Put(body,LabelOf(caption,9,Teal,true),26,19,360,22);Put(body,LabelOf(title,27,TextColor,true),22,40,380,54);}
            switch(name) {case "Dashboard": Dashboard(body);break;case "Servers": Servers(body);break;case "Subscriptions": Subscriptions(body);break;case "Statistics": Statistics(body);break;case "Settings": Settings(body);break;default: Diagnostics(body);break;}
            UpdateDisplay();
        }
        private static Label LabelOf(string text,int size,Color color,bool strong=false) {return new Label {Text=text,Font=new Font("Segoe UI",size,strong?FontStyle.Bold:FontStyle.Regular),ForeColor=color,BackColor=Color.Transparent,UseMnemonic=false,AutoEllipsis=true};}
        private static void Put(Control parent,Control item,int left,int top,int width,int height) {item.SetBounds(left,top,width,height);parent.Controls.Add(item);}
        private Button Action(string text,Action run,bool accent=false) {
            var button=new Button { Text=text,UseMnemonic=false,FlatStyle=FlatStyle.Flat,BackColor=accent?Accent:Surface,ForeColor=accent?Ink:TextColor,Cursor=Cursors.Hand,UseVisualStyleBackColor=false,Font=new Font("Segoe UI",10,FontStyle.Bold)};
            button.FlatAppearance.BorderSize=0; button.FlatAppearance.MouseOverBackColor=accent?Mix(Accent,Ink,0.09):Mix(Surface,Teal,0.12);
            Shape(button,accent?18:12);button.Click+=(o,e)=>run();return button;
        }
        private static GraphicsPath Rounded(Rectangle bounds,int radius) {
            var shape=new GraphicsPath();int diameter=Math.Min(radius*2,Math.Min(bounds.Width,bounds.Height));if(diameter<=0)return shape;
            shape.AddArc(bounds.X,bounds.Y,diameter,diameter,180,90);shape.AddArc(bounds.Right-diameter,bounds.Y,diameter,diameter,270,90);
            shape.AddArc(bounds.Right-diameter,bounds.Bottom-diameter,diameter,diameter,0,90);shape.AddArc(bounds.X,bounds.Bottom-diameter,diameter,diameter,90,90);shape.CloseFigure();
            return shape;
        }
        private static void Shape(Control control,int radius) {
            control.SizeChanged+=(sender,args)=>{
                if(control.Width<1 || control.Height<1)return;
                using(var path=Rounded(control.ClientRectangle,radius)) {var previous=control.Region;control.Region=new Region(path);if(previous!=null)previous.Dispose();}
            };
        }
        private TextBox Field(string text="",bool masked=false) {return new TextBox {Text=text,BackColor=Surface,ForeColor=TextColor,BorderStyle=BorderStyle.FixedSingle,UseSystemPasswordChar=masked};}
        private void RefreshPage(string name) {if(page==name && !closing) ShowPage(name);}
        private Profile Selected() {return model.Profiles.FirstOrDefault(item=>item.Key==model.Selected);}
        private void Report(string message,bool error=false) {
            if(IsDisposed || closing)return;
            notice.Text=message;notice.ForeColor=error?Red:Muted;
            events.Add(DateTime.Now.ToString("HH:mm:ss")+"  "+message); if(events.Count>150) events.RemoveAt(0);
            if(page=="Diagnostics" && logBox!=null && !logBox.IsDisposed)logBox.Text=String.Join(Environment.NewLine,events);
            SendWeb();
        }
        private bool Save() {try {Data.Save(model);return true;} catch {Report("Settings could not be saved to the encrypted local vault.",true);return false;}}
    }
}
