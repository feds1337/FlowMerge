using System;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Shapes;
using Forms=System.Windows.Forms;
namespace FlowMerge {
    internal sealed partial class App {
        string Format(double value) {
            return value>0 && value<0.01 ? "<"+0.01.ToString("0.00",culture) :
                value.ToString(value>=100?"0.0":"0.00",culture);
        }
        readonly static Brush Divider=BrushOf("#19FFFFFF"), TrackOff=BrushOf("#484848"), Dark=BrushOf("#141414");
        string lastAlert="";
        DateTime lastPoint;
        void Update(Report r,bool repaint=false){
            if(!repaint)lastData=DateTime.UtcNow;
            if(!repaint && !String.IsNullOrEmpty(r.Reply)) {Busy(false,"");closing=false;}
            bool vpn=r.Mode=="vpn", merge=r.Mode=="merge";
            bool balanced=merge || r.ExternalOn;
            var all=(r.Links??new Link[0]).Where(x=>x.Present).ToArray();
            double down=all.Sum(n=>n.LinkIn)*8e-6, up=all.Sum(n=>n.LinkOut)*8e-6;
            if(current!=null && current.Mode!=r.Mode){
                plot.Clear();
                AccentChanged(vpn,merge);
            }
            current=r;
            if(!repaint && r.Sample){
                if(lastPoint!=default(DateTime) && (lastData-lastPoint).TotalSeconds>2.5)plot.Clear();
                plot.Push(down,up);
                lastPoint=lastData;
            }
            Rate("Down",down);Rate("Up",up);
            Text("Count").Text=all.Length.ToString();
            RenderLinks(all,balanced);
            long age=(long)(DateTime.UtcNow-new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc)).TotalSeconds-r.Handshake;
            bool connected=vpn && r.Routes && r.Handshake>0 && age>=0 && age<=180 && !r.External;
            string status, hint, alert="";
            Brush accent=Soft;
            int active=all.Count(n=>n.State=="up" || n.State6=="up");
            string note=balanced? Locale.Tr("Active links: ")+active+Locale.Tr(" of ")+all.Length:Locale.Tr("Automatic link selection");
            string wg=Locale.Tr("Route all IPv4 and IPv6 traffic");
            if(vpn){
                status=connected?Locale.Tr("VPN connected"):r.Handshake==0?Locale.Tr("Connecting VPN"):Locale.Tr("Check VPN");
                accent=connected?Ink:Caution;
                if(!r.Routes){
                    wg=Locale.Tr("Checking IPv4 and IPv6 routes");
                    hint=Locale.Tr("Full tunnel routes are unconfirmed. Traffic may bypass the VPN.");
                }else if(!connected){
                    wg=r.Handshake==0?Locale.Tr("Waiting for the server"):Locale.Tr("No recent handshake");
                    hint=Locale.Tr("VPN unconfirmed. If you lose internet access, disconnect the VPN or check your profile.");
                }else{
                    wg=Locale.Tr("IPv4 + IPv6   ·   Handshake ")+age+Locale.Tr("s ago");
                    hint=Locale.Tr("WireGuard is routing traffic. Load balancing is paused until you switch modes.");
                }
                if(!connected && (r.Handshake!=0 || r.Delayed)){
                    status=Locale.Tr("Check VPN");
                    if(r.Handshake==0 && r.Routes) wg=Locale.Tr("No response after 25 seconds");
                    alert=hint;
                }
                note=Locale.Tr("Switching will disconnect VPN");
            } else if(r.External) {
                status=r.ExternalOn?Locale.Tr("net-merge active"):Locale.Tr("net-merge paused");
                accent=Caution;
                hint=Locale.Tr("Showing net-merge data. Choose a mode to switch to FlowMerge.");
            } else if(merge && r.Standby){
                status=active>=2?Locale.Tr("Resuming"):Locale.Tr("On standby");
                accent=Caution;
                hint=active>=2?Locale.Tr("Links are back. Checking their stability before resuming."):
                    Locale.Tr("Waiting for a second link. Traffic goes directly until balancing resumes.");
            } else if(merge){
                status=active>=2?Locale.Tr("Balancing active"):active==1?Locale.Tr("One link"):Locale.Tr("Checking links");
                accent=active>=2?Ink:Caution;
                hint=active>=2?Locale.Tr("New connections are distributed by link speed and current load."):active==1?
                    Locale.Tr("Only one link is available. Balancing resumes when another link comes online."):Locale.Tr("Checking internet access. If the network stops responding, turn off balancing.");
            } else {
                status=Locale.Tr("Direct connection");
                hint=Locale.Tr("Combine independent links for parallel downloads or use WireGuard for a full tunnel.");
            }
            if(monitor){
                status=Locale.Tr("Monitoring");
                hint=Locale.Tr("Read-only session. Enable controls to manage routing and VPN with administrator approval.");
                note=Locale.Tr("Administrator access required");
                wg=Locale.Tr("VPN status not checked");
                accent=Silver;
            }
            if(!String.IsNullOrEmpty(r.Warning)){
                hint=alert=Locale.Error(r.Warning);
                accent=Fault;status=Locale.Tr("Check network");
            }
            if(tray!=null){
                tray.Text="FlowMerge • "+status;
                if(!repaint && alert!="" && lastAlert!=alert)tray.ShowBalloonTip(6000,"FlowMerge",alert,Forms.ToolTipIcon.Warning);
            }
            lastAlert=alert;
            Text("Status").Text=status;
            Text("Status").Foreground=accent;
            View<Ellipse>("Led").Fill=accent;
            Text("MergeNote").Text=note;
            Text("VPNNote").Text=wg;
            Text("Profile").Text=r.Profile?(concealed?Locale.Tr("Profile saved"):r.Endpoint):Locale.Tr("No profile");
            Text("Profile").ToolTip=concealed?null:r.Profile?Locale.Tr("WireGuard server  •  ")+r.Endpoint:Locale.Tr("Import a WireGuard .conf file");
            Btn("Merge").BorderBrush=merge?EnabledEdge:ButtonEdge;
            Btn("VPN").BorderBrush=vpn?EnabledEdge:ButtonEdge;
            View<Border>("StatusBadge").Background=accent==Ink?ActiveTint:accent==Caution?CautionTint:accent==Fault?FaultTint:NeutralTint;
            bool waiting=busy && !String.IsNullOrEmpty(task);
            Text("Hint").Text=waiting?task:hint;
            Text("Hint").Foreground=waiting?Soft:alert!=""?Fault:accent==Caution?Caution:Soft;
            Btn("Merge").Content=merge?(r.Standby?Locale.Tr("Stop standby"):Locale.Tr("Stop balancing")):vpn && r.Resume?Locale.Tr("Resume balancing"):Locale.Tr("Combine links");
            Btn("VPN").Content=vpn?Locale.Tr("Disconnect VPN"):r.Profile?Locale.Tr("Connect VPN"):Locale.Tr("Add VPN profile");
            Btn("Import").IsEnabled=!busy && !vpn;
            Btn("Game").IsEnabled=!busy && !vpn;
            Btn("VPN").IsEnabled=Btn("Merge").IsEnabled=!busy;
            if(monitor){
                Btn("VPN").Content=Btn("Merge").Content=Locale.Tr("Enable controls");
                Btn("Game").IsEnabled=Btn("Import").IsEnabled=false;
            }
            View<Border>("Track").Background=r.Game?Ink:TrackOff;
            var knob=View<Ellipse>("Thumb");
            knob.Fill=r.Game?Dark:Primary;
            var move=Offset(knob);
            if((double)move.GetAnimationBaseValue(TranslateTransform.XProperty)!=(r.Game?16:0))
                Transition(move,TranslateTransform.XProperty,r.Game?16:0,195);
            if(repaint)return;
            if(r.Reply=="import" && String.IsNullOrEmpty(r.Error)) MessageBox.Show(win,Locale.Tr("Profile saved for this Windows account."),"FlowMerge");
            if(!String.IsNullOrEmpty(r.Error)){
                if(hidden)Restore();
                if(r.Reply=="quit"){
                    if(Ask(Locale.Error(r.Error)+Locale.Tr("\n\nCould not confirm VPN shutdown. Close only the dashboard? The tunnel may remain active."))){
                        done=true;
                        win.Close();
                    }
                    return;
                }
                MessageBox.Show(win,Locale.Error(r.Error),"FlowMerge",MessageBoxButton.OK,MessageBoxImage.Warning);
            }
        }
        static readonly Brush EnabledEdge=BrushOf("#767676"), ButtonEdge=BrushOf("#2AFFFFFF"),
            ActiveTint=BrushOf("#2C2C2C"), CautionTint=BrushOf("#333333"), FaultTint=BrushOf("#3F3F3F"),
            NeutralTint=BrushOf("#202020");
        sealed class LinkRow {
            public Border Share;
            public TextBlock Percent;
            public System.Windows.Shapes.Path Icon;
            public TextBlock Name,Address,State,Flows,Down,Up;
            public Ellipse Dot;
        }
        static TextBlock Cell(Panel p,int column,int size,Brush brush,bool right) {
            var t=new TextBlock{VerticalAlignment=VerticalAlignment.Center,Foreground=brush,
                FontSize=size,TextTrimming=TextTrimming.CharacterEllipsis,
                TextAlignment=right?TextAlignment.Right:TextAlignment.Left};
            Grid.SetColumn(t,column);
            p.Children.Add(t);
            return t;
        }
        LinkRow MakeRow(StackPanel container){
            var row=new LinkRow();
            var g=new Grid();
            foreach(int w in new[]{238,126,160,107,147,146})
                g.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(w)});
            row.Icon=new System.Windows.Shapes.Path{Stroke=Soft,StrokeThickness=1.5,
                VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center,
                StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,StrokeLineJoin=PenLineJoin.Round};
            g.Children.Add(new Border{Child=row.Icon,Width=36,Height=36,HorizontalAlignment=HorizontalAlignment.Left,
                Background=NeutralTint,CornerRadius=new CornerRadius(10)});
            var namePanel=new StackPanel{VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(48,0,14,0)};
            g.Children.Add(namePanel);
            row.Name=Cell(namePanel,0,14,Primary,false);
            row.Name.FontWeight=FontWeights.SemiBold;
            row.Address=Cell(namePanel,0,12,Soft,false);
            var state=new StackPanel{VerticalAlignment=VerticalAlignment.Center,Orientation=Orientation.Horizontal};
            Grid.SetColumn(state,1);g.Children.Add(state);
            row.Dot=new Ellipse{Width=7,Height=7,Margin=new Thickness(0,2,8,0)};
            state.Children.Add(row.Dot);
            row.State=Cell(state,0,13,Primary,false);
            var meter=new Grid{Width=136,HorizontalAlignment=HorizontalAlignment.Left};
            Grid.SetColumn(meter,2);g.Children.Add(meter);
            var track=new Border{Background=TrackOff,Height=6,Width=85,CornerRadius=new CornerRadius(3),
                HorizontalAlignment=HorizontalAlignment.Left};
            meter.Children.Add(track);
            row.Share=new Border{Height=6,Width=85,CornerRadius=new CornerRadius(3),RenderTransform=new ScaleTransform(0,1),
                HorizontalAlignment=HorizontalAlignment.Left,Background=Ink};
            meter.Children.Add(row.Share);
            row.Percent=Cell(meter,0,12,Soft,true);
            row.Flows=Cell(g,3,14,Primary,true);
            row.Down=Cell(g,4,14,Ink,true);
            row.Up=Cell(g,5,14,Silver,true);
            var border=new Border{Height=60,BorderThickness=new Thickness(0,1,0,0),BorderBrush=Divider,Child=g,Tag=row};
            container.Children.Add(border);
            Enter(border,30);
            return row;
        }
        static readonly Geometry Wired=Geometry.Parse("M1,2 H19 V14 H1 Z M10,14 V18 M6,18 H14 M5,7 H7 V5 H13 V7 H15 V11 H5 Z"),
            Wifi=Geometry.Parse("M0,5 Q10,-3 20,5 M3,9 Q10,3 17,9 M6.5,12.5 Q10,9.5 13.5,12.5 M9.5,16 H10.5"),
            Mobile=Geometry.Parse("M3,1 H13 Q15,1 15,3 V19 Q15,21 13,21 H3 Q1,21 1,19 V3 Q1,1 3,1 Z M6,18 H10");
        void RenderLinks(Link[] all,bool stats){
            var panel=View<StackPanel>("Links");
            if(all.Length==0){
                panel.Children.Clear();
                var empty=Cell(panel,0,14,Soft,false);
                empty.Text=Locale.Tr("No adapters with a default gateway. Connect Ethernet, Wi-Fi or a phone.");
                empty.Margin=new Thickness(0,20,0,0);
                return;
            }
            if(panel.Children.Count>0 && !(panel.Children[0] is Border)) panel.Children.Clear();
            while(panel.Children.Count>all.Length)panel.Children.RemoveAt(panel.Children.Count-1);
            double total=all.Sum(n=>n.LinkIn+n.LinkOut);
            for(int i=0;i<all.Length;i++){
                Link link=all[i];
                LinkRow row=i==panel.Children.Count?MakeRow(panel):(LinkRow)((Border)panel.Children[i]).Tag;
                row.Name.Text=link.Name;
                row.Name.ToolTip=link.Name;
                row.Icon.Data=link.Phone?Mobile:link.Name.IndexOf("Wi-Fi",StringComparison.OrdinalIgnoreCase)>=0 ||
                    link.Name.IndexOf("WLAN",StringComparison.OrdinalIgnoreCase)>=0?Wifi:Wired;
                double fraction=total>0?Math.Min(1,Math.Max(0,(link.LinkIn+link.LinkOut)/total)):0;
                row.Percent.Text=total>0?Math.Round(fraction*100).ToString(culture)+"%":"—";
                var scale=(ScaleTransform)row.Share.RenderTransform;
                if(Math.Abs((double)scale.GetAnimationBaseValue(ScaleTransform.ScaleXProperty)-fraction)>.0001)
                    Transition(scale,ScaleTransform.ScaleXProperty,fraction,395);
                row.Icon.Stroke=Silver;
                row.Share.Background=Silver;
                row.Address.Text=concealed?"•••.•••.•••.•••":String.IsNullOrEmpty(link.IP)?link.IP6:link.IP;
                row.Address.ToolTip=concealed?null:(link.IP+" "+link.IP6).Trim();
                bool ok=link.State=="up" || link.State6=="up";
                bool check=link.State=="checking" || link.State6=="checking";
                row.State.Text=!stats?Locale.Tr("Connected"):ok?Locale.Tr("Online"):check?Locale.Tr("Checking"):Locale.Tr("Offline");
                row.Dot.Fill=!stats?Silver:ok?Ink:check?Caution:TrackOff;
                row.Flows.Text=stats?link.Active.ToString("N0",culture):"—";
                row.Down.Text=Format(link.LinkIn*8e-6);
                row.Up.Text=Format(link.LinkOut*8e-6);
            }
        }
    }
}
