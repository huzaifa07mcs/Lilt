using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Windows.Media.Control;
using Manager = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager;

namespace Lilt {
    internal static class LiveSpotify {
        [STAThread] internal static int Main(string[] args) {
            int result=0;
            var app=new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
            app.Dispatcher.BeginInvoke(new Action(async delegate {
                try {
                    result=args.Contains("--hindi") ? await TestHindiLyrics() :
                        args.Contains("--caller-tune") ? await TestLiveLyrics(true) :
                        args.Contains("--lyrics") ? await TestLiveLyrics(false) :
                        args.Contains("--fallback") ? await TestFallback() : await Run(args.Contains("--exercise"),args.Contains("--online"));
                } catch(Exception e) { Console.WriteLine(e); result=1; }
                finally { app.Shutdown(); }
            }));
            app.Run(); return result;
        }
        static async Task<bool> Until(Func<bool> predicate,int ms=6000) {
            var timer=Stopwatch.StartNew();
            while(timer.ElapsedMilliseconds<ms) { if(predicate()) return true; await Task.Delay(90); }
            return predicate();
        }
        sealed class TraceLookup : DelegatingHandler {
            public bool ForcePrimaryMiss;
            public TraceLookup() : base(new HttpClientHandler { AutomaticDecompression=DecompressionMethods.GZip|DecompressionMethods.Deflate }) { }
            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token) {
                bool simulated=ForcePrimaryMiss && request.RequestUri.Host=="lrclib.net";
                var response=simulated ? new HttpResponseMessage(HttpStatusCode.NotFound) : await base.SendAsync(request,token);
                Console.WriteLine("{0} {1}: {2}{3}",request.RequestUri.Host,request.RequestUri.AbsolutePath,(int)response.StatusCode,simulated ? " (forced miss)" : "");
                return response;
            }
        }
        static async Task<int> TestFallback() {
            var handler=new TraceLookup();
            using(var http=OnlineLyrics.CreateClient(handler)) {
                var track=new Track { Title="Toot Gaya",Artist="Yashal Shahid",Album="Love Guru (Original Motion Picture Soundtrack)" };
                var result=await new OnlineLyrics(http).Find(track,301,CancellationToken.None);
                Console.WriteLine("{0}, 5:01: {1} cues. {2} {3}",track.Title,result.Lines.Count,result.Source,result.Message);
                if(result.Temporary) Console.WriteLine("At least one provider was temporarily unavailable.");
                track=new Track { Title="Explorer",Artist="Justice",Album="Hyperdrama" };
                result=await new OnlineLyrics(http).Find(track,249,CancellationToken.None);
                if(result.Source=="LRCLIB") {
                    Console.WriteLine("Primary matched the reference. Exercising live Unison with a simulated primary miss.");
                    handler.ForcePrimaryMiss=true;
                    result=await new OnlineLyrics(http).Find(track,249,CancellationToken.None);
                }
                Console.WriteLine("Explorer: {0} cues, source {1}, credited contributor {2}. {3}",result.Lines.Count,result.Source,
                    result.Submitter==null ? "(none)" : result.Submitter.displayName,result.Message);
                return result.Lines.Count>0 && result.Source=="Unison" && result.Submitter!=null ? 0 : 1;
            }
        }
        static async Task<int> TestHindiLyrics() {
            var song=new Track { Title="Caller Tune",Artist="Neeti Mohan",Album="Long Drive With Himesh Reshammiya" };
            var found=await new OnlineLyrics().Find(song,273,CancellationToken.None);
            int hindi=found.Lines.Count(c=>c.Words.Any(ch=>ch>=0x900 && ch<=0x97F));
            if(hindi==0) throw new Exception("No Hindi timestamp fixture available");
            var widget=new Widget(new Preferences(),true,true);
            try {
                widget.Control("toggle",0);
                await Task.Delay(250);
                widget.SetLines(found.Lines);
                // Use the same button template with a recorder in place of Spotify's transport.
                var canvas=new Canvas();
                canvas.Resources["LyricButton"]=((Grid)widget.Content).FindResource("LyricButton");
                canvas.Arrange(new Rect(0,0,310,220));
                var view=new LyricView(canvas);
                view.Load(widget.TimedLines);
                view.SetSeekEnabled(true);
                double requested=-1;
                view.LineSelected+=seconds=>requested=seconds;
                for(int i=0;i<found.Lines.Count;i++) {
                    var source=found.Lines[i];
                    var displayed=widget.TimedLines[i];
                    if(displayed.Words.Any(ch=>ch>=0x900 && ch<=0x97F) ||
                        source.Words.Length>0 && displayed.Words.Length==0)
                        throw new Exception("Roman Urdu conversion failed at line "+(i+1));
                    view.Move(source.Seconds);
                    var button=canvas.Children.OfType<Button>().Single(b=>b.Tag==displayed && b.IsEnabled);
                    requested=-1;
                    button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,button));
                    if(requested!=source.Seconds) throw new Exception("Wrong timestamp at line "+(i+1));
                }
                Console.WriteLine("PASS Caller Tune: {0} Hindi lines romanized; all {1} buttons emitted original timestamps in preview",hindi,found.Lines.Count);
                return 0;
            } finally { widget.Quit(); }
        }
        static async Task<int> TestLiveLyrics(bool allCallerTune) {
            var manager=await Manager.RequestAsync();
            var session=manager.GetSessions().Where(s=>Playback.IsSpotify(s.SourceAppUserModelId))
                .OrderByDescending(s=>s.GetPlaybackInfo().PlaybackStatus==GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing).FirstOrDefault();
            if(session==null) throw new Exception("No Spotify session");
            var song=await session.TryGetMediaPropertiesAsync();
            Console.WriteLine("Spotify: "+song.Title+" / "+song.Artist);
            if(allCallerTune && (song.Title!="Caller Tune" || song.Artist!="Neeti Mohan" ||
                Math.Abs(session.GetTimelineProperties().EndTime.TotalSeconds-273.1)>.5))
                throw new Exception("Caller Tune is not the active recording");
            var media=new Playback(Dispatcher.CurrentDispatcher,Playback.IsSpotify);
            var lookup=new OnlineLyrics();
            var widget=new Widget(new Preferences(),false,true,media,lookup.Find);
            var ui=(Grid)widget.Content;
            var canvas=(Canvas)ui.FindName("Lines");
            var bar=(Slider)ui.FindName("Seek");
            bool changed=false,playing=false;
            double original=0;
            int result=0;
            try {
                widget.Start();
                if(!await Until(()=>media.Track.Title==song.Title && canvas.Children.Count>0 && media.CanSeek,30000))
                    throw new Exception("No seekable lyrics for this recording.");
                var cues=widget.TimedLines;
                Console.WriteLine("Timed cues: "+cues.Count+"; Devanagari rows: "+cues.Count(c=>c.Words.Any(ch=>ch>=0x900 && ch<=0x97F)));
                var usable=cues.Where(c=>c.Words.Length>0 && c.Seconds>1 && c.Seconds<media.Clock.Duration-10).ToList();
                if(usable.Count<3) throw new Exception("Insufficient timed lyrics");
                original=media.Clock.Position; playing=media.Clock.Playing;
                Console.WriteLine("Starting at {0:F2}s, playing={1}",original,playing);
                var targets=new[]{usable[usable.Count/4],usable[usable.Count*3/4],usable[usable.Count/2]};
                if(allCallerTune) {
                    var source=await lookup.Find(media.Track,273,CancellationToken.None);
                    if(source.Lines.Count!=cues.Count) throw new Exception("Different source and displayed line counts");
                    int converted=0;
                    for(int i=0;i<cues.Count;i++) {
                        var row=source.Lines[i];
                        if(row.Words.Any(ch=>ch>=0x900 && ch<=0x97f)) converted++;
                        if(cues[i].Seconds!=row.Seconds || cues[i].Words.Any(ch=>ch>=0x900 && ch<=0x97f) ||
                            (row.Words.Length>0 && string.IsNullOrWhiteSpace(cues[i].Words)))
                            throw new Exception("Unexpected script or timestamp at line "+(i+1));
                    }
                    if(converted==0) throw new Exception("No Hindi lines to verify");
                    Console.WriteLine("PASS {0} Devanagari lines converted, {1} timestamps preserved, last cue {2:F3}s",converted,cues.Count,cues.Last().Seconds);
                    // Interleave the halves to test both forward and backward jumps.
                    int split=(cues.Count+1)/2;
                    targets=cues.OrderBy(c=>cues.IndexOf(c)%split).ToArray();
                }
                double worst=0;
                foreach(var cue in targets) {
                    var live=(await Manager.RequestAsync()).GetSessions().First(x=>x.SourceAppUserModelId==session.SourceAppUserModelId);
                    var track=await live.TryGetMediaPropertiesAsync();
                    if(track.Title!=song.Title || track.Artist!=song.Artist) throw new Exception("Song changed");
                    changed=true;
                    int i=cues.IndexOf(cue);
                    if(cue==targets.First() && media.Clock.Playing) {
                        if(!await media.Command("toggle",0) || !await Until(()=>!media.Clock.Playing,1800))
                            throw new Exception("Pause did not propagate");
                    }
                    widget.LyricsView.Browse(i);
                    await Task.Delay(300);
                    var button=canvas.Children.OfType<Button>().Single(b=>b.Tag==cue && b.IsEnabled);
                    if(!button.IsVisible || ((TextBlock)button.Content).Text!=(cue.Words.Length==0 ? "♪" : cue.Words))
                        throw new Exception("Unexpected rendered lyric at "+i);
                    button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,button));
                    if(!await Until(()=>media.Clock.Playing && widget.ActiveCue==i && Math.Abs(media.Clock.Position-cue.Seconds)<1.25 &&
                        Math.Abs(bar.Value-media.Clock.Position)<.25,2200))
                        throw new Exception("Click mismatch: target "+cue.Seconds+", position "+media.Clock.Position+", bar "+bar.Value+", playing "+media.Clock.Playing);
                    var fresh=(await Manager.RequestAsync()).GetSessions().First(x=>Playback.IsSpotify(x.SourceAppUserModelId));
                    double raw=fresh.GetTimelineProperties().Position.TotalSeconds;
                    worst=Math.Max(worst,Math.Abs(raw-cue.Seconds));
                    if(Math.Abs(raw-cue.Seconds)>1.25 || fresh.GetPlaybackInfo().PlaybackStatus!=GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
                        throw new Exception("Spotify did not confirm the seek: "+raw);
                    Console.WriteLine("PASS line {0}: target {1:F3}, Spotify {2:F3}, bar {3:F3}",i+1,cue.Seconds,raw,bar.Value);
                }
                Console.WriteLine("Verified {0} live buttons; maximum reported seek difference {1:F0} ms",targets.Length,worst*1000);
                if(allCallerTune && worst>.1) throw new Exception("A reported seek exceeded 100 ms");
                int next=widget.ActiveCue+1;
                if(next<cues.Count && cues[next].Seconds-media.Clock.Position<15) {
                    if(!await Until(()=>widget.ActiveCue==next,16000)) throw new Exception("Natural line transition missed");
                    Console.WriteLine("PASS natural advance: {0:F3}s after timestamp",media.Clock.Position-cues[next].Seconds);
                }
            } catch(Exception e) { Console.WriteLine(e); result=1; }
            try {
                var latest=(await Manager.RequestAsync()).GetSessions().First(x=>x.SourceAppUserModelId==session.SourceAppUserModelId);
                var track=await latest.TryGetMediaPropertiesAsync();
                if(changed && track.Title==song.Title && track.Artist==song.Artist) {
                    if(allCallerTune) { original=0; playing=true; }
                    if(!playing && media.Clock.Playing) await media.Command("toggle",0);
                    await media.Command("seek",original);
                    if(playing && !media.Clock.Playing) await media.Command("toggle",0);
                    if(!await Until(()=>media.Clock.Playing==playing && Math.Abs(media.Clock.Position-original)<1.5))
                        throw new Exception("Could not confirm restoration");
                    Console.WriteLine(allCallerTune ? "PASS restarted Caller Tune" : "PASS original playback state and position restored");
                }
            } finally { widget.Quit(); }
            return result;
        }
        static async Task<int> Run(bool exercise,bool online) {
            var manager=await Manager.RequestAsync();
            var s=manager.GetSessions().FirstOrDefault(x=>Playback.IsSpotify(x.SourceAppUserModelId));
            if(s==null) {
                Console.WriteLine("Spotify has not published a media session.");
                return online ? await CheckCatalog() : 2;
            }
            var p=await s.TryGetMediaPropertiesAsync(); var info=s.GetPlaybackInfo(); var timeline=s.GetTimelineProperties();
            Console.WriteLine("Spotify | "+s.SourceAppUserModelId+" | "+p.Title+" | "+p.Artist+" | "+info.PlaybackStatus+" | duration "+timeline.EndTime);
            if(online) {
                var lookup=new OnlineLyrics();
                var found=await lookup.Find(new Track { Title=p.Title,Artist=p.Artist,Album=p.AlbumTitle },(int)Math.Round(timeline.EndTime.TotalSeconds),System.Threading.CancellationToken.None);
                Console.WriteLine("Current Spotify recording: "+found.Lines.Count+" synced cues. "+found.Message);
                return found.Lines.Count>0 ? 0 : await CheckCatalog();
            }
            if(!exercise || string.IsNullOrWhiteSpace(p.Title)) return 0;
            var media=new Playback(Dispatcher.CurrentDispatcher,Playback.IsSpotify);
            var widget=new Widget(new Preferences(),false,true,media);
            bool wrote=false,modified=false; string path=Lyrics.ImportedPath(p.Artist,p.Title);
            bool wasPlaying=info.PlaybackStatus==GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            double original=0; int result=0;
            try {
                if(Lyrics.Find(p.Artist,p.Title)==null) {
                    Directory.CreateDirectory(Preferences.Library);
                    using(var stream=new FileStream(path,FileMode.CreateNew,FileAccess.Write))
                    using(var w=new StreamWriter(stream)) w.Write("[00:00]Timing check one\n[00:04]Timing check two\n[00:09]Timing check three");
                    wrote=true;
                }
                widget.Start();
                if(!await Until(()=>media.Track.Title==p.Title && media.Track.Art!=null && widget.IsVisible)) throw new Exception("Live metadata, artwork or visibility check did not complete.");
                Console.WriteLine("PASS real Spotify metadata, artwork, and live window");
                Console.WriteLine("Capabilities: play/pause="+media.CanToggle+" seek="+media.CanSeek+" next="+media.CanNext+" previous="+media.CanPrevious);
                original=media.Clock.Position;
                if(media.Clock.Duration<14 || !media.CanToggle || !media.CanSeek) throw new Exception("Spotify did not advertise a seekable track with play/pause support.");
                var file=Lyrics.Find(p.Artist,p.Title); var cues=Lyrics.Parse(Lyrics.Read(file));
                modified=true;
                if(wasPlaying && !await media.Command("toggle",0)) throw new Exception("Pause declined");
                if(!await Until(()=>!media.Clock.Playing)) throw new Exception("Pause did not propagate");
                var ui=(Grid)widget.Content;
                var bar=(Slider)ui.FindName("Seek");
                // Bypass Lilt's own command confirmation to simulate a seek from another app.
                foreach(double target in new[]{10.5,2.25}) {
                    var timer=Stopwatch.StartNew();
                    if(!await s.TryChangePlaybackPositionAsync(TimeSpan.FromSeconds(target).Ticks))
                        throw new Exception("External seek declined");
                    if(!await Until(()=>!media.Clock.Playing && Math.Abs(media.Clock.Position-target)<.25 &&
                        Math.Abs(bar.Value-target)<.25 && widget.ActiveCue==Lyrics.At(cues,target),1500))
                        throw new Exception("Paused external seek did not update the bar and lyric");
                    Console.WriteLine("PASS paused external seek to {0:F2}s in {1} ms",target,timer.ElapsedMilliseconds);
                }
                if(!await media.Command("seek",5.2)) throw new Exception("Seek declined");
                if(!await Until(()=>Math.Abs(media.Clock.Position-5.2)<1 && widget.ActiveCue==Lyrics.At(cues,media.Clock.Position))) throw new Exception("Real Spotify seek/cue did not converge");
                double frozen=media.Clock.Position; await Task.Delay(550);
                if(Math.Abs(media.Clock.Position-frozen)>.25) throw new Exception("Pause drift");
                Console.WriteLine("PASS real Spotify seek and paused lyric position");
                var rows=((Canvas)ui.FindName("Lines")).Children.OfType<Button>().Where(b=>b.IsEnabled).ToList();
                var line=rows.FirstOrDefault(b=>((Cue)b.Tag).Seconds>5.3) ?? rows.First();
                var start=((Cue)line.Tag).Seconds;
                line.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,line));
                if(!await Until(()=>media.Clock.Playing && Math.Abs(media.Clock.Position-start)<2 &&
                    Math.Abs(bar.Value-media.Clock.Position)<0.5 && widget.ActiveCue==Lyrics.At(cues,media.Clock.Position)))
                    throw new Exception("Lyric click, Spotify playback and progress bar did not converge.");
                Console.WriteLine("PASS real Spotify lyric click resumed playback at "+start+" seconds with synchronized progress bar");
                float? originalVolume=await Task.Run(()=>SpotifyVolume.Adjust(0));
                if(originalVolume==null) throw new Exception("No local Spotify mixer session found.");
                int delta=originalVolume.Value>=.5 ? -120 : 120;
                var wheel=new System.Windows.Input.MouseWheelEventArgs(System.Windows.Input.Mouse.PrimaryDevice,Environment.TickCount,delta) {
                    RoutedEvent=System.Windows.Input.Mouse.PreviewMouseWheelEvent };
                widget.RaiseEvent(wheel);
                await Until(()=>((Border)ui.FindName("VolumePill")).IsVisible);
                var adjusted=await Task.Run(()=>SpotifyVolume.Adjust(0));
                if(!adjusted.HasValue) throw new Exception("Spotify mixer session disappeared.");
                var restored=await Task.Run(()=>SpotifyVolume.Adjust(originalVolume.Value-adjusted.Value));
                if(Math.Abs(adjusted.Value-originalVolume.Value-delta/120f*.04f)>.002 || !restored.HasValue || Math.Abs(restored.Value-originalVolume.Value)>.002)
                    throw new Exception("Wheel volume change or restoration did not match.");
                Console.WriteLine("PASS widget wheel adjusted Spotify mixer by four percentage points and restored original volume");
            } catch(Exception e) { Console.WriteLine(e); result=1; }
                try {
                    var now=await s.TryGetMediaPropertiesAsync();
                    if(modified && now.Title==p.Title && now.Artist==p.Artist) {
                        if(media.Clock.Playing && !wasPlaying) { await media.Command("toggle",0); await Until(()=>!media.Clock.Playing); }
                        await media.Command("seek",original);
                        if(!media.Clock.Playing && wasPlaying) await media.Command("toggle",0);
                        Console.WriteLine("Restored original playback position and state.");
                    }
                } finally { widget.Quit(); if(wrote) File.Delete(path); }
            return result;
        }
        static async Task<int> CheckCatalog() {
            var result=await new OnlineLyrics().Find(new Track { Artist="Rick Astley",Title="Never Gonna Give You Up",Album="Whenever You Need Somebody" },213,System.Threading.CancellationToken.None);
            Console.WriteLine("Reference recording: "+result.Lines.Count+" synced cues. "+result.Message);
            return result.Lines.Count>0 ? 0 : 1;
        }
    }
}
