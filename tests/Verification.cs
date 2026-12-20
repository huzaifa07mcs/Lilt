using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Windows.Media;
using Windows.Media.Playback;
using Manager=Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager;
using Drawing=System.Drawing;
using Forms=System.Windows.Forms;
using System.Reflection;
using System.Runtime.InteropServices;

namespace Lilt {
    internal static class Verification {
        static int failures;
        static string output;
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Drawing.Point point);
        [StructLayout(LayoutKind.Sequential)] struct Bounds { public int Left, Top, Right, Bottom; }
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out Bounds rect);
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hwnd, int index);
        [DllImport("user32.dll")] static extern int GetWindowRgnBox(IntPtr hwnd, out Bounds rect);
        static void Check(bool pass,string text) { Console.WriteLine((pass?"PASS ":"FAIL ")+text); if (!pass) failures++; }
        [STAThread] internal static int Main() {
            output=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"..","verification-output");
            Directory.CreateDirectory(output);
            var app=new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
            app.Dispatcher.BeginInvoke(new Action(async delegate {
                try { await Run(); } catch (Exception e) { Console.WriteLine(e); failures++; }
                finally { app.Shutdown(); }
            }));
            app.Run(); return failures==0 ? 0 : 1;
        }
        static async Task Run() {
            Check(OnlineLyrics.Clean("Song (From the movie) [Official Audio] - Remastered")=="Song" &&
                OnlineLyrics.Clean("Artist feat. Guest")=="Artist" && OnlineLyrics.Clean("Song (Acoustic)")=="Song (Acoustic)","metadata cleanup preserves distinct acoustic versions");
            var fuzzy=OnlineLyrics.Match(new[]{
                new LrcRecord {artistName="Artist",trackName="Song Titlee",duration=103,syncedLyrics="[00:01]far"},
                new LrcRecord {artistName="Artist",trackName="Song Title",duration=100,syncedLyrics="[00:01]near"}
            },new Track {Title="Song Title [Official Audio]",Artist="Artist feat. Guest"},100);
            Check(fuzzy.Lines.Count==1 && fuzzy.Lines[0].Words=="near","fuzzy candidates are ranked by duration");
            var credits=OnlineLyrics.Match(new[] {
                new LrcRecord {artistName="Singer",trackName="Duet",duration=null,syncedLyrics="[00:02]unknown"},
                new LrcRecord {artistName="Guest; Singer",trackName="Duet",duration=214,syncedLyrics="[00:01]match"}
            },new Track {Title="Duet",Artist="Singer"},214);
            Check(credits.Lines.Count==1 && credits.Lines[0].Words=="match","missing duration and reversed duet credits still allow a matching timed recording");
            var parsed=Lyrics.Parse("[offset:200]\n[00:01.20][00:03.200]first\n[00:05]بارش\n[00:05]हवा\n[00:07]ਪਾਣੀ");
            Check(parsed.Count==4 && Lyrics.At(parsed,.99)==-1 && Lyrics.At(parsed,1)==0 && Lyrics.At(parsed,3)==1 && parsed[2].Words.Contains("\n"),"LRC offsets, fractions, repeated timestamps, bilingual cues");
            Check(Lyrics.RightToLeft("♪ بارش") && !Lyrics.RightToLeft("हवा") && !Lyrics.RightToLeft("ਪਾਣੀ"),"Unicode lyric direction");
            Check(RomanUrdu.Render("मैं तुमसे प्यार करता हूँ।\nदिल, ख़ुशी १२३!")== "main tumse pyaar karta hoon.\ndil, khushi 123!",
                "Roman Urdu handles Hindi vowels, conjuncts, nukta, punctuation and numbers");
            Check(RomanUrdu.Render("तेरी दुनिया / Hello, بارش, ਪੰਜਾਬੀ")=="teri duniya / Hello, بارش, ਪੰਜਾਬੀ",
                "Roman Urdu preserves mixed English, Urdu and Punjabi text");
            Check(Playback.IsSpotify("SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify") && Playback.IsSpotify("Spotify.exe") && !Playback.IsSpotify("chrome.exe"),"Spotify source selection");
            var resized=Widget.Resized(new Rect(100,100,380,400),4,new Vector(200,50),270,200);
            Check(resized.Width==270 && resized.Height==350 && resized.Right==480 && resized.Bottom==500,"resize limits keep opposite edges anchored");
            var clock=new Timeline(); var stamp=DateTimeOffset.UtcNow.AddSeconds(-2);
            clock.Update(10,30,stamp,true,1); Check(clock.Position>=12 && clock.Position<12.5,"Windows timeline timestamp compensation");
            clock.Update(10,30,stamp,false,1); double stopped=clock.Position; await Task.Delay(220);
            clock.Update(10,30,stamp,false,1); Check(Math.Abs(clock.Position-stopped)<.01,"unchanged paused sample stays frozen");
            var manager=await Manager.RequestAsync();
            Console.WriteLine("GSMTC available. Active Spotify sessions: "+manager.GetSessions().Count(s=>Playback.IsSpotify(s.SourceAppUserModelId)));
            var canvas=new Canvas();
            var under=new Window { WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,ShowInTaskbar=false,
                Left=45,Top=45,Width=620,Height=480,Background=Brushes.CornflowerBlue,Content=canvas,Topmost=true,ShowActivated=false };
            under.Show();
            var w=new Widget(new Preferences {Left=65,Top=65,Tint=42},true,true);
            try {
                w.Activate(); await Task.Delay(850); w.Control("toggle",0); w.Control("seek",9.2);
                var ui=(Grid)w.Content;
                Check(ControlsVisible(w),"launch shows interactive window and playback buttons before hover");
                await LeaveWidget(w);
                Check(ControlsVisible(w),"default controls stay visible and clickable with the pointer outside");
                w.Reveal();
                await LeaveWidget(w);
                Check(ControlsVisible(w),"controls stay visible after reopening and leaving again");
                w.RaiseEvent(new System.Windows.Input.MouseEventArgs(System.Windows.Input.Mouse.PrimaryDevice,Environment.TickCount) {
                    RoutedEvent=UIElement.MouseEnterEvent });
                await Task.Delay(300);
                Check(ControlsVisible(w),"pointer re-entry reveals interactive controls");
                var row=((Canvas)ui.FindName("Lines")).Children.OfType<Button>().First(button=>((Cue)button.Tag).Seconds==12);
                row.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,row));
                Check(w.Clock.Playing && w.ActiveCue==4 && ((Slider)ui.FindName("Seek")).Value>=12,"clicking a paused lyric resumes at its timestamp and moves the progress bar");
                ((Button)ui.FindName("Minimize")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await Task.Delay(100);
                Check(w.IsVisible && w.ActualHeight==68 && ((TextBlock)ui.FindName("MiniLine")).Text=="ਵਿਹੜੇ ਵਿੱਚ ਚਾਨਣ ਹੈ","amber button opens slim mini-player with current lyric");
                await LeaveWidget(w);
                var expand=(Button)ui.FindName("ExpandMini");
                Check(expand.IsHitTestVisible && expand.Opacity==1,"mini-player expand button stays available");
                ((Button)ui.FindName("ExpandMini")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                w.Control("toggle",0); w.Control("seek",9.2);
                Check(w.ActiveCue==3 && !w.Clock.Playing,"paused seek selects Hindi cue");
                Check(w.TimedLines[3].Words=="khirki par dhoop hai" && w.TimedLines[3].Seconds==9,
                    "Hindi preview shows Roman Urdu with the original timestamp");
                w.Control("seek",5.85); w.Control("toggle",0); await Task.Delay(550);
                Check(w.ActiveCue==2,"resume crosses Urdu cue boundary"); w.Control("toggle",0);
                w.Control("seek",12.2); Check(w.ActiveCue==4,"forward seek selects Punjabi cue");
                w.Control("seek",1); Check(w.ActiveCue==0,"backward seek selects English cue");
                w.Control("next",0); Check(w.ActiveCue==0 && w.Clock.Position<1,"next preview track resets lyrics and position");
                w.Control("toggle",0); w.Control("seek",6.2);
                w.Mode(LayoutMode.Compact); await Task.Delay(100); Check(w.ActualHeight<200,"compact layout");
                await CheckGlassEdges(w,under,34,"mini");
                w.Mode(LayoutMode.Lyrics); await Task.Delay(100); Check(w.ActiveCue==2 && w.ActualHeight>=200,"lyrics-only layout");
                w.Mode(LayoutMode.Expanded); await Task.Delay(150);
                await CheckGlassEdges(w,under,22,"expanded");
                double width=w.Width, height=w.Height;
                w.Width=width+47; w.Height=height-35; await Task.Delay(150);
                await CheckGlassEdges(w,under,22,"resized");
                w.Width=width; w.Height=height; await Task.Delay(180);
                var point=w.PointToScreen(new Point(w.ActualWidth-34,w.ActualHeight/2));
                CheckCard(w);
                var a=await Sample(under,Brushes.CornflowerBlue,point); var b=await Sample(under,Brushes.OrangeRed,point);
                Console.WriteLine("Backdrop: "+w.EffectName+"; sampled pixels "+a+" / "+b);
                Check(Distance(a,b)>30,"desktop colors transmit through the glass at 42%");
                Check(a.B>a.R && b.R>b.B,"blue and orange backgrounds retain their color channels");
                w.SetTint(22);
                var lightA=await Sample(under,Brushes.CornflowerBlue,point); var lightB=await Sample(under,Brushes.OrangeRed,point);
                Check(Distance(lightA,lightB)>Distance(a,b),"22% tint transmits more background color than 42%");
                w.SetTint(100); var c=await Sample(under,Brushes.CornflowerBlue,point); var d=await Sample(under,Brushes.OrangeRed,point);
                Check(Distance(c,d)<12,"100% tint blocks background");
                // Sample the bare glass beside the content so glyphs cannot alter the contrast.
                double split=w.Left-under.Left+12;
                var stripe = new System.Windows.Shapes.Rectangle { Width=split,Height=480,Fill=Brushes.White };
                canvas.Children.Add(stripe); under.Background=Brushes.Black; w.SetTint(0); await Task.Delay(450);
                var edge=under.PointToScreen(new Point(split,w.Top-under.Top+w.ActualHeight/2));
                int clear=EdgeContrast(edge);
                w.SetTint(42); await Task.Delay(550); int frosted=EdgeContrast(edge);
                Console.WriteLine("Edge contrast, clear / frosted: "+clear+" / "+frosted);
                bool blurred=w.EffectName=="Windows blur" || w.EffectName=="Local blur";
                if(Environment.OSVersion.Version.Build>=22000 && !SystemParameters.HighContrast &&
                   new Windows.UI.ViewManagement.UISettings().AdvancedEffectsEnabled &&
                   Windows.System.Power.PowerManager.EnergySaverStatus==Windows.System.Power.EnergySaverStatus.On)
                    Check(blurred,"Battery Saver keeps blur when Windows transparency is enabled");
                if(blurred) Check(clear>500 && frosted<clear*.30,"blur softens a sharp desktop edge beyond tint alone");
                else Check(clear>500 && frosted>clear*.35 && frosted<clear*.75,"tint fallback keeps the desktop visible when effects are unavailable");
                w.Left+=50; await Task.Delay(300);
                Check(EdgeContrast(edge)==clear,"moving the widget clears the old blur");
                stripe.Width=split+50;
                var moved=under.PointToScreen(new Point(split+50,w.Top-under.Top+w.ActualHeight/2));
                await Task.Delay(300);
                Check(Math.Abs(EdgeContrast(moved)-frosted)<40,"glass follows the widget to its new position");
                w.Hide(); await Task.Delay(300);
                Check(EdgeContrast(moved)==clear,"hiding the widget clears the blur");
                w.Left-=50; w.Show(); w.Activate();
                w.SetTint(40); canvas.Children.Clear(); under.Background=new LinearGradientBrush(Colors.SteelBlue,Colors.DarkSalmon,55);
                w.Control("seek",3.2); await Task.Delay(450);
                var origin=w.PointToScreen(new Point(0,0)); var end=w.PointToScreen(new Point(w.ActualWidth,w.ActualHeight));
                using (var bmp=Grab((int)origin.X,(int)origin.Y,(int)(end.X-origin.X),(int)(end.Y-origin.Y)))
                    bmp.Save(Path.Combine(output,"widget.png"),Drawing.Imaging.ImageFormat.Png);
                w.EndPreview(); Check(!w.IsVisible,"auto-hide when there is no Spotify media session");
                w.StartPreview(0);
                await TestMenu(w);
                bool closed=false;
                w.Closed+=delegate { closed=true; };
                ((Button)ui.FindName("CloseWidget")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(closed && !w.IsVisible,"red cross closes the widget");
            } finally { w.Quit(); under.Close(); }
            await TestSession(manager);
        }
        static async Task CheckGlassEdges(Widget w,Window under,double radius,string mode) {
            var hwnd=new WindowInteropHelper(w).Handle;
            Bounds rect,region;
            if(!GetWindowRect(hwnd,out rect)) throw new InvalidOperationException("Missing widget bounds");
            int width=rect.Right-rect.Left, height=rect.Bottom-rect.Top;
            int kind=GetWindowRgnBox(hwnd,out region);
            Check(kind==3 && region.Left==0 && region.Top==0 && region.Right==width && region.Bottom==height,
                mode+" native region "+region.Right+"x"+region.Bottom+" fits "+width+"x"+height);
            var glass=(Border)((Grid)w.Content).FindName("Glass");
            Check((GetWindowLong(hwnd,-16)&0x00c40000)==0 && glass.Margin==new Thickness(0) && glass.Effect==null &&
                glass.ActualWidth==w.ActualWidth && glass.ActualHeight==w.ActualHeight,mode+" frameless, flush glass");
            var stripes=new LinearGradientBrush(Colors.CornflowerBlue,Colors.Gold,0) {
                MappingMode=BrushMappingMode.Absolute,EndPoint=new Point(8,8),SpreadMethod=GradientSpreadMethod.Repeat
            };
            under.Background=stripes;
            const int pad=6;
            int left=rect.Left-pad,top=rect.Top-pad;
            double r=radius*PresentationSource.FromVisual(w).CompositionTarget.TransformToDevice.M11;
            await Task.Delay(420);
            using(var after=Grab(left,top,width+2*pad,height+2*pad)) {
                w.Hide(); await Task.Delay(280);
                using(var before=Grab(left,top,after.Width,after.Height)) {
                    int changed=0, samples=0;
                    for(int y=-pad;y<height+pad;y++) for(int x=-pad;x<width+pad;x++) {
                        double dx=Math.Max(0,r-Math.Min(x+.5,width-x-.5));
                        double dy=Math.Max(0,r-Math.Min(y+.5,height-y-.5));
                        // Allow one physical pixel for rasterization along the arc.
                        if(x>=0 && x<width && y>=0 && y<height && dx*dx+dy*dy<=(r+1)*(r+1)) continue;
                        samples++;
                        if(before.GetPixel(x+pad,y+pad)!=after.GetPixel(x+pad,y+pad)) changed++;
                    }
                    Check(changed==0,mode+" exterior pixels altered: "+changed+" / "+samples);
                    Check(Distance(before.GetPixel(pad+3,pad+height/2),after.GetPixel(pad+3,pad+height/2))>20,
                        mode+" glass visible just inside edge");
                }
            }
            w.Show(); w.Activate(); await Task.Delay(120);
        }
        static void CheckCard(Widget w) {
            var hwnd=new WindowInteropHelper(w).Handle;
            foreach(var p in new[]{new Point(1,1),new Point(w.ActualWidth-1,1),new Point(1,w.ActualHeight-1),new Point(w.ActualWidth-1,w.ActualHeight-1)}) {
                var corner=w.PointToScreen(p);
                Check(WindowFromPoint(new Drawing.Point((int)corner.X,(int)corner.Y))!=hwnd,"rounded card excludes the corner from hit testing");
            }
            var ui=(Grid)w.Content;
            foreach(var name in new[]{"CloseWidget","Minimize","More","Play"}) {
                var button=(Button)ui.FindName(name);
                var center=button.PointToScreen(new Point(button.ActualWidth/2,button.ActualHeight/2));
                Check(WindowFromPoint(new Drawing.Point((int)center.X,(int)center.Y))==hwnd,name+" is inside the native window region");
            }
        }
        static bool ControlsVisible(Widget widget) {
            var ui=(Grid)widget.Content;
            return new[]{"Chrome","PlaybackControls","CloseWidget","Minimize","More","Previous","Play","Next"}.All(name=>{
                var element=(FrameworkElement)ui.FindName(name);
                return element.IsVisible && element.IsHitTestVisible && element.Opacity>.99;
            });
        }
        static async Task LeaveWidget(Widget widget) {
            widget.RaiseEvent(new System.Windows.Input.MouseEventArgs(System.Windows.Input.Mouse.PrimaryDevice,Environment.TickCount) {
                RoutedEvent=UIElement.MouseLeaveEvent });
            await Task.Delay(300);
        }
        static async Task TestMenu(Widget w) {
            const BindingFlags flags=BindingFlags.NonPublic|BindingFlags.Instance;
            typeof(Widget).GetMethod("SetupTray",flags).Invoke(w,null);
            var menu=(Forms.ContextMenuStrip)typeof(Widget).GetField("menu",flags).GetValue(w);
            var anchor=w.PointToScreen(new Point(25,w.ActualHeight/2));
            var pt=new Drawing.Point((int)anchor.X,(int)anchor.Y);
            var hwnd=new WindowInteropHelper(w).Handle;
            menu.Show(pt); await Task.Delay(150);
            Check(menu.Visible && menu.Items.Count>=10,"tray and overflow menu opens with widget controls");
            menu.Close();
            var items=menu.Items.OfType<Forms.ToolStripMenuItem>().ToList();
            var roman=items.First(i=>i.Text=="Hindi lyrics in Roman Urdu");
            roman.PerformClick();
            Check(w.TimedLines[3].Words=="खिड़की पर धूप है","original Hindi text available from menu");
            roman.PerformClick();
            Check(w.TimedLines[3].Words=="khirki par dhoop hai","Roman Urdu can be restored from menu");
            var click=items.First(i=>i.Text=="Click through");
            bool before=WindowFromPoint(pt)==hwnd;
            click.PerformClick(); await Task.Delay(90); bool passed=WindowFromPoint(pt)!=hwnd;
            click.PerformClick(); await Task.Delay(90);
            Check(before && passed && WindowFromPoint(pt)==hwnd,"native hit test passes through and can be restored from tray");
            click.PerformClick();
            w.Reveal(); await Task.Delay(150);
            Check(ControlsVisible(w) && WindowFromPoint(pt)==hwnd,"reopening restores mouse input after click-through");
            var pin=items.First(i=>i.Text=="Always on top"); pin.PerformClick();
            Check(!w.Topmost,"always-on-top menu toggle"); pin.PerformClick();
            var fade=items.First(i=>i.Text=="Auto-hide controls");
            Check(!fade.Checked,"auto-hide controls is opt-in");
            fade.PerformClick();
            await LeaveWidget(w);
            var ui=(Grid)w.Content;
            Check(((Grid)ui.FindName("Chrome")).Opacity<.01 && ((Grid)ui.FindName("PlaybackControls")).Opacity<.01,
                "opt-in controls fade after pointer leaves");
            w.Reveal();
            Check(ControlsVisible(w),"reopening restores faded controls immediately");
            await LeaveWidget(w);
            items.First(i=>i.Text=="Minimize to tray").PerformClick();
            Check(!w.IsVisible,"minimize to tray"); w.Reveal(); Check(w.IsVisible,"restore from tray");
            await Task.Delay(300);
            Check(ControlsVisible(w),"tray restore shows interactive controls even after a fade");
            fade.PerformClick();
            await LeaveWidget(w);
            Check(ControlsVisible(w),"disabling auto-hide keeps controls visible after tray restore");
            var view=items.First(i=>i.Text=="View");
            ((Forms.ToolStripMenuItem)view.DropDownItems[1]).PerformClick();
            Check(w.Height<200,"switch view through menu");
            w.Mode(LayoutMode.Expanded);
            menu.Show(pt); await Task.Delay(90); Check(menu.Visible,"menu reopens after settings changes"); menu.Close();
        }
        static int EdgeContrast(Point edge) {
            using(var b=Grab((int)edge.X-6,(int)edge.Y,13,1)) return Distance(b.GetPixel(0,0),b.GetPixel(12,0));
        }
        static int Distance(Drawing.Color a,Drawing.Color b) { return Math.Abs(a.R-b.R)+Math.Abs(a.G-b.G)+Math.Abs(a.B-b.B); }
        static Drawing.Bitmap Grab(int x,int y,int width,int height) {
            var b=new Drawing.Bitmap(width,height);
            using(var g=Drawing.Graphics.FromImage(b)) g.CopyFromScreen(x,y,0,0,b.Size,Drawing.CopyPixelOperation.SourceCopy);
            return b;
        }
        static async Task<Drawing.Color> Sample(Window under,Brush color,Point p) {
            under.Background=color; await Task.Delay(360);
            using(var b=Grab((int)p.X,(int)p.Y,1,1)) return b.GetPixel(0,0);
        }
        static async Task<bool> Until(Func<bool> condition,int timeout=4500) {
            var t=Stopwatch.StartNew(); while(t.ElapsedMilliseconds<timeout) { if(condition()) return true; await Task.Delay(50); }
            return condition();
        }
        static void Stamp(SystemMediaTransportControls smtc,double position) {
            smtc.UpdateTimelineProperties(new SystemMediaTransportControlsTimelineProperties {
                StartTime=TimeSpan.Zero,EndTime=TimeSpan.FromSeconds(60),MinSeekTime=TimeSpan.Zero,MaxSeekTime=TimeSpan.FromSeconds(60),Position=TimeSpan.FromSeconds(position) });
        }
        static async Task TestSession(Manager manager) {
            using(var player=new Windows.Media.Playback.MediaPlayer()) {
                player.CommandManager.IsEnabled=false;
                var s=player.SystemMediaTransportControls;
                var id="Lilt verification "+Guid.NewGuid().ToString("N").Substring(0,8);
                s.IsPlayEnabled=s.IsPauseEnabled=s.IsNextEnabled=s.IsPreviousEnabled=true; s.IsEnabled=true;
                var display=s.DisplayUpdater; display.Type=MediaPlaybackType.Music; display.MusicProperties.Artist="Lilt test";
                display.MusicProperties.Title=id; display.Update(); Stamp(s,4);
                s.PlaybackStatus=MediaPlaybackStatus.Playing;
                string appId=null;
                for(int i=0;i<30 && appId==null;i++) {
                    foreach(var item in manager.GetSessions()) {
                        var prop=await item.TryGetMediaPropertiesAsync();
                        if(prop!=null && prop.Title==id) { appId=item.SourceAppUserModelId; break; }
                    }
                    if(appId==null) await Task.Delay(100);
                }
                Check(appId!=null,"controlled publisher registered a real Windows media session"); if(appId==null) return;
                var reader=new Playback(Dispatcher.CurrentDispatcher,x=>x==appId);
                int lookups=0;
                var slow=new TaskCompletionSource<OnlineResult>();
                var widget=new Widget(new Preferences {Left=65,Top=65,AutoCompact=true},false,true,reader,delegate(Track t,int seconds,System.Threading.CancellationToken token) {
                    lookups++;
                    if(t.Title.EndsWith(" D")) return Task.FromResult(OnlineLyrics.Match(new[] { new LrcRecord {
                        artistName=t.Artist,trackName=t.Title,duration=seconds,plainLyrics=string.Join("\n",Enumerable.Repeat("हवा है",80)) } },t,seconds));
                    if(t.Title.EndsWith(" E")) return Task.FromResult(new OnlineResult());
                    return t.Title.EndsWith(" B") ? slow.Task : Task.FromResult(new OnlineResult {
                        Lines=Lyrics.Parse("[00:00]sample\n[00:01]दिल है"),Source="Unison",VideoId="example",
                        Submitter=new UnisonAuthor { displayName="Test contributor",keyId="test" }
                    });
                });
                string path=Lyrics.ImportedPath("Lilt test",id);
                try {
                    Directory.CreateDirectory(Preferences.Library);
                    File.WriteAllText(path,"[00:00]zero\n[00:04]मेरा दिल\n[00:09]nine\n[00:20]twenty");
                    widget.Start();
                    Check(await Until(()=>reader.Track.Title==id && widget.ActiveCue==1),"real media session discovery, metadata and local LRC selection");
                    Check(widget.TimedLines[1].Words=="mera dil" && widget.TimedLines[1].Seconds==4,"local LRC uses Roman Urdu without retiming");
                    s.PlaybackStatus=MediaPlaybackStatus.Paused; Stamp(s,9.25);
                    Check(await Until(()=>!reader.Clock.Playing && widget.ActiveCue==2),"Windows pause and external seek move the highlight");
                    double position=reader.Clock.Position; await Task.Delay(350);
                    Check(Math.Abs(position-reader.Clock.Position)<.05,"real paused session holds its position");
                    Stamp(s,19.75); s.PlaybackStatus=MediaPlaybackStatus.Playing;
                    Check(await Until(()=>reader.Clock.Playing && widget.ActiveCue==3),"Windows resume advances across next lyric boundary");
                    Stamp(s,1); Check(await Until(()=>widget.ActiveCue==0),"Windows backward seek");
                    bool next=false,previous=false,playPause=false; double seek=-1;
                    s.ButtonPressed+=(sender,args)=>{ if(args.Button==SystemMediaTransportControlsButton.Next) next=true;
                        if(args.Button==SystemMediaTransportControlsButton.Previous) previous=true;
                        if(args.Button==SystemMediaTransportControlsButton.Play || args.Button==SystemMediaTransportControlsButton.Pause) playPause=true; };
                    s.PlaybackPositionChangeRequested+=(sender,args)=>{seek=args.RequestedPlaybackPosition.TotalSeconds;};
                    bool sent=await reader.Command("next",0); Check(sent && await Until(()=>next),"outbound next command delivered");
                    sent=await reader.Command("previous",0); Check(sent && await Until(()=>previous),"outbound previous command delivered");
                    sent=await reader.Command("toggle",0); Check(sent && await Until(()=>playPause),"outbound play/pause command delivered");
                    sent=await reader.Command("seek",17); Check(sent && await Until(()=>Math.Abs(seek-17)<.05),"outbound seek delivered in correct units");
                    Check(lookups==0,"local LRC suppresses online lookup");
                    display.MusicProperties.Title=id+" B"; display.Update();
                    Check(await Until(()=>lookups==1),"track change starts online lookup");
                    display.MusicProperties.Title=id+" C"; display.Update();
                    Check(await Until(()=>lookups==2 && widget.ActiveCue==1),"new recording automatically displays online cues at playback position");
                    Check(widget.TimedLines[1].Words=="dil hai","online timed Hindi renders in Roman Urdu");
                    var credit=(TextBlock)((Grid)widget.Content).FindName("LyricCredit");
                    var links=credit.Inlines.OfType<System.Windows.Documents.Hyperlink>().Select(l=>l.NavigateUri.AbsolutePath).ToArray();
                    Check(credit.IsVisible && links.SequenceEqual(new[]{"/song/example","/curator/test"}),"Unison song and contributor links accompany the lyrics");
                    slow.SetResult(new OnlineResult { Lines=Lyrics.Parse("[00:40]stale") });
                    await Task.Delay(100);
                    Check(widget.ActiveCue==1,"late lookup from skipped recording is discarded");
                    display.MusicProperties.Title=id+" D"; display.Update();
                    var panel=(DockPanel)((Grid)widget.Content).FindName("PlainPanel");
                    Check(await Until(()=>panel.IsVisible && widget.ActiveCue==-1),"untimed lyrics are readable without artificial seek points");
                    Check(((TextBlock)((Grid)widget.Content).FindName("PlainWords")).Text.StartsWith("hawa hai"),"plain Hindi renders in Roman Urdu");
                    Stamp(s,30);
                    var scroll=(ScrollViewer)((Grid)widget.Content).FindName("PlainScroll");
                    Check(await Until(()=>scroll.ScrollableHeight>0 && Math.Abs(scroll.VerticalOffset/scroll.ScrollableHeight-.5)<.07),"plain lyrics follow playback proportionally after a seek");
                    display.MusicProperties.Title=id+" E"; display.Update();
                    Check(await Until(()=>widget.ActualHeight==68 && ((TextBlock)((Grid)widget.Content).FindName("MiniLine")).Text.EndsWith(" E")),"no lyrics auto-compacts to track title");
                    display.MusicProperties.Title=id; display.Update();
                    Check(await Until(()=>widget.ActualHeight==420 && widget.ActiveCue>=0),"lyrics returning restores expanded height");
                    s.IsEnabled=false; Check(await Until(()=>!widget.IsVisible),"session removal hides the live window");
                } finally { widget.Quit(); if(File.Exists(path)) File.Delete(path); }
            }
        }
    }
}
