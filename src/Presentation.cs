using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

namespace Lilt {
    internal static class PlainScrolling {
        static readonly DependencyProperty Offset=DependencyProperty.RegisterAttached("Offset",typeof(double),typeof(PlainScrolling),
            new PropertyMetadata(0d,delegate(DependencyObject d,DependencyPropertyChangedEventArgs e) { ((ScrollViewer)d).ScrollToVerticalOffset((double)e.NewValue); }));
        public static void Move(ScrollViewer viewer,double target,bool playing) {
            if(Math.Abs(target-viewer.VerticalOffset)<.1) return;
            if(playing && SystemParameters.ClientAreaAnimation && Math.Abs(target-viewer.VerticalOffset)<30) {
                viewer.BeginAnimation(Offset,new DoubleAnimation(viewer.VerticalOffset,target,TimeSpan.FromMilliseconds(100)));
            } else {
                viewer.BeginAnimation(Offset,null); viewer.SetValue(Offset,target); viewer.ScrollToVerticalOffset(target);
            }
        }
    }
    internal sealed class LyricView {
        readonly Canvas canvas;
        readonly Dictionary<int, Button> visible = new Dictionary<int, Button>();
        readonly DispatcherTimer follow;
        int browsing=-1;
        bool canSeek;
        public event Action<double> LineSelected=delegate {};
        IList<Cue> cues = new List<Cue>();
        int current = int.MinValue;
        public int Current { get { return current; } }
        public LyricView(Canvas surface) {
            canvas = surface;
            follow=new DispatcherTimer { Interval=TimeSpan.FromSeconds(6) };
            follow.Tick+=delegate { Follow(); };
            canvas.Unloaded+=delegate { Follow(); };
            canvas.SizeChanged += delegate { if (current != int.MinValue) Layout(browsing>=0 ? browsing : current, false); };
            canvas.PreviewKeyDown+=delegate(object s,KeyEventArgs e) {
                int index=browsing>=0 ? browsing : current;
                switch(e.Key) {
                    case Key.Home: index=0; break;
                    case Key.End: index=cues.Count-1; break;
                    case Key.Up: index--; break;
                    case Key.Down: index++; break;
                    case Key.PageUp: index-=4; break;
                    case Key.PageDown: index+=4; break;
                    default: return;
                }
                if(cues.Count>0) {
                    Browse(index);
                    Button button;
                    if(visible.TryGetValue(browsing,out button)) button.Focus();
                    e.Handled=true;
                }
            };
        }
        internal void Browse(int index) {
            browsing=Math.Max(0,Math.Min(cues.Count-1,index)); Layout(browsing,true);
            follow.Stop(); follow.Start();
        }
        void Follow() {
            follow.Stop(); browsing=-1;
            if(current!=int.MinValue) Layout(current,false);
        }
        public void SetSeekEnabled(bool enabled) {
            if(canSeek==enabled) return;
            canSeek=enabled;
            foreach(var button in visible.Values) button.IsEnabled=enabled;
        }
        public void Load(IList<Cue> value) {
            follow.Stop(); browsing=-1; cues = value; visible.Clear(); canvas.Children.Clear(); current = int.MinValue;
        }
        public void Move(double seconds) {
            int index = Lyrics.At(cues, seconds);
            if (index != current) {
                bool animate=Math.Abs((long)current-index)==1; current=index;
                Layout(browsing>=0 ? browsing : current,animate && browsing<0);
            }
        }
        void Layout(int index, bool animate) {
            double width = canvas.ActualWidth, height = canvas.ActualHeight;
            if (width < 1 || height < 1 || cues.Count == 0) return;
            int first = Math.Max(0, index-1), last = Math.Min(cues.Count-1, index+1);
            foreach (int k in visible.Keys.Where(i => i < first || i > last).ToList()) {
                canvas.Children.Remove(visible[k]); visible.Remove(k);
            }
            double offset = 0, activeHeight = 0;
            double space = Math.Max(7, Math.Min(15, height * .045));
            for (int i = first; i <= last; i++) {
                Button t;
                if (!visible.TryGetValue(i, out t)) {
                    var cue=cues[i];
                    var words=new TextBlock { Text=cue.Words.Length==0 ? "♪" : cue.Words,TextWrapping=TextWrapping.Wrap,
                        FlowDirection=Lyrics.RightToLeft(cue.Words) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight };
                    var time=TimeSpan.FromSeconds(cue.Seconds);
                    t=new Button { Content=words, Tag=cue, IsEnabled=canSeek, Style=(Style)canvas.FindResource("LyricButton"),
                        ToolTip="Play from "+(int)time.TotalMinutes+":"+time.Seconds.ToString("00") };
                    System.Windows.Automation.AutomationProperties.SetName(t,words.Text);
                    t.Click+=delegate { follow.Stop(); browsing=-1; LineSelected(cue.Seconds); };
                    visible[i] = t; canvas.Children.Add(t);
                }
                t.Width = width; t.FontSize = i==current ? Math.Max(20,Math.Min(29,width/12.3)) : Math.Max(17,Math.Min(24,width/14.5));
                t.FontWeight = i == current ? FontWeights.SemiBold : FontWeights.Normal;
                t.Measure(new Size(width, double.PositiveInfinity));
                double budget=i==index ? height*.40 : height*.30-space;
                if (budget>0 && t.DesiredSize.Height > budget) {
                    t.FontSize = Math.Max(12, t.FontSize * budget / t.DesiredSize.Height);
                    t.Measure(new Size(width,double.PositiveInfinity));
                }
                if (i < index) offset += t.DesiredSize.Height + space;
                if (i == index) activeHeight = t.DesiredSize.Height;
            }
            double y = index < 0 ? height * .5 : Math.Max(0,(height-activeHeight)*.5) - offset;
            for (int i = first; i <= last; i++) {
                var t = visible[i];
                double old = Canvas.GetTop(t), opacity = t.Opacity;
                double target = i == current ? 1 : i<current ? .35 : .45;
                t.BeginAnimation(Canvas.TopProperty, null); t.BeginAnimation(UIElement.OpacityProperty, null);
                Canvas.SetTop(t, y); t.Opacity = target;
                if (animate && SystemParameters.ClientAreaAnimation) {
                    var motion = new DoubleAnimation(double.IsNaN(old) ? y+12 : old, y, TimeSpan.FromMilliseconds(245)) {
                        EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop };
                    t.BeginAnimation(Canvas.TopProperty, motion);
                    t.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(double.IsNaN(old) ? 0 : opacity,target, TimeSpan.FromMilliseconds(220)) { FillBehavior=FillBehavior.Stop });
                }
                y += t.DesiredSize.Height + space;
            }
        }
    }
    internal static class Palette {
        public static Color From(BitmapSource image) {
            if (image == null) return Color.FromRgb(186, 168, 238);
            var small = new TransformedBitmap(image, new ScaleTransform(16.0/image.PixelWidth,16.0/image.PixelHeight));
            var rgb = new FormatConvertedBitmap(small, PixelFormats.Bgra32,null,0);
            var pixels = new byte[rgb.PixelWidth*rgb.PixelHeight*4]; rgb.CopyPixels(pixels,rgb.PixelWidth*4,0);
            var weights=new double[64]; var reds=new double[64]; var greens=new double[64]; var blues=new double[64];
            for (int i=0;i<pixels.Length;i+=4) {
                byte red=pixels[i+2], green=pixels[i+1], blue=pixels[i];
                double chroma=Math.Max(red,Math.Max(green,blue))-Math.Min(red,Math.Min(green,blue));
                int bin=(red>>6)*16+(green>>6)*4+(blue>>6);
                double weight=(1+chroma/100)*pixels[i+3]/255.0;
                reds[bin]+=red*weight; greens[bin]+=green*weight; blues[bin]+=blue*weight; weights[bin]+=weight;
            }
            double total=weights.Max(); if(total==0) return From(null);
            int dominant=Array.IndexOf(weights,total);
            return Color.FromRgb((byte)(68+.73*reds[dominant]/total),(byte)(68+.73*greens[dominant]/total),(byte)(68+.73*blues[dominant]/total));
        }
    }
    internal static class Preview {
        public static Track Track(int n) {
            var visual = new DrawingVisual();
            using (var d = visual.RenderOpen()) {
                var bg = new LinearGradientBrush(n==0 ? Color.FromRgb(248,172,126) : Color.FromRgb(99,225,203),
                    n==0 ? Color.FromRgb(90,56,136) : Color.FromRgb(34,74,149),75);
                d.DrawRectangle(bg,null,new Rect(0,0,128,128));
                for (int i=0;i<8;i++) {
                    var pen=new Pen(new SolidColorBrush(Color.FromArgb((byte)(160-i*12),255,238,222)),2.5);
                    d.DrawEllipse(null,pen,new Point(30+i*4,110-i*5),73,42);
                }
            }
            var bmp = new RenderTargetBitmap(128,128,96,96,PixelFormats.Pbgra32); bmp.Render(visual); bmp.Freeze();
            return new Track { Title=n==0 ? "After the rain" : "River light", Artist="Lilt · Playback preview", Art=bmp };
        }
        public static List<Cue> Cues(int n) {
            return Lyrics.Parse(n==0 ? "[00:00.00]The sky unfolds\n[00:03.00]Light settles on the sill\n[00:06.00]بارش تھم گئی\n[00:09.00]खिड़की पर धूप है\n[00:12.00]ਵਿਹੜੇ ਵਿੱਚ ਚਾਨਣ ਹੈ\n[00:15.00]The garden breathes again"
                : "[00:00.00]Under the footbridge\n[00:03.00]The water carries light\n[00:06.00]دریا بہتا ہے\n[00:09.00]लहरों पर उजाला\n[00:12.00]ਪਾਣੀ ਵਿੱਚ ਰੰਗ\n[00:15.00]Evening drifts downstream");
        }
    }
}
