using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace FlowMerge {
    internal static class Locale {
        static readonly Dictionary<string,string> russian;
        public static bool Russian;
        public static CultureInfo Culture {
            get {return CultureInfo.GetCultureInfo(Russian ? "ru-RU" : "en-US");}
        }
        static Locale(){
            using(var reader=new StreamReader(Payload.Open("ru.json")))
                russian=new JavaScriptSerializer().Deserialize<Dictionary<string,string>>(reader.ReadToEnd());
#if !PREVIEW
            string language=CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
            try {language=Registry.GetValue(App.prefs,"Language",language) as string;}
            catch { }
            Russian=language=="ru";
#endif
        }
        public static string Tr(string english){
            string t;
            return Russian && english!=null && russian.TryGetValue(english,out t) ? t : english;
        }
        public static string Error(string text){
            if(!Russian || String.IsNullOrEmpty(text))return text;
            string result;
            if(russian.TryGetValue(text,out result))return result;
            // Preserve the OS or driver diagnostic that follows a translated prefix.
            foreach(var entry in russian){
                if(entry.Key.Length>12 && entry.Key.EndsWith(" ",StringComparison.Ordinal)
                    && text.StartsWith(entry.Key,StringComparison.Ordinal))
                    return entry.Value+Error(text.Substring(entry.Key.Length));
                if(!entry.Key.Contains("%"))continue;
                var pattern=Regex.Escape(entry.Key).Replace("%d","([0-9]+)").Replace("%s","([^()]+)");
                var match=Regex.Match(text,"^"+pattern,RegexOptions.CultureInvariant);
                if(!match.Success)continue;
                int n=1;
                var label=Regex.Replace(entry.Value,"%[ds]",m=>match.Groups[n++].Value);
                return label+text.Substring(match.Length);
            }
            return text;
        }
    }

    internal sealed partial class App {
        readonly List<Action> labels=new List<Action>();
        bool concealed;
        void CollectLabels(DependencyObject element){
            var t=element as TextBlock;
            var c=element as ContentControl;
            var e=element as FrameworkElement;
            if(t!=null && !String.IsNullOrEmpty(t.Text)){
                string value=t.Text;
                labels.Add(()=>t.Text=Locale.Tr(value));
            }
            if(c!=null && c.Content is string){
                string value=(string)c.Content;
                labels.Add(()=>c.Content=Locale.Tr(value));
            }
            if(e!=null && e.ToolTip is string){
                string value=(string)e.ToolTip;
                labels.Add(()=>e.ToolTip=Locale.Tr(value));
            }
            string name=AutomationProperties.GetName(element);
            if(!String.IsNullOrEmpty(name))labels.Add(()=>AutomationProperties.SetName(element,Locale.Tr(name)));
            foreach(object child in LogicalTreeHelper.GetChildren(element)){
                var next=child as DependencyObject;
                if(next!=null)CollectLabels(next);
            }
        }
        void Preferences(){
            CollectLabels((DependencyObject)win.Content);
#if !PREVIEW
            try {concealed=Convert.ToInt32(Registry.GetValue(prefs,"HideAddresses",0))==1;} catch { }
#endif
            ApplyLanguage();
            Btn("LocaleSwitch").Click+=delegate{
                if(checkingUpdate || installingUpdate || busy || lost)return;
                Locale.Russian=!Locale.Russian;
                ApplyLanguage();
                SavePref("Language",Locale.Russian?"ru":"en");
            };
            Btn("Privacy").Click+=delegate{
                concealed=!concealed;
                RefreshPrivacy();
                SavePref("HideAddresses",concealed?1:0);
            };
            foreach(int seconds in new[]{15,30,60}){
                int interval=seconds;
                Btn("Range"+seconds).Click+=delegate{SelectRange(interval);SavePref("GraphSeconds",interval);};
            }
            SelectRange(SavedRange());
        }
        void SavePref(string key,object value){
#if !PREVIEW
            try {Registry.SetValue(prefs,key,value);}
            catch {MessageBox.Show(win,Locale.Tr("Could not save this preference."),"FlowMerge");}
#endif
        }
        void SelectRange(int seconds){
            int before=plot.Interval;
            plot.Interval=seconds;
            var rail=Offset(View<Border>("RangeSelection"));
            Transition(rail,TranslateTransform.XProperty,seconds==15?0:seconds==30?47:94,250);
            if(before!=seconds)Transition(plot,UIElement.OpacityProperty,1,300,.48);
            foreach(int i in new[]{15,30,60}){
                var b=Btn("Range"+i);
                b.Background=Brushes.Transparent;
                b.Foreground=i==seconds?Primary:Soft;
            }
        }
        void ApplyLanguage(){
            foreach(var apply in labels)apply();
            Btn("LocaleSwitch").Content=Locale.Russian?"EN":"RU";
            Btn("LocaleSwitch").ToolTip=Locale.Tr("Switch to Russian");
            if(tray!=null){
                tray.ContextMenuStrip.Items[0].Text=Locale.Tr("Open FlowMerge");
                tray.ContextMenuStrip.Items[1].Text=Locale.Tr("Settings");
                tray.ContextMenuStrip.Items[2].Text=Locale.Tr("Quit");
            }
            Text("ChannelLabel").Text=Locale.Tr("Installed ")+ReleaseInfo.Version+"   ·   GitHub Releases";

            if(available!=null){
                Text("UpdateLabel").Text=Locale.Tr("Update to ")+available.Version;
                ShowUpdate(Locale.Tr("Version ")+available.Version+Locale.Tr("  ·   Signature verified"),Notes(available.Notes),Locale.Tr("Download and install"),true,false);
            }
            if(pendingUpdate)ShowRestart();
            plot.InvalidateVisual();
            RefreshPrivacy();
        }
        void RefreshPrivacy(){
            RefreshSettings();
            Text("PrivacyText").Text=Locale.Tr(concealed?"Show IPs":"Hide IPs");
            View<System.Windows.Shapes.Path>("HiddenLine").Visibility=concealed?Visibility.Visible:Visibility.Collapsed;
            if(current!=null && !lost)Update(current,true);
        }
    }
}
