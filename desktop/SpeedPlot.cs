using System;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace FlowMerge
{
    /// <summary>Downstream and upstream, in Mbit/s, sampled once per second.</summary>
    public sealed class SpeedPlot : FrameworkElement
    {
        private const int Seconds = 60;
        // Keep the point leaving the left edge for the duration of its last transition.
        private const int Last = Seconds + 1;
        private readonly double[] inbound = new double[Last + 1];
        private readonly double[] outbound = new double[Last + 1];
        private int count, interval = Seconds;
        private bool animate = true;
        private double? inspect;
        private double previousStep;
        private DrawingGroup axes;
        private Rect chart;
        private Size axesSize;
        private int axesInterval;
        private bool axesRussian;
        private double axesStep, axesDpi;

        private static readonly DependencyProperty ProgressProperty = DependencyProperty.Register(
            "Progress", typeof(double), typeof(SpeedPlot),
            new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsRender));
        private static readonly DoubleAnimation Slide = CreateSlide();

        private static DoubleAnimation CreateSlide()
        {
            var motion = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(460));
            motion.EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseInOut };
            motion.FillBehavior = FillBehavior.Stop;
            motion.Freeze();
            return motion;
        }

        public bool Animate {
            get { return animate; }
            set { animate = value; if (!value) StopMotion(); }
        }
        public int Interval {
            get { return interval; }
            set {
                if (value != 15 && value != 30 && value != 60) throw new ArgumentOutOfRangeException("value");
                interval = value;
                inspect = null;
                StopMotion();
                InvalidateVisual();
            }
        }

        public SpeedPlot()
        {
            MouseMove += delegate(object sender, System.Windows.Input.MouseEventArgs e) {
                // Readouts refer to complete samples, never to in-between animation frames.
                var mouse = e.GetPosition(this);
                double? x = chart.Contains(mouse) ? (double?)mouse.X : null;
                if (x == inspect) return;
                if (!inspect.HasValue && x.HasValue) StopMotion();
                inspect = x;
                InvalidateVisual();
            };
            MouseLeave += delegate { inspect = null; InvalidateVisual(); };
            IsVisibleChanged += delegate {
                if (!IsVisible) { inspect = null; StopMotion(); }
            };
        }

        private void StopMotion()
        {
            BeginAnimation(ProgressProperty, null);
        }

        private static SolidColorBrush Solid(byte a, byte r, byte g, byte b)
        {
            var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
            brush.Freeze();
            return brush;
        }
        private static Pen Line(Brush color, double weight, bool dashed = false)
        {
            var pen = new Pen(color, weight);
            pen.StartLineCap = pen.EndLineCap = PenLineCap.Round;
            pen.LineJoin = PenLineJoin.Round;
            if (dashed) pen.DashStyle = new DashStyle(new double[] { 2, 4 }, 0);
            pen.Freeze();
            return pen;
        }
        private sealed class Ink
        {
            public readonly Brush Color, Area;
            public readonly Pen Stroke;
            public Ink(byte tone, byte blue, bool dashed)
            {
                Color = Solid(255,tone,tone,blue);
                if (dashed) {
                    var pen = new Pen(Color,1.5) {
                        DashStyle = new DashStyle(new double[] { 3, 2.5 }, 0),
                        DashCap = PenLineCap.Flat,
                        LineJoin = PenLineJoin.Round
                    };
                    pen.Freeze();
                    Stroke = pen;
                    return;
                }
                Stroke = Line(Color,2);
                var fill = new LinearGradientBrush { StartPoint = new Point(0,0), EndPoint = new Point(0,1) };
                fill.GradientStops.Add(new GradientStop(System.Windows.Media.Color.FromArgb(37,255,255,255),0));
                fill.GradientStops.Add(new GradientStop(System.Windows.Media.Color.FromArgb(14,255,255,255),.56));
                fill.GradientStops.Add(new GradientStop(System.Windows.Media.Color.FromArgb(0,255,255,255),1));
                fill.Freeze();
                Area = fill;
            }
        }
        private static readonly Ink ReceiveInk = new Ink(0xE4,0xE4,false);
        private static readonly Ink SendInk = new Ink(0xA2,0xA2,true);
        private static readonly Brush Muted = Solid(255,166,166,166);
        private static readonly Brush Panel = Solid(253,23,23,23);
        private static readonly Pen DotEdge = Line(Solid(255,16,16,16),1.3);
        private static readonly Pen Guide = Line(Solid(37,198,198,198),1,true);
        private static readonly Pen Baseline = Line(Solid(65,194,194,194),1);
        private static readonly Pen Vertical = Line(Solid(17,196,196,196),1);
        private static readonly Pen CursorGuide = Line(Solid(154,188,188,188),1);
        private static readonly Pen PanelEdge = Line(Solid(255,69,69,69),1);
        private static readonly Typeface LabelFace = new Typeface("Segoe UI");
        private static readonly Typeface NumberFace = new Typeface(new FontFamily("Segoe UI"),
            FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        private static CultureInfo Culture { get { return Locale.Culture; } }
        private int First { get { return Math.Max(Last - interval, Last + 1 - count); } }
        private int Rows { get { return ActualHeight >= 114 ? 4 : 2; } }
        private static readonly double[] NiceSteps = { 1, 1.5, 2, 2.5, 3, 4, 5, 6, 8, 10 };

        public void Push(double downMbps, double upMbps)
        {
            VerifyAccess();
            var window = Window.GetWindow(this);
            bool slide = animate && count > 0 && !inspect.HasValue && IsVisible &&
                (window == null || window.WindowState != WindowState.Minimized) && SystemParameters.ClientAreaAnimation;
            previousStep = slide ? ScaleStep() : 0;
            Array.Copy(inbound, 1, inbound, 0, Last);
            Array.Copy(outbound, 1, outbound, 0, Last);
            inbound[Last] = Sample(downMbps);
            outbound[Last] = Sample(upMbps);
            count = Math.Min(count + 1, Last + 1);
            // A finite animation clock replaces the previous one. No frame callbacks in the tray.
            if (slide) BeginAnimation(ProgressProperty, Slide);
            else StopMotion();
            InvalidateVisual();
        }

        public void Clear()
        {
            VerifyAccess();
            StopMotion();
            Array.Clear(inbound, 0, inbound.Length);
            Array.Clear(outbound, 0, outbound.Length);
            count = 0;
            inspect = null;
            InvalidateVisual();
        }

        private static double Sample(double value)
        {
            return value > 0 && !Double.IsInfinity(value) ? value : 0;
        }

        private double ScaleStep()
        {
            double peak = 0;
            for (int i = First; i <= Last; i++)
                peak = Math.Max(peak, Math.Max(inbound[i], outbound[i]));
            double raw = peak == 0 ? 1.0 / Rows : Math.Max(0.005, peak * 1.06 / Rows);
            double basis = Math.Pow(10, Math.Floor(Math.Log10(raw)));
            foreach (double step in NiceSteps)
                if (basis * step >= raw) return basis * step;
            return 10 * basis;
        }

        private FormattedText Label(string value, Brush ink = null, bool bold = false)
        {
            return new FormattedText(value, Culture, FlowDirection.LeftToRight,
                bold ? NumberFace : LabelFace, bold ? 12.5 : 11.5, ink ?? Muted, axesDpi);
        }

        private static string When(int age)
        {
            return age == 0 ? Locale.Tr("Now") : "−" + age + Locale.Tr("s");
        }

        // Cache the text and grid while only the signal moves.
        private void PrepareAxes(double step)
        {
            double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            if (axes != null && axesSize == RenderSize && axesDpi == dpi && axesInterval == interval &&
                axesStep == step && axesRussian == Locale.Russian) return;
            axesSize = RenderSize;
            axesDpi = dpi;
            axesInterval = interval;
            axesStep = step;
            axesRussian = Locale.Russian;
            int rows = Rows;
            string format = step < 0.01 ? "0.####" : step < 0.1 ? "0.###" : "0.##";
            var labels = new FormattedText[rows + 1];
            double textWidth = 28;
            for (int i = 0; i <= rows; i++) {
                labels[i] = Label((i * step).ToString(format, Culture));
                textWidth = Math.Max(textWidth, labels[i].Width);
            }
            chart = new Rect(2, 10, Math.Max(1,ActualWidth - textWidth - 16), ActualHeight - 35);
            axes = new DrawingGroup();
            using (var dc = axes.Open()) {
                for (int i = 0; i <= rows; i++) {
                    double y = chart.Bottom - chart.Height * i / rows;
                    dc.DrawLine(i == 0 ? Baseline : Guide, new Point(chart.Left,y), new Point(chart.Right,y));
                    dc.DrawText(labels[i],new Point(ActualWidth - labels[i].Width - 1,y - labels[i].Height / 2));
                }
                int ticks = interval == 60 ? 4 : 3;
                for (int i = 0; i <= ticks; i++) {
                    var label = Label(When(interval - i * interval / ticks));
                    double x = chart.Left + chart.Width * i / ticks;
                    if (i > 0 && i < ticks)
                        dc.DrawLine(Vertical, new Point(x,chart.Top), new Point(x,chart.Bottom));
                    x = Math.Max(0, Math.Min(chart.Right - label.Width + 1, x - label.Width / 2));
                    dc.DrawText(label, new Point(x, ActualHeight - label.Height));
                }
            }
            axes.Freeze();
        }

        protected override void OnRender(DrawingContext dc)
        {
            base.OnRender(dc);
            dc.DrawRectangle(Brushes.Transparent,null,new Rect(RenderSize));
            if (ActualWidth < 190 || ActualHeight < 60) return;
            double step = ScaleStep();
            PrepareAxes(step);
            dc.DrawDrawing(axes);
            if (count == 0) return;
            double progress = (double)GetValue(ProgressProperty);
            double max = Rows * (step * progress + previousStep * (1 - progress));
            if (max <= 0) max = Rows * step;
            dc.PushClip(new RectangleGeometry(new Rect(chart.Left-1,chart.Top-2,chart.Width+3,chart.Height+5)));
            Point receive = Series(dc, inbound, max, progress, ReceiveInk);
            Point send = Series(dc, outbound, max, progress, SendInk);
            dc.Pop();
            Dot(dc, receive, ReceiveInk);
            Dot(dc, send, SendInk);
            if (inspect.HasValue) Inspect(dc,max);
        }

        private void Inspect(DrawingContext dc,double max)
        {
            double dx = chart.Width / interval;
            int i = Last - (int)Math.Round((chart.Right - inspect.Value)/dx);
            if (i < First || i > Last) return;
            double x = chart.Right - (Last-i) * dx;
            dc.DrawLine(CursorGuide,new Point(x,chart.Top),new Point(x,chart.Bottom));
            Dot(dc,new Point(x,chart.Bottom-inbound[i]*chart.Height/max),ReceiveInk);
            Dot(dc,new Point(x,chart.Bottom-outbound[i]*chart.Height/max),SendInk);
            var time = Label(When(Last-i), Brushes.White, true);
            var unit = Label(Locale.Tr("Mbps"));
            var down = Label(Locale.Tr("Download"),ReceiveInk.Color);
            var up = Label(Locale.Tr("Upload"),SendInk.Color);
            var a = Label(inbound[i].ToString("0.00",Culture),Brushes.White,true);
            var b = Label(outbound[i].ToString("0.00",Culture),Brushes.White,true);
            double w = Math.Max(161,Math.Max(down.Width,up.Width)+Math.Max(a.Width,b.Width)+59);
            var box = new Rect(Math.Max(1,Math.Min(ActualWidth-w-1,
                x > chart.Left+chart.Width/2 ? x-w-14 : x+14)),Math.Max(1,chart.Top-4),w,79);
            dc.DrawRoundedRectangle(Panel,PanelEdge,box,11,11);
            dc.DrawText(time,new Point(box.Left+12,box.Top+8));
            dc.DrawText(unit,new Point(box.Right-unit.Width-12,box.Top+9));
            dc.DrawLine(Guide,new Point(box.Left+12,box.Top+29),new Point(box.Right-12,box.Top+29));
            dc.DrawLine(ReceiveInk.Stroke,new Point(box.Left+12,box.Top+42),new Point(box.Left+26,box.Top+42));
            dc.DrawText(down,new Point(box.Left+33,box.Top+34));
            dc.DrawText(a,new Point(box.Right-a.Width-12,box.Top+33));
            dc.DrawLine(SendInk.Stroke,new Point(box.Left+12,box.Top+62),new Point(box.Left+26,box.Top+62));
            dc.DrawText(up,new Point(box.Left+33,box.Top+54));
            dc.DrawText(b,new Point(box.Right-b.Width-12,box.Top+53));
        }

        // A harmonic mean tangent keeps the spline monotone between real samples.
        private static double Slope(double before, double after)
        {
            return before * after <= 0 ? 0 : 2 * before * after / (before + after);
        }

        private Point Series(DrawingContext dc, double[] samples, double max, double progress, Ink ink)
        {
            int first = Math.Max(Last+1-count, Last-interval-(progress<1 ? 1 : 0));
            double dx = chart.Width / interval;
            double scale = chart.Height/max;
            double x = chart.Right - (Last-first-(1-progress))*dx;
            var point = new Point(x,chart.Bottom - samples[first]*scale);
            if (first == Last) return point;
            var path = new StreamGeometry();
            using (StreamGeometryContext curve = path.Open()) {
                // The fill closes along the baseline. Only the upper edge is stroked.
                curve.BeginFigure(new Point(x,chart.Bottom),true,false);
                curve.LineTo(point,false,false);
                double slope = samples[first+1] - samples[first];
                for (int i = first+1; i <= Last; i++) {
                    double delta = samples[i] - samples[i-1];
                    double nextSlope = i == Last ? delta : Slope(delta, samples[i+1] - samples[i]);
                    double part = i == Last ? progress : 1;
                    var next = new Point(i == Last ? chart.Right : x + (i-first)*dx,
                        chart.Bottom - (samples[i-1]+delta*part)*scale);
                    var a = new Point(point.X + dx*part/3, point.Y - slope*scale*part/3);
                    var b = new Point(next.X - dx*part/3, next.Y + nextSlope*scale*part/3);
                    curve.BezierTo(a,b,next,true,true);
                    slope = nextSlope;
                    point = next;
                }
                curve.LineTo(new Point(point.X,chart.Bottom),false,false);
            }
            path.Freeze();
            dc.DrawGeometry(ink.Area, ink.Stroke, path);
            return point;
        }

        private static void Dot(DrawingContext dc, Point point, Ink ink)
        {
            dc.DrawEllipse(ink.Color,DotEdge,point,3.35,3.35);
        }
    }
}
