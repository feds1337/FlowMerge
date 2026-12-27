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
            return value>0 && value<0.01 ? "<0,01" :
                value.ToString(value>=100?"0.0":"0.00",ru);
        }
        void Rate(string name,double rate) {
            Text(name).Text=Format(rate>=1000?rate/1000:rate);
            Text(name+"Unit").Text=rate>=1000?"Гбит/с":"Мбит/с";
        }
        readonly static Brush Divider=BrushOf("#243449"), TrackOff=BrushOf("#384A63"), Dark=BrushOf("#0B2325");
        string lastAlert="";
        DateTime lastPoint;
        void Update(Report r){
            lastData=DateTime.UtcNow;
            if(!String.IsNullOrEmpty(r.Reply)) {Busy(false,"");closing=false;}
            bool vpn=r.Mode=="vpn", merge=r.Mode=="merge";
            bool balanced=merge || r.ExternalOn;
            var all=(r.Links??new Link[0]).Where(x=>x.Present).ToArray();
            double down=all.Sum(n=>n.LinkIn)*8e-6, up=all.Sum(n=>n.LinkOut)*8e-6;
            if(current!=null && current.Mode!=r.Mode)plot.Clear();
            current=r;
            if(r.Sample){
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
            string note=balanced? "Доступно каналов: "+active+" из "+all.Length:"Автовыбор быстрого канала";
            string wg="Весь трафик IPv4 и IPv6";
            if(vpn){
                status=connected?"VPN подключён":r.Handshake==0?"Ожидание VPN":"Проверьте VPN";
                accent=connected?Mint:Amber;
                if(!r.Routes){
                    wg="Проверяем маршруты IPv4 и IPv6";
                    hint="Полный маршрут пока не подтверждён. Трафик может идти без VPN.";
                }else if(!connected){
                    wg=r.Handshake==0?"Ожидаем ответа сервера":"Давно нет ответа сервера";
                    hint="Подключение не подтверждено. Если сеть недоступна, отключите VPN или проверьте профиль.";
                }else{
                    wg="IPv4 + IPv6   ·   Ответ "+age+" с назад";
                    hint="Трафик идёт через WireGuard. Объединение приостановлено до смены режима.";
                }
                if(!connected && (r.Handshake!=0 || r.Delayed)){
                    status="Проверьте VPN";
                    if(r.Handshake==0 && r.Routes) wg="Сервер не ответил за 25 с";
                    alert=hint;
                }
                note="При включении отключит VPN";
            } else if(r.External) {
                status=r.ExternalOn?"Работает net-merge":"net-merge на паузе";
                accent=Amber;
                hint="Показаны данные net-merge. При выборе режима FlowMerge предложит закрыть его.";
            } else if(merge && r.Standby){
                status=active>=2?"Возобновление":"Автопауза";
                accent=Amber;
                hint=active>=2?"Каналы снова доступны. Проверяем стабильность перед включением объединения.":
                    "Ожидаем второй канал. Сейчас трафик идёт напрямую. Объединение возобновится автоматически.";
            } else if(merge){
                status=active>=2?"Сети объединены":active==1?"Один канал":"Проверка каналов";
                accent=active>=2?Mint:Amber;
                hint=active>=2?"Новые соединения распределяются по нагрузке и скорости каналов.":active==1?
                    "Работает один канал. Когда появится второй, новые соединения начнут распределяться.":"Проверяем доступ в интернет. Если сеть не отвечает, отключите объединение.";
            } else {
                status="Режимы выключены";
                hint="Объединение ускоряет параллельные загрузки. Для всего трафика через VPN выберите WireGuard.";
            }
            if(!String.IsNullOrEmpty(r.Warning)){
                hint=alert=r.Warning;
                accent=Red;status="Проверьте сеть";
            }
            if(tray!=null){
                tray.Text="FlowMerge • "+status;
                if(alert!="" && lastAlert!=alert)tray.ShowBalloonTip(6000,"FlowMerge",alert,Forms.ToolTipIcon.Warning);
            }
            lastAlert=alert;
            Text("Status").Text=status;
            Text("Status").Foreground=accent;
            View<Ellipse>("Led").Fill=accent;
            Text("MergeNote").Text=note;
            Text("VPNNote").Text=wg;
            Text("Profile").Text=r.Profile?r.Endpoint:"Нет профиля";
            Text("Profile").ToolTip=r.Profile?"Сервер WireGuard  •  "+r.Endpoint:"Импортируйте конфигурацию .conf";
            bool waiting=busy && !String.IsNullOrEmpty(task);
            Text("Hint").Text=waiting?task:hint;
            Text("Hint").Foreground=waiting?Soft:alert!=""?Red:accent==Amber?Amber:Soft;
            Btn("Merge").Content=merge?(r.Standby?"Остановить ожидание":"Остановить объединение"):vpn && r.Resume?"Вернуть объединение":"Объединить сети";
            Btn("VPN").Content=vpn?"Отключить VPN":r.Profile?"Включить VPN":"Добавить профиль VPN";
            Btn("Import").IsEnabled=!busy && !vpn;
            Btn("Game").IsEnabled=!busy && !vpn;
            Btn("VPN").IsEnabled=Btn("Merge").IsEnabled=!busy;
            View<Border>("Track").Background=r.Game?Mint:TrackOff;
            var knob=View<Ellipse>("Thumb");
            knob.Fill=r.Game?Dark:Primary;
            knob.HorizontalAlignment=r.Game?HorizontalAlignment.Right:HorizontalAlignment.Left;
            if(r.Reply=="import" && String.IsNullOrEmpty(r.Error)) MessageBox.Show(win,"Профиль сохранён в этой учётной записи Windows.","FlowMerge");
            if(!String.IsNullOrEmpty(r.Error)){
                if(hidden)Restore();
                if(r.Reply=="quit"){
                    if(Ask(r.Error+"\n\nНе удалось подтвердить отключение VPN. Закрыть только панель? Туннель может остаться активным.")){
                        done=true;
                        win.Close();
                    }
                    return;
                }
                MessageBox.Show(win,r.Error,"FlowMerge",MessageBoxButton.OK,MessageBoxImage.Warning);
            }
        }
        sealed class LinkRow {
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
            foreach(int w in new[]{238,134,148,145,140})
                g.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(w)});
            var namePanel=new StackPanel{VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,10,0)};
            g.Children.Add(namePanel);
            row.Name=Cell(namePanel,0,14,Primary,false);
            row.Name.FontWeight=FontWeights.SemiBold;
            row.Address=Cell(namePanel,0,12,Soft,false);
            var state=new StackPanel{VerticalAlignment=VerticalAlignment.Center,Orientation=Orientation.Horizontal};
            Grid.SetColumn(state,1);g.Children.Add(state);
            row.Dot=new Ellipse{Width=7,Height=7,Margin=new Thickness(0,2,8,0)};
            state.Children.Add(row.Dot);
            row.State=Cell(state,0,13,Primary,false);
            row.Flows=Cell(g,2,14,Primary,true);
            row.Down=Cell(g,3,14,Mint,true);
            row.Up=Cell(g,4,14,Iris,true);
            var border=new Border{Height=52,BorderThickness=new Thickness(0,1,0,0),BorderBrush=Divider,Child=g,Tag=row};
            container.Children.Add(border);
            return row;
        }
        void RenderLinks(Link[] all,bool stats){
            var panel=View<StackPanel>("Links");
            if(all.Length==0){
                panel.Children.Clear();
                var empty=Cell(panel,0,14,Soft,false);
                empty.Text="Нет подключений с основным шлюзом. Подключите Ethernet, Wi-Fi или телефон.";
                empty.Margin=new Thickness(0,20,0,0);
                return;
            }
            if(panel.Children.Count>0 && !(panel.Children[0] is Border)) panel.Children.Clear();
            while(panel.Children.Count>all.Length)panel.Children.RemoveAt(panel.Children.Count-1);
            for(int i=0;i<all.Length;i++){
                Link link=all[i];
                LinkRow row=i==panel.Children.Count?MakeRow(panel):(LinkRow)((Border)panel.Children[i]).Tag;
                row.Name.Text=link.Name;
                row.Name.ToolTip=link.Name;
                row.Address.Text=String.IsNullOrEmpty(link.IP)?link.IP6:link.IP;
                row.Address.ToolTip=(link.IP+" "+link.IP6).Trim();
                bool ok=link.State=="up" || link.State6=="up";
                bool check=link.State=="checking" || link.State6=="checking";
                row.State.Text=!stats?"Подключён":ok?"В сети":check?"Проверка":"Нет сети";
                row.Dot.Fill=!stats?Iris:ok?Mint:check?Amber:Red;
                row.Flows.Text=stats?link.Active.ToString("N0",ru):"—";
                row.Down.Text=Format(link.LinkIn*8e-6);
                row.Up.Text=Format(link.LinkOut*8e-6);
            }
        }
    }
}
