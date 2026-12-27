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
                    new Link{Name="Ethernet 2",IP="10.0.0.3",State="up",LinkIn=9840100,LinkOut=1080300,Present=true,Active=45}}};
            r.Standby=true;
            Update(r);
            if(Text("Status").Text!="Возобновление")throw new Exception("Standby");
            r.Standby=false;
            Update(r);
            for(int i=0;i<=60;i++){
                double a=120+32*Math.Sin(i*.31)+16*Math.Cos(i*.79)+i*.9;
                plot.Push(a,18+7*Math.Sin(i*.45));
            }
            Capture(view,"merge");
            View<System.Windows.Controls.Grid>("UpdateOverlay").Visibility=Visibility.Visible;
            ShowUpdate("У вас последняя версия","Новых стабильных выпусков на GitHub пока нет.","Проверить снова",true,false);
            Capture(view,"updates");
            if(Notes("## Тест **версии**")!="Тест версии")throw new Exception("Release notes");
            ShowUpdate("Версия 1.2.0   ·   Подпись проверена","Улучшена работа при смене сетей. Установка вступит в силу при следующем запуске.","Скачать и установить",true,false);
            Capture(view,"available");
            CloseUpdatePanel();
            r.Mode="vpn";r.Handshake=0;r.Routes=true;r.Resume=true;r.Game=false;
            Update(r);
            if(Text("Status").Text!="Ожидание VPN")throw new Exception("Handshake check");
            r.Delayed=true;Update(r);
            if(Text("Status").Text!="Проверьте VPN")throw new Exception("Wait warning");
            r.Delayed=false;
            r.Handshake=(long)(DateTime.UtcNow-new DateTime(1970,1,1)).TotalSeconds-14;
            r.Routes=false;
            Update(r);
            if(Text("Status").Text=="VPN подключён")throw new Exception("Route check");
            r.Routes=true;
            Update(r);
            if(Text("Status").Text!="VPN подключён" || Btn("Import").IsEnabled)throw new Exception("VPN UI");
            Capture(view,"vpn");
            r.Handshake-=500;
            Update(r);
            if(Text("Status").Text=="VPN подключён")throw new Exception("Handshake stale");
            r.Mode="idle";r.Profile=false;r.Links=new Link[0];
            Update(r);
            Capture(view,"idle");
            closing=true;
            Send("quit",false,false,null);
            done=true;
            if(!child.WaitForExit(5000) || child.ExitCode!=0)throw new Exception("Worker shutdown");
            return 0;
        }
        void Capture(FrameworkElement root,string name){
            var size=new Size(926,660);
            root.Measure(size);root.Arrange(new Rect(size));root.UpdateLayout();
            var bmp=new RenderTargetBitmap(926,660,96,96,PixelFormats.Pbgra32);
            bmp.Render(root);
            var file=new PngBitmapEncoder();
            file.Frames.Add(BitmapFrame.Create(bmp));
            using(var stream=File.Create(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,name+".png")))file.Save(stream);
        }
    }
}
#endif
