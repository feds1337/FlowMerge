using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Forms = System.Windows.Forms;
using Drawing = System.Drawing;

[assembly: AssemblyTitle("FlowMerge")]
[assembly: AssemblyDescription("FlowMerge network dashboard")]
[assembly: AssemblyProduct("FlowMerge")]
[assembly: AssemblyCopyright("FlowMerge, based on net-merge (MIT)")]
namespace FlowMerge {
    public sealed class Link {
        public string Name {get;set;}
        public string IP {get;set;}
        public string IP6 {get;set;}
        public string State {get;set;}
        public string State6 {get;set;}
        public bool Phone {get;set;}
        public bool Present {get;set;}
        public long Active {get;set;}
        public double LinkIn {get;set;}
        public double LinkOut {get;set;}
    }
    public sealed class Report {
        public string Mode {get;set;}
        public string Warning {get;set;}
        public string Error {get;set;}
        public string Reply {get;set;}
        public string Endpoint {get;set;}
        public bool External {get;set;}
        public bool ExternalOn {get;set;}
        public bool Routes {get;set;}
        public bool Standby {get;set;}
        public bool Delayed {get;set;}
        public bool Profile {get;set;}
        public bool Resume {get;set;}
        public bool Sample {get;set;}
        public bool Game {get;set;}
        public long Handshake {get;set;}
        public Link[] Links {get;set;}
    }
    internal static class Payload {
        public static Stream Open(string name) {
            Stream s = typeof(Payload).Assembly.GetManifestResourceStream(name);
            if (s == null) throw new InvalidDataException(Locale.Tr("Missing resource: ") + name);
            return s;
        }

        private static string Digest(Stream s) {
            using (var hash=SHA256.Create()) return BitConverter.ToString(hash.ComputeHash(s)).Replace("-","");
        }
        private static void Extract(string folder,string name) {
            string dest=Path.Combine(folder,name);
            using(var source=Open(name)){
                string expected=Digest(source);
                if(!File.Exists(dest)){
                    string temp=Path.Combine(folder,Guid.NewGuid().ToString("N")+".tmp");
                    try {
                        source.Position=0;
                        using (var file=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                            source.CopyTo(file);
                        File.Move(temp,dest);
                    } finally { if(File.Exists(temp)) File.Delete(temp); }
                }
                if((File.GetAttributes(dest)&FileAttributes.ReparsePoint)!=0)
                    throw new IOException(Locale.Tr("Invalid component path."));
                using(var existing=File.OpenRead(dest)){
                    if(!String.Equals(expected,Digest(existing),StringComparison.Ordinal))
                        throw new IOException(Locale.Tr("Component ")+name+Locale.Tr(" has changed. Delete the folder ")+folder+Locale.Tr(" and reopen FlowMerge."));
                }
            }
        }
        public static string Unpack(string baseDir){
            string version;
            using(var s=Open("FlowCore.exe"))version=Digest(s).Substring(0,16);
            string root=Path.Combine(baseDir,"FlowMerge");
            string folder=Path.Combine(root,version);
            foreach(string d in new[]{root,folder}){
                Directory.CreateDirectory(d);
                if((File.GetAttributes(d)&FileAttributes.ReparsePoint)!=0) throw new IOException(Locale.Tr("Invalid FlowMerge directory."));
            }
            foreach(string file in new[]{"FlowCore.exe","wintun.dll","wintun-LICENSE.txt","LICENSE","THIRD-PARTY-NOTICES.md","Component-Licenses.txt"})
                Extract(folder,file);
            return folder;
        }
    }

    internal sealed partial class App {
        Window win;
        SpeedPlot plot;
        Forms.NotifyIcon tray=null;
        Drawing.Icon icon;
        Process child;
        readonly JavaScriptSerializer json = new JavaScriptSerializer();
        Report current;
        bool busy=true, closing, done, lost, hidden;
        string task=Locale.Tr("Starting…");
        DateTime lastData=DateTime.UtcNow;
        readonly DispatcherTimer watchdog=new DispatcherTimer();
        CultureInfo culture {get{return Locale.Culture;}}
        static readonly Brush Ink=BrushOf("#F1F1F1"), Silver=BrushOf("#C3C3C3"), Soft=BrushOf("#A6A6A6"),
            Caution=BrushOf("#DEDEDE"), Fault=BrushOf("#FFFFFF"), Primary=BrushOf("#F2F2F2");
        static Brush BrushOf(string value){
            var b=(SolidColorBrush)new BrushConverter().ConvertFromString(value);
            b.Freeze();
            return b;
        }
        T View<T>(string id) where T:FrameworkElement { return (T)win.FindName(id); }
        TextBlock Text(string id) {return View<TextBlock>(id);}
        Button Btn(string id){return View<Button>(id);}
        [STAThread] static int Main(string[] args){
#if !PREVIEW
            if(args.Length==1 && args[0]=="--remove-startup"){
                try{if(SameEntry(LoginValue()))SetLogin(false);return 0;}catch{return 1;}
            }
            login=args.Length==1 && args[0]==startupArg;
            monitor=login;
            if(login && SessionOpen())return 0;
            if(!login && !Admin()){
                if(args.Length!=0)return 1;
                return Elevate()?0:1;
            }
            try {
                if(LaunchAvailableUpdate())return 0;
            }catch(Exception ex){
                MessageBox.Show(Locale.Tr("Could not open the update. Using the original version.\n\n")+ex.GetBaseException().Message,
                    "FlowMerge",MessageBoxButton.OK,MessageBoxImage.Warning);
            }
#endif
            bool created;
            using(var mutex=new Mutex(true,
#if PREVIEW
                @"Local\FlowMerge-Preview-"+Process.GetCurrentProcess().Id.ToString(CultureInfo.InvariantCulture),
#else
                monitor ? monitorLock : dashboardLock,
#endif
                out created)){
                if(!created) {
                    if(login)return 0;
                    MessageBox.Show(Locale.Tr("FlowMerge is already open. Click its icon in the system tray."),"FlowMerge");
                    return 0;
                }
                var app=new App();
                try { return app.Run(); }
                catch(Exception ex){
#if PREVIEW
                    Console.Error.WriteLine(ex);
#else
                    MessageBox.Show(ex.GetBaseException().Message,Locale.Tr("Could not start FlowMerge"),MessageBoxButton.OK,MessageBoxImage.Error);
#endif
                    return 1;
                }
                finally {app.DisposeResources();}
            }
        }
        int Run(){
            var gui=new Application();
            gui.ShutdownMode=ShutdownMode.OnMainWindowClose;
            using(var ui=Payload.Open("Panel.xaml")) win=(Window)XamlReader.Load(ui);
            gui.MainWindow=win;
            gui.Resources[typeof(ToolTip)]=win.Resources[typeof(ToolTip)];
            var area=SystemParameters.WorkArea;
            double factor=Math.Min(1,Math.Min((area.Width-16)/win.Width,(area.Height-16)/win.Height));
            win.Width*=factor;
            win.Height*=factor;
            using(var data=Payload.Open("FlowMerge.ico")){
                var decoder=new IconBitmapDecoder(data,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad);
                var large=decoder.Frames.OrderByDescending(x=>x.PixelWidth).First();
                win.Icon=large;
                View<Image>("Logo").Source=large;
            }
            using(var data=Payload.Open("FlowMerge.ico")) using(var tmp=new Drawing.Icon(data,32,32))
                icon=(Drawing.Icon)tmp.Clone();
            plot=new SpeedPlot();
            View<Grid>("Plot").Children.Add(plot);
            View<Grid>("Top").MouseLeftButtonDown+=delegate(object sender,MouseButtonEventArgs e){
                if(e.ButtonState==MouseButtonState.Pressed) win.DragMove();
            };
            Btn("Merge").Click+=delegate { if(CanControl())Act("merge"); };
            Btn("VPN").Click+=delegate { if(CanControl())Act("vpn"); };
            Btn("Game").Click+=delegate { if(CanControl())Send("game",false,!current.Game,null); };
            Btn("Import").Click+=delegate { if(CanControl())Import(); };
            Btn("Help").Click+=delegate { Help(); };
            ConfigureUpdates();
            Preferences();
            ConfigureSettings();
            ConfigureMotion();
            Btn("Close").Click+=delegate { win.Close(); };
            Btn("Min").Click+=delegate { Hide(); };
            win.StateChanged+=delegate { if(win.WindowState==WindowState.Minimized) Hide(); };
            win.Closing+=OnClosing;
            Busy(true,Locale.Tr("Checking connections…"));
#if PREVIEW
            return RenderingTest();
#else
            tray=new Forms.NotifyIcon{Icon=icon,Text="FlowMerge",Visible=true};
            var menu=new Forms.ContextMenuStrip{
                BackColor=Drawing.Color.FromArgb(22,22,22),ForeColor=Drawing.Color.WhiteSmoke,
                ShowImageMargin=false,Renderer=new TrayRenderer()
            };
            menu.Items.Add(Locale.Tr("Open FlowMerge"),null,delegate{Restore();});
            menu.Items.Add(Locale.Tr("Settings"),null,delegate{Restore();ShowSettings(true);});
            menu.Items.Add(Locale.Tr("Quit"),null,delegate{ExitFromTray();});
            tray.ContextMenuStrip=menu;
            tray.MouseClick+=delegate(object sender,Forms.MouseEventArgs e){if(e.Button==Forms.MouseButtons.Left)Restore();};
            tray.BalloonTipClicked+=delegate{Restore();};
            string folder=Payload.Unpack(WorkerRoot());
            StartWorker(folder,monitor?"monitor":"session");
            bool startHidden=login && On("TrayToggle");
            hidden=startHidden;
            gui.Startup+=delegate{StartAutoUpdates(folder);};
            if(startHidden)return gui.Run();
            return gui.Run(win);
#endif
        }
        void StartWorker(string folder,string mode){
            child=new Process();
            var info=new ProcessStartInfo(Path.Combine(folder,"FlowCore.exe"),mode){
                WorkingDirectory=folder, UseShellExecute=false,CreateNoWindow=true,
                RedirectStandardInput=true,RedirectStandardOutput=true,StandardOutputEncoding=new UTF8Encoding(false)
            };
            string system=Environment.SystemDirectory;
            info.EnvironmentVariables["PATH"]=system+";"+Path.Combine(system,@"WindowsPowerShell\v1.0");
            child.StartInfo=info;
            child.OutputDataReceived+=delegate(object sender,DataReceivedEventArgs e){
                if(e.Data==null)return;
                win.Dispatcher.BeginInvoke(new Action(delegate{
                    if(lost || done)return;
                    if(!e.Data.StartsWith("{\"Mode\":",StringComparison.Ordinal))return;
                    try{Update(json.Deserialize<Report>(e.Data));}
                    catch(Exception){Disconnected(Locale.Tr("Invalid response from the network engine."));}
                }));
            };
            child.EnableRaisingEvents=true;
            child.Exited+=delegate{
                win.Dispatcher.BeginInvoke(new Action(delegate{
                    if(closing){done=true;win.Close();}
                    else Disconnected(Locale.Tr("The network engine stopped. Check WireGuard and restart FlowMerge."));
                }));
            };
            if(!child.Start())throw new IOException(Locale.Tr("Could not start the network engine."));
            child.BeginOutputReadLine();
            watchdog.Interval=TimeSpan.FromSeconds(2);
            watchdog.Tick+=delegate{
                if(lost || done)return;
                if(monitor && SessionOpen()){done=true;win.Close();return;}
                if((DateTime.UtcNow-lastData).TotalSeconds>(busy?60:8)){
                    Text("Hint").Text=Locale.Tr("The engine is not responding. Check the network and WireGuard.");
                    Text("Hint").Foreground=Fault;
                    View<Border>("StatusBadge").Background=FaultTint;
                    Text("Status").Text=Locale.Tr("No data");
                    View<System.Windows.Shapes.Ellipse>("Led").Fill=Fault;
                    if(tray!=null)tray.Text=Locale.Tr("FlowMerge • No data");
                    if(busy && (DateTime.UtcNow-lastData).TotalSeconds>90)
                        Disconnected(Locale.Tr("The engine is not responding. Restart FlowMerge and check WireGuard."));
                }
            };
            watchdog.Start();
        }
        void DisposeResources(){
            watchdog.Stop();
            updateClock.Stop();
            if(tray!=null){tray.Visible=false;tray.Dispose();}
            if(icon!=null)icon.Dispose();
            if(child!=null){
                try{child.StandardInput.Close();}catch{}
                child.Dispose();
            }
        }
        void Disconnected(string message){
            if(lost)return;
            lost=true;
            closing=false;
            Busy(true,message);
            Text("Hint").Foreground=Fault;
            View<Border>("StatusBadge").Background=FaultTint;
            Text("Status").Text=Locale.Tr("No data");
            View<System.Windows.Shapes.Ellipse>("Led").Fill=Fault;
            if(tray!=null)tray.Text=Locale.Tr("FlowMerge • No data");
            Restore();
        }
        void Hide(){if(tray==null)return;hidden=true;win.Hide();}
        void Restore(){hidden=false;win.Show();win.WindowState=WindowState.Normal;win.Activate();}
        bool Ask(string question){
            return MessageBox.Show(win,question,"FlowMerge",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes;
        }
        void OnClosing(object sender,CancelEventArgs e){
            if(done || lost)return;
            e.Cancel=true;
            if(minimizeOnClose && !forceExit && !closing){Hide();return;}
            if(busy || closing)return;
            if(installingUpdate){
                MessageBox.Show(win,Locale.Tr("Wait for the installation to finish. You can minimize FlowMerge to the tray."),"FlowMerge");
                return;
            }
            if(current!=null && current.Mode!="idle" &&
                !Ask(Locale.Tr("Turn off ")+(current.Mode=="vpn"?"VPN":Locale.Tr("load balancing"))+Locale.Tr(" and quit?\n\nTo stay connected, choose No and minimize FlowMerge to the tray.")))return;
            closing=true;
            Send("quit",false,false,null);
        }
        void Act(string mode){
            if(busy || current==null)return;
            if(current.Mode==mode) {Send("off",false,false,null);return;}
            if(mode=="vpn" && !current.Profile){Import();return;}
            bool take=current.External;
            if(take && !Ask(Locale.Tr("net-merge is running. Quit it and ")+(mode=="vpn"?Locale.Tr("connect to WireGuard"):Locale.Tr("start load balancing in FlowMerge"))+Locale.Tr("?\n\nActive connections may drop. Your net-merge startup settings will stay the same.")))return;
            if(current.Mode=="vpn" && mode=="merge" && !Ask(Locale.Tr("Disconnect the VPN and start load balancing? Traffic will go directly through your network adapters.")))return;
            Send(mode,take,false,null);
        }
        void Send(string action,bool take,bool game,byte[] data){
            if(busy || lost)return;
            Busy(true,action=="vpn"?Locale.Tr("Starting WireGuard…"):action=="merge"?Locale.Tr("Connecting adapters…"):action=="off"?Locale.Tr("Restoring the direct connection…"):action=="quit"?Locale.Tr("Stopping the network engine…"):Locale.Tr("Saving settings…"));
            try{
                string line=json.Serialize(new {Action=action,TakeOver=take,Enabled=game,Data=data==null?null:Convert.ToBase64String(data)});
                // Keep the wire protocol ASCII regardless of the Windows console code page.
                byte[] input=Encoding.ASCII.GetBytes(line+"\n");
                try{
                    var pipe=child.StandardInput.BaseStream;
                    pipe.Write(input,0,input.Length);
                    pipe.Flush();
                }finally{Array.Clear(input,0,input.Length);}
            }catch{Disconnected(Locale.Tr("The network engine is unreachable. Restart FlowMerge."));}
        }
        void Busy(bool value,string caption){
            busy=value;
            Btn("LocaleSwitch").IsEnabled=!value && !checkingUpdate && !installingUpdate;
            task=caption;
            foreach(var name in new[]{"Merge","VPN","Import","Game"})Btn(name).IsEnabled=!busy;
            if(busy){
                Text("Hint").Text=task;
                Text("Hint").Foreground=Soft;
                lastData=DateTime.UtcNow;
            }
        }
        void Import(){
            if(busy || current==null || current.Mode=="vpn")return;
            var picker=new Microsoft.Win32.OpenFileDialog{Filter="WireGuard (*.conf)|*.conf",Title=Locale.Tr("Select a WireGuard profile"),CheckFileExists=true,Multiselect=false};
            if(picker.ShowDialog(win)!=true)return;
            if(current.Profile && !Ask(Locale.Tr("Replace the current WireGuard profile? The new one will be encrypted for your Windows account.")))return;
            byte[] bytes=null;
            try{
                using (var fs=File.OpenRead(picker.FileName)){
                    if(fs.Length<1 || fs.Length>65536)throw new IOException(Locale.Tr("Choose a file between 1 byte and 64 KiB."));
                    using(var reader=new BinaryReader(fs))bytes=reader.ReadBytes((int)fs.Length);
                }
                Send("import",false,false,bytes);
            }
            catch(Exception ex){MessageBox.Show(win,ex.Message,Locale.Tr("Import"),MessageBoxButton.OK,MessageBoxImage.Warning);}
            finally {if(bytes!=null)Array.Clear(bytes,0,bytes.Length);}
        }
        sealed class TrayRenderer:Forms.ToolStripProfessionalRenderer {
            protected override void OnRenderMenuItemBackground(Forms.ToolStripItemRenderEventArgs e){
                using(var fill=new Drawing.SolidBrush(e.Item.Selected?Drawing.Color.FromArgb(54,54,54):Drawing.Color.FromArgb(22,22,22)))
                    e.Graphics.FillRectangle(fill,0,0,e.Item.Width,e.Item.Height);
            }
            protected override void OnRenderItemText(Forms.ToolStripItemTextRenderEventArgs e){
                e.TextColor=Drawing.Color.WhiteSmoke;
                base.OnRenderItemText(e);
            }
            protected override void OnRenderToolStripBorder(Forms.ToolStripRenderEventArgs e){
                var size=e.ToolStrip.Size;
                using(var pen=new Drawing.Pen(Drawing.Color.FromArgb(59,59,59)))
                    e.Graphics.DrawRectangle(pen,0,0,size.Width-1,size.Height-1);
            }
        }
        void Help(){
            Text("GuideMerge").Text=(Locale.Tr("FlowMerge distributes new connections across independent networks. Parallel downloads can use multiple links. Each TCP connection stays on one adapter.\n\n")+
                Locale.Tr("When only one link is available and traffic is low, balancing pauses. It resumes once a second link is stable.\n\n")).TrimEnd();
            Text("GuideGame").Text=Locale.Tr("Game mode steers new downloads away from an adapter carrying a game or a call when another link is available.\n\n").TrimEnd();
            Text("GuideVPN").Text=Locale.Tr("WireGuard pauses balancing and routes IPv4 and IPv6 through one VPN. Traffic may go directly during a switch or before confirmation. If the server is unreachable, disconnect the VPN to restore normal access.\n\n").TrimEnd();
            Text("GuideTraffic").Text=Locale.Tr("The graph includes traffic from all apps on your physical adapters. Hover to inspect a sample. Minimize to keep the network running. Use Quit in the tray menu to exit.\n\n").TrimEnd();
            Text("GuideCredit").Text="FlowMerge "+ReleaseInfo.Version+Locale.Tr("  •  Based on net-merge 0.4.7 (MIT).");
            View<StackPanel>("OptionsPage").Visibility=Visibility.Collapsed;
            var guide=View<Grid>("GuidePage");
            guide.Visibility=Visibility.Visible;
            Enter(guide,0);
            Btn("GoBack").Focus();
        }
        void BackToOptions(){
            View<Grid>("GuidePage").Visibility=Visibility.Collapsed;
            View<StackPanel>("OptionsPage").Visibility=Visibility.Visible;
            Btn("Help").Focus();
        }
    }
}
