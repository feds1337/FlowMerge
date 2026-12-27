#if PREVIEW
using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace FlowMerge {
    internal sealed partial class App {
        // Offline UI/render smoke test built only by -Preview. The worker
        // accepts read-only monitoring here even when the tester is elevated.
        int RenderingTest(){
            string folder = Payload.Unpack(AppDomain.CurrentDomain.BaseDirectory);
            StartWorker(folder,"monitor");
            var deadline=DateTime.UtcNow.AddSeconds(12);
            var loop=new DispatcherFrame();
            var tick=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(100)};
            tick.Tick+=delegate{
                if((current!=null && current.Sample) || lost || DateTime.UtcNow>deadline)loop.Continue=false;
            };
            tick.Start();
            Dispatcher.PushFrame(loop);
            tick.Stop();
            if(lost || current==null || !current.Sample || busy)throw new Exception("Worker pipe");
            Console.WriteLine("Read-only sample. Profile attached: "+current.Profile+", external: "+current.External+", adapters: "+current.Links.Length);
            if(!Btn("Merge").IsEnabled || !Btn("VPN").IsEnabled)throw new Exception("Buttons");
            var view=(FrameworkElement)win.Content;
            Capture(view,"monitor");
            var r=new Report{Mode="merge",Profile=true,Endpoint="vpn.example.org:51820",Game=true,
                Links=new[]{new Link{Name="Ethernet",IP="192.168.1.4",State="up",LinkIn=15203000,LinkOut=1340230,Present=true,Active=68},
                    new Link{Name="Wi-Fi",IP="10.0.0.3",State="up",LinkIn=9840100,LinkOut=1080300,Present=true,Active=45}}};
            r.Standby=true;
            Update(r);
            if(Text("Status").Text!="Resuming")throw new Exception("Standby");
            r.Standby=false;
            Update(r);
            for(int i=0;i<=60;i++){
                double a=120+32*Math.Sin(i*.31)+16*Math.Cos(i*.79)+i*.9;
                plot.Push(i==60?200.3232:a,i==60?19.3624:18+7*Math.Sin(i*.45));
            }
            Capture(view,"merge");
            if(!win.AllowsTransparency || View<System.Windows.Controls.Grid>("Frame").Clip.FillContains(new Point(1,1)))
                throw new Exception("Unclipped window");
            ShowSettings(true);
            Capture(view,"settings");
            if(glass || !animate)throw new Exception("Appearance defaults");
            Toggle("GlassToggle").IsChecked=true;
            Toggle("GlassToggle").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            Toggle("GlassToggle").IsChecked=false;
            Toggle("GlassToggle").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            if(glass || View<System.Windows.Controls.Border>("OpaqueBase").Opacity!=1)throw new Exception("Solid background");
            Toggle("GlassToggle").IsChecked=true;
            Toggle("GlassToggle").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            if(!glass || View<System.Windows.Controls.Border>("OpaqueBase").Opacity!=0)throw new Exception("Glass background");
            Toggle("MotionToggle").IsChecked=false;
            Toggle("MotionToggle").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            if(animate || plot.Animate)throw new Exception("Reduce motion");
            Toggle("MotionToggle").IsChecked=true;
            Toggle("MotionToggle").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            if(!animate)throw new Exception("Enable motion");
            var knob=Toggle("GlassToggle").Template.FindName("dot",Toggle("GlassToggle")) as FrameworkElement;
            if(knob==null || ((TranslateTransform)knob.RenderTransform).X!=19)throw new Exception("Switch thumb");
            Toggle("GlassToggle").IsChecked=false;
            Toggle("GlassToggle").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            if(!SettingsOpen || On("LoginToggle") || Toggle("TrayToggle").IsEnabled || On("CloseToggle"))throw new Exception("Settings defaults");
            Toggle("DailyToggle").IsChecked=false;
            Toggle("DailyToggle").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            if(On("AutoUpdates") || Toggle("NotifyToggle").IsEnabled)throw new Exception("Daily off");
            Toggle("AutoUpdates").IsChecked=true;
            Toggle("AutoUpdates").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            if(!On("DailyToggle") || !Toggle("NotifyToggle").IsEnabled)throw new Exception("Daily on");
            Toggle("LoginToggle").IsChecked=true;
            Toggle("LoginToggle").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            Toggle("CloseToggle").IsChecked=true;
            Toggle("CloseToggle").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            if(!minimizeOnClose || (string)Btn("Close").ToolTip!="Minimize to tray")throw new Exception("Tray close");
            if(!Toggle("TrayToggle").IsEnabled || !On("TrayToggle"))throw new Exception("Login dependency");
            ShowSettings(false);
            monitor=true;Update(r,true);
            if(Text("Status").Text!="Monitoring" || Btn("Import").IsEnabled || Btn("Game").IsEnabled)throw new Exception("Login monitoring");
            Capture(view,"startup");
            monitor=false;Update(r,true);
            if(!LoginCommand.EndsWith("\" --startup") || !SameEntry(LoginCommand) || SameEntry("unrelated.exe"))throw new Exception("Startup command");
            SelectRange(15);
            if(plot.Interval!=15)throw new Exception("Range selector");
            SelectRange(60);
            Overlay(false,true);
            ShowUpdate("You’re up to date","You have the latest stable release from GitHub.","Check again",true,false);
            Capture(view,"updates");
            if(Notes("## New **features**")!="New features")throw new Exception("Release notes");
            ShowUpdate("Version 1.5.0   ·   Signature verified","Improved adapter detection and routing.","Download and install",true,false);
            Capture(view,"available");
            CloseUpdatePanel();
            Locale.Russian=true;ApplyLanguage();
            SelectRange(30);concealed=true;RefreshPrivacy();
            if(plot.Interval!=30 || Text("Status").Text!=Locale.Tr("Balancing active"))throw new Exception("Language or range");
            var first=(LinkRow)((System.Windows.Controls.Border)View<System.Windows.Controls.StackPanel>("Links").Children[0]).Tag;
            if(first.Address.ToolTip!=null || first.Address.Text.Contains("192") || Text("Profile").Text.Contains("example"))throw new Exception("Privacy");
            Capture(view,"russian");
            Toggle("HideToggle").IsChecked=false;
            Toggle("HideToggle").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            if(concealed || !Text("Profile").Text.Contains("example.org"))throw new Exception("Settings privacy");
            Btn("Privacy").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            ShowSettings(true);
            Capture(view,"settings-ru");
            Help();
            if(String.IsNullOrWhiteSpace(Text("GuideMerge").Text))throw new Exception("Help");
            Capture(view,"help-ru");
            BackToOptions();
            if(!On("HideToggle") || !On("DailyToggle") || !On("NotifyToggle"))throw new Exception("Settings synchronization");
            ShowSettings(false);
            Locale.Russian=false;ApplyLanguage();
            SelectRange(60);concealed=false;RefreshPrivacy();
            r.Mode="vpn";r.Handshake=0;r.Routes=true;r.Resume=true;r.Game=false;
            Update(r);
            if(Text("Status").Text!="Connecting VPN")throw new Exception("Handshake check");
            r.Delayed=true;Update(r);
            if(Text("Status").Text!="Check VPN")throw new Exception("Wait warning");
            r.Delayed=false;
            r.Handshake=(long)(DateTime.UtcNow-new DateTime(1970,1,1)).TotalSeconds-14;
            r.Routes=false;
            Update(r);
            if(Text("Status").Text=="VPN connected")throw new Exception("Route check");
            r.Routes=true;
            Update(r);
            if(Text("Status").Text!="VPN connected" || Btn("Import").IsEnabled)throw new Exception("VPN UI");
            Capture(view,"vpn");
            r.Handshake-=500;
            Update(r);
            if(Text("Status").Text=="VPN connected")throw new Exception("Handshake stale");
            plot.Clear();r.Mode="idle";r.Profile=false;r.Links=new Link[0];
            Update(r);
            Capture(view,"idle");
            closing=true;
            Send("quit",false,false,null);
            done=true;
            if(!child.WaitForExit(5000) || child.ExitCode!=0)throw new Exception("Worker shutdown");
            return 0;
        }
        void Capture(FrameworkElement root,string name){
            var size=new Size(1040,728);
            root.Measure(size);root.Arrange(new Rect(size));root.UpdateLayout();
            var bmp=new RenderTargetBitmap(2080,1456,192,192,PixelFormats.Pbgra32);
            bmp.Render(root);
            byte[] pixels=new byte[4];
            foreach(int x in new[]{0,bmp.PixelWidth-1})foreach(int y in new[]{0,bmp.PixelHeight-1}){
                bmp.CopyPixels(new Int32Rect(x,y,1,1),pixels,4,0);
                if(pixels[3]!=0)throw new Exception("Opaque corner on "+name);
            }
            bmp.CopyPixels(new Int32Rect(1040,728,1,1),pixels,4,0);
            if(pixels[3]<175)throw new Exception("Blank panel on "+name);
            // Samples from actual adapters may contain glyphs outside our control.
            if(name!="monitor"){
                int stride=bmp.PixelWidth*4;
                var data=new byte[stride*bmp.PixelHeight];
                bmp.CopyPixels(data,stride,0);
                for(int j=0;j<data.Length;j+=4){
                    if(data[j]!=data[j+1] || data[j+1]!=data[j+2])
                        throw new Exception("Non-neutral pixel on "+name);
                }
            }
            var file=new PngBitmapEncoder();
            file.Frames.Add(BitmapFrame.Create(bmp));
            using(var stream=File.Create(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,name+".png")))file.Save(stream);
        }
    }
}
#endif
