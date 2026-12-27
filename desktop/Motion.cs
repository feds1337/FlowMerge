using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace FlowMerge {
    internal sealed partial class App {
        bool animate, glass, sheetOpen, updateOpen;
        int settingsStep, updateStep;
        bool Motion {
            get {
#if PREVIEW
                return false;
#else
                return animate && !hidden && win.IsVisible && !SystemParameters.HighContrast && SystemParameters.ClientAreaAnimation;
#endif
            }
        }

        // Set the final value immediately. A finite animation temporarily presents
        // the preceding value, and can be replaced from its current position.
        void Transition(DependencyObject target,DependencyProperty property,double end,int ms,
                        double? from=null,int delay=0,Action completed=null){
            double start=from??(double)target.GetValue(property);
            var node=(IAnimatable)target;
            target.SetValue(property,end);
            if(!Motion || Math.Abs(end-start)<0.0001){
                node.BeginAnimation(property,null);
                if(completed!=null)completed();
                return;
            }
            var tween=new DoubleAnimation(start,end,TimeSpan.FromMilliseconds(ms)){
                EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut},
                FillBehavior=FillBehavior.Stop
            };
            if(target is Readout)Timeline.SetDesiredFrameRate(tween,30);
            if(completed!=null)tween.Completed+=delegate{completed();};
            if(delay>0){
                // Hold the entrance offset only while other cards arrive.
                var frames=new DoubleAnimationUsingKeyFrames{FillBehavior=FillBehavior.Stop};
                frames.KeyFrames.Add(new DiscreteDoubleKeyFrame(start,KeyTime.FromTimeSpan(TimeSpan.Zero)));
                frames.KeyFrames.Add(new DiscreteDoubleKeyFrame(start,KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(delay))));
                frames.KeyFrames.Add(new EasingDoubleKeyFrame(end,KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(ms+delay)),tween.EasingFunction));
                node.BeginAnimation(property,frames,HandoffBehavior.SnapshotAndReplace);
            }else node.BeginAnimation(property,tween,HandoffBehavior.SnapshotAndReplace);
        }
        static TranslateTransform Offset(UIElement element){
            var t=element.RenderTransform as TranslateTransform;
            if(t==null || t.IsFrozen){t=new TranslateTransform();element.RenderTransform=t;}
            return t;
        }
        void Enter(FrameworkElement child,int delay){
            Transition(Offset(child),TranslateTransform.YProperty,0,440,16,delay);
            Transition(child,UIElement.OpacityProperty,1,350,0,delay);
        }
        void Reveal(){
            plot.Animate=Motion && !SettingsOpen && !updateOpen;
            if(!Motion)return;
            Enter(View<Grid>("Top"),0);
            Enter(View<Border>("TrafficCard"),38);
            Enter(View<Border>("MergeCard"),76);
            Enter(View<Border>("VPNCard"),114);
            Enter(View<Border>("AdaptersCard"),152);
            Enter(View<Grid>("Foot"),174);
        }
        void Overlay(bool settings,bool open){
            var layer=View<Grid>(settings?"SettingsOverlay":"UpdateOverlay");
            var surface=View<Border>(settings?"SettingsSheet":"UpdateSheet");
            int seq=settings?++settingsStep:++updateStep;
            if(settings)sheetOpen=open;else updateOpen=open;
            plot.Animate=Motion && !sheetOpen && !updateOpen;
            bool fresh=layer.Visibility!=Visibility.Visible;
            if(!open && fresh)return;
            layer.Visibility=Visibility.Visible;
            layer.IsHitTestVisible=open;
            KeyboardNavigation.SetTabNavigation(layer,open?KeyboardNavigationMode.Cycle:KeyboardNavigationMode.None);
            var axis=settings?TranslateTransform.XProperty:TranslateTransform.YProperty;
            double distance=settings?115:23;
            Transition(Offset(surface),axis,open?0:distance,open?365:185,fresh?(double?)distance:null);
            Transition(layer,UIElement.OpacityProperty,open?1:0,open?225:165,fresh?(double?)0:null,0,delegate{
                if(!open && seq==(settings?settingsStep:updateStep))layer.Visibility=Visibility.Collapsed;
            });
        }
        void ApplyAppearance(){
            bool reduce=SystemParameters.HighContrast || !SystemParameters.ClientAreaAnimation;
            bool opaque=!glass || SystemParameters.HighContrast;
            Toggle("MotionToggle").IsEnabled=!reduce;
            Toggle("GlassToggle").IsEnabled=!SystemParameters.HighContrast;
            Toggle("MotionToggle").ToolTip=reduce?Locale.Tr("Motion is turned off in Windows."):null;
            plot.Animate=Motion && !sheetOpen && !updateOpen;
            Transition(View<Border>("OpaqueBase"),UIElement.OpacityProperty,opaque?1:0,280);
        }
        void SwitchPosition(CheckBox box,bool instant){
            box.ApplyTemplate();
            var knob=box.Template.FindName("dot",box) as FrameworkElement;
            if(knob==null)return;
            var shift=Offset(knob);
            if(instant)shift.X=box.IsChecked==true?19:0;
            else Transition(shift,TranslateTransform.XProperty,box.IsChecked==true?19:0,200);
        }
        void ButtonState(Button btn,bool hover){
            var glow=btn.Template.FindName("hover",btn) as FrameworkElement;
            if(glow!=null)Transition(glow,UIElement.OpacityProperty,hover?1:0,hover?135:205);
        }
        void Bend(Button btn,bool press){
            var scale=btn.RenderTransform as ScaleTransform;
            if(scale==null || scale.IsFrozen){
                scale=new ScaleTransform();
                btn.RenderTransformOrigin=new Point(.5,.5);
                btn.RenderTransform=scale;
            }
            double f=press?(btn.ActualWidth>140?.974:.94):1;
            Transition(scale,ScaleTransform.ScaleXProperty,f,press?95:195);
            Transition(scale,ScaleTransform.ScaleYProperty,f,press?95:195);
        }
        void BindButtons(DependencyObject node){
            var button=node as Button;
            if(button!=null){
                button.MouseEnter+=delegate{ButtonState(button,true);};
                button.MouseLeave+=delegate{ButtonState(button,false);Bend(button,false);};
                button.PreviewMouseLeftButtonDown+=delegate{Bend(button,true);};
                button.PreviewMouseLeftButtonUp+=delegate{Bend(button,false);};
                button.LostMouseCapture+=delegate{Bend(button,false);};
            }
            foreach(object o in LogicalTreeHelper.GetChildren(node))
                if(o is DependencyObject)BindButtons((DependencyObject)o);
        }
        void ModeIcon(string mode){
            var card=View<Border>(mode+"Card");
            card.MouseEnter+=delegate{Lift(mode,true);};
            card.MouseLeave+=delegate{Lift(mode,false);};
        }
        void Lift(string name,bool hover){
            var art=View<Grid>(name+"Art");
            Transition(Offset(art),TranslateTransform.YProperty,hover?-2:0,220);
        }
        sealed class Readout : Animatable {
            public static readonly DependencyProperty RateProperty=DependencyProperty.Register(
                "Rate",typeof(double),typeof(Readout),new PropertyMetadata(0.0,RateChanged));
            public Action<double> Draw;
            static void RateChanged(DependencyObject obj,DependencyPropertyChangedEventArgs e){
                var update=((Readout)obj).Draw;
                if(update!=null)update((double)e.NewValue);
            }
            protected override Freezable CreateInstanceCore(){return new Readout();}
        }
        readonly Readout inboundRate=new Readout(),outboundRate=new Readout();
        void Rate(string name,double sample){
            var counter=name=="Down"?inboundRate:outboundRate;
            if(counter.Draw==null){
                var figure=Text(name);
                var unit=Text(name+"Unit");
                counter.Draw=delegate(double value){
                    bool gigs=value>=1000;
                    figure.Text=Format(gigs?value/1000:value);
                    unit.Text=Locale.Tr(gigs?"Gbps":"Mbps");
                };
            }
            double previous=(double)counter.GetValue(Readout.RateProperty);
            // Keep small fluctuations exact and avoid reformatting stale samples.
            if(!Motion || sheetOpen || updateOpen || (previous>=1000)!=(sample>=1000) ||
               Math.Abs(sample-previous)<Math.Max(.15,previous*.02)){
                counter.BeginAnimation(Readout.RateProperty,null);
                counter.SetValue(Readout.RateProperty,sample);
                counter.Draw(sample);
            }else Transition(counter,Readout.RateProperty,sample,340);
        }
        void AccentChanged(bool vpn,bool merge){
            var art=View<Grid>((vpn?"VPN":"Merge")+"Art");
            if(vpn||merge){
                Transition(Offset(art),TranslateTransform.YProperty,0,450,9);
                Transition(art,UIElement.OpacityProperty,1,440,.45);
            }
            Enter(View<Border>("StatusBadge"),0);
        }
        void ConfigureMotion(){
            glass=Option("Glass",false);
            animate=Option("Motion",true);
            Toggle("GlassToggle").IsChecked=glass;
            Toggle("MotionToggle").IsChecked=animate;
            Toggle("GlassToggle").Click+=delegate{
                glass=On("GlassToggle");SavePref("Glass",glass?1:0);ApplyAppearance();
            };
            Toggle("MotionToggle").Click+=delegate{
                animate=On("MotionToggle");SavePref("Motion",animate?1:0);ApplyAppearance();
            };
            ModeIcon("Merge");
            ModeIcon("VPN");
            foreach(string id in new[]{"Login","Tray","Close","Notify","Daily","Hide","Motion","Glass","AutoUpdates"}){
                var box=Toggle(id=="AutoUpdates"?id:id+"Toggle");
                SwitchPosition(box,true);
                box.Loaded+=delegate{SwitchPosition(box,true);};
                box.Checked+=delegate{SwitchPosition(box,false);};
                box.Unchecked+=delegate{SwitchPosition(box,false);};
            }
            BindButtons((DependencyObject)win.Content);
            ApplyAppearance();
            var panel=View<Grid>("SettingsOverlay");
            panel.MouseLeftButtonDown+=delegate(object sender,MouseButtonEventArgs e){
                if(e.OriginalSource==panel){ShowSettings(false);e.Handled=true;}
            };
            var info=View<Grid>("UpdateOverlay");
            info.MouseLeftButtonDown+=delegate(object sender,MouseButtonEventArgs e){
                if(e.OriginalSource==info){CloseUpdatePanel();e.Handled=true;}
            };
            win.IsVisibleChanged+=delegate{
                if(win.IsVisible)Reveal();
                else {
                    plot.Animate=false;
                    inboundRate.BeginAnimation(Readout.RateProperty,null);
                    outboundRate.BeginAnimation(Readout.RateProperty,null);
                }
            };
            System.ComponentModel.PropertyChangedEventHandler policy=delegate(object sender,System.ComponentModel.PropertyChangedEventArgs e){
                if(e.PropertyName=="ClientAreaAnimation"||e.PropertyName=="HighContrast")ApplyAppearance();
            };
            SystemParameters.StaticPropertyChanged+=policy;
            win.Closed+=delegate{SystemParameters.StaticPropertyChanged-=policy;};
        }
    }
}
