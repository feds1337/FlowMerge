using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;
using Forms=System.Windows.Forms;

namespace FlowMerge {
    public sealed class UpdateReply {
        public string Error {get;set;}
        public string Version {get;set;}
        public string Path {get;set;}
        public string Notes {get;set;}
    }
    internal sealed partial class App {
        internal const string prefs=@"HKEY_CURRENT_USER\Software\FlowMerge";
        readonly DispatcherTimer updateClock=new DispatcherTimer();
        string updateFolder;
        bool checkingUpdate,installingUpdate,pendingUpdate;
        UpdateReply available;

        // Run update requests separately from the routing process, so even a
        // hung HTTP request cannot pause handshakes, balancing or the graph.
        static UpdateReply QueryUpdate(string folder,string verb) {
            var psi=new ProcessStartInfo(Path.Combine(folder,"FlowCore.exe"),"updates "+verb){
                WorkingDirectory=folder,UseShellExecute=false,CreateNoWindow=true,
                RedirectStandardOutput=true,StandardOutputEncoding=new UTF8Encoding(false)
            };
            psi.EnvironmentVariables["PATH"]=Environment.SystemDirectory;
            using(var p=Process.Start(psi)){
                if(p==null)throw new IOException(Locale.Tr("Could not start the update check."));
                var line=p.StandardOutput.ReadToEnd();
                if(!p.WaitForExit(5000) || p.ExitCode!=0 || line.Length>50000)
                    throw new IOException(Locale.Tr("The update engine did not respond."));
                UpdateReply result=new JavaScriptSerializer().Deserialize<UpdateReply>(line);
                if(result==null)throw new IOException(Locale.Tr("The update engine returned no data."));
                if(!String.IsNullOrEmpty(result.Error))throw new IOException(Locale.Error(result.Error));
                if(!String.IsNullOrEmpty(result.Version) && !Regex.IsMatch(result.Version,@"^[0-9]{1,4}\.[0-9]{1,4}\.[0-9]{1,4}$"))
                    throw new IOException(Locale.Tr("Unsupported version number."));
                return result;
            }
        }

        // Called before creating the single-instance mutex. The protected
        // worker checks the pinned signature and entire file offline on every run.
        static bool LaunchAvailableUpdate(){
            string programs=Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string updates=Path.Combine(programs,"FlowMerge","Updates")+Path.DirectorySeparatorChar;
            if(!Directory.Exists(updates))return false;
            string folder=Payload.Unpack(programs);
            var reply=QueryUpdate(folder,"lookup");
            if(String.IsNullOrEmpty(reply.Path))return false;
            string path=Path.GetFullPath(reply.Path);
            if(!path.StartsWith(updates,StringComparison.OrdinalIgnoreCase) ||
                !path.EndsWith(".exe",StringComparison.OrdinalIgnoreCase) ||
                String.Equals(path,typeof(App).Assembly.Location,StringComparison.OrdinalIgnoreCase))
                throw new IOException(Locale.Tr("Unexpected update path."));
            var version=FileVersionInfo.GetVersionInfo(path);
            if(version.FileVersion!=reply.Version+".0" || version.ProductName!="FlowMerge" ||
                new Version(reply.Version)<=new Version(ReleaseInfo.Version))
                throw new IOException(Locale.Tr("The file version differs from the signed version."));
            using(var proc=Process.Start(new ProcessStartInfo(path){UseShellExecute=false,
                    WorkingDirectory=Path.GetDirectoryName(path)})){
                return proc!=null;
            }
        }

        void ConfigureUpdates(){
            Text("BuildNumber").Text="FlowMerge  v"+ReleaseInfo.Version;
            Text("ChannelLabel").Text=Locale.Tr("Installed ")+ReleaseInfo.Version+"   ·   GitHub Releases";
            var auto=View<CheckBox>("AutoUpdates");
            try{auto.IsChecked=Convert.ToInt32(Registry.GetValue(prefs,"AutoCheck",1)??1)!=0;}
            catch{auto.IsChecked=false;}
            auto.Click+=delegate{
                try {Registry.SetValue(prefs,"AutoCheck",auto.IsChecked==true?1:0,RegistryValueKind.DWord);}
                catch{MessageBox.Show(win,Locale.Tr("Could not save this preference."),"FlowMerge");}
            };
            Btn("Updates").Click+=delegate{
                View<Grid>("UpdateOverlay").Visibility=Visibility.Visible;
                Btn("DismissUpdate").Focus();
                if(!pendingUpdate && available==null && !checkingUpdate && !installingUpdate)
                    UpdateRequest(false,false);
            };
            Btn("DismissUpdate").Click+=delegate{CloseUpdatePanel();};
            win.PreviewKeyDown+=delegate(object sender,KeyEventArgs args){
                if(args.Key==Key.Escape && View<Grid>("UpdateOverlay").IsVisible){
                    args.Handled=true;
                    CloseUpdatePanel();
                }
            };
            Btn("UpdateAction").Click+=delegate{
                if(pendingUpdate){CloseUpdatePanel();return;}
                UpdateRequest(available!=null,false);
            };
        }
        void CloseUpdatePanel(){
            View<Grid>("UpdateOverlay").Visibility=Visibility.Collapsed;
            Btn("Updates").Focus();
        }
        void StartAutoUpdates(string folder){
            if(updateFolder!=null)return;
            updateFolder=folder;
            updateClock.Interval=TimeSpan.FromMinutes(30);
            updateClock.Tick+=delegate{AutoUpdateIfDue();};
            updateClock.Start();
            AutoUpdateIfDue();
        }
        void AutoUpdateIfDue(){
            if(available!=null || pendingUpdate || closing || lost || done || View<CheckBox>("AutoUpdates").IsChecked!=true)return;
            long last=0;
            try{last=Convert.ToInt64(Registry.GetValue(prefs,"LastUpdateCheck",0L)??0L);}
            catch{}
            long delta=DateTime.UtcNow.Ticks-last;
            if(delta<0 || delta>=TimeSpan.TicksPerDay)UpdateRequest(false,true);
        }
        static string Notes(string content){
            // Plain text only. URL handlers, HTML and remote images are never enabled.
            if(String.IsNullOrWhiteSpace(content))return Locale.Tr("Release signature verified. The update will open next time you launch FlowMerge.");
            string text=Regex.Replace(content,@"(?m)^#{1,6}\s*","").Replace("**","").Replace("\u0060","");
            return Regex.Replace(text,@"\[([^\]\n]+)\]\([^\)\n]*\)","$1");
        }
        void ShowUpdate(string title,string description,string button,bool active,bool error){
            Text("UpdateState").Text=title;
            Text("UpdateState").Foreground=error?Amber:Mint;
            Text("UpdateNotes").Text=description;
            Btn("UpdateAction").Content=button;
            Btn("UpdateAction").IsEnabled=active;
        }
        string installedVersion;
        void ShowRestart(){
            Text("UpdateLabel").Text=Locale.Tr("Ready ")+installedVersion;
            ShowUpdate(Locale.Tr("Version ")+installedVersion+Locale.Tr(" is ready"),
                Locale.Tr("The update will open next time you launch FlowMerge. Your current connections stay active."),
                Locale.Tr("Done"),true,false);
        }
        async void UpdateRequest(bool install,bool background){
            if(checkingUpdate || installingUpdate || pendingUpdate || updateFolder==null || done || closing)return;
            Btn("LocaleSwitch").IsEnabled=false;
            installingUpdate=install;
            checkingUpdate=!install;
            string folder=updateFolder;
            string verb=install?"install "+available.Version:"check";
            if(install)ShowUpdate(Locale.Tr("Installing ")+available.Version,Locale.Tr("Checking the signature, file size and SHA-256. You can minimize this window."),Locale.Tr("Downloading…"),false,false);
            else ShowUpdate(Locale.Tr("Checking releases…"),Locale.Tr("Looking for a stable release on GitHub."),Locale.Tr("Checking…"),false,false);
            try{
                UpdateReply reply=await Task.Run(()=>QueryUpdate(folder,verb));
                if(done || closing)return;
                if(install){
                    if(String.IsNullOrEmpty(reply.Path))throw new IOException(Locale.Tr("The update file was not found."));
                    pendingUpdate=true;
                    available=null;
                    installedVersion=reply.Version;
                    ShowRestart();
                }else{
                    try{Registry.SetValue(prefs,"LastUpdateCheck",DateTime.UtcNow.Ticks,RegistryValueKind.QWord);}catch{}
                    if(String.IsNullOrEmpty(reply.Version)){
                        available=null;
                        Text("UpdateLabel").Text=Locale.Tr("Updates");
                        ShowUpdate(Locale.Tr("You’re up to date"),Locale.Tr("You have the latest stable release from GitHub."),Locale.Tr("Check again"),true,false);
                    }else{
                        available=reply;
                        Text("UpdateLabel").Text=Locale.Tr("Update to ")+reply.Version;
                        ShowUpdate(Locale.Tr("Version ")+reply.Version+Locale.Tr("  ·   Signature verified"),Notes(reply.Notes),Locale.Tr("Download and install"),true,false);
                        if(background && tray!=null)
                            tray.ShowBalloonTip(5000,"FlowMerge",Locale.Tr("A new version is available on GitHub. Version ")+reply.Version+".",Forms.ToolTipIcon.Info);
                    }
                }
            }catch(Exception ex){
                if(done || closing)return;
                available=null;
                Text("UpdateLabel").Text=Locale.Tr("Updates");
                ShowUpdate(install?Locale.Tr("Installation failed"):Locale.Tr("Update check failed"),ex.GetBaseException().Message,Locale.Tr("Retry"),true,true);
            }finally{checkingUpdate=installingUpdate=false;Btn("LocaleSwitch").IsEnabled=!busy && !lost;}
        }
    }
}
