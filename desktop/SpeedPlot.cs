using System;
using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace FlowMerge
{
    /// <summary>Downstream and upstream, in Mbit/s, sampled once per second.</summary>
    public sealed class SpeedPlot : FrameworkElement
    {
        private const int Seconds = 60;
        // 61 observations span 60 full seconds. Unobserved time stays blank.
        private readonly double[] inbound = new double[Seconds + 1];
        private readonly double[] outbound = new double[Seconds + 1];
        private int count;
        private int interval=Seconds;
        private double? inspect;
        public int Interval {
            get{return interval;}
            set{
                if(value!=15 && value!=30 && value!=60)throw new ArgumentOutOfRangeException("value");
                interval=value;inspect=null;InvalidateVisual();
            }
        }
        public SpeedPlot(){
            MouseMove+=delegate(object sender,System.Windows.Input.MouseEventArgs e){
                inspect=e.GetPosition(this).X;InvalidateVisual();
            };
            MouseLeave+=delegate{inspect=null;InvalidateVisual();};
        }

        private static readonly Color Mint = Color.FromRgb(0x52, 0xE4, 0xB7);
        private static readonly Color Iris = Color.FromRgb(0xAB, 0xA5, 0xFF);
        private static readonly Brush TickBrush = new SolidColorBrush(Color.FromRgb(0x91, 0xA1, 0xB7));
        private static readonly Brush UnderDot = new SolidColorBrush(Color.FromRgb(0x14, 0x1F, 0x30));
        private static readonly Typeface LabelFace = new Typeface("Segoe UI");
        private static CultureInfo Culture {get{return Locale.Culture;}}
        private int First { get{return Math.Max(Seconds-interval,Seconds+1-count);} }
        private static readonly double[] NiceSteps = { 1, 1.5, 2, 2.5, 3, 4, 5, 6, 8, 10 };

        public void Push(double downMbps, double upMbps)
        {
            VerifyAccess();
            Array.Copy(inbound, 1, inbound, 0, Seconds);
            Array.Copy(outbound, 1, outbound, 0, Seconds);
            inbound[Seconds] = Sample(downMbps);
            outbound[Seconds] = Sample(upMbps);
            count = Math.Min(count + 1, Seconds + 1);
            InvalidateVisual();
        }

        public void Clear()
        {
            VerifyAccess();
            Array.Clear(inbound, 0, inbound.Length);
            Array.Clear(outbound, 0, outbound.Length);
            count = 0;
            InvalidateVisual();
        }

        private static double Sample(double value)
        {
            return value > 0 && !Double.IsInfinity(value) ? value : 0;
        }

        private double ScaleStep(int rows)
        {
            double peak = 0;
            for (int i = First; i <= Seconds; i++)
                peak = Math.Max(peak, Math.Max(inbound[i], outbound[i]));
            double raw = peak == 0 ? 1.0 / rows : Math.Max(0.005, peak * 1.04 / rows);
            double basis = Math.Pow(10, Math.Floor(Math.Log10(raw)));
            foreach (double step in NiceSteps)
                if (basis * step >= raw)
                    return basis * step;
            return 10 * basis;
        }

        private FormattedText Label(string value)
        {
            return new FormattedText(value, Culture, FlowDirection.LeftToRight,
                LabelFace, 11, TickBrush, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        }

        protected override void OnRender(DrawingContext dc)
        {
            base.OnRender(dc);
            dc.DrawRectangle(Brushes.Transparent,null,new Rect(RenderSize));
            if (ActualWidth < 190 || ActualHeight < 60)
                return;

            int rows = ActualHeight >= 114 ? 4 : 2;
            double step = ScaleStep(rows);
            double max = step * rows;
            string format = step < 0.01 ? "0.####" : step < 0.1 ? "0.###" : "0.##";
            var labels = new FormattedText[rows + 1];
            double textWidth = 24;
            for (int i = 0; i <= rows; i++)
            {
                labels[i] = Label((i * step).ToString(format, Culture));
                textWidth = Math.Max(textWidth, labels[i].Width);
            }

            const double left = 2, top = 9;
            double right = ActualWidth - textWidth - 13;
            double bottom = ActualHeight - 24;
            double width = right - left, height = bottom - top;
            if (width <= 0)
                return;
            var guide = new Pen(new SolidColorBrush(Color.FromArgb(58, 145, 161, 183)), 1);
            guide.DashStyle = new DashStyle(new double[] { 2, 4 }, 0);
            for (int i = 0; i <= rows; i++)
            {
                double y = bottom - height * i / rows;
                dc.DrawLine(guide, new Point(left, y), new Point(right, y));
                dc.DrawText(labels[i], new Point(ActualWidth - labels[i].Width - 1, y - labels[i].Height / 2));
            }
            int ticks=interval==60?4:3;
            for (int i = 0; i <= ticks; i++)
            {
                FormattedText label = Label(i==ticks ? Locale.Tr("Now") : "−"+(interval-i*interval/ticks)+Locale.Tr("s"));
                double x = left + width * i / ticks;
                x = Math.Max(0, Math.Min(right - label.Width + 1, x - label.Width / 2));
                dc.DrawText(label, new Point(x, ActualHeight - label.Height));
            }
            if (count == 0)
                return;

            var bounds = new Rect(left, top, width, height);
            Point receive = Series(dc, inbound, bounds, max, Mint);
            Point send = Series(dc, outbound, bounds, max, Iris);
            Dot(dc, receive, Mint);
            Dot(dc, send, Iris);
            if(inspect.HasValue) Inspect(dc,bounds,max);
        }

        private void Inspect(DrawingContext dc,Rect chart,double max){
            double dx=chart.Width/interval;
            int i=Seconds-(int)Math.Round((chart.Right-inspect.Value)/dx);
            if(i<First || i>Seconds)return;
            double x=chart.Right-(Seconds-i)*dx;
            dc.DrawLine(new Pen(TickBrush,1),new Point(x,chart.Top),new Point(x,chart.Bottom));
            Dot(dc,new Point(x,chart.Bottom-inbound[i]*chart.Height/max),Mint);
            Dot(dc,new Point(x,chart.Bottom-outbound[i]*chart.Height/max),Iris);
            string when=i==Seconds?Locale.Tr("Now"):"−"+(Seconds-i)+Locale.Tr("s");
            string label=String.Format(Culture,"{0}    ↓ {1:0.00}    ↑ {2:0.00}  {3}",when,inbound[i],outbound[i],Locale.Tr("Mbps"));
            var text=new FormattedText(label,Culture,FlowDirection.LeftToRight,LabelFace,12,
                Brushes.White,VisualTreeHelper.GetDpi(this).PixelsPerDip);
            var p=new Point(x>chart.Left+chart.Width/2?x-text.Width-32:x+12,chart.Top+4);
            dc.DrawRoundedRectangle(UnderDot,new Pen(TickBrush,.7),new Rect(p,new Size(text.Width+20,32)),7,7);
            dc.DrawText(text,new Point(p.X+10,p.Y+7));
        }

        private Point Series(DrawingContext dc, double[] samples, Rect chart, double max, Color color)
        {
            int first = First;
            var stroke = new StreamGeometry();
            var area = new StreamGeometry();
            double dx = chart.Width / interval;
            Point last = new Point(chart.Right - (Seconds-first) * dx, chart.Bottom - samples[first] / max * chart.Height);
            if (first == Seconds)
                return last;
            using (StreamGeometryContext line = stroke.Open())
            using (StreamGeometryContext fill = area.Open())
            {
                line.BeginFigure(last, false, false);
                fill.BeginFigure(new Point(last.X, chart.Bottom), true, true);
                fill.LineTo(last, false, false);
                for (int i = first + 1; i <= Seconds; i++)
                {
                    var next = new Point(chart.Right - (Seconds-i) * dx, chart.Bottom - samples[i] / max * chart.Height);
                    // Both controls are inside this interval, so peaks never exceed the readings.
                    var a = new Point(last.X + dx * 0.36, last.Y);
                    var b = new Point(next.X - dx * 0.36, next.Y);
                    line.BezierTo(a, b, next, true, false);
                    fill.BezierTo(a, b, next, false, false);
                    last = next;
                }
                fill.LineTo(new Point(last.X, chart.Bottom), false, false);
            }
            area.Freeze();
            stroke.Freeze();
            var gradient = new LinearGradientBrush(Color.FromArgb(68, color.R, color.G, color.B),
                Color.FromArgb(3, color.R, color.G, color.B), new Point(0, 0), new Point(0, 1));
            dc.DrawGeometry(gradient, null, area);
            var pen = new Pen(new SolidColorBrush(color), 1.9);
            pen.LineJoin = PenLineJoin.Round;
            dc.DrawGeometry(null, pen, stroke);
            return last;
        }

        private static void Dot(DrawingContext dc, Point point, Color color)
        {
            var halo = new SolidColorBrush(Color.FromArgb(40, color.R, color.G, color.B));
            dc.DrawEllipse(halo, null, point, 6, 6);
            dc.DrawEllipse(new SolidColorBrush(color), new Pen(UnderDot, 1.3), point, 3.4, 3.4);
        }
    }
}
