using Microsoft.Win32;
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace FlowMerge {
    internal sealed partial class App {
        const string loginKey=@"Software\Microsoft\Windows\CurrentVersion\Run";
        const string dashboardLock=@"Global\FlowMerge-Dashboard-1";
        const string monitorLock=@"Local\FlowMerge-Login-1";
        const string startupArg="--startup";
        static bool login=false,monitor;
        bool minimizeOnClose,forceExit,notifyReleases,settingsReady;
        static string Executable {get{return typeof(App).Assembly.Location;}}
        static string LoginCommand {
            get {
                // Keep the stable installed launcher when a verified in-app update is running.
                string path=Executable;
                var home=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"FlowMerge");
                var entry=Path.Combine(home,"FlowMerge.exe");
                if(path.StartsWith(Path.Combine(home,"Updates")+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)
                    && File.Exists(entry) && new Version(FileVersionInfo.GetVersionInfo(entry).FileVersion)>=new Version(1,3,0,0))path=entry;
                return "\""+path+"\" "+startupArg;
            }
        }
        static bool Admin(){
            using(var me=WindowsIdentity.GetCurrent())
                return new WindowsPrincipal(me).IsInRole(WindowsBuiltInRole.Administrator);
        }
        static bool SessionOpen(){
            try{
                Mutex m;
                if(!Mutex.TryOpenExisting(dashboardLock,System.Security.AccessControl.MutexRights.Synchronize,out m))return false;
                m.Dispose();
                return true;
            }catch(UnauthorizedAccessException){return true;}
        }
        static bool Elevate(){
            try{
                var start=new ProcessStartInfo(Executable,"--controls"){
                    UseShellExecute=true,Verb="runas",WorkingDirectory=Path.GetDirectoryName(Executable)
                };
                using(var p=Process.Start(start))return p!=null;
            }catch(Win32Exception e){
                if(e.NativeErrorCode!=1223)MessageBox.Show(e.Message,"FlowMerge");
                return false;
            }
        }
        bool CanControl(){
            if(!monitor)return true;
            if(Elevate()){done=true;win.Close();}
            return false;
        }
        static string WorkerRoot(){
            if(!monitor || Admin())return Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"FlowMerge","Monitor");
        }
        static bool Option(string key,bool fallback){
#if !PREVIEW
            try {return Convert.ToInt32(Registry.GetValue(prefs,key,fallback?1:0)??(fallback?1:0))==1;}
            catch {}
#endif
            return fallback;
        }
        static int SavedRange(){
#if !PREVIEW
            try{
                int v=Convert.ToInt32(Registry.GetValue(prefs,"GraphSeconds",60));
                if(v==15||v==30)return v;
            }catch{}
#endif
            return 60;
        }
        // The only launch argument registered for sign-in selects a read-only worker.
        // Starting the elevated dashboard is a separate, interactive decision.
        static string LoginValue(){
            using(var key=Registry.CurrentUser.OpenSubKey(loginKey))
                return key==null?null:key.GetValue("FlowMerge",null,RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
        }
        static bool SameEntry(string value){
            return String.Equals(value,LoginCommand,StringComparison.OrdinalIgnoreCase);
        }
        static void SetLogin(bool enable){
            string command=LoginCommand;
            if(enable && command.Length>260)throw new IOException(Locale.Tr("The startup path is too long. Install FlowMerge with the MSI."));
            using(var key=Registry.CurrentUser.CreateSubKey(loginKey)){
                object old=key.GetValue("FlowMerge",null,RegistryValueOptions.DoNotExpandEnvironmentNames);
                if(old!=null && !SameEntry(old as string))
                    throw new IOException(Locale.Tr("Another copy owns the startup entry. Disable it in that copy first."));
                if(enable)key.SetValue("FlowMerge",command,RegistryValueKind.String);
                else if(old!=null)key.DeleteValue("FlowMerge",false);
            }
            if(SameEntry(LoginValue())!=enable)throw new IOException(Locale.Tr("Could not save this preference."));
        }
        CheckBox Toggle(string id){return View<CheckBox>(id);}
        bool On(string id){return Toggle(id).IsChecked==true;}
        bool SettingsOpen {get{return sheetOpen;}}
        void ShowSettings(bool show){
            if(show && updateOpen)CloseUpdatePanel();
            Overlay(true,show);
            if(show){
                if(View<Grid>("GuidePage").Visibility==Visibility.Visible)BackToOptions();
#if !PREVIEW
                try{Toggle("LoginToggle").IsChecked=SameEntry(LoginValue());}
                catch{Toggle("LoginToggle").IsEnabled=false;}
#endif
                RefreshSettings();
                Btn("DismissSettings").Focus();
            }else Btn("Settings").Focus();
        }
        void RefreshSettings(){
            if(!settingsReady)return;
            Toggle("TrayToggle").IsEnabled=On("LoginToggle") && Toggle("LoginToggle").IsEnabled;
            Toggle("HideToggle").IsChecked=concealed;
            Toggle("DailyToggle").IsChecked=On("AutoUpdates");
            Toggle("NotifyToggle").IsEnabled=On("DailyToggle");
            string close=Locale.Tr(minimizeOnClose?"Minimize to tray":"Quit FlowMerge");
            Btn("Close").ToolTip=close;
            System.Windows.Automation.AutomationProperties.SetName(Btn("Close"),close);
        }
        void ConfigureSettings(){
            Btn("Settings").Click+=delegate{ShowSettings(true);};
            Btn("GoBack").Click+=delegate{BackToOptions();};
            Btn("DoneSettings").Click+=delegate{ShowSettings(false);};
            Btn("DismissSettings").Click+=delegate{ShowSettings(false);};
            minimizeOnClose=Option("CloseToTray",false);
            notifyReleases=Option("NotifyUpdates",true);
            Toggle("TrayToggle").IsChecked=Option("LoginTray",true);
            Toggle("CloseToggle").IsChecked=minimizeOnClose;
            Toggle("NotifyToggle").IsChecked=notifyReleases;
            Toggle("LoginToggle").Click+=delegate{
#if !PREVIEW
                bool enable=On("LoginToggle");
                try{SetLogin(enable);}
                catch(Exception e){
                    Toggle("LoginToggle").IsChecked=!enable;
                    MessageBox.Show(win,e.Message,"FlowMerge",MessageBoxButton.OK,MessageBoxImage.Warning);
                }
#endif
                RefreshSettings();
            };
            Toggle("TrayToggle").Click+=delegate{SavePref("LoginTray",On("TrayToggle")?1:0);};
            Toggle("CloseToggle").Click+=delegate{
                minimizeOnClose=On("CloseToggle");SavePref("CloseToTray",minimizeOnClose?1:0);
                RefreshSettings();
            };
            Toggle("NotifyToggle").Click+=delegate{
                notifyReleases=On("NotifyToggle");SavePref("NotifyUpdates",notifyReleases?1:0);
            };
            Toggle("HideToggle").Click+=delegate{
                concealed=On("HideToggle");SavePref("HideAddresses",concealed?1:0);RefreshPrivacy();
            };
            Toggle("DailyToggle").Click+=delegate{
                Toggle("AutoUpdates").IsChecked=On("DailyToggle");SavePref("AutoCheck",On("DailyToggle")?1:0);RefreshSettings();
            };
            win.PreviewKeyDown+=delegate(object sender,KeyEventArgs e){
                if(e.Key==Key.OemComma && Keyboard.Modifiers==ModifierKeys.Control){
                    ShowSettings(!SettingsOpen);e.Handled=true;
                }else if(e.Key==Key.Escape && SettingsOpen){
                    if(View<Grid>("GuidePage").Visibility==Visibility.Visible)BackToOptions();
                    else ShowSettings(false);
                    e.Handled=true;
                }
            };
            settingsReady=true;
            RefreshSettings();
        }
        void ExitFromTray(){
            forceExit=true;
            try {Restore();if(SettingsOpen)ShowSettings(false);win.Close();}
            finally {forceExit=false;}
        }
    }
}
