using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace LumenVPN {
    internal sealed partial class Window {
        private bool dark;
        private Color tint;
        private sealed class Canvas : Panel {
            internal Canvas() {DoubleBuffered=true;SetStyle(ControlStyles.ResizeRedraw,true);}
        }
        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr window,int attribute,ref int value,int size);
        internal static Color Mix(Color first,Color second,double amount) {
            return Color.FromArgb(
                (int)Math.Round(first.R+(second.R-first.R)*amount),
                (int)Math.Round(first.G+(second.G-first.G)*amount),
                (int)Math.Round(first.B+(second.B-first.B)*amount));
        }
        private static bool SystemDark() {
            try {return (int)Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","AppsUseLightTheme",1)==0;}
            catch {return false;}
        }
        private void ApplyFrame() {
            if(!IsHandleCreated)return;
            int enabled=dark?1:0;
            if(DwmSetWindowAttribute(Handle,20,ref enabled,4)!=0)DwmSetWindowAttribute(Handle,19,ref enabled,4);
        }
        private void ApplyTheme() {
            dark=model.Theme=="Dark" || (model.Theme=="System" && SystemDark());
            tint=Color.FromArgb(unchecked((int)0xff000000)|(model.AccentRgb&0xffffff));
            Back=dark?Color.FromArgb(17,23,35):Color.FromArgb(240,246,253);
            TextColor=dark?Color.FromArgb(239,245,254):Color.FromArgb(16,29,51);
            Muted=dark?Color.FromArgb(169,186,213):Color.FromArgb(75,94,124);
            Rail=Mix(dark?Color.FromArgb(27,37,54):Color.FromArgb(251,253,255),tint,model.Matte?0.025:0.08);
            Surface=Mix(Rail,dark?Color.White:Color.FromArgb(82,125,176),dark?0.055:0.10);
            Accent=tint;
            double luminance=Luma(tint);
            Ink=luminance>0.179?Color.Black:Color.White;
            Teal=AccessibleTint(tint,Back,TextColor);
            SelectedFill=Mix(Rail,tint,dark?0.24:0.15);
            Edge=Mix(Rail,dark?Color.White:Color.FromArgb(85,117,156),dark?0.20:0.24);
            Red=dark?Color.FromArgb(255,164,170):Color.FromArgb(143,29,48);
            BackColor=screen.BackColor=dock.BackColor=notice.BackColor=Back;ForeColor=TextColor;notice.ForeColor=Muted;
            nav.BackColor=Rail;ApplyFrame();Invalidate(true);
        }
        private static double Luma(Color color) {
            Func<int,double> channel=value=>value/255.0<=0.04045?value/3294.6:Math.Pow((value/255.0+0.055)/1.055,2.4);
            return 0.2126*channel(color.R)+0.7152*channel(color.G)+0.0722*channel(color.B);
        }
        private static Color AccessibleTint(Color color,Color background,Color text) {
            var baseLuma=Luma(background);
            for(int step=0;step<=10;step++){
                var mixed=Mix(color,text,step/10.0);var candidate=Luma(mixed);
                if((Math.Max(baseLuma,candidate)+0.05)/(Math.Min(baseLuma,candidate)+0.05)>=5.5)return mixed;
            }
            return text;
        }
        private static void Center(Control parent,Label label,int top,int height) {
            label.TextAlign=ContentAlignment.MiddleCenter;
            Put(parent,label,20,top,Math.Max(100,parent.ClientSize.Width-40),height);
            label.Anchor=AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Right;
        }
        private void PaintBackdrop(Control parent,Graphics graphics) {
            if(model.Matte || parent.Width<1 || parent.Height<1)return;
            using(var brush=new LinearGradientBrush(parent.ClientRectangle,Mix(Back,tint,dark?0.16:0.11),Back,64f))
                graphics.FillRectangle(brush,parent.ClientRectangle);
        }
        private void PaintGlass(Control parent,Graphics graphics) {
            if(parent.Width<2 || parent.Height<2)return;
            var area=new Rectangle(0,0,parent.Width-1,parent.Height-1);
            graphics.SmoothingMode=SmoothingMode.AntiAlias;
            using(var outline=Rounded(area,22)) {
                if(model.Matte) {
                    using(var solid=new SolidBrush(Rail))graphics.FillPath(solid,outline);
                } else {
                    using(var glass=new LinearGradientBrush(area,Mix(Rail,Color.White,dark?0.12:0.69),Mix(Rail,tint,dark?0.14:0.13),42f))
                        graphics.FillPath(glass,outline);
                    using(var sheen=new LinearGradientBrush(area,Color.FromArgb(dark?38:134,Color.White),Color.FromArgb(0,Color.White),LinearGradientMode.Vertical))
                        graphics.FillPath(sheen,outline);
                }
                using(var pen=new Pen(Edge))graphics.DrawPath(pen,outline);
            }
        }
        private void Orbit(Control parent,int top) {
            var icon=new Canvas {BackColor=Color.Transparent,AccessibleName="Connection indicator"};
            Put(parent,icon,20,top,Math.Max(140,parent.Width-40),132);icon.Anchor=AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Right;
            icon.Paint+=(sender,args)=>{
                var graphics=args.Graphics;graphics.SmoothingMode=SmoothingMode.AntiAlias;int center=icon.Width/2;
                var signal=status=="Connected"?Teal:status=="Error"?Red:tint;
                using(var outer=new Pen(Mix(Back,signal,dark?0.48:0.39),1f))
                using(var inner=new Pen(Mix(Back,signal,dark?0.58:0.53),1f))
                using(var dot=new SolidBrush(signal)) {
                    graphics.DrawEllipse(outer,center-60,6,120,120);
                    graphics.DrawEllipse(inner,center-40,26,80,80);
                    graphics.FillEllipse(dot,center-9,57,18,18);
                    graphics.FillEllipse(dot,center+39,18,8,8);
                }
            };
            orbit=icon;
        }
        private Control orbit;
        private void AppearanceSettings(Panel body) {
            var panel=Card(body,108,202);
            Put(panel,LabelOf("Appearance",17,TextColor,true),21,14,310,32);
            Put(panel,LabelOf("Theme",10,Muted),23,61,111,24);
            var modes=new ComboBox {DropDownStyle=ComboBoxStyle.DropDownList,BackColor=Surface,ForeColor=TextColor,AccessibleName="Theme"};
            modes.Items.AddRange(new object[]{"Light","Dark","System"});
            modes.SelectedItem=modes.Items.Contains(model.Theme)?model.Theme:"Light";Put(panel,modes,144,58,142,28);
            var matte=new CheckBox {Text="Matte glass",Checked=model.Matte,ForeColor=TextColor,BackColor=Color.Transparent};
            Put(panel,matte,321,57,168,30);
            Put(panel,LabelOf("Accent",10,Muted),23,111,100,26);
            var presets=new[]{0x2979C9,0x16836D,0x8057CA,0xC05272,0xAA5C22};var names=new[]{"Ice","Mint","Lilac","Rose","Copper"};
            var tips=new ToolTip();panel.Disposed+=(sender,args)=>tips.Dispose();
            for(int index=0;index<presets.Length;index++) {
                int rgb=presets[index];
                var swatch=Action(model.AccentRgb==rgb?"✓":"",()=>SetAppearance(model.Theme,model.Matte,rgb));
                swatch.AccessibleName=names[index]+" accent";tips.SetToolTip(swatch,names[index]);
                swatch.BackColor=swatch.FlatAppearance.MouseOverBackColor=Color.FromArgb(unchecked((int)0xff000000)|rgb);
                swatch.ForeColor=Luma(swatch.BackColor)>0.179?Color.Black:Color.White;
                Put(panel,swatch,145+index*43,106,36,35);
            }
            Put(panel,Action("Custom…",()=>{
                using(var picker=new ColorDialog {FullOpen=true,Color=tint})
                    if(picker.ShowDialog(this)==DialogResult.OK)SetAppearance(model.Theme,model.Matte,picker.Color.ToArgb()&0xffffff);
            }),370,104,118,39);
            Put(panel,LabelOf("Matte removes gloss and uses solid surfaces for easier reading.",9,Muted),23,158,472,24);
            modes.SelectedIndexChanged+=(sender,args)=>SetAppearance((string)modes.SelectedItem,model.Matte,model.AccentRgb);
            matte.CheckedChanged+=(sender,args)=>SetAppearance(model.Theme,matte.Checked,model.AccentRgb);
        }
        private void SetAppearance(string theme,bool matte,int rgb) {
            var previousTheme=model.Theme;var previousFinish=model.Matte;var previousTint=model.AccentRgb;
            model.Theme=theme;model.Matte=matte;model.AccentRgb=rgb;
            if(!Save()){model.Theme=previousTheme;model.Matte=previousFinish;model.AccentRgb=previousTint;}
            ApplyTheme();ShowPage("Settings");
        }
    }
}
