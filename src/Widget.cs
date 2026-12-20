using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace Lilt {
    internal sealed class Widget : Window {
        readonly Preferences prefs;
        readonly Playback media;
        readonly Grid root;
        readonly LyricView lyricView;
        readonly DispatcherTimer tick, save, reload, pausedSeek;
        readonly bool testing;
        Forms.NotifyIcon tray;
        Forms.ContextMenuStrip menu;
        FileSystemWatcher watcher;
        IntPtr handle;
        bool regionApplied, passThrough;
        Glass.Backdrop backdrop;
        Track rendered, demoTrack;
        Timeline demoClock = new Timeline();
        List<Cue> cues = new List<Cue>();
        string loadedRecording;
        bool missing, suppressAuto, changingLayout, changingVolume;
        bool Mini { get { return prefs.Mode==LayoutMode.Compact || (missing && prefs.AutoCompact && !suppressAuto); } }
        float pendingVolume;
        readonly DispatcherTimer volumeTimer;
        readonly Func<Track,int,CancellationToken,Task<OnlineResult>> lookup;
        CancellationTokenSource pendingLyrics;
        DateTime retryLyricsAt=DateTime.MaxValue;
        bool preview, manuallyHidden, forceShown, exiting, draggingSeek, lastSession, ready;
        int demoIndex;
        int resizeEdge;
        Rect resizeBounds;
        Point resizeOrigin;
        Matrix resizeScale;
        ImageSource lastArt;
        Color accent;
        internal string EffectName { get; private set; }
        internal int ActiveCue { get { return lyricView.Current; } }
        internal IList<Cue> TimedLines { get { return cues; } }
        internal LyricView LyricsView { get { return lyricView; } }
        internal bool Previewing { get { return preview; } }
        internal Timeline Clock { get { return preview ? demoClock : media.Clock; } }
        Track Current { get { return preview ? demoTrack : media.Track; } }
        T Get<T>(string name) where T : class { return (T)root.FindName(name); }

        internal Widget(Preferences options, bool startPreview, bool test = false, Playback source = null,
            Func<Track,int,CancellationToken,Task<OnlineResult>> onlineLookup=null) {
            prefs = options; testing = test;
            lookup=onlineLookup ?? new OnlineLyrics().Find;
            Title = "Lilt · Spotify lyrics"; WindowStyle = WindowStyle.None; AllowsTransparency = true;
            Background = new SolidColorBrush(Color.FromArgb(0,0,0,0));
            Padding = BorderThickness = new Thickness(0);
            ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.Manual; ShowActivated = false;
            Topmost = prefs.Pinned;
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Widget.xaml")) root = (Grid)XamlReader.Load(stream);
            Content = root; lyricView = new LyricView(Get<Canvas>("Lines"));
            ApplyMode();
            Width = Math.Max(MinWidth, Math.Min(1200, Finite(prefs.Width,Preferences.DefaultWidth)));
            var work = SystemParameters.WorkArea;
            Left = Finite(prefs.Left, work.Right-Width-28); Top=Finite(prefs.Top,work.Top+60);
            if (!OnScreen()) { Left = work.Right-Width-20; Top = work.Top+25; }
            prefs.Tint = Math.Max(0,Math.Min(100,Finite(prefs.Tint,40)));
            media = source ?? new Playback(Dispatcher,Playback.IsSpotify);
            media.Changed += Refresh;
            tick = Timer(100, RenderTime);
            pausedSeek = Timer(350, media.CheckPausedPosition);
            volumeTimer=Timer(900,delegate { volumeTimer.Stop(); Get<Border>("VolumePill").Visibility=Visibility.Collapsed; });
            save = Timer(500, delegate { save.Stop(); Save(); });
            reload = Timer(220, delegate { reload.Stop(); if (!preview) { LoadLyrics(); RenderTime(); } });
            LocationChanged += delegate { Dirty(); };
            SizeChanged += delegate { ShapeWindow(); Dirty(); };
            SourceInitialized += delegate {
                handle = new WindowInteropHelper(this).Handle;
                var windowSource=HwndSource.FromHwnd(handle);
                windowSource.CompositionTarget.BackgroundColor=Color.FromArgb(0,0,0,0);
                Glass.ConfigureFrame(handle);
                backdrop=new Glass.Backdrop(handle,Get<Border>("Frost"),PaintGlass);
                ShapeWindow();
                Glass.PassThrough(handle,passThrough);
                windowSource.AddHook(delegate(IntPtr hwnd,int msg,IntPtr wp,IntPtr lp,ref bool handled) {
                    if(msg==0x0047) backdrop.Sync(); // WM_WINDOWPOSCHANGED
                    if(msg==0x02E0) Dispatcher.BeginInvoke(new Action(ShapeWindow));
                    return IntPtr.Zero;
                });
            };
            IsVisibleChanged += delegate {
                if(IsVisible) ShowControls(true,false);
                UpdateTimer(); Marquee();
            };
            StateChanged += delegate { if (WindowState == WindowState.Minimized) ToTray(); };
            Closing += delegate(object s,System.ComponentModel.CancelEventArgs e) { if (!exiting) { e.Cancel=true; ToTray(); } };
            Closed += delegate { if(backdrop!=null) backdrop.Dispose();
                tick.Stop(); pausedSeek.Stop(); save.Stop(); reload.Stop(); volumeTimer.Stop(); media.Dispose(); if (watcher!=null) watcher.Dispose();
                if (tray!=null) { tray.Visible=false; tray.Dispose(); } if (menu!=null) menu.Dispose(); };
            WireInput();
            if (!test) SetupTray();
            ready = true;
            if (startPreview) StartPreview(0); else Refresh();
        }
        static double Finite(double value, double fallback) { return double.IsInfinity(value)||double.IsNaN(value) ? fallback : value; }
        bool OnScreen() {
            var scale = System.Drawing.Graphics.FromHwnd(IntPtr.Zero);
            double factor; using (scale) factor = scale.DpiX/96.0;
            var rect = new System.Drawing.Rectangle((int)(Left*factor),(int)(Top*factor),(int)(Width*factor),(int)(Height*factor));
            foreach (var screen in Forms.Screen.AllScreens) {
                var visible = System.Drawing.Rectangle.Intersect(rect,screen.WorkingArea);
                if (visible.Width>=64 && visible.Height>=48) return true;
            }
            return false;
        }
        DispatcherTimer Timer(int ms, Action action) {
            var t = new DispatcherTimer(DispatcherPriority.Background,Dispatcher) { Interval=TimeSpan.FromMilliseconds(ms) };
            t.Tick += delegate { action(); }; return t;
        }
        public void Start() {
            if (!testing) {
                try {
                    Directory.CreateDirectory(Preferences.Library);
                    watcher = new FileSystemWatcher(Preferences.Library, "*.lrc");
                    watcher.Created += Watch; watcher.Changed += Watch; watcher.Deleted += Watch; watcher.Renamed += Watch;
                    watcher.EnableRaisingEvents=true;
                } catch (IOException e) { Notify(e.Message); }
            }
            media.Start(); Refresh();
        }
        void Watch(object sender,FileSystemEventArgs e) { Dispatcher.BeginInvoke(new Action(delegate { if (!exiting) { reload.Stop(); reload.Start(); } })); }
        void ShapeWindow() {
            if(exiting || backdrop==null) return;
            double radius=Mini ? Height/2 : 22;
            bool clipped=backdrop.Round(radius);
            if (regionApplied!=clipped) {
                regionApplied=clipped;
                PaintGlass();
            }
            if(ActualWidth<=0 || ActualHeight<=0) return;
            root.Clip=new RectangleGeometry(new Rect(0,0,ActualWidth,ActualHeight),radius,radius);
            Get<Border>("Glass").CornerRadius=new CornerRadius(radius);
            Get<Border>("Glow").CornerRadius=new CornerRadius(radius);
        }
        void ApplyMode() {
            changingLayout=true;
            bool compact=Mini, lyrics=prefs.Mode==LayoutMode.Lyrics;
            MaxHeight=double.PositiveInfinity;
            MinHeight=compact ? 68 : lyrics ? 155 : missing ? 180 : 240; MinWidth=235;
            if(compact) MaxHeight=68;
            Get<Border>("Cover").Width=Get<Border>("Cover").Height=48;
            Height=compact ? 68 : Math.Max(MinHeight, Math.Min(missing ? 212 : 1400,Finite(prefs.ModeHeight,420)));
            Get<Grid>("Interior").Margin=new Thickness(18,7,18,12);
            Get<Grid>("Interior").Visibility=compact ? Visibility.Collapsed : Visibility.Visible;
            Get<Grid>("Mini").Visibility=compact ? Visibility.Visible : Visibility.Collapsed;
            Get<Grid>("Header").Visibility = lyrics ? Visibility.Collapsed : Visibility.Visible;
            Get<Grid>("LyricArea").Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
            Get<StackPanel>("Transport").Visibility = lyrics ? Visibility.Collapsed : Visibility.Visible;
            ShapeWindow(); changingLayout=false;
        }
        internal void Mode(LayoutMode mode) {
            if (ready && IsVisible && !Mini && !missing) prefs.ModeHeight=Height;
            suppressAuto=missing && mode!=LayoutMode.Compact;
            prefs.Mode=mode; ApplyMode(); Dirty(); RenderTime();
        }
        void Save() {
            if (testing) return;
            if (IsVisible && WindowState == WindowState.Normal) {
                prefs.Left=Left; prefs.Top=Top; prefs.Width=Width;
                if(!Mini && !missing && !changingLayout) prefs.ModeHeight=Height;
            }
            try { prefs.Save(); } catch (Exception e) { Notify("Settings could not be saved. " + e.Message); }
        }
        void Dirty() { if (!ready || testing) return; save.Stop(); save.Start(); }
        void PaintGlass() {
            EffectName = backdrop==null ? "Uninitialized" : backdrop.Apply(regionApplied ? prefs.Tint : 0);
            byte alpha=(byte)Math.Round(255*prefs.Tint/100);
            Get<Border>("Glass").Background=new SolidColorBrush(Color.FromArgb(alpha,18,18,22));
            var glow=new RadialGradientBrush(Color.FromArgb((byte)(alpha*.32),accent.R,accent.G,accent.B),Colors.Transparent);
            glow.Center=glow.GradientOrigin=new Point(.12,.19); glow.RadiusX=.82; glow.RadiusY=.68;
            Get<Border>("Glow").Background=glow;
        }
        internal void SetTint(int percent) { prefs.Tint=Math.Max(0,Math.Min(100,percent)); PaintGlass(); Dirty(); }
        void ShowControls(bool show,bool animate=true) {
            show=show && !passThrough;
            foreach(string name in new[]{"Chrome","PlaybackControls","ExpandMini"}) {
                var element=Get<FrameworkElement>(name);
                element.IsHitTestVisible=show;
                double from=element.Opacity;
                double to=show ? 1 : 0;
                element.BeginAnimation(UIElement.OpacityProperty,null);
                element.Opacity=to;
                if(animate && SystemParameters.ClientAreaAnimation && from!=to) {
                    element.BeginAnimation(UIElement.OpacityProperty,new DoubleAnimation(from,to,
                        TimeSpan.FromMilliseconds(180)) { FillBehavior=FillBehavior.Stop });
                }
            }
        }
        void Marquee() {
            var label=Get<TextBlock>("TitleLine"); var shift=(TranslateTransform)label.RenderTransform;
            double overflow=label.ActualWidth-Get<Canvas>("TitleViewport").ActualWidth;
            shift.BeginAnimation(TranslateTransform.XProperty,null); shift.X=0;
            if(overflow<=1 || !IsVisible || Mini || !SystemParameters.ClientAreaAnimation) return;
            TimeSpan travel=TimeSpan.FromSeconds(overflow/27), pause=TimeSpan.FromSeconds(1.2);
            var frames=new DoubleAnimationUsingKeyFrames { AutoReverse=true, RepeatBehavior=RepeatBehavior.Forever };
            frames.KeyFrames.Add(new LinearDoubleKeyFrame(0,KeyTime.FromTimeSpan(pause)));
            frames.KeyFrames.Add(new LinearDoubleKeyFrame(-overflow,KeyTime.FromTimeSpan(pause+travel)));
            frames.KeyFrames.Add(new LinearDoubleKeyFrame(-overflow,KeyTime.FromTimeSpan(pause+travel+pause)));
            shift.BeginAnimation(TranslateTransform.XProperty,frames);
        }
        async void Volume(int wheelDelta) {
            pendingVolume+=wheelDelta/120f*.04f;
            if(changingVolume || wheelDelta==0) return;
            changingVolume=true;
            try {
                while(!exiting && pendingVolume!=0) {
                    float delta=pendingVolume; pendingVolume=0;
                    float? level=await Task.Run(()=>SpotifyVolume.Adjust(delta));
                    if(exiting) break;
                    Get<TextBlock>("VolumeText").Text=level.HasValue ? "♪   "+Math.Round(level.Value*100)+"%" : "Volume unavailable";
                    Get<Border>("VolumePill").Visibility=Visibility.Visible; volumeTimer.Stop(); volumeTimer.Start();
                }
            } catch(Exception e) { Trace.WriteLine(e); } finally { changingVolume=false; }
        }
        void SetMissing(bool value) {
            if(missing==value) return;
            if(value && !Mini && IsVisible) prefs.ModeHeight=Height;
            missing=value; ApplyMode();
        }
        void WireInput() {
            Get<Button>("CloseWidget").Click+=delegate { Quit(); };
            Get<Button>("Minimize").Click+=delegate { Mode(LayoutMode.Compact); };
            Get<Button>("ExpandMini").Click+=delegate { Mode(LayoutMode.Expanded); };
            Get<Button>("MiniPlay").Click+=delegate { Control("toggle",0); };
            Get<Button>("MiniSeek").Click+=delegate {
                int index=Lyrics.At(cues,Clock.Position);
                if(index>=0) Control("line",cues[index].Seconds);
            };
            MouseEnter+=delegate { if(prefs.AutoHideControls) ShowControls(true); };
            MouseLeave+=delegate { if(prefs.AutoHideControls) ShowControls(false); };
            PreviewKeyDown+=delegate { if(prefs.AutoHideControls) ShowControls(true); };
            PreviewMouseWheel+=delegate(object sender,MouseWheelEventArgs e) { e.Handled=true; Volume(e.Delta); };
            Get<Canvas>("TitleViewport").SizeChanged+=delegate { Marquee(); };
            Get<TextBlock>("TitleLine").SizeChanged+=delegate { Marquee(); };
            Get<ScrollViewer>("PlainScroll").ScrollChanged+=delegate(object sender,ScrollChangedEventArgs args) {
                if(ready && !exiting && (args.ExtentHeightChange!=0 || args.ViewportHeightChange!=0)) RenderTime();
            };
            lyricView.LineSelected+=delegate(double seconds) { Control("line",seconds); };
            Get<Button>("Previous").Click += delegate { Control("previous",0); };
            Get<Button>("Play").Click += delegate { Control("toggle",0); };
            Get<Button>("Next").Click += delegate { Control("next",0); };
            Get<Button>("More").Click += delegate { OpenMenu(); };
            MouseRightButtonUp += delegate(object s,MouseButtonEventArgs e) { OpenMenu(); e.Handled=true; };
            PreviewMouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e) {
                int edge=Edge(e.GetPosition(this));
                if (edge!=0) {
                    resizeOrigin=PointToScreen(e.GetPosition(this));
                    resizeBounds=new Rect(Left,Top,ActualWidth,ActualHeight);
                    resizeScale=PresentationSource.FromVisual(this).CompositionTarget.TransformFromDevice;
                    if (CaptureMouse()) resizeEdge=edge;
                    e.Handled=true; return;
                }
                if (IsControl(e.OriginalSource as DependencyObject)) return;
                if (!prefs.LockPosition && e.ButtonState==MouseButtonState.Pressed) DragMove();
            };
            MouseMove += delegate(object s,MouseEventArgs e) {
                if (resizeEdge!=0) {
                    var delta=resizeScale.Transform(PointToScreen(e.GetPosition(this))-resizeOrigin);
                    var bounds=Resized(resizeBounds,resizeEdge,delta,MinWidth,MinHeight);
                    Left=bounds.Left; Top=bounds.Top; Width=bounds.Width; Height=bounds.Height;
                    e.Handled=true; return;
                }
                int edge=Edge(e.GetPosition(this));
                Cursor=edge==1||edge==2 ? Cursors.SizeWE : edge==3||edge==6 ? Cursors.SizeNS :
                    edge==4||edge==8 ? Cursors.SizeNWSE : edge==5||edge==7 ? Cursors.SizeNESW : null;
            };
            PreviewMouseLeftButtonUp += delegate { if (resizeEdge!=0) { resizeEdge=0; ReleaseMouseCapture(); } };
            LostMouseCapture += delegate { resizeEdge=0; };
            var seek=Get<Slider>("Seek");
            seek.PreviewMouseLeftButtonDown += delegate { draggingSeek=true; };
            seek.AddHandler(Mouse.PreviewMouseUpEvent,new MouseButtonEventHandler(delegate {
                if (draggingSeek) { draggingSeek=false; Control("seek",seek.Value); }
            }),true);
            seek.LostMouseCapture += delegate { if (draggingSeek && Mouse.LeftButton==MouseButtonState.Released) { draggingSeek=false; Control("seek",seek.Value); } };
            seek.PreviewKeyDown += delegate(object s,KeyEventArgs e) {
                if (e.Key==Key.Left || e.Key==Key.Right || e.Key==Key.Home || e.Key==Key.End) {
                    Control("seek", e.Key==Key.Home ? 0 : e.Key==Key.End ? Clock.Duration : Clock.Position + (e.Key==Key.Right ? 5 : -5)); e.Handled=true;
                }
            };
            KeyDown += delegate(object s,KeyEventArgs e) {
                if (e.Key==Key.Apps || (e.Key==Key.F10 && Keyboard.Modifiers==ModifierKeys.Shift)) { OpenMenu(); e.Handled=true; }
                if (e.Key==Key.Escape) ToTray();
            };
        }
        static bool IsControl(DependencyObject d) {
            while (d!=null) {
                if(d is ButtonBase || d is Slider || d is Hyperlink || d is ScrollViewer || d is Thumb) return true;
                var content=d as FrameworkContentElement;
                d=content==null ? VisualTreeHelper.GetParent(d) : content.Parent;
            }
            return false;
        }
        int Edge(Point p) {
            if(prefs.LockPosition) return 0;
            bool left=p.X<7,right=p.X>ActualWidth-7;
            if(!Mini && p.Y<7) return left ? 4 : right ? 5 : 3;
            if(!Mini && p.Y>ActualHeight-7) return left ? 7 : right ? 8 : 6;
            return left ? 1 : right ? 2 : 0;
        }
        internal static Rect Resized(Rect original,int edge,Vector delta,double minWidth,double minHeight) {
            bool left=edge==1 || edge==4 || edge==7, right=edge==2 || edge==5 || edge==8;
            bool top=edge>=3 && edge<=5, bottom=edge>=6;
            double w=Math.Max(minWidth,original.Width+(left ? -delta.X : right ? delta.X : 0));
            double h=Math.Max(minHeight,original.Height+(top ? -delta.Y : bottom ? delta.Y : 0));
            return new Rect(left ? original.Right-w : original.Left,top ? original.Bottom-h : original.Top,w,h);
        }
        internal void StartPreview(int index) {
            CancelLookup();
            SetMissing(false);
            SetCredit(null);
            SetPlain(null);
            preview=true; manuallyHidden=false; demoIndex=index; demoTrack=Preview.Track(index);
            demoClock=new Timeline(); demoClock.Update(0,18,DateTimeOffset.UtcNow,true,1);
            SetLines(Preview.Cues(index)); Refresh();
        }
        internal void EndPreview() {
            preview=false; loadedRecording=null; forceShown=false; Refresh();
        }
        internal async void Control(string name,double value) {
            if (preview) {
                if (name=="next" || name=="previous") { StartPreview(1-demoIndex); return; }
                demoClock.Update(name=="seek" || name=="line" ? Math.Max(0,Math.Min(18,value)) : Clock.Position,18,DateTimeOffset.UtcNow,
                    name=="line" || (name=="toggle" ? !Clock.Playing : Clock.Playing),1); Refresh(); return;
            }
            if (!await media.Command(name,value)) Notify("Spotify did not accept this playback command.");
        }
        int RecordingSeconds { get { return (int)Math.Round(media.Clock.Duration); } }
        void CancelLookup() {
            retryLyricsAt=DateTime.MaxValue;
            if(pendingLyrics!=null) { pendingLyrics.Cancel(); pendingLyrics=null; }
        }
        internal void SetLines(List<Cue> source) {
            cues=prefs.RomanHindi ? source.ConvertAll(c=>new Cue { Seconds=c.Seconds, Words=RomanUrdu.Render(c.Words) }) : source;
            lyricView.Load(cues);
        }
        void LoadLyrics() {
            CancelLookup();
            SetCredit(null);
            SetPlain(null);
            var track=Current; int seconds=RecordingSeconds;
            if(loadedRecording!=OnlineLyrics.Key(track,seconds)) suppressAuto=false;
            loadedRecording=OnlineLyrics.Key(track,seconds);
            var lines = new List<Cue>();
            try {
                if (!string.IsNullOrWhiteSpace(track.Title)) {
                    string path=Lyrics.Find(track.Artist,track.Title);
                    if (path!=null) lines=Lyrics.Parse(Lyrics.Read(path));
                    else if(prefs.FetchLyrics && !string.IsNullOrWhiteSpace(track.Artist)) {
                        FindOnline(track,seconds);
                    }
                }
            } catch (Exception e) { Trace.WriteLine(e); }
            SetLines(lines);
            if(pendingLyrics==null) SetMissing(track.Title.Length>0 && cues.Count==0);
        }
        async void FindOnline(Track track,int seconds) {
            using(var request=new CancellationTokenSource()) {
                pendingLyrics=request;
                try {
                    await Task.Delay(250,request.Token);
                    var result=await lookup(track,seconds,request.Token);
                    if(request!=pendingLyrics || request.IsCancellationRequested || preview || exiting) return;
                    // An import can finish before the filesystem notification reaches the UI.
                    if(Lyrics.Find(track.Artist,track.Title)!=null) { LoadLyrics(); RenderTime(); return; }
                    SetLines(result.Lines);
                    SetPlain(result.Plain);
                    SetCredit(result);
                    if(result.Temporary) retryLyricsAt=DateTime.UtcNow.AddMinutes(1);
                    SetMissing(cues.Count==0 && string.IsNullOrWhiteSpace(result.Plain)); RenderTime();
                } catch(OperationCanceledException) { }
                catch(Exception e) {
                    if(request==pendingLyrics && !exiting) {
                        Trace.WriteLine(e); retryLyricsAt=DateTime.UtcNow.AddMinutes(1); SetMissing(true);
                    }
                } finally { if(request==pendingLyrics) pendingLyrics=null; }
            }
        }
        void SetCredit(OnlineResult result) {
            foreach(var name in new[]{"LyricCredit","MiniCredit"}) {
                var label=Get<TextBlock>(name);
                label.Inlines.Clear();
                bool visible=result!=null && result.Source=="Unison" && result.Submitter!=null;
                label.Visibility=visible ? Visibility.Visible : Visibility.Collapsed;
                if(!visible) continue;
                label.Inlines.Add(CreditLink("Lyrics from Unison","song",result.VideoId));
                label.Inlines.Add(new Run(" · "));
                label.Inlines.Add(CreditLink(result.Submitter.displayName,"curator",result.Submitter.keyId));
            }
        }
        Hyperlink CreditLink(string text,string section,string id) {
            var uri=new Uri("https://unison.betterlyrics.org/"+section+"/"+Uri.EscapeDataString(id));
            var link=new Hyperlink(new Run(text)) { Foreground=Brushes.White, NavigateUri=uri, ToolTip=uri.AbsoluteUri };
            link.RequestNavigate+=delegate(object sender,System.Windows.Navigation.RequestNavigateEventArgs args) {
                args.Handled=true;
                try { Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute=true }); }
                catch(System.ComponentModel.Win32Exception e) { Notify(e.Message); }
            };
            return link;
        }
        void SetPlain(string text) {
            var words=Get<TextBlock>("PlainWords");
            words.Text=(prefs.RomanHindi ? RomanUrdu.Render(text) : text) ?? "";
            words.FlowDirection=Lyrics.RightToLeft(words.Text) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
            Get<ScrollViewer>("PlainScroll").ScrollToTop();
            Get<DockPanel>("PlainPanel").Visibility=words.Text.Length==0 ? Visibility.Collapsed : Visibility.Visible;
        }
        void Refresh() {
            if (!ready || exiting) return;
            if (lastSession && !media.HasSession) forceShown=false;
            lastSession=media.HasSession;
            bool show=!manuallyHidden && (preview || media.HasSession || !prefs.AutoHide || forceShown);
            if (show && !IsVisible) Show(); else if (!show && IsVisible) Hide();
            var track=Current;
            if (!preview && (loadedRecording!=OnlineLyrics.Key(track,RecordingSeconds) || DateTime.UtcNow>=retryLyricsAt)) LoadLyrics();
            if (rendered!=track || lastArt!=track.Art) {
                rendered=track; lastArt=track.Art;
                Get<TextBlock>("TitleLine").Text=track.Title.Length==0 ? "Spotify" : track.Title;
                Get<TextBlock>("ArtistLine").Text=track.Artist;
                Get<Border>("Artwork").Background=track.Art==null ? null : new ImageBrush(track.Art) { Stretch=Stretch.UniformToFill };
                Get<Border>("MiniCover").Background=Get<Border>("Artwork").Background ?? Get<Border>("Cover").Background;
                Get<TextBlock>("Note").Visibility=track.Art==null ? Visibility.Visible : Visibility.Hidden;
                accent=Palette.From(track.Art); root.Resources["Accent"]=new SolidColorBrush(accent); PaintGlass();
            }
            Get<Button>("Previous").IsEnabled=preview || media.CanPrevious;
            Get<Button>("Next").IsEnabled=preview || media.CanNext;
            Get<Button>("Play").IsEnabled=preview || media.CanToggle;
            Get<Button>("Play").Content=Clock.Playing ? "\uE769" : "\uE768";
            Get<Button>("MiniPlay").Content=Get<Button>("Play").Content;
            Get<Button>("MiniPlay").IsEnabled=Get<Button>("Play").IsEnabled;
            Get<Slider>("Seek").IsEnabled=(preview || media.CanSeek) && Clock.Duration>0;
            lyricView.SetSeekEnabled(preview || media.CanSeek && Clock.Duration>0);
            UpdateTimer(); RenderTime();
        }
        void UpdateTimer() {
            if(tick==null) return;
            tick.IsEnabled=IsVisible && Clock.Playing;
            pausedSeek.IsEnabled=IsVisible && !preview && media.HasSession && media.CanSeek && !Clock.Playing;
        }
        static string TimeLabel(double s) { var t=TimeSpan.FromSeconds(Math.Max(0,s)); return ((int)t.TotalMinutes)+":"+t.Seconds.ToString("00"); }
        void RenderTime() {
            var clock=Clock; double pos=clock.Position;
            if (preview && clock.Playing && pos>=18) { StartPreview(1-demoIndex); return; }
            lyricView.Move(pos);
            if(Mini) {
                int index=lyricView.Current;
                string line=index>=0 && index<cues.Count && !string.IsNullOrWhiteSpace(cues[index].Words) ? cues[index].Words : Current.Title;
                var label=Get<TextBlock>("MiniLine");
                Get<Button>("MiniSeek").IsEnabled=index>=0 && (preview || media.CanSeek);
                if(label.Text!=line) { label.Text=line; label.FlowDirection=Lyrics.RightToLeft(line) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight; }
                return;
            }
            if(Get<DockPanel>("PlainPanel").IsVisible && clock.Duration>0) {
                var scroll=Get<ScrollViewer>("PlainScroll");
                double to=scroll.ScrollableHeight*Math.Min(1,pos/clock.Duration);
                PlainScrolling.Move(scroll,to,clock.Playing);
            }
            if (prefs.Mode==LayoutMode.Lyrics) return;
            var slider=Get<Slider>("Seek");
            slider.Maximum=Math.Max(1,clock.Duration); if (!draggingSeek) slider.Value=pos;
            Get<TextBlock>("Elapsed").Text=TimeLabel(draggingSeek ? slider.Value : pos);
            Get<TextBlock>("Total").Text=clock.Duration>0 ? TimeLabel(clock.Duration) : "–:––";
        }
        public void Reveal() {
            manuallyHidden=false; forceShown=true; WindowState=WindowState.Normal;
            Refresh();
            // An explicit reopen should always bring back an interactive widget.
            SetPassThrough(false);
            Activate();
        }
        void SetPassThrough(bool enabled) {
            passThrough=enabled;
            Glass.PassThrough(handle,enabled);
            ShowControls(true,false);
        }
        void ToTray() { Save(); manuallyHidden=true; Hide(); WindowState=WindowState.Normal; }
        void Notify(string message) { if (tray!=null) tray.ShowBalloonTip(3500,"Lilt",message,Forms.ToolTipIcon.Info); }
        internal void Quit() {
            if(exiting) return;
            Save(); exiting=true; CancelLookup(); Close();
            if (!testing) Application.Current.Shutdown();
        }

        void SetupTray() {
            menu=new Forms.ContextMenuStrip { ShowImageMargin=false,ShowCheckMargin=true };
            menu.Opening += delegate(object sender,System.ComponentModel.CancelEventArgs args) { BuildMenu(); args.Cancel=false; };
            tray=new Forms.NotifyIcon { Text="Lilt · Spotify lyrics", Icon=System.Drawing.Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location),
                ContextMenuStrip=menu,Visible=true };
            tray.DoubleClick += delegate { Reveal(); };
        }
        void OpenMenu() { if (menu!=null) menu.Show(Forms.Cursor.Position); }
        Forms.ToolStripMenuItem Item(string label, Action action,bool check=false) {
            var item=new Forms.ToolStripMenuItem(label) { Checked=check }; item.Click+=delegate { action(); }; return item;
        }
        void BuildMenu() {
            while (menu.Items.Count>0) menu.Items[0].Dispose();
            menu.Items.Add(Item(IsVisible ? "Minimize to tray" : "Show widget",delegate { if(IsVisible) ToTray(); else Reveal(); }));
            var mode=new Forms.ToolStripMenuItem("View");
            foreach (LayoutMode v in Enum.GetValues(typeof(LayoutMode))) {
                var choice=v; mode.DropDownItems.Add(Item(v==LayoutMode.Lyrics ? "Lyrics only" : v.ToString(),delegate { Mode(choice); },v==prefs.Mode));
            }
            menu.Items.Add(mode);
            var opacity=new Forms.ToolStripMenuItem("Background opacity");
            var label=new Forms.ToolStripLabel(((int)prefs.Tint)+"%");
            var slider=new Forms.TrackBar { Minimum=0,Maximum=100,Value=(int)prefs.Tint,TickFrequency=10,Width=154,AccessibleName="Background opacity" };
            slider.ValueChanged+=delegate { SetTint(slider.Value); label.Text=slider.Value+"%"; };
            opacity.DropDownItems.Add(label); opacity.DropDownItems.Add(new Forms.ToolStripControlHost(slider)); menu.Items.Add(opacity);
            menu.Items.Add(Item("Always on top",delegate { Topmost=prefs.Pinned=!prefs.Pinned; Dirty(); },prefs.Pinned));
            menu.Items.Add(Item("Auto-hide controls",delegate {
                prefs.AutoHideControls=!prefs.AutoHideControls;
                ShowControls(!prefs.AutoHideControls || IsMouseOver,false);
                Dirty();
            },prefs.AutoHideControls));
            menu.Items.Add(Item("Lock Widget Position",delegate { prefs.LockPosition=!prefs.LockPosition; Dirty(); },prefs.LockPosition));
            menu.Items.Add(Item("Auto-Compact When No Lyrics",delegate { prefs.AutoCompact=!prefs.AutoCompact; suppressAuto=false; ApplyMode(); RenderTime(); Dirty(); },prefs.AutoCompact));
            menu.Items.Add(Item("Click through",delegate {
                SetPassThrough(!passThrough);
                if(passThrough) Notify("Reopen Lilt or use the tray icon to turn click-through off.");
            },passThrough));
            menu.Items.Add(Item("Hide when Spotify is closed",delegate { prefs.AutoHide=!prefs.AutoHide; forceShown=false; Dirty(); Refresh(); },prefs.AutoHide));
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add(Item("Hindi lyrics in Roman Urdu",delegate {
                prefs.RomanHindi=!prefs.RomanHindi;
                if(preview) SetLines(Preview.Cues(demoIndex)); else LoadLyrics();
                RenderTime(); Dirty();
            },prefs.RomanHindi));
            menu.Items.Add(Item("Fetch synced lyrics online",delegate {
                prefs.FetchLyrics=!prefs.FetchLyrics; Dirty();
                if(!preview) { LoadLyrics(); RenderTime(); }
            },prefs.FetchLyrics));
            var import=Item("Import LRC…",Import); import.Enabled=!preview && Current.Title.Length>0; menu.Items.Add(import);
            menu.Items.Add(Item("Open lyrics folder",delegate { Directory.CreateDirectory(Preferences.Library); Process.Start("explorer.exe","\""+Preferences.Library+"\""); }));
            menu.Items.Add(Item("Playback preview",delegate { if(preview) EndPreview(); else StartPreview(0); },preview));
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add(Item("Start with Windows",ToggleStartup,IsStartup()));
            menu.Items.Add(Item("Quit Lilt",Quit));
        }
        const string RunKey=@"Software\Microsoft\Windows\CurrentVersion\Run";
        static bool IsStartup() { using (var k=Registry.CurrentUser.OpenSubKey(RunKey)) return k!=null && k.GetValue("Lilt Widget")!=null; }
        void ToggleStartup() {
            try {
                using (var k=Registry.CurrentUser.CreateSubKey(RunKey)) {
                    if(k.GetValue("Lilt Widget")!=null) k.DeleteValue("Lilt Widget");
                    else k.SetValue("Lilt Widget","\""+Assembly.GetExecutingAssembly().Location+"\"");
                }
            } catch (Exception e) { Notify(e.Message); }
        }
        void Import() {
            string title=Current.Title,artist=Current.Artist;
            var dlg=new OpenFileDialog { Title="Import synchronized lyrics for "+title,Filter="Timestamped lyrics (*.lrc)|*.lrc" };
            if (dlg.ShowDialog(this)!=true) return;
            try { Lyrics.Import(dlg.FileName,artist,title); LoadLyrics(); RenderTime(); }
            catch (Exception e) { MessageBox.Show(this,e.Message,"Import lyrics",MessageBoxButton.OK,MessageBoxImage.Information); }
        }
    }
}
