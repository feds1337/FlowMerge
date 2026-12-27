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
[assembly: AssemblyDescription("FlowMerge • Панель сети")]
[assembly: AssemblyProduct("FlowMerge")]
[assembly: AssemblyCopyright("FlowMerge, based on net-merge (MIT)")]
namespace FlowMerge {
    public sealed class Link {
        public string Name {get;set;}
        public string IP {get;set;}
        public string IP6 {get;set;}
        public string State {get;set;}
        public string State6 {get;set;}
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
            if (s == null) throw new InvalidDataException("Нет ресурса " + name);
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
                    throw new IOException("Недопустимый путь к компоненту.");
                using(var existing=File.OpenRead(dest)){
                    if(!String.Equals(expected,Digest(existing),StringComparison.Ordinal))
                        throw new IOException("Компонент "+name+" изменён. Удалите папку "+folder+" и откройте FlowMerge заново.");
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
                if((File.GetAttributes(d)&FileAttributes.ReparsePoint)!=0) throw new IOException("Неверный каталог FlowMerge.");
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
        string task="Запуск…";
        DateTime lastData=DateTime.UtcNow;
        readonly DispatcherTimer watchdog=new DispatcherTimer();
        readonly CultureInfo ru=CultureInfo.GetCultureInfo("ru-RU");
        static readonly Brush Mint=BrushOf("#50E3B0"), Iris=BrushOf("#A2AEFF"), Soft=BrushOf("#A2B3CA"),
            Amber=BrushOf("#FFD28D"), Red=BrushOf("#FF9A9E"), Primary=BrushOf("#F2F6FF");
        static Brush BrushOf(string value){
            var b=(SolidColorBrush)new BrushConverter().ConvertFromString(value);
            b.Freeze();
            return b;
        }
        T View<T>(string id) where T:FrameworkElement { return (T)win.FindName(id); }
        TextBlock Text(string id) {return View<TextBlock>(id);}
        Button Btn(string id){return View<Button>(id);}
        [STAThread] static int Main(){
#if !PREVIEW
            try {
                if(LaunchAvailableUpdate())return 0;
            }catch(Exception ex){
                MessageBox.Show("Не удалось открыть обновление. Используется исходная версия.\n\n"+ex.GetBaseException().Message,
                    "FlowMerge",MessageBoxButton.OK,MessageBoxImage.Warning);
            }
#endif
            bool created;
            using(var mutex=new Mutex(true,
#if PREVIEW
                @"Local\FlowMerge-Preview",
#else
                @"Global\FlowMerge-Dashboard-1",
#endif
                out created)){
                if(!created) {
                    MessageBox.Show("FlowMerge уже открыт. Нажмите на значок в трее.","FlowMerge");
                    return 0;
                }
                var app=new App();
                try { return app.Run(); }
                catch(Exception ex){
#if PREVIEW
                    Console.Error.WriteLine(ex);
#else
                    MessageBox.Show(ex.GetBaseException().Message,"Не удалось запустить FlowMerge",MessageBoxButton.OK,MessageBoxImage.Error);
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
            Btn("Merge").Click+=delegate { Act("merge"); };
            Btn("VPN").Click+=delegate { Act("vpn"); };
            Btn("Game").Click+=delegate { Send("game",false,!current.Game,null); };
            Btn("Import").Click+=delegate { Import(); };
            Btn("Help").Click+=delegate { Help(); };
            ConfigureUpdates();
            Btn("Close").Click+=delegate { win.Close(); };
            Btn("Min").Click+=delegate { Hide(); };
            win.StateChanged+=delegate { if(win.WindowState==WindowState.Minimized) Hide(); };
            win.Closing+=OnClosing;
            Busy(true,"Проверка подключений…");
#if PREVIEW
            return RenderingTest();
#else
            tray=new Forms.NotifyIcon{Icon=icon,Text="FlowMerge",Visible=true};
            var menu=new Forms.ContextMenuStrip();
            menu.Items.Add("Открыть FlowMerge",null,delegate{Restore();});
            menu.Items.Add("Выход",null,delegate{Restore();win.Close();});
            tray.ContextMenuStrip=menu;
            tray.MouseClick+=delegate(object sender,Forms.MouseEventArgs e){if(e.Button==Forms.MouseButtons.Left)Restore();};
            tray.BalloonTipClicked+=delegate{Restore();};
            string folder=Payload.Unpack(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles));
            StartWorker(folder,"session");
            win.ContentRendered+=delegate{StartAutoUpdates(folder);};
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
                    catch(Exception){Disconnected("Некорректный ответ сетевого модуля.");}
                }));
            };
            child.EnableRaisingEvents=true;
            child.Exited+=delegate{
                win.Dispatcher.BeginInvoke(new Action(delegate{
                    if(closing){done=true;win.Close();}
                    else Disconnected("Сетевой модуль остановлен. Проверьте WireGuard и перезапустите FlowMerge.");
                }));
            };
            if(!child.Start())throw new IOException("Не удалось запустить сетевой модуль.");
            child.BeginOutputReadLine();
            watchdog.Interval=TimeSpan.FromSeconds(2);
            watchdog.Tick+=delegate{
                if(lost || done)return;
                if((DateTime.UtcNow-lastData).TotalSeconds>(busy?60:8)){
                    Text("Hint").Text="Модуль не отвечает. Проверьте состояние сети и WireGuard.";
                    Text("Hint").Foreground=Red;
                    Text("Status").Text="Нет данных";
                    View<System.Windows.Shapes.Ellipse>("Led").Fill=Red;
                    if(tray!=null)tray.Text="FlowMerge • Нет данных";
                    if(busy && (DateTime.UtcNow-lastData).TotalSeconds>90)
                        Disconnected("Модуль не отвечает. Перезапустите FlowMerge и проверьте WireGuard.");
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
            Text("Hint").Foreground=Red;
            Text("Status").Text="Нет данных";
            View<System.Windows.Shapes.Ellipse>("Led").Fill=Red;
            if(tray!=null)tray.Text="FlowMerge • Нет данных";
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
            if(busy || closing)return;
            if(installingUpdate){
                MessageBox.Show(win,"Дождитесь завершения установки. Окно можно свернуть в трей.","FlowMerge");
                return;
            }
            if(current!=null && current.Mode!="idle" &&
                !Ask("Выключить "+(current.Mode=="vpn"?"VPN":"объединение")+" и выйти?\n\nЧтобы оставить соединение активным, выберите «Нет» и сверните окно кнопкой «−»."))return;
            closing=true;
            Send("quit",false,false,null);
        }
        void Act(string mode){
            if(busy || current==null)return;
            if(current.Mode==mode) {Send("off",false,false,null);return;}
            if(mode=="vpn" && !current.Profile){Import();return;}
            bool take=current.External;
            if(take && !Ask("Сейчас запущен net-merge. Закрыть его и "+(mode=="vpn"?"включить WireGuard":"начать объединение в FlowMerge")+"?\n\nОткрытые соединения могут прерваться. Автозапуск исходной программы не изменится."))return;
            if(current.Mode=="vpn" && mode=="merge" && !Ask("Отключить VPN и перейти к объединению? Трафик пойдёт напрямую через подключённые сети."))return;
            Send(mode,take,false,null);
        }
        void Send(string action,bool take,bool game,byte[] data){
            if(busy || lost)return;
            Busy(true,action=="vpn"?"Запускаем WireGuard…":action=="merge"?"Подключаем адаптеры…":action=="off"?"Восстанавливаем прямое соединение…":action=="quit"?"Отключаем сетевой модуль…":"Сохраняем выбор…");
            try{
                string line=json.Serialize(new {Action=action,TakeOver=take,Enabled=game,Data=data==null?null:Convert.ToBase64String(data)});
                // Keep the wire protocol ASCII regardless of the Windows console code page.
                byte[] input=Encoding.ASCII.GetBytes(line+"\n");
                try{
                    var pipe=child.StandardInput.BaseStream;
                    pipe.Write(input,0,input.Length);
                    pipe.Flush();
                }finally{Array.Clear(input,0,input.Length);}
            }catch{Disconnected("Не удалось связаться с сетевым модулем. Перезапустите FlowMerge.");}
        }
        void Busy(bool value,string caption){
            busy=value;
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
            var picker=new Microsoft.Win32.OpenFileDialog{Filter="WireGuard (*.conf)|*.conf",Title="Выберите профиль WireGuard",CheckFileExists=true,Multiselect=false};
            if(picker.ShowDialog(win)!=true)return;
            if(current.Profile && !Ask("Заменить личный профиль WireGuard? Новый профиль будет зашифрован для вашей учётной записи Windows."))return;
            byte[] bytes=null;
            try{
                using (var fs=File.OpenRead(picker.FileName)){
                    if(fs.Length<1 || fs.Length>65536)throw new IOException("Размер файла должен быть от 1 байта до 64 КБ.");
                    using(var reader=new BinaryReader(fs))bytes=reader.ReadBytes((int)fs.Length);
                }
                Send("import",false,false,bytes);
            }
            catch(Exception ex){MessageBox.Show(win,ex.Message,"Импорт",MessageBoxButton.OK,MessageBoxImage.Warning);}
            finally {if(bytes!=null)Array.Clear(bytes,0,bytes.Length);}
        }
        void Help(){
            MessageBox.Show(win,
                "Объединение делит новые соединения между доступными сетями. Оно особенно полезно для параллельных загрузок. Один поток идёт через один адаптер. Для прироста нужны независимые каналы.\n\n"+
                "Если остался один канал, при низкой нагрузке объединение приостанавливается. Когда второй канал снова доступен, работа возобновляется автоматически.\n\n"+
                "Игровой режим действует при объединении. Новые загрузки по возможности обходят адаптер с активной игрой или звонком.\n\n"+
                "WireGuard направляет IPv4 и IPv6 в один VPN и останавливает объединение. До подтверждения подключения, при переключении и после остановки службы возможен прямой трафик. При недоступности сервера сеть может блокироваться. Отключите VPN, чтобы вернуться к обычной сети.\n\n"+
                "Скорость показана по счётчикам физических адаптеров и включает весь трафик. Цифры у каналов показывают число соединений через балансировщик. «−» оставляет программу в трее, «×» завершает работу.\n\n"+
                "FlowMerge "+ReleaseInfo.Version+"  •  На базе net-merge 0.4.7 (MIT).",
                "Как работает FlowMerge",MessageBoxButton.OK,MessageBoxImage.Information);
        }
    }
}
